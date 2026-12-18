using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Google.OrTools.LinearSolver;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Builds small <see cref="RangeModel"/>s by hand, and evaluates them by brute force over all chest states.
/// </summary>
internal sealed class RangeModelBuilder {
    private readonly List<RangeRowKind> kinds = [];
    private readonly List<double> amounts = [];
    private readonly List<(int row, double amount)[]> columns = [];
    private readonly List<RangeChest> chests = [];

    /// <summary>Adds a row that is not a chest, and returns its index.</summary>
    public int Row(RangeRowKind kind = RangeRowKind.Equal, double amount = 0) {
        kinds.Add(kind);
        amounts.Add(amount);

        return kinds.Count - 1;
    }

    /// <summary>Adds a chest with its own row, and returns the index of the row.</summary>
    public int Chest(double min, double max, RangeRowKind kind = RangeRowKind.Equal) {
        int row = Row(kind, 0);
        chests.Add(new RangeChest(row, min, max, null));

        return row;
    }

    /// <summary>Adds a column (a recipe) with the production (positive) and consumption (negative) of one run.</summary>
    public void Column(params (int row, double amount)[] entries) => columns.Add(entries);

    public RangeModel Build(double threshold) => new(
        [.. columns.Select((_, i) => "c" + i)],
        [.. kinds.Select((_, i) => "r" + i)],
        [.. kinds],
        [.. amounts],
        [.. columns],
        [.. chests],
        threshold);

    /// <summary>
    /// The waste consumer: recipe A makes the product A and the by-product W; recipe B makes the product B from W (or from nothing). When chest
    /// B is full and chest A requests, recipe B consumes at most the minimum of chest B, and the rest of W has nowhere to go.
    /// </summary>
    /// <returns>The model, and the rows of the chests A and B.</returns>
    public static (RangeModel model, int a, int b) WasteConsumer(double threshold, double bMin = 0, double bMax = 1) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(bMin, bMax);
        int waste = builder.Row();
        builder.Column((a, 1), (waste, 1));
        builder.Column((b, 1), (waste, -1));
        builder.Column((b, 1)); // B can also be made without W, so B never starves.

        return (builder.Build(threshold), a, b);
    }

    /// <summary>
    /// Returns the largest smallest imbalance Φ over all 2^N chest states, or NaN if the solver failed for a state.
    /// </summary>
    public static double BruteForceMaximum(RangeModel model, out bool[] worstState) {
        int n = model.chests.Length;
        using Phase1Lp lp = new(model, RangeCopy.Real);
        double maximum = double.NegativeInfinity;
        worstState = new bool[n];

        for (int mask = 0; mask < 1 << n; mask++) {
            bool[] state = [.. Enumerable.Range(0, n).Select(i => (mask & (1 << i)) != 0)];
            StateSolution solution = lp.Evaluate(model.ChestAmounts(state));
            double phi = solution.imbalance;

            if (solution.status == StateClass.Unknown) {
                return double.NaN;
            }

            if (phi > maximum) {
                maximum = phi;
                worstState = state;
            }
        }

        return maximum;
    }

    /// <summary>
    /// Creates a random model: each column produces and consumes a few random rows. With <paramref name="general"/>, the model also has chest
    /// minimums above 0 and rows with constant amounts.
    /// </summary>
    public static RangeModel Random(Random random, double threshold, bool general) {
        RangeModelBuilder builder = new();
        int n = random.Next(3, 7);
        int intermediates = random.Next(2, 5);
        List<int> rows = [];

        for (int i = 0; i < n; i++) {
            double max = Math.Round(0.5 + (random.NextDouble() * 1.5), 2);
            double min = general && random.Next(3) == 0 ? Math.Round(max * random.NextDouble() * 0.8, 2) : 0;
            RangeRowKind kind = random.Next(6) == 0 ? RangeRowKind.AtLeast : RangeRowKind.Equal;
            rows.Add(builder.Chest(min, max, kind));
        }

        for (int i = 0; i < intermediates; i++) {
            RangeRowKind kind = random.Next(8) switch {
                0 => RangeRowKind.AtLeast,
                1 => RangeRowKind.AtMost,
                _ => RangeRowKind.Equal,
            };
            double amount = general && random.Next(3) == 0 ? Math.Round((random.NextDouble() - 0.5) * 2, 2) : 0;
            rows.Add(builder.Row(kind, amount));
        }

        int columnCount = n + intermediates + random.Next(1, 4);

        for (int c = 0; c < columnCount; c++) {
            // The first n columns produce one chest each, so that most requests can be served.
            Dictionary<int, double> entries = [];

            if (c < n) {
                entries[rows[c]] = Math.Round(0.5 + random.NextDouble(), 2);
            }

            int extra = random.Next(1, 3);

            for (int e = 0; e < extra; e++) {
                int row = rows[n + random.Next(intermediates)];
                double amount = Math.Round((0.2 + (random.NextDouble() * 2.8)) * (random.Next(2) == 0 ? -1 : 1), 2);
                entries[row] = amount;
            }

            builder.Column([.. entries.Select(x => (x.Key, x.Value))]);
        }

        return builder.Build(threshold);
    }

    public static StageAResult RunStageA(RangeModel model) => BalanceProver.Run(model, null, CancellationToken.None);

    /// <summary>
    /// Returns the largest share of its amount that <paramref name="goal"/> can get in a state, exactly (no imbalance allowed): every goal gets
    /// between 0 and its amount, and the other rows keep their bounds. A goal stalls when this is 0.
    /// </summary>
    public static double MaxShare(RangeModel model, bool[] state, int goal) {
        using Solver solver = Phase1Lp.CreateGlop(dualSimplex: true, 100_000);
        double[] chestAmounts = model.ChestAmounts(state);
        Constraint[] rows = new Constraint[model.rowCount];
        Variable target = null;
        double targetAmount = 0;

        for (int row = 0; row < model.rowCount; row++) {
            if (model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            int chest = model.chestOfRow[row];
            double amount = chest >= 0 ? chestAmounts[chest] : model.rowAmounts[row];

            if (model.goalRows.Contains(row)) {
                (double min, double max) = RangeModel.Bounds(model.rowKinds[row], 0);
                rows[row] = solver.MakeConstraint(min, max);
                Variable delivery = solver.MakeNumVar(0, Math.Abs(amount), "a" + row);
                rows[row].SetCoefficient(delivery, -Math.Sign(chest >= 0 ? 1 : amount));

                if (row == goal) {
                    (target, targetAmount) = (delivery, Math.Abs(amount));
                }
            }
            else {
                (double min, double max) = model.RowBounds(row, chestAmounts, RangeCopy.Real, -1);
                rows[row] = solver.MakeConstraint(min, max);
            }
        }

        for (int column = 0; column < model.columnCount; column++) {
            Variable variable = solver.MakeNumVar(0, double.PositiveInfinity, "c" + column);

            foreach ((int row, double amount) in model.columnEntries[column]) {
                rows[row].SetCoefficient(variable, amount);
            }
        }

        solver.Objective().SetCoefficient(target, 1);
        solver.Objective().SetMaximization();

        return solver.Solve() == Solver.ResultStatus.OPTIMAL ? target.SolutionValue() / targetAmount : double.NaN;
    }
}
