using System.Linq;
using System.Threading.Tasks;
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
    private const string CompetingRecipesLua = "Yafc.Model.Tests.Model.ProductionTableImportCostsTests.lua";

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

    // Without the dummy_3 link, "recipe2" uses 5 dummy_3 and gives back 5, so it imports nothing. "recipe" saves nothing for the dummy_3 that it
    // makes: only a link that allows overconsumption does that.
    [Fact]
    public void BuildSolverModel_RecipeThatGivesBackItsIngredient_CostsOnlyTheNetImport() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        ProductionTable table = CreateTable(project);
        RecipeRow producer = AddRecipe(table, "recipe");
        RecipeRow consumer = AddRecipe(table, "recipe2");
        Assert.True(table.CreateLink(Database.items.all.Single(g => g.name == "ash").With(Quality.Normal)));
        SetCosts(2f, 0f);

        SolverModel model = table.BuildSolverModel();

        Assert.Equal(11d, ColumnCost(model, producer), 4);
        Assert.Equal(1d, ColumnCost(model, consumer), 4);
    }

    // Both recipes make 1 plate per run and cost 1 without their imports. "plate-from-a" imports 1 ore-a. "plate-from-b" imports 1 ore-b, and
    // 1 catalyst, because it uses 10 and gives back 9. Ore-b and catalyst cost 1, so "plate-from-b" costs 3.
    [Theory]
    [InlineData(1f, 1d, 0d)] // "plate-from-a" costs 2.
    [InlineData(4f, 0d, 1d)] // "plate-from-a" costs 5. If "plate-from-b" paid for all 10 catalyst, it would cost 12.
    public async Task Solve_CompetingRecipes_ChoosesTheRecipeWithCheaperImports(float oreACost, double expectedFromARate, double expectedFromBRate) {
        Project project = LuaDependentTestHelper.GetProjectForLua(CompetingRecipesLua);
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);
        ProductionTable table = (ProductionTable)page.content;
        RecipeRow fromA = AddRecipe(table, "plate-from-a");
        RecipeRow fromB = AddRecipe(table, "plate-from-b");
        IObjectWithQuality<Goods> plate = Database.items.all.Single(g => g.name == "plate").With(Quality.Normal);
        Assert.True(table.CreateLink(plate));
        table.links.Single(l => l.goods == plate).amount = 1f;

        CostAnalysis.Instance.recipeCost[(Recipe)fromA.recipe.target] = 1f;
        CostAnalysis.Instance.recipeCost[(Recipe)fromB.recipe.target] = 1f;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "ore-a")] = oreACost;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "ore-b")] = 1f;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "catalyst")] = 1f;
        CostAnalysis.Instance.cost[plate.target] = 1f;

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(expectedFromARate, fromA.recipesPerSecond, 6);
        Assert.Equal(expectedFromBRate, fromB.recipesPerSecond, 6);
    }

    // "coal-from-ore-a" makes 2 coal per run from 1 ore-a, and its burner-assembler burns 3 coal per run, so it imports only 1 coal.
    [Fact]
    public void BuildSolverModel_RecipeThatBurnsWhatItMakes_CostsOnlyTheNetImportOfTheFuel() {
        Project project = LuaDependentTestHelper.GetProjectForLua(CompetingRecipesLua);
        ProductionTable table = CreateTable(project);
        RecipeRow row = AddRecipe(table, "coal-from-ore-a");
        Recipe recipe = (Recipe)row.recipe.target;
        CostAnalysis.Instance.recipeCost[recipe] = 1f;
        CostAnalysis.Instance.recipeCostBreakdown[recipe] = CostAnalysis.Instance.recipeCostBreakdown[recipe] with { EnergyCost = 0f };
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "ore-a")] = 1f;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "coal")] = 5f;

        SolverModel model = table.BuildSolverModel();

        Assert.Equal("coal", row.fuel?.target.name);
        Assert.Equal(3f, row.parameters.fuelUsagePerSecondPerRecipe, 4);
        Assert.Equal(1d + 1d + 5d, ColumnCost(model, row), 4);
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
