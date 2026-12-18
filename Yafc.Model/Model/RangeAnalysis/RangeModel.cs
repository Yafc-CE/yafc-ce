using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// How a row of the range analysis constrains the production minus the consumption of its goods.
/// </summary>
internal enum RangeRowKind {
    /// <summary>The row does not constrain the solution (the link has no producer or no consumer).</summary>
    Free,
    /// <summary><see cref="LinkAlgorithm.Match"/>: production minus consumption equals the amount.</summary>
    Equal,
    /// <summary><see cref="LinkAlgorithm.AllowOverProduction"/>: production minus consumption is at least the amount.</summary>
    AtLeast,
    /// <summary><see cref="LinkAlgorithm.AllowOverConsumption"/>: production minus consumption is at most the amount.</summary>
    AtMost,
}

/// <summary>
/// The linear program that a <see cref="Phase1Lp"/> describes: the model itself or one of its copies.
/// </summary>
internal enum RangeCopy {
    /// <summary>The model itself.</summary>
    Real,
    /// <summary>The homogeneous copy: the rows that are not chests have the amount 0.</summary>
    Homogeneous,
    /// <summary>
    /// The tangent cone of the model at the zero plan: the plans that are allowed near "nothing runs", scaled up. A row that the zero plan
    /// satisfies with room to spare does not constrain them, and a goal (<see cref="RangeModel.IsGoal"/>) is open in its direction. Only the
    /// target row of <see cref="Phase1Lp.Evaluate"/> keeps its amount: the target stalls (it cannot get anything at all) exactly when that is
    /// unbalanced.
    /// </summary>
    Cone,
}

/// <summary>
/// A desired product of the root table whose amount depends on its output chest: <see cref="min"/> when the chest is full, <see cref="max"/>
/// when it is requesting.
/// </summary>
/// <param name="row">The row of the desired product's link.</param>
/// <param name="link">The desired product, or <see langword="null"/> in models that are not built from a sheet (tests).</param>
internal sealed record RangeChest(int row, double min, double max, ProductionLink? link) {
    public double delta => max - min;

    public double Amount(bool requesting) => requesting ? max : min;
}

/// <summary>
/// One link that a solution of the range analysis cannot balance.
/// </summary>
/// <param name="row">The row of the link.</param>
/// <param name="amount">The imbalance in the link's units per second: positive for production that nothing can consume (surplus), negative for
/// consumption that nothing can supply (shortage).</param>
/// <param name="throughput">The production plus the consumption of the row in the solution, in the link's units per second: the scale of the
/// rounding errors of the row.</param>
internal readonly record struct RangeRowImbalance(int row, double amount, double throughput);

/// <summary>
/// The linear program of one sheet, as the range analysis sees it: the rows of the links with their constant amounts, the columns of
/// the recipes, and the chests, whose rows change between the states. The numbers are copied, so the analysis can run on a
/// background thread without touching the sheet.
/// </summary>
/// <remarks>
/// A state is unbalanced when its smallest total imbalance Φ (the sum over the rows, each in its own units) is above <see cref="threshold"/>.
/// The threshold only separates real imbalances from the rounding errors of the solvers: by default it is <see cref="NoiseShare"/> of
/// <see cref="amountScale"/>, so it scales with the amounts of the sheet, like the imbalances and the rounding errors.
/// </remarks>
internal sealed class RangeModel {
    /// <summary>
    /// The threshold of a sheet as a share of its <see cref="amountScale"/>. On the sample sheets, at 0.001 to 1000 times their amounts, the
    /// rounding errors of the solvers stayed below 6e-11 of the amounts, and the smallest real imbalance was 3.5e-9 of them.
    /// </summary>
    public const double NoiseShare = 1e-9;
    /// <summary>
    /// The sum of the amounts in the linear programs of the analysis (see <see cref="solverFactor"/>). GLOP's tolerances are absolute: with
    /// tiny amounts it reported a real imbalance as 0, with this scale it did not.
    /// </summary>
    public const double SolverAmountSum = 100;

    /// <param name="columnNames">The name of each column, for the solver's logs.</param>
    /// <param name="rowNames">The name of each row, for the solver's logs.</param>
    /// <param name="rowKinds">How each row constrains the solution.</param>
    /// <param name="rowAmounts">The amount of each row that is not a chest.</param>
    /// <param name="columnEntries">For each column, the non-zero coefficients (row, production minus consumption of one recipe run).</param>
    /// <param name="chests">The chests. Each chest has its own row, and <see cref="RangeChest.delta"/> is above 0.</param>
    /// <param name="threshold">The largest total imbalance that does not make a state unbalanced, per second, or <see langword="null"/> for
    /// <see cref="NoiseShare"/> of <see cref="amountScale"/>.</param>
    /// <param name="rowLinks">The link of each row, for the messages and the scenario view; <see langword="null"/> in tests.</param>
    public RangeModel(string[] columnNames, string[] rowNames, RangeRowKind[] rowKinds, double[] rowAmounts,
        (int row, double amount)[][] columnEntries, RangeChest[] chests, double? threshold = null, IProductionLink?[]? rowLinks = null) {

        this.columnNames = columnNames;
        this.rowNames = rowNames;
        this.rowKinds = rowKinds;
        this.rowAmounts = rowAmounts;
        this.columnEntries = columnEntries;
        this.chests = chests;
        this.rowLinks = rowLinks ?? new IProductionLink?[rowNames.Length];
        chestOfRow = new int[rowNames.Length];
        Array.Fill(chestOfRow, -1);
        isHomogeneous = true;

        foreach (RangeChest chest in chests) {
            amountScale += chest.max;
        }

        for (int i = 0; i < chests.Length; i++) {
            if (rowKinds[chests[i].row] == RangeRowKind.Free || chests[i].delta <= 0 || chestOfRow[chests[i].row] >= 0) {
                throw new ArgumentException("Each chest needs its own constrained row and a positive range.", nameof(chests));
            }

            chestOfRow[chests[i].row] = i;
            isHomogeneous &= chests[i].min == 0;
        }

        List<int> goals = [];

        for (int row = 0; row < rowNames.Length; row++) {
            isHomogeneous &= rowKinds[row] == RangeRowKind.Free || chestOfRow[row] >= 0 || rowAmounts[row] == 0;
            int chest = chestOfRow[row];

            if (rowKinds[row] != RangeRowKind.Free && chest < 0) {
                amountScale += Math.Abs(rowAmounts[row]);
            }

            if (IsGoal(rowKinds[row], chest >= 0 ? chests[chest].max : rowAmounts[row])) {
                goals.Add(row);
            }
        }

        goalRows = [.. goals];
        this.threshold = threshold ?? (NoiseShare * amountScale);
    }

    public string[] columnNames { get; }
    public string[] rowNames { get; }
    public RangeRowKind[] rowKinds { get; }
    public double[] rowAmounts { get; }
    public (int row, double amount)[][] columnEntries { get; }
    public RangeChest[] chests { get; }
    public double threshold { get; }
    /// <summary>The sum of the absolute amounts of the rows, with the chests at their maximum, per second: the scale of the sheet's numbers.</summary>
    public double amountScale { get; }
    /// <summary>
    /// The linear programs of the analysis (except the normal one) solve for this factor times the rates, so that their amounts add up to
    /// <see cref="SolverAmountSum"/>.
    /// </summary>
    public double solverFactor => amountScale > 0 ? SolverAmountSum / amountScale : 1;
    /// <summary>The link of each row. The analysis only reads its goods, which never change.</summary>
    public IProductionLink?[] rowLinks { get; }

    /// <summary>For each row, the index of its chest, or -1.</summary>
    public int[] chestOfRow { get; }

    /// <summary>
    /// <see langword="true"/> if every row that is not a chest has the amount 0, and every chest has the minimum 0.
    /// Then the imbalance of every state is at most the sum of the imbalances of the states in which one chest requests.
    /// </summary>
    public bool isHomogeneous { get; }

    /// <summary>
    /// The rows that are goals (<see cref="IsGoal"/>): the chests that are goals when they request, and the rows with a constant amount that are
    /// goals, such as fixed targets and desired ingredients.
    /// </summary>
    public int[] goalRows { get; }

    public int columnCount => columnNames.Length;
    public int rowCount => rowNames.Length;

    /// <summary>
    /// Returns the bounds of production minus consumption of a row of the given kind and amount.
    /// </summary>
    public static (double min, double max) Bounds(RangeRowKind kind, double amount) => kind switch {
        RangeRowKind.Equal => (amount, amount),
        RangeRowKind.AtLeast => (amount, double.PositiveInfinity),
        RangeRowKind.AtMost => (double.NegativeInfinity, amount),
        _ => (double.NegativeInfinity, double.PositiveInfinity),
    };

    /// <summary>
    /// Returns <see langword="true"/> if a row of the given kind and amount is a goal: the zero plan does not satisfy it, so the factory must
    /// deliver something to it (a production, or a consumption for a negative amount). A goal gets between 0 and its amount: a chest that is
    /// full or requesting, a fixed target, or a desired ingredient that the factory consumes.
    /// </summary>
    public static bool IsGoal(RangeRowKind kind, double amount) => kind switch {
        RangeRowKind.Equal => amount != 0,
        RangeRowKind.AtLeast => amount > 0,
        RangeRowKind.AtMost => amount < 0,
        _ => false,
    };

    /// <summary>
    /// Returns the chest amounts of a state.
    /// </summary>
    /// <param name="requesting">For each chest, <see langword="true"/> if it requests (Max), or <see langword="false"/> if it is full (Min).</param>
    public double[] ChestAmounts(bool[] requesting) {
        double[] amounts = new double[chests.Length];

        for (int i = 0; i < chests.Length; i++) {
            amounts[i] = chests[i].Amount(requesting[i]);
        }

        return amounts;
    }

    /// <summary>
    /// Returns the bounds of production minus consumption of a row in a state of the model or of one of its copies.
    /// </summary>
    /// <param name="target">For <see cref="RangeCopy.Cone"/>: the row that keeps its amount.</param>
    public (double min, double max) RowBounds(int row, double[] chestAmounts, RangeCopy copy, int target) {
        int chest = chestOfRow[row];
        double amount = chest >= 0 ? chestAmounts[chest] : copy == RangeCopy.Homogeneous ? 0 : rowAmounts[row];
        (double min, double max) = Bounds(rowKinds[row], amount);

        if (copy == RangeCopy.Cone && row != target) {
            // Near the zero plan, only the bounds at 0 constrain the plans.
            return (min < 0 ? double.NegativeInfinity : 0, max > 0 ? double.PositiveInfinity : 0);
        }

        return (min, max);
    }

    /// <summary>
    /// Computes the total imbalance of an explicit solution directly, without relying on the tolerances of the solver.
    /// </summary>
    /// <param name="recipesPerSecond">The solution. It must not be negative.</param>
    /// <param name="chestAmounts">The chest amounts of the state.</param>
    /// <param name="copy">The model or the copy to measure against.</param>
    /// <param name="target">For <see cref="RangeCopy.Cone"/>: the row that keeps its amount.</param>
    /// <param name="imbalances">If not <see langword="null"/>, receives the rows that are not balanced.</param>
    public double Imbalance(double[] recipesPerSecond, double[] chestAmounts, RangeCopy copy, int target = -1,
        List<RangeRowImbalance>? imbalances = null) {
        double[] rowSums = new double[rowCount];
        double[]? throughputs = imbalances == null ? null : new double[rowCount];

        for (int column = 0; column < columnCount; column++) {
            double value = recipesPerSecond[column];

            if (value == 0) {
                continue;
            }

            foreach ((int row, double amount) in columnEntries[column]) {
                rowSums[row] += amount * value;

                if (throughputs != null) {
                    throughputs[row] += Math.Abs(amount * value);
                }
            }
        }

        double total = 0;

        for (int row = 0; row < rowCount; row++) {
            if (rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            (double min, double max) = RowBounds(row, chestAmounts, copy, target);
            double violation = rowSums[row] > max ? rowSums[row] - max : rowSums[row] < min ? rowSums[row] - min : 0;

            if (violation != 0) {
                total += Math.Abs(violation);
                imbalances?.Add(new RangeRowImbalance(row, violation, throughputs![row])); // null-forgiving: set with the imbalances.
            }
        }

        return total;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="other"/> describes the same problem, so that an analysis of one is valid for the other.
    /// </summary>
    public bool SameAs(RangeModel other) {
        if (columnCount != other.columnCount || rowCount != other.rowCount || chests.Length != other.chests.Length || threshold != other.threshold) {
            return false;
        }

        for (int column = 0; column < columnCount; column++) {
            (int row, double amount)[] entries = columnEntries[column];
            (int row, double amount)[] otherEntries = other.columnEntries[column];

            if (entries.Length != otherEntries.Length) {
                return false;
            }

            for (int i = 0; i < entries.Length; i++) {
                if (entries[i] != otherEntries[i]) {
                    return false;
                }
            }
        }

        for (int row = 0; row < rowCount; row++) {
            if (rowKinds[row] != other.rowKinds[row] || !ProductionTable.SameLink(rowLinks[row], other.rowLinks[row])
                || (chestOfRow[row] < 0 && rowAmounts[row] != other.rowAmounts[row])) {

                return false;
            }
        }

        for (int i = 0; i < chests.Length; i++) {
            if (chests[i] != other.chests[i]) {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Creates the range analysis model of a sheet from the linear program of its normal solve.
    /// </summary>
    /// <param name="model">The linear program, built in the range analysis mode (with its <see cref="SolverModel.chests"/>).</param>
    public static RangeModel Create(SolverModel model) {
        int columns = model.recipes.Count;
        int rows = model.links.Count;
        RangeRowKind[] kinds = new RangeRowKind[rows];
        double[] amounts = new double[rows];

        for (int row = 0; row < rows; row++) {
            (kinds[row], amounts[row]) = (double.IsInfinity(model.rowMin[row]), double.IsInfinity(model.rowMax[row])) switch {
                (true, true) => (RangeRowKind.Free, 0),
                (false, true) => (RangeRowKind.AtLeast, model.rowMin[row]),
                (true, false) => (RangeRowKind.AtMost, model.rowMax[row]),
                _ => (RangeRowKind.Equal, model.rowMin[row]),
            };
        }

        List<RangeChest> chests = [];

        foreach (SolverModel.Chest chest in model.chests) {
            if (kinds[chest.row] == RangeRowKind.Free) {
                continue; // Nothing produces the desired product, so its link does not constrain anything.
            }

            if (chest.max > chest.min) {
                chests.Add(new RangeChest(chest.row, chest.min, chest.max, chest.link));
            }
            else {
                amounts[chest.row] = chest.max; // A fixed target: a constant row, also while a scenario shows another amount.
            }
        }

        List<(int row, double amount)>[] entries = new List<(int row, double amount)>[columns];

        for (int i = 0; i < columns; i++) {
            entries[i] = [];
        }

        foreach ((int row, int column, float amount) in model.coefficients) {
            if (amount != 0 && kinds[row] != RangeRowKind.Free) {
                entries[column].Add((row, amount));
            }
        }

        return new RangeModel([.. model.columnNames], [.. model.rowNames], kinds, amounts,
            [.. entries.Select(e => e.ToArray())], [.. chests], rowLinks: [.. model.links]);
    }
}
