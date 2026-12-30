using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;
using Yafc.Blueprints;
using Yafc.I18n;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests the fuel of recipe rows. In ProductionTableFuelTests.lua, 10 burner buildings (assembling-machine-f1, 75 kW) make 1 plate per second
/// with "smelt", so they burn 0.75 MW: 0.375 wood (2 MJ), 0.1875 coal (4 MJ), 0.075 canisters (10 MJ) or 0.05 fuel (15 MJ) per second. Wood and
/// coal leave ash, a canister leaves an empty canister, and fuel leaves nothing.
/// </summary>
[Collection("LuaDependentTests")]
public partial class ProductionTableFuelTests {
    [Fact]
    public async Task Solve_BurnerWithBurntInventory_AddsTheSpentFuelAfterTheProducts() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", "coal");
        _ = CreateLink(table, "plate", 1f);

        Assert.Null(await table.Solve(page));

        Assert.Equal(10f, row.buildingCount, precision: 4);
        Assert.Equal(0.1875f, row.FuelInformation.Amount, precision: 4);
        AssertProducts(row, ("plate", 1f), ("ash", 0.1875f));
    }

    [Fact]
    public async Task Solve_SpentFuelThatIsAProductOfTheRecipe_IsAddedToTheProduct() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddRow(table, "smelt-with-ash", "coal");
        _ = CreateLink(table, "plate", 1f);

        Assert.Null(await table.Solve(page));

        AssertProducts(row, ("plate", 1f), ("ash", 1.1875f));
    }

    [Fact]
    public async Task Solve_BurnerWithoutBurntInventory_HasNoSpentFuel() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", "coal", "assembling-machine-f0");
        _ = CreateLink(table, "plate", 1f);

        Assert.Null(await table.Solve(page));

        AssertProducts(row, ("plate", 1f));
    }

    [Fact]
    public async Task Solve_LinkedSpentFuel_IsBalancedWithItsConsumption() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        _ = AddRow(table, "smelt", "coal");
        _ = CreateLink(table, "plate", 1f);
        ProductionLink ash = CreateLink(table, "ash", 0.1875f); // The sheet makes exactly the ash of the row.

        Assert.Null(await table.Solve(page));

        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, ash.flags);
    }

    [Fact]
    public async Task DetermineFlow_FuelAndSpentFuel_AreTheConsumptionAndProductionOfTheRow() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", "coal");
        _ = CreateLink(table, "plate", 1f);

        Assert.Null(await table.Solve(page));

        Assert.Equal(-0.1875f, row.DetermineFlow(Goods("coal")), precision: 4);
        Assert.Equal(0.1875f, row.DetermineFlow(Goods("ash")), precision: 4);
        Assert.Equal(-0.1875f, table.flow.Single(f => f.goods == Goods("coal")).amount, precision: 4);
    }

    [Fact]
    public async Task Solve_DisabledRow_ClearsItsResults() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", "coal");
        row.fixedBuildings = 10;
        Assert.Null(await table.Solve(page));
        Assert.Equal(0.1875f, row.FuelInformation.Amount, precision: 4);

        row.enabled = false;
        Assert.Null(await table.Solve(page));

        Assert.False(row.hierarchyEnabled);
        Assert.Equal(0, row.recipesPerSecond);
        Assert.Equal(0f, row.FuelInformation.Amount);
    }

    [Fact]
    public void Search_FuelOfARow_FindsTheRow() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", "wood");

        Assert.True(table.Search(new SearchQuery("wood")));
        Assert.True(row.visible);
        Assert.False(table.Search(new SearchQuery("fuel")));
        Assert.False(row.visible);
    }

    [Theory]
    [InlineData(true, "assembling-machine-f1", "coal")]
    [InlineData(false, "assembling-machine-f1", null)]
    [InlineData(true, "assembling-machine-e1", null)] // Electricity is not requested.
    public void ExportRecipiesAsBlueprint_IncludeFuel_RequestsTheFuelOfABurner(bool includeFuel, string crafter, string expectedFuel) {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", "coal", crafter);

        if (row.entity!.target.energy.type == EntityEnergyType.Electric) {
            row.fuel = Database.electricity;
        }

        string json = BlueprintUtilities.ExportRecipiesAsBlueprint("test", [row], includeFuel, BlueprintFormat.RawJson);

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement entity = document.RootElement.GetProperty("blueprint").GetProperty("entities").EnumerateArray().Single();

        if (expectedFuel is null) {
            Assert.False(entity.TryGetProperty("burner_fuel_inventory", out _));
        }
        else {
            JsonElement filter = entity.GetProperty("burner_fuel_inventory").GetProperty("filters").EnumerateArray().Single();
            Assert.Equal(expectedFuel, filter.GetProperty("name").GetString());
        }
    }

    // "dig-coal" makes 0.005 coal per second per building and burns 0.01875, so it cannot supply the requested coal. The loop through its fuel
    // makes it a deadlock candidate.
    [Fact]
    public async Task Solve_RecipeThatBurnsMoreOfItsProductThanItMakes_MarksTheDeadlockCandidate() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        CostAnalysis.Instance.cost[Goods("coal").target] = 1;
        RecipeRow row = AddRow(table, "dig-coal", "coal");
        ProductionLink coal = CreateLink(table, "coal", 1f);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.True(coal.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.True(row.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    [Fact]
    public void DisplayLink_OfALink_IsTheLinkItself() {
        (ProductionTable table, _) = CreatePage();
        ProductionLink link = CreateLink(table, "coal", 0f);

        Assert.Same(link, ((IProductionLink)link).DisplayLink);
    }

    [Fact]
    public void AddRecipe_SelectedFuel_IsTheFuelOfTheRow() {
        (ProductionTable table, _) = CreatePage();

        table.AddRecipe(Recipe("smelt"), DataUtils.DeterministicComparer, selectedFuel: Goods("coal"));

        Assert.Equal(Goods("coal"), table.recipes[^1].fuel);
    }

    [Fact]
    public void AddRecipe_SpentFuel_SelectsAFuelThatLeavesIt() {
        (ProductionTable table, _) = CreatePage();
        Project.current.preferences.ToggleFavorite(Goods("fuel").target); // It leaves nothing.

        table.AddRecipe(Recipe("smelt"), DataUtils.DeterministicComparer, spentFuel: Goods("ash"));

        Assert.Equal(Goods("ash").target, ((Item)table.recipes[^1].fuel!.target).fuelResult);
    }

    [Fact]
    public void AddRecipe_FavoriteFuel_IsTheFuelOfTheRow() {
        (ProductionTable table, _) = CreatePage();
        Project.current.preferences.ToggleFavorite(Crafter("assembling-machine-f1")); // A burner building.
        Project.current.preferences.ToggleFavorite(Goods("coal").target); // Wood is the fuel without favorites.

        table.AddRecipe(Recipe("smelt"), DataUtils.DeterministicComparer);

        Assert.Equal(Goods("coal"), table.recipes[^1].fuel);
    }

    [Fact]
    public async Task Solve_FuelWithoutTemperatureForABuildingThatUsesHotFluid_WarnsThatItIsNotLinked() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", "coal", "assembling-machine-h1");
        row.fixedBuildings = 1;

        _ = await table.Solve(page);

        Assert.True(row.warningFlags.HasFlag(WarningFlags.FuelWithTemperatureNotLinked));
    }

    [Fact]
    public async Task Solve_FluidColderThanTheBuildingAccepts_WarnsThatItGivesNoEnergy() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", null, "assembling-machine-h1");
        row.fuel = Database.goods.all.OfType<Fluid>().Single(f => f.name == "steam" && f.temperature == 500).With(Quality.Normal);
        row.fixedBuildings = 1;

        _ = await table.Solve(page);

        Assert.True(row.warningFlags.HasFlag(WarningFlags.FuelDoesNotProvideEnergy));
        Assert.False(row.warningFlags.HasFlag(WarningFlags.FuelWithTemperatureNotLinked));
    }

    private static (ProductionTable table, ProjectPage page) CreatePage() => CreatePage(LuaDependentTestHelper.GetProjectForLua());

    private static (ProductionTable table, ProjectPage page) CreatePage(Project project) {
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);

        return ((ProductionTable)page.content, page);
    }

    /// <param name="fuel">The fuel of the row, or <see langword="null"/> to keep the fuel that the table selected.</param>
    private static RecipeRow AddRow(ProductionTable table, string recipe, string fuel, string crafter = "assembling-machine-f1") {
        table.AddRecipe(Recipe(recipe), DataUtils.DeterministicComparer);
        RecipeRow row = table.recipes[^1];
        row.entity = CrafterWithQuality(crafter);

        if (fuel is not null) {
            row.fuel = Goods(fuel);
        }

        return row;
    }

    private static IObjectWithQuality<RecipeOrTechnology> Recipe(string name) => Database.recipes.all.Single(r => r.name == name).With(Quality.Normal);

    private static IObjectWithQuality<EntityCrafter> CrafterWithQuality(string name) => Crafter(name).With(Quality.Normal);

    private static EntityCrafter Crafter(string name) => Database.allCrafters.Single(c => c.name == name);

    private static IObjectWithQuality<Goods> Goods(string name) => Database.goods.all.Single(g => g.name == name).With(Quality.Normal);

    /// <summary>
    /// Sets the cost of a craft of the <paramref name="recipe"/> in the solver. The recipes in ProductionTableFuelTests.lua cost nothing, because
    /// the cost analysis skips them: their ingredient has no source.
    /// </summary>
    private static void SetRecipeCost(string recipe, float cost)
        => CostAnalysis.Instance.recipeCost[Database.recipes.all.OfType<Recipe>().Single(r => r.name == recipe)] = cost;

    private static ProductionLink CreateLink(ProductionTable table, string goodsName, float amount) {
        IObjectWithQuality<Goods> goods = Goods(goodsName);
        Assert.True(table.CreateLink(goods));
        ProductionLink link = table.links.Single(l => l.goods == goods);
        link.amount = amount;

        return link;
    }

    private static void AssertProducts(RecipeRow row, params (string name, float amount)[] expected) {
        RecipeRowProduct[] products = [.. row.Products];
        Assert.Equal(expected.Select(e => e.name), products.Select(p => p.Goods!.target.name));

        for (int i = 0; i < expected.Length; i++) {
            Assert.Equal(expected[i].amount, products[i].Amount, precision: 4);
        }
    }
}
