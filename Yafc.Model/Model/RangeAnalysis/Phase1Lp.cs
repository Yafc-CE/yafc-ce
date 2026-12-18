using System;
using System.Collections.Generic;
using System.Globalization;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>
/// The classification of a chest state by the range analysis.
/// </summary>
internal enum StateClass {
    /// <summary>An explicit solution balances the state, up to the threshold of the model (the rounding errors).</summary>
    Balanced,
    /// <summary>The smallest imbalance of the state is above the threshold of the model.</summary>
    Unbalanced,
    /// <summary>The solver did not find the optimum, even after a retry. This is never read as "balanced" nor as "unbalanced".</summary>
    Unknown,
}

/// <summary>
/// The result of the phase-1 linear program for one state.
/// </summary>
/// <param name="status">The classification of the state.</param>
/// <param name="imbalance">The smallest imbalance Φ found by the solver (its objective value), or NaN if it did not find the optimum.</param>
/// <param name="residual">The imbalance of <paramref name="recipesPerSecond"/>, computed directly; at least Φ.</param>
/// <param name="recipesPerSecond">The solution, or <see langword="null"/>.</param>
/// <param name="chestAmounts">The chest amounts of the state.</param>
internal sealed record StateSolution(StateClass status, double imbalance, double residual, double[]? recipesPerSecond, double[] chestAmounts);

/// <summary>
/// The phase-1 linear program: Φ = min Σ_ℓ (s⁺_ℓ + s⁻_ℓ) such that each row ℓ of A r + s⁺ - s⁻ is within its bounds and
/// r ≥ 0. Φ is the smallest imbalance of a state; the state is unbalanced if Φ is above the threshold of the model.
/// </summary>
/// <remarks>
/// One instance is reused for many states (warm start): a state only changes the bounds of the chest rows (and of the target row of the cone).
/// It can describe the real model or one of its copies (<see cref="RangeCopy"/>).
/// The LP is solved in the scale of <see cref="RangeModel.solverFactor"/>, and its results are scaled back. The default (strict) tolerances of
/// GLOP are used, not the relaxed ones of the normal solve.
/// </remarks>
internal sealed class Phase1Lp : IDisposable {
    private readonly RangeModel model;
    private readonly RangeCopy copy;
    private readonly bool dualSimplex;
    private readonly Solver solver;
    private readonly Variable[] vars;
    private readonly Constraint?[] constraints;
    /// <summary>The target row of the cone whose bounds are set, or -1.</summary>
    private int target = -1;

    /// <summary>
    /// For tests, on the current thread: the states whose chest amounts this returns <see langword="true"/> for are not solved, as if the solver
    /// failed, so they are <see cref="StateClass.Unknown"/>.
    /// </summary>
    [ThreadStatic] internal static Func<double[], bool>? simulatedFailure;

    /// <param name="copy">The model or the copy that this describes.</param>
    /// <param name="dualSimplex">Use the dual simplex (the primal simplex returned ABNORMAL for some states in the benchmark). The retry
    /// of a failed solve uses the other simplex.</param>
    public Phase1Lp(RangeModel model, RangeCopy copy, bool dualSimplex = true) {
        this.model = model;
        this.copy = copy;
        this.dualSimplex = dualSimplex;
        solver = CreateGlop(dualSimplex, IterationLimit(model));
        Objective objective = solver.Objective();
        objective.SetMinimization();
        vars = new Variable[model.columnCount];

        for (int column = 0; column < vars.Length; column++) {
            vars[column] = solver.MakeNumVar(0, double.PositiveInfinity, model.columnNames[column]);
        }

        constraints = AddSlackRows(solver, model, slack => objective.SetCoefficient(slack, 1));
        double[] zeroChests = new double[model.chests.Length];

        for (int row = 0; row < constraints.Length; row++) {
            if (constraints[row] != null) {
                SetRowBounds(row, zeroChests);
            }
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach ((int row, double amount) in model.columnEntries[column]) {
                constraints[row]!.SetCoefficient(vars[column], amount); // null-forgiving: entries are never on free rows.
            }
        }
    }

    /// <summary>
    /// Adds a constraint without bounds for each row of <paramref name="model"/> that is not free, with the slack variables s⁺ and s⁻
    /// (row + s⁺ - s⁻), and returns the constraints (<see langword="null"/> for the free rows).
    /// </summary>
    /// <param name="slack">Receives each slack variable, to add it to the total imbalance.</param>
    internal static Constraint?[] AddSlackRows(Solver solver, RangeModel model, Action<Variable> slack) {
        Constraint?[] rows = new Constraint?[model.rowCount];

        for (int row = 0; row < rows.Length; row++) {
            if (model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            Constraint constraint = solver.MakeConstraint(double.NegativeInfinity, double.PositiveInfinity, model.rowNames[row]);
            Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + row);
            Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + row);
            constraint.SetCoefficient(positive, 1);
            constraint.SetCoefficient(negative, -1);
            slack(positive);
            slack(negative);
            rows[row] = constraint;
        }

        return rows;
    }

    /// <summary>
    /// Creates a GLOP solver with its default (strict) tolerances, which stops after <paramref name="iterationLimit"/> simplex iterations
    /// (<see cref="IterationLimit"/>).
    /// </summary>
    internal static Solver CreateGlop(bool dualSimplex, long iterationLimit) {
        Solver solver = Solver.CreateSolver("GLOP_LINEAR_PROGRAMMING");
        string parameters = (dualSimplex ? "use_dual_simplex:true " : "") + "max_number_of_iterations:" + iterationLimit.ToString(CultureInfo.InvariantCulture);
        _ = solver.SetSolverSpecificParametersAsString(parameters);

        return solver;
    }

    /// <summary>
    /// Returns the largest number of simplex iterations of one linear program of the range analysis: 10 × (3 × rows + columns), at least
    /// 10 000. On the sample sheets the linear programs needed about 1 iteration per row and column, so this only stops a solver that stalls
    /// (GLOP once ran for minutes on one LP). A stopped solve is handled like a failed one: it is retried with the other simplex, or the state is
    /// unknown.
    /// </summary>
    internal static long IterationLimit(RangeModel model) => Math.Max(10_000, 10L * ((3L * model.rowCount) + model.columnCount));

    private void SetRowBounds(int row, double[] chestAmounts) {
        (double min, double max) = model.RowBounds(row, chestAmounts, copy, target);
        double factor = model.solverFactor;
        constraints[row]!.SetBounds(min * factor, max * factor); // null-forgiving: only called for rows that are not free.
    }

    /// <summary>
    /// Solves the state with the given chest amounts and classifies it. A result that is not optimal, or whose solution contradicts its
    /// objective value, is retried once in a fresh instance with the other simplex; if that fails too, the state is
    /// <see cref="StateClass.Unknown"/>.
    /// </summary>
    /// <param name="target">For <see cref="RangeCopy.Cone"/>: the row that keeps its amount, a goal.</param>
    public StateSolution Evaluate(double[] chestAmounts, int target = -1) {
        StateSolution solution = SolveOnce(chestAmounts, target);

        if (solution.status != StateClass.Unknown) {
            return solution;
        }

        using Phase1Lp retry = new(model, copy, !dualSimplex);

        return retry.SolveOnce(chestAmounts, target);
    }

    private StateSolution SolveOnce(double[] chestAmounts, int newTarget) {
        if (newTarget != target) {
            int oldTarget = target;
            target = newTarget;

            foreach (int row in (ReadOnlySpan<int>)[oldTarget, newTarget]) {
                if (row >= 0 && constraints[row] != null) {
                    SetRowBounds(row, chestAmounts);
                }
            }
        }

        foreach (RangeChest chest in model.chests) {
            SetRowBounds(chest.row, chestAmounts);
        }

        Solver.ResultStatus status = simulatedFailure?.Invoke(chestAmounts) == true ? Solver.ResultStatus.ABNORMAL : solver.Solve();

        if (status != Solver.ResultStatus.OPTIMAL) {
            return new StateSolution(StateClass.Unknown, double.NaN, double.NaN, null, chestAmounts);
        }

        double imbalance = solver.Objective().Value() / model.solverFactor;
        double[] recipesPerSecond = new double[vars.Length];

        for (int column = 0; column < vars.Length; column++) {
            // The solution may be negative by the solver's tolerance; the direct check of the imbalance needs an exact solution.
            recipesPerSecond[column] = Math.Max(vars[column].SolutionValue() / model.solverFactor, 0);
        }

        double residual = model.Imbalance(recipesPerSecond, chestAmounts, copy, target);
        StateClass state = residual <= model.threshold ? StateClass.Balanced : imbalance > model.threshold ? StateClass.Unbalanced : StateClass.Unknown;

        return new StateSolution(state, imbalance, residual, recipesPerSecond, chestAmounts);
    }

    /// <summary>
    /// Returns the rows that a solution leaves unbalanced, the largest first.
    /// </summary>
    public static List<RangeRowImbalance> Imbalances(RangeModel model, StateSolution solution) {
        List<RangeRowImbalance> imbalances = [];

        if (solution.recipesPerSecond != null) {
            _ = model.Imbalance(solution.recipesPerSecond, solution.chestAmounts, RangeCopy.Real, imbalances: imbalances);
        }

        imbalances.Sort((a, b) => Math.Abs(b.amount).CompareTo(Math.Abs(a.amount)));

        return imbalances;
    }

    public void Dispose() => solver.Dispose();
}
