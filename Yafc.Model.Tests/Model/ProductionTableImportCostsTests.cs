using System.Linq;
using Xunit;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests the cost of imports in the <see cref="SolverModel"/> of a <see cref="ProductionTable"/>, with the recipes of
/// ProductionTableTests.InfeasibleLink.lua: "recipe" makes 5 dummy_3 and 3 ash from 5 dummy_1 and 10 dummy_2, and "recipe2" makes 5 dummy_3
/// from 5 dummy_3 and 10 ash. The table links dummy_3 and ash, so "recipe" imports dummy_1 and dummy_2, and "recipe2" imports nothing.
/// The recipes cost 1 per run without their imports.
/// </summary>
[Collection("LuaDependentTests")]
public class ProductionTableImportCostsTests {
    private const string SheetLua = "Yafc.Model.Tests.Model.ProductionTableTests.InfeasibleLink.lua";

    [Theory]
    [InlineData(2f, -3f, 11d)] // A negative cost counts as 0.
    [InlineData(float.PositiveInfinity, 1f, 11d)] // An infinite cost counts as 0.
    public void BuildSolverModel_AddsTheCostOfImportsToTheRecipes(float dummy1Cost, float dummy2Cost, double expectedProducerCost) {
        Sheet sheet = CreateSheet();
        SetCosts(dummy1Cost, dummy2Cost);

        SolverModel model = sheet.table.BuildSolverModel();

        Assert.Equal(expectedProducerCost, ColumnCost(model, sheet.producer), 4);
        Assert.Equal(1d, ColumnCost(model, sheet.consumer), 4);
    }

    // With overconsumption, the ash that the producer does not make is imported: each run of "recipe2" imports 10 ash, which costs 5 each, and
    // each run of "recipe" saves 3 of them.
    [Fact]
    public void BuildSolverModel_LinkThatAllowsOverconsumption_CostsTheImportedGoods() {
        Sheet sheet = CreateSheet();
        SetCosts(2f, 0f);
        sheet.table.links.Single(l => l.goods.target.name == "ash").algorithm = LinkAlgorithm.AllowOverConsumption;

        SolverModel model = sheet.table.BuildSolverModel();

        Assert.Equal(11d - 15d, ColumnCost(model, sheet.producer), 4);
        Assert.Equal(1d + 50d, ColumnCost(model, sheet.consumer), 4);
    }

    // The cost of a recipe that pays the flat price for its energy already includes it, so the imported electricity costs nothing more.
    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.5f, false)]
    public void BuildSolverModel_ImportedFuel_CostsOnlyWhenTheRecipeCostDoesNotIncludeTheEnergy(float energyCost, bool fuelCosts) {
        Sheet sheet = CreateSheet();
        SetCosts(2f, 0f);
        CostAnalysis.Instance.cost[Database.goods.all.Single(g => g.name == "electricity")] = 1f;
        Recipe recipe = (Recipe)Database.recipes.all.Single(r => r.name == "recipe");
        CostAnalysis.Instance.recipeCostBreakdown[recipe] = CostAnalysis.Instance.recipeCostBreakdown[recipe] with { EnergyCost = energyCost };

        SolverModel model = sheet.table.BuildSolverModel();

        double fuel = fuelCosts ? sheet.producer.parameters.fuelUsagePerSecondPerRecipe : 0;
        Assert.True(sheet.producer.parameters.fuelUsagePerSecondPerRecipe > 0);
        Assert.Equal(11d + fuel, ColumnCost(model, sheet.producer), 4);
    }

    // The links of the parent table supply the nested table, so its recipes do not import their goods.
    [Fact]
    public void BuildSolverModel_NestedTable_DoesNotImportTheGoodsOfTheParentLinks() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        ProductionTable table = CreateTable(project);
        RecipeRow producer = AddRecipe(table, "recipe");
        RecipeRow header = new(table);
        header.subgroup = new ProductionTable(header);
        table.recipes.Add(header);
        RecipeRow consumer = AddRecipe(header.subgroup, "recipe2");
        CreateLinks(table);
        SetCosts(2f, 0f);

        SolverModel model = table.BuildSolverModel();

        Assert.Equal(11d, ColumnCost(model, producer), 4);
        Assert.Equal(1d, ColumnCost(model, consumer), 4);
    }

    private static void SetCosts(float dummy1Cost, float dummy2Cost) {
        CostAnalysis.Instance.recipeCost[(Recipe)Database.recipes.all.Single(r => r.name == "recipe")] = 1f;
        CostAnalysis.Instance.recipeCost[(Recipe)Database.recipes.all.Single(r => r.name == "recipe2")] = 1f;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "dummy_1")] = dummy1Cost;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "dummy_2")] = dummy2Cost;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "dummy_3")] = 7f;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "ash")] = 5f;
        CostAnalysis.Instance.cost[Database.goods.all.Single(g => g.name == "electricity")] = 0f;
    }

    private static double ColumnCost(SolverModel model, RecipeRow row) => model.columnCosts[model.recipes.FindIndex(r => r.RecipeRow == row)];

    private sealed record Sheet(ProductionTable table, RecipeRow producer, RecipeRow consumer);

    private static Sheet CreateSheet() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        ProductionTable table = CreateTable(project);
        RecipeRow producer = AddRecipe(table, "recipe");
        RecipeRow consumer = AddRecipe(table, "recipe2");
        CreateLinks(table);

        return new Sheet(table, producer, consumer);
    }

    private static ProductionTable CreateTable(Project project) {
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);

        return (ProductionTable)page.content;
    }

    private static RecipeRow AddRecipe(ProductionTable table, string name) {
        table.AddRecipe(Database.recipes.all.Single(r => r.name == name).With(Quality.Normal), DataUtils.DeterministicComparer);

        return table.recipes[^1];
    }

    private static void CreateLinks(ProductionTable table) {
        foreach (string name in new[] { "dummy_3", "ash" }) {
            Assert.True(table.CreateLink(Database.items.all.Single(g => g.name == name).With(Quality.Normal)));
        }
    }
}
