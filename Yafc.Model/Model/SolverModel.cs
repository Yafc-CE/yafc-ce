using System;
using System.Collections.Generic;
using System.Linq;
using Google.OrTools.LinearSolver;
using Serilog;
using Yafc.Core;

namespace Yafc.Model;

/// <summary>
/// Describes the linear program that <see cref="ProductionTable.Solve"/> asks the solver to solve. It has one column (variable) for each
/// <see cref="ISolverRow"/>, which is the number of recipe runs per second, and one row (constraint) for each <see cref="IProductionLink"/>,
/// which constrains the production minus the consumption of the linked goods. The columns and rows are numbered in the order of
/// <see cref="recipes"/> and <see cref="links"/>.
/// </summary>
/// <remarks>
/// This is not an immutable snapshot: <see cref="recipes"/> and <see cref="links"/> are the live objects of the production table, and the
/// infeasibility diagnostics of <see cref="Solve"/> read them, and the costs in the <see cref="CostAnalysis"/>. So <see cref="Solve"/> must only run
/// where the model that built this object may be read. Background work that outlasts changes of the model has to copy the numbers it needs first.
/// </remarks>
internal sealed class SolverModel(List<ISolverRow> recipes, List<IProductionLink> links) {
    private static readonly ILogger logger = Logging.GetLogger<SolverModel>();

    /// <summary>
    /// A slack that is not larger than this share of the production and consumption of its link is a rounding error, not an imbalance. The
    /// amounts and the fixed building counts are floats, which have a precision of about 1e-7.
    /// </summary>
    private const double SlackNoiseShare = 1e-6;

    /// <summary>
    /// One entry of the constraint matrix: one run of the recipe in <see cref="column"/> produces <paramref name="amount"/> (consumes,
    /// if negative) of the goods of the link in <see cref="row"/>, in total.
    /// </summary>
    internal readonly record struct Coefficient(int row, int column, float amount);

    /// <summary>
    /// A desired product of the root table in the range analysis mode: its chest is full at <paramref name="min"/>, and requests
    /// <paramref name="max"/>.
    /// </summary>
    /// <param name="row">The row of the desired product's link.</param>
    internal readonly record struct Chest(int row, double min, double max, ProductionLink link);

    internal sealed class Solution(Solver.ResultStatus status, bool diagnosticsRan) {
        /// <summary>
        /// The status of the solver run that gave this solution. If <see cref="diagnosticsRan"/> is <see langword="true"/>, this is a run
        /// that included the slack variables.
        /// </summary>
        public Solver.ResultStatus status { get; } = status;
        /// <summary>
        /// <see langword="true"/> if the model without slack variables had no solution, and the model was solved again with the slack variables.
        /// <see langword="false"/> if that solve showed that the model has no imbalance, except for rounding errors.
        /// </summary>
        public bool diagnosticsRan { get; } = diagnosticsRan;
        /// <summary>
        /// <see langword="true"/> if this solution only minimized the slack, because the solver could not find the cheapest solution with the
        /// least slack. Only valid if <see cref="diagnosticsRan"/> and <see cref="hasSolution"/>.
        /// </summary>
        public bool costsIgnored { get; init; }
        /// <summary>
        /// <see langword="true"/> if <see cref="status"/> is a status that provides values for the other properties.
        /// </summary>
        public bool hasSolution => status is Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE;
        /// <summary>
        /// The value of each column. Only valid if <see cref="hasSolution"/> is <see langword="true"/>.
        /// </summary>
        public double[] recipesPerSecond { get; init; } = [];
        /// <summary>
        /// The basis status of each row. Only valid if <see cref="hasSolution"/> is <see langword="true"/>.
        /// </summary>
        public Solver.BasisStatus[] rowBasisStatus { get; init; } = [];
        /// <summary>
        /// For each row, the value of the slack variable that lets the row have unneeded production, or <see langword="null"/> if the row has no
        /// such slack variable or does not use it. Only valid if <see cref="diagnosticsRan"/> and <see cref="hasSolution"/>.
        /// </summary>
        public double?[] positiveSlack { get; init; } = [];
        /// <summary>
        /// For each row, the value of the slack variable that lets the row have unmet consumption, or <see langword="null"/> if the row has no
        /// such slack variable or does not use it. Only valid if <see cref="diagnosticsRan"/> and <see cref="hasSolution"/>.
        /// </summary>
        public double?[] negativeSlack { get; init; } = [];
    }

    /// <summary>
    /// The recipe rows of the columns. These are the live rows of the model, not copies.
    /// </summary>
    public List<ISolverRow> recipes { get; } = recipes;
    /// <summary>
    /// The links of the rows. These are the live links of the model, not copies.
    /// </summary>
    public List<IProductionLink> links { get; } = links;

    /// <summary>
    /// The name of each column, for the solver's logs.
    /// </summary>
    public string[] columnNames { get; } = new string[recipes.Count];
    /// <summary>
    /// The objective coefficient (cost per recipe run per second) of each column.
    /// </summary>
    public double[] columnCosts { get; } = new double[recipes.Count];
    /// <summary>
    /// If not <see langword="null"/>, the column is fixed to this number of recipe runs per second.
    /// </summary>
    public double?[] fixedRecipesPerSecond { get; } = new double?[recipes.Count];
    /// <summary>
    /// In the range analysis mode, the desired products of the root table, with the amounts of their chests. Empty otherwise.
    /// </summary>
    public List<Chest> chests { get; } = [];
    /// <summary>
    /// The name of each row, for the solver's logs.
    /// </summary>
    public string[] rowNames { get; } = new string[links.Count];
    /// <summary>
    /// The lower bound of each row. Rows that should not constrain the solution have infinite bounds.
    /// </summary>
    public double[] rowMin { get; } = new double[links.Count];
    /// <summary>
    /// The upper bound of each row. Rows that should not constrain the solution have infinite bounds.
    /// </summary>
    public double[] rowMax { get; } = new double[links.Count];
    /// <summary>
    /// For each row, an imbalance that the solve allows beyond <see cref="rowMin"/> and <see cref="rowMax"/>: a positive value raises the upper
    /// bound (a surplus), a negative value lowers the lower bound (a shortage). Used to show an unbalanced scenario of the range analysis
    /// (<see cref="ChestScenario.solveImbalances"/>); the analysis itself ignores it.
    /// </summary>
    public double[] rowAllowedImbalance { get; } = new double[links.Count];
    /// <summary>
    /// The entries of the constraint matrix, with one entry for each row and column, in the order in which <see cref="AddCoefficient"/> first
    /// received the row and column. An entry can be 0, if the amounts for its row and column cancel each other.
    /// </summary>
    public IReadOnlyList<Coefficient> coefficients => coefficientList;
    private readonly List<Coefficient> coefficientList = [];
    private readonly Dictionary<(int row, int column), int> coefficientIndices = [];

    /// <summary>
    /// Adds <paramref name="amount"/> to the entry of the constraint matrix for <paramref name="row"/> and <paramref name="column"/>.
    /// The amounts are added in <see langword="float"/>, in the order they are added: the sum depends on the order, and the solver also stores floats.
    /// </summary>
    public void AddCoefficient(int row, int column, float amount) {
        if (coefficientIndices.TryGetValue((row, column), out int index)) {
            coefficientList[index] = new Coefficient(row, column, amount + coefficientList[index].amount);
        }
        else {
            coefficientIndices.Add((row, column), coefficientList.Count);
            coefficientList.Add(new Coefficient(row, column, amount));
        }
    }

    /// <summary>
    /// Solves this model, without the presolve if the solver finds no solution with it. If it has no solution, this reports the likely cause by
    /// solving it again, with slack variables added to the rows that could be the reason (see
    /// <see cref="ProductionTable.GetInfeasibilityCandidates"/>), or to every row if that has no solution either. That solve finds the least slack,
    /// weighted by the cost of the goods, and another solve finds the cheapest solution with that slack.
    /// </summary>
    public Solution Solve() {
        using Solver solver = DataUtils.CreateSolver();
        Objective objective = solver.Objective();
        objective.SetMinimization();
        Variable[] vars = new Variable[recipes.Count];

        for (int i = 0; i < vars.Length; i++) {
            Variable variable = solver.MakeNumVar(0f, double.PositiveInfinity, columnNames[i]);

            if (fixedRecipesPerSecond[i] is double fixedRps) {
                variable.SetBounds(fixedRps, fixedRps);
            }

            vars[i] = variable;
        }

        Constraint[] constraints = new Constraint[links.Count];

        for (int i = 0; i < constraints.Length; i++) {
            double allowed = rowAllowedImbalance[i];
            constraints[i] = solver.MakeConstraint(rowMin[i] + Math.Min(allowed, 0), rowMax[i] + Math.Max(allowed, 0), rowNames[i]);
        }

        foreach ((int row, int column, float amount) in coefficients) {
            constraints[row].SetCoefficient(vars[column], amount);
        }

        SetCostObjective(objective, vars);
        Solver.ResultStatus result = solver.Solve();

        if (result is not Solver.ResultStatus.FEASIBLE and not Solver.ResultStatus.OPTIMAL) {
            // The presolve can fail numerically (ABNORMAL), or make a feasible model look infeasible (https://github.com/google/or-tools/issues/5796).
            // The diagnostics below also solve without it.
            solver.DisablePresolve();
            Solver.ResultStatus presolveResult = result;
            result = solver.Solve();

            logger.Information("Solver returned {presolveResult} with the presolve, and {result} without it", presolveResult, result);
        }

        if (result is Solver.ResultStatus.FEASIBLE or Solver.ResultStatus.OPTIMAL) {
            return ReadSolution(result, vars, constraints, [], diagnosticsRan: false);
        }

        // The slack of expensive goods is small, so by default the solver can stop with an imbalance of them that is not needed.
        solver.RequireExactOptimum();
        objective.Clear();
        (List<IProductionLink> deadlocks, List<IProductionLink> splits) = ProductionTable.GetInfeasibilityCandidates(recipes);
        (Variable? positive, Variable? negative)[] slackVars = new (Variable? positive, Variable? negative)[links.Count];
        List<Variable> allSlackVars = [];

        // The slack is the imbalance divided by the cost, so the solver avoids an imbalance of cheap goods the most. A cost of 0 would make the slack
        // useless and an infinite cost would break the model, so goods with a cost of 0, such as the science of technologies, get the smallest cost
        // of the linked goods, and goods with an infinite cost get the largest.
        List<float> usableCosts = [.. links.Select(goodsCost).Where(c => float.IsFinite(c) && c > 0).DefaultIfEmpty(1)];
        float minCost = usableCosts.Min();
        float maxCost = usableCosts.Max();

        // Solution does not exist. Adding slack variables to find the reason: negative slack to possible deadlocks (loops), positive slack to splits.
        foreach (IProductionLink link in deadlocks) {
            addSlack(link, negative: true);
        }

        foreach (IProductionLink link in splits) {
            addSlack(link, negative: false);
        }

        result = solver.Solve();
        logger.Information("Solver finished with result {result}", result);

        if (result is not Solver.ResultStatus.FEASIBLE and not Solver.ResultStatus.OPTIMAL) {
            // The slack on the likely reasons is not enough, for example with building counts fixed to amounts that do not fit together. Allow the
            // slack on every link, so that the solution still shows the links that cannot be balanced.
            foreach (IProductionLink link in links) {
                if (slackVars[link.solverIndex].negative == null) {
                    addSlack(link, negative: true);
                }

                if (slackVars[link.solverIndex].positive == null) {
                    addSlack(link, negative: false);
                }
            }

            result = solver.Solve();
            logger.Information("Solver finished with the slack on every link with result {result}", result);

            if (result is not Solver.ResultStatus.FEASIBLE and not Solver.ResultStatus.OPTIMAL) {
                return new Solution(result, true);
            }
        }

        Solution leastSlack = ReadSolution(result, vars, constraints, slackVars, diagnosticsRan: true, costsIgnored: true);

        // The slack solve ignored the recipe costs, so find the cheapest solution that needs no more slack on any link. A limit on the total
        // slack would not be precise enough for a link with a much smaller slack than another link. The values must be read before the model
        // changes.
        List<double> slackValues = allSlackVars.ConvertAll(slack => Math.Max(slack.SolutionValue(), 0));

        for (int i = 0; i < allSlackVars.Count; i++) {
            allSlackVars[i].SetUb(slackValues[i]);
        }

        objective.Clear();
        SetCostObjective(objective, vars);
        result = solver.Solve();
        logger.Information("Solver finished the cheapest solution with the least slack with result {result}", result);

        if (result is not Solver.ResultStatus.FEASIBLE and not Solver.ResultStatus.OPTIMAL) {
            return leastSlack;
        }

        Solution cheapest = ReadSolution(result, vars, constraints, slackVars, diagnosticsRan: true);

        // If no link has an imbalance, only rounding errors made the model look infeasible, so this is its normal solution.
        bool isBalanced = cheapest.positiveSlack.Concat(cheapest.negativeSlack).All(slack => slack is null);

        return isBalanced ? ReadSolution(result, vars, constraints, [], diagnosticsRan: false) : cheapest;

        static float goodsCost(IProductionLink link) => MathF.Abs(link.goods.target.Cost());

        // Adds a slack variable, for cost of the goods per unit, that lets the link have unmet consumption (negative) or unneeded production.
        void addSlack(IProductionLink link, bool negative) {
            if (link.DisplayLink is null) {
                // The user cannot see the energy link of a row with several fuels. The slack on the links of its fuels can balance it.
                return;
            }

            float cost = goodsCost(link);

            if (cost == 0) {
                cost = minCost;
            }
            else if (!float.IsFinite(cost)) {
                cost = maxCost;
            }

            Variable slack = solver.MakeNumVar(0d, double.PositiveInfinity, (negative ? "negative-slack." : "positive-slack.") + link.goods.QualityName());
            constraints[link.solverIndex].SetCoefficient(slack, negative ? cost : -cost);
            objective.SetCoefficient(slack, 1f);

            if (negative) {
                slackVars[link.solverIndex].negative = slack;
            }
            else {
                slackVars[link.solverIndex].positive = slack;
            }

            allSlackVars.Add(slack);
        }
    }

    private void SetCostObjective(Objective objective, Variable[] vars) {
        for (int i = 0; i < vars.Length; i++) {
            objective.SetCoefficient(vars[i], columnCosts[i]);
        }
    }

    private Solution ReadSolution(Solver.ResultStatus result, Variable[] vars, Constraint[] constraints,
        (Variable? positive, Variable? negative)[] slackVars, bool diagnosticsRan, bool costsIgnored = false) {

        double?[] positiveSlackValues = new double?[constraints.Length];
        double?[] negativeSlackValues = new double?[constraints.Length];

        // The production plus the consumption of each link.
        double[] linkFlows = new double[constraints.Length];

        foreach ((int row, int column, float amount) in coefficients) {
            linkFlows[row] += Math.Abs(amount * vars[column].SolutionValue());
        }

        for (int i = 0; i < slackVars.Length; i++) {
            positiveSlackValues[i] = readSlack(slackVars[i].positive, i);
            negativeSlackValues[i] = readSlack(slackVars[i].negative, i);
        }

        double[] recipesPerSecond = new double[vars.Length];

        for (int i = 0; i < vars.Length; i++) {
            recipesPerSecond[i] = vars[i].SolutionValue();
        }

        Solver.BasisStatus[] rowBasisStatus = new Solver.BasisStatus[constraints.Length];

        for (int i = 0; i < constraints.Length; i++) {
            rowBasisStatus[i] = constraints[i].BasisStatus();
        }

        return new Solution(result, diagnosticsRan) {
            costsIgnored = costsIgnored,
            recipesPerSecond = recipesPerSecond,
            rowBasisStatus = rowBasisStatus,
            positiveSlack = positiveSlackValues,
            negativeSlack = negativeSlackValues,
        };

        // Returns null if the link does not use the slack.
        double? readSlack(Variable? slack, int row) {
            if (slack is null) {
                return null;
            }

            double value = slack.SolutionValue();
            // The value is divided by the cost of the goods, so it must be converted to compare it with the flow.
            double amount = Math.Abs(value * constraints[row].GetCoefficient(slack));

            return amount > linkFlows[row] * SlackNoiseShare ? value : null;
        }
    }
}
