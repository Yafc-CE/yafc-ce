using Google.OrTools.LinearSolver;
using Xunit;

namespace Yafc.Model.Tests.Model;

public class SolverModelTests {
    // The models in these tests do not need real recipes or links: they are only used by the infeasibility diagnostics, which are not triggered here.
    private static SolverModel CreateModel(int columns, int rows)
        => new([.. new ISolverRow[columns]], [.. new IProductionLink[rows]]);

    [Fact]
    public void AddCoefficient_AddsTheAmountsForTheSameRowAndColumnTogether() {
        SolverModel model = CreateModel(1, 1);

        model.AddCoefficient(0, 0, 1f);
        model.AddCoefficient(0, 0, 0.5f);

        Assert.Equal(new SolverModel.Coefficient(0, 0, 1.5f), Assert.Single(model.coefficients));
    }

    [Fact]
    public void AddCoefficient_KeepsTheOrderInWhichTheRowsAndColumnsWereFirstAdded() {
        SolverModel model = CreateModel(2, 2);

        model.AddCoefficient(0, 1, 1f);
        model.AddCoefficient(1, 0, 2f);
        model.AddCoefficient(0, 1, 3f);
        model.AddCoefficient(0, 0, 4f);

        Assert.Equal([new SolverModel.Coefficient(0, 1, 4f), new SolverModel.Coefficient(1, 0, 2f), new SolverModel.Coefficient(0, 0, 4f)], model.coefficients);
    }

    // The sum of floats depends on the order: (1e8 + 1) rounds to 1e8, which loses the 1, but 1e8 - 1e8 + 1 does not.
    [Fact]
    public void AddCoefficient_AddsInFloatInTheOrderOfTheAmounts() {
        SolverModel lostOne = CreateModel(1, 1);
        SolverModel keptOne = CreateModel(1, 1);

        lostOne.AddCoefficient(0, 0, 1e8f);
        lostOne.AddCoefficient(0, 0, 1f);
        lostOne.AddCoefficient(0, 0, -1e8f);
        keptOne.AddCoefficient(0, 0, 1e8f);
        keptOne.AddCoefficient(0, 0, -1e8f);
        keptOne.AddCoefficient(0, 0, 1f);

        Assert.Equal(0f, Assert.Single(lostOne.coefficients).amount);
        Assert.Equal(1f, Assert.Single(keptOne.coefficients).amount);
    }

    [Fact]
    public void AddCoefficient_KeepsTheEntryWhenTheAmountsCancelEachOther() {
        SolverModel model = CreateModel(1, 1);

        model.AddCoefficient(0, 0, 5f);
        model.AddCoefficient(0, 0, -5f);

        Assert.Equal(new SolverModel.Coefficient(0, 0, 0f), Assert.Single(model.coefficients));
    }

    [Fact]
    public void Solve_UsesTheSumOfTheAmountsAddedForTheSameRowAndColumn() {
        SolverModel model = CreateModel(1, 1);
        model.columnNames[0] = "recipe";
        model.columnCosts[0] = 1;
        model.rowNames[0] = "link";
        model.rowMin[0] = 3;
        model.rowMax[0] = 3;
        model.AddCoefficient(0, 0, 1f);
        model.AddCoefficient(0, 0, 0.5f);

        SolverModel.Solution solution = model.Solve();

        Assert.True(solution.hasSolution);
        Assert.False(solution.diagnosticsRan);
        Assert.Equal(2, Assert.Single(solution.recipesPerSecond), 1e-6);
        _ = Assert.Single(solution.rowBasisStatus);
    }

    [Fact]
    public void Solve_UsesFixedRecipesPerSecond() {
        SolverModel model = CreateModel(2, 1);
        model.columnNames[0] = "fixed producer";
        model.columnNames[1] = "consumer";
        model.columnCosts[1] = 1;
        model.fixedRecipesPerSecond[0] = 0.5;
        model.rowNames[0] = "link";
        model.AddCoefficient(0, 0, 2f);
        model.AddCoefficient(0, 1, -1f);

        SolverModel.Solution solution = model.Solve();

        Assert.True(solution.hasSolution);
        Assert.Equal(2, solution.recipesPerSecond.Length);
        Assert.Equal(0.5, solution.recipesPerSecond[0], 1e-6);
        Assert.Equal(1, solution.recipesPerSecond[1], 1e-6);
    }

    // A loop of recipes from a Pyanodons sheet, reduced to the rows and columns that GLOP needs to fail: its presolve returns ABNORMAL (the dual
    // values after the postsolve violate the tolerance), although the only solution, all recipes at 0, is easy to find without the presolve.
    // The last two rows are the same link in opposite directions, like heating and cooling of molten salt.
    [Fact]
    public void Solve_FindsTheSolution_WhenGlopFailsAfterThePresolve() {
        SolverModel model = CreateModel(8, 8);

        for (int column = 0; column < 8; column++) {
            model.columnNames[column] = "recipe" + column;
            model.columnCosts[column] = column == 5 ? 6 : 1;
        }

        for (int row = 0; row < 8; row++) {
            model.rowNames[row] = "link" + row;
        }

        (int row, int column, float amount)[] entries = [
            (0, 2, -1), (0, 7, 1),
            (1, 0, 1), (1, 3, -1),
            (2, 0, -1), (2, 1, 1),
            (3, 1, -1), (3, 2, 1),
            (4, 3, 1), (4, 4, -100), (4, 5, 100),
            (5, 4, 100), (5, 5, -150), (5, 6, -100),
            (6, 6, -30), (6, 7, 500),
            (7, 6, 30), (7, 7, -500),
        ];

        foreach (var (row, column, amount) in entries) {
            model.AddCoefficient(row, column, amount);
        }

        SolverModel.Solution solution = model.Solve();

        Assert.Equal(Solver.ResultStatus.OPTIMAL, solution.status);
        Assert.False(solution.diagnosticsRan);
        Assert.All(solution.recipesPerSecond, rps => Assert.Equal(0, rps, 1e-9));
    }

    // A Pyanodons sheet with one goal, reduced to the recipes and links that GLOP needs to fail: after its presolve, the model looks infeasible
    // (INFEASIBLE), although GLOP solves it exactly without the presolve. Link 1 has only production, so it is not a constraint; links 6 and 7
    // are the same link in opposite directions, like heating and cooling of molten salt.
    [Fact]
    public void Solve_FindsTheSolution_WhenThePresolveReportsAFeasibleModelAsInfeasible() {
        SolverModel model = CreateModel(10, 8);
        float[] costs = [0.27625f, 6.4049997f, 0.8825f, 6.2400007f, 6.4975f, 6.0724998f, 7.245f, 54.300003f, 5.1349998f, 3.7150002f];

        for (int column = 0; column < 10; column++) {
            model.columnNames[column] = "recipe" + column;
            model.columnCosts[column] = costs[column];
        }

        for (int row = 0; row < 8; row++) {
            model.rowNames[row] = "link" + row;
        }

        model.rowMin[0] = 1;
        model.rowMax[0] = 1;
        model.rowMin[1] = double.NegativeInfinity;
        model.rowMax[1] = double.PositiveInfinity;

        // In the order in which the sheet adds them.
        (int row, int column, float amount)[] entries = [
            (0, 0, 1), (2, 0, -1), (2, 1, 5), (3, 1, -150), (1, 2, 1), (5, 2, -3), (1, 3, 2), (4, 4, 600), (4, 5, 200), (3, 6, 100),
            (7, 6, 30), (6, 6, -30), (6, 7, 500), (5, 7, 66.666664f), (7, 7, -500), (4, 8, -800), (2, 8, -1), (4, 9, -350),
        ];

        foreach (var (row, column, amount) in entries) {
            model.AddCoefficient(row, column, amount);
        }

        SolverModel.Solution solution = model.Solve();

        Assert.Equal(Solver.ResultStatus.OPTIMAL, solution.status);
        Assert.False(solution.diagnosticsRan);
        double[] expected = [1, 0.2, 0.4, 0, 0, 0, 0.3, 0.018, 0, 0];

        for (int column = 0; column < 10; column++) {
            Assert.Equal(expected[column], solution.recipesPerSecond[column], 1e-6);
        }
    }

    [Fact]
    public void Solve_IgnoresRowsWithInfiniteBounds() {
        SolverModel model = CreateModel(2, 1);
        model.columnNames[0] = "fixed producer";
        model.columnNames[1] = "consumer";
        model.columnCosts[1] = 1;
        model.fixedRecipesPerSecond[0] = 0.5;
        model.rowNames[0] = "link";
        model.rowMin[0] = double.NegativeInfinity;
        model.rowMax[0] = double.PositiveInfinity;
        model.AddCoefficient(0, 0, 2f);
        model.AddCoefficient(0, 1, -1f);

        SolverModel.Solution solution = model.Solve();

        Assert.True(solution.hasSolution);
        Assert.Equal(2, solution.recipesPerSecond.Length);
        Assert.Equal(0.5, solution.recipesPerSecond[0], 1e-6);
        Assert.Equal(0, solution.recipesPerSecond[1], 1e-6);
    }
}
