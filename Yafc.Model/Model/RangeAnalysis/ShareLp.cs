using System;
using System.Collections.Generic;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>
/// The share LP of a state: λ* = the largest share λ such that every goal (<see cref="RangeModel.IsGoal"/>) gets at least λ times its amount in
/// the state, while the sum of the imbalances of all rows stays within the threshold of the model. A goal gets between 0 and its amount: a full
/// chest at most its minimum, a requesting chest at most its maximum, a fixed target or a desired ingredient at most its amount.
/// </summary>
/// <remarks>
/// λ* is 1 exactly when the state is balanced (up to the threshold), and it is the share of every goal at an equal split when it is not. It
/// ranks the unbalanced states; whether a state is unbalanced is decided by the <see cref="Phase1Lp"/> alone.
/// Like the <see cref="Phase1Lp"/>, one instance is reused for many states, and the LP is solved in the scale of
/// <see cref="RangeModel.solverFactor"/>.
/// </remarks>
internal sealed class ShareLp : IDisposable {
    /// <summary>
    /// Two shares closer than this are equal, up to the tolerances of the solver. The imbalance budget raises a share above its exact value by
    /// more than this (by 3e-5 on a sample sheet), so only shares with the same budget are compared.
    /// </summary>
    public const double Noise = 1e-6;

    /// <summary>
    /// A goal is among the slowest (<see cref="SlowestGoals"/>) if it cannot get this share more than λ* while all goals keep λ*.
    /// </summary>
    public const double SlowestGain = 0.01;

    private readonly RangeModel model;
    private readonly bool dualSimplex;
    private readonly Solver solver;
    private readonly Variable share;
    private readonly Constraint?[] rows;
    /// <summary>For each goal row: the delivery to the goal.</summary>
    private readonly Variable?[] deliveries;
    /// <summary>For each goal row: delivery - (λ + gain) × amount ≥ 0.</summary>
    private readonly Constraint?[] minimums;
    /// <summary>For each goal row: its gain over λ, which only <see cref="SlowestGoals"/> allows.</summary>
    private readonly Variable?[] gains;

    /// <param name="dualSimplex">Use the dual simplex; the retry of a failed solve uses the other one.</param>
    public ShareLp(RangeModel model, bool dualSimplex = true) {
        this.model = model;
        this.dualSimplex = dualSimplex;
        solver = Phase1Lp.CreateGlop(dualSimplex, Phase1Lp.IterationLimit(model));
        share = solver.MakeNumVar(0, 1, "share");
        solver.Objective().SetCoefficient(share, 1);
        solver.Objective().SetMaximization();
        Constraint budget = solver.MakeConstraint(0, model.threshold * model.solverFactor, "budget");
        rows = Phase1Lp.AddSlackRows(solver, model, slack => budget.SetCoefficient(slack, 1));
        deliveries = new Variable?[model.rowCount];
        minimums = new Constraint?[model.rowCount];
        gains = new Variable?[model.rowCount];
        double[] zeroChests = new double[model.chests.Length];

        for (int row = 0; row < model.rowCount; row++) {
            if (rows[row] != null) {
                SetRowBounds(row, zeroChests);
            }
        }

        foreach (int row in model.goalRows) {
            // The goal's amount is replaced by its delivery: production minus consumption, minus the delivery, is within the bounds of 0.
            (double min, double max) = RangeModel.Bounds(model.rowKinds[row], 0);
            Constraint constraint = rows[row]!; // null-forgiving: goal rows are not free.
            constraint.SetBounds(min, max);
            Variable delivery = solver.MakeNumVar(0, 0, "a" + row);
            constraint.SetCoefficient(delivery, model.chestOfRow[row] >= 0 ? -1 : -Math.Sign(model.rowAmounts[row]));
            Constraint minimum = solver.MakeConstraint(0, double.PositiveInfinity, "share" + row);
            minimum.SetCoefficient(delivery, 1);
            deliveries[row] = delivery;
            minimums[row] = minimum;
            gains[row] = solver.MakeNumVar(0, 0, "gain" + row);

            if (model.chestOfRow[row] < 0) {
                SetGoalAmount(row, Math.Abs(model.rowAmounts[row]));
            }
        }

        for (int column = 0; column < model.columnCount; column++) {
            Variable variable = solver.MakeNumVar(0, double.PositiveInfinity, model.columnNames[column]);

            foreach ((int row, double amount) in model.columnEntries[column]) {
                rows[row]!.SetCoefficient(variable, amount); // null-forgiving: entries are never on free rows.
            }
        }
    }

    private void SetRowBounds(int row, double[] chestAmounts) {
        (double min, double max) = model.RowBounds(row, chestAmounts, RangeCopy.Real, -1);
        rows[row]!.SetBounds(min * model.solverFactor, max * model.solverFactor); // null-forgiving: only called for rows that are not free.
    }

    /// <summary>Sets the amount of a goal row: its delivery is between 0 and the amount, and at least λ times the amount.</summary>
    private void SetGoalAmount(int row, double amount) {
        double scaled = amount * model.solverFactor;
        deliveries[row]!.SetBounds(0, scaled); // null-forgiving: only called for goal rows.
        minimums[row]!.SetCoefficient(share, -scaled);
        minimums[row]!.SetCoefficient(gains[row]!, -scaled);
    }

    /// <summary>
    /// Returns λ* of the state with the given chest amounts, or NaN if the solver failed, also after a retry with the other simplex.
    /// </summary>
    public double Evaluate(double[] chestAmounts) {
        double result = SolveOnce(chestAmounts);

        if (!double.IsNaN(result)) {
            return result;
        }

        using ShareLp retry = new(model, !dualSimplex);

        return retry.SolveOnce(chestAmounts);
    }

    /// <summary>
    /// Returns the goals with an amount above 0 that cannot get <see cref="SlowestGain"/> more than <paramref name="lowest"/> (λ* of the state)
    /// while every goal keeps it: the goals that limit λ*. Returns <see langword="null"/> if the solver failed.
    /// </summary>
    public List<int>? SlowestGoals(double[] chestAmounts, double lowest) {
        SetState(chestAmounts);
        share.SetBounds(Math.Max(0, lowest - Noise), Math.Max(0, lowest - Noise));
        solver.Objective().SetCoefficient(share, 0);

        foreach (int row in model.goalRows) {
            gains[row]!.SetBounds(0, SlowestGain); // null-forgiving: every goal row has one.
            solver.Objective().SetCoefficient(gains[row]!, 1);
        }

        List<int>? slowest = null;

        if (solver.Solve() == Solver.ResultStatus.OPTIMAL) {
            slowest = [.. model.goalRows.Where(row => GoalAmount(row, chestAmounts) > 0 && gains[row]!.SolutionValue() < SlowestGain / 2)];
        }

        share.SetBounds(0, 1);
        solver.Objective().SetCoefficient(share, 1);

        foreach (int row in model.goalRows) {
            gains[row]!.SetBounds(0, 0);
            solver.Objective().SetCoefficient(gains[row]!, 0);
        }

        return slowest;
    }

    /// <summary>Returns the amount of a goal row in a state.</summary>
    private double GoalAmount(int row, double[] chestAmounts) {
        int chest = model.chestOfRow[row];

        return chest >= 0 ? chestAmounts[chest] : Math.Abs(model.rowAmounts[row]);
    }

    private double SolveOnce(double[] chestAmounts) {
        SetState(chestAmounts);

        return solver.Solve() == Solver.ResultStatus.OPTIMAL ? share.SolutionValue() : double.NaN;
    }

    private void SetState(double[] chestAmounts) {
        for (int i = 0; i < model.chests.Length; i++) {
            int row = model.chests[i].row;

            if (deliveries[row] != null) {
                SetGoalAmount(row, chestAmounts[i]);
            }
            else {
                SetRowBounds(row, chestAmounts);
            }
        }
    }

    public void Dispose() => solver.Dispose();
}
