using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Yafc.Blueprints;
using Yafc.I18n;

namespace Yafc.Model.Tests.Model;

// Tests of rows that can burn several fuels.
public partial class ProductionTableFuelTests {
    [Fact]
    public async Task Solve_LinkedFuel_IsBurnedAndAnotherFuelGivesTheRestOfTheEnergy() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");
        _ = CreateLink(table, "plate", 1f);
        _ = CreateLink(table, "coal", -0.1f); // The sheet gets exactly 0.1 coal per second (0.4 MW).

        Assert.Null(await table.Solve(page));

        // The fuels do not change the building count.
        Assert.Equal(10f, row.buildingCount, precision: 4);
        // The canisters give the remaining 0.35 MW.
        AssertFuels(row, ("coal", 0.1f), ("canister", 0.035f));
        // Each fuel leaves its own spent fuel.
        AssertProducts(row, ("plate", 1f), ("ash", 0.1f), ("empty-canister", 0.035f));
        AssertFlow(table, "canister", -0.035f);
        AssertFlow(table, "empty-canister", 0.035f);
    }

    [Theory]
    [InlineData("coal", "canister", 0.1875f)]
    [InlineData("canister", "coal", 0.075f)]
    public async Task Solve_UnlinkedFuels_OnlyTheFirstIsBurned(string first, string second, float firstAmount) {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, first, second);
        _ = CreateLink(table, "plate", 1f);

        Assert.Null(await table.Solve(page));

        AssertFuels(row, (first, firstAmount), (second, 0f));
    }

    [Fact]
    public async Task Solve_SurplusOfALaterLinkedFuel_IsBurnedBeforeAnUnlinkedFuel() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "canister", "coal");
        _ = CreateLink(table, "plate", 1f);
        ProductionLink coal = CreateLink(table, "coal", -0.1f); // Up to 0.1 coal per second (0.4 MW).
        coal.algorithm = LinkAlgorithm.AllowOverProduction;

        Assert.Null(await table.Solve(page));

        AssertFuels(row, ("canister", 0.035f), ("coal", 0.1f));
    }

    [Fact]
    public async Task Solve_LinkedFuelWithoutSupply_CountsAsUnlinked() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");
        _ = CreateLink(table, "plate", 1f);
        _ = CreateLink(table, "canister", 0f);

        Assert.Null(await table.Solve(page));

        AssertFuels(row, ("coal", 0.1875f), ("canister", 0f));
    }

    [Fact]
    public async Task Solve_UnlinkedFuelsBesideAVeryExpensiveRecipe_OnlyTheFirstIsBurned() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");
        _ = AddRow(table, "make-gear", null, "assembling-machine-e1");
        _ = CreateLink(table, "plate", 1f);
        _ = CreateLink(table, "gear", 1000f);
        SetRecipeCost("make-gear", 1e6f);

        Assert.Null(await table.Solve(page));

        AssertFuels(row, ("coal", 0.1875f), ("canister", 0f));
    }

    [Fact]
    public async Task Solve_UnlinkedFluidFuelsWithLittleEnergy_OnlyTheFirstIsBurned() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddRow(table, "smelt", null, "assembling-machine-g1");
        row.SetFuels([Goods("gas"), Goods("oil")]);
        _ = CreateLink(table, "plate", 1f);

        Assert.Null(await table.Solve(page));

        // With 1 kJ per unit, the priority costs 1e-8 per unit of the second fuel; the solver stops telling the fuels apart below about 1e-9.
        AssertFuels(row, ("gas", 750f), ("oil", 0f));
    }

    [Fact]
    public async Task Solve_FirstFuelHasARealCost_TheLaterFreeFuelIsBurned() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");
        _ = AddRow(table, "dig-coal", null, "assembling-machine-e1");
        _ = CreateLink(table, "plate", 1f);
        _ = CreateLink(table, "coal", 0f);
        // As low as the transport of one item in the cost analysis.
        SetRecipeCost("dig-coal", 0.02f);

        Assert.Null(await table.Solve(page));

        AssertFuels(row, ("coal", 0f), ("canister", 0.075f));
    }

    [Fact]
    public async Task BurnedFuelsInformation_HasTheBurnedFuelsOrElseTheFirstOne() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "wood", "canister");
        _ = CreateLink(table, "plate", 1f);
        _ = CreateLink(table, "canister", -0.05f); // 0.5 MW

        Assert.Equal([Goods("coal")], row.BurnedFuelsInformation.Select(f => f.Goods));

        Assert.Null(await table.Solve(page));

        Assert.Equal([Goods("coal"), Goods("canister")], row.BurnedFuelsInformation.Select(f => f.Goods));
    }

    [Fact]
    public void ExportRecipiesAsBlueprint_RowWithSeveralFuels_RequestsNoFuel() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");

        string json = BlueprintUtilities.ExportRecipiesAsBlueprint("test", [row], true, BlueprintFormat.RawJson);

        Assert.DoesNotContain("burner_fuel_inventory", json);
    }

    [Fact]
    public async Task Solve_FuelsWithTheSameSpentFuel_ReportItOnce() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "wood");
        _ = CreateLink(table, "plate", 1f);
        _ = CreateLink(table, "coal", -0.1f);

        Assert.Null(await table.Solve(page));

        AssertFuels(row, ("coal", 0.1f), ("wood", 0.175f));
        AssertProducts(row, ("plate", 1f), ("ash", 0.275f));
    }

    [Fact]
    public async Task Solve_FuelWithoutSpentFuel_LeavesOnlyTheSpentFuelOfTheOtherFuel() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "fuel", "canister");
        _ = CreateLink(table, "plate", 1f);
        _ = CreateLink(table, "canister", -0.05f); // 0.5 MW

        Assert.Null(await table.Solve(page));

        AssertFuels(row, ("fuel", 0.25f / 15), ("canister", 0.05f));
        AssertProducts(row, ("plate", 1f), ("empty-canister", 0.05f));
    }

    [Fact]
    public async Task Solve_FixedBuildings_KeepTheirCount() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");
        row.fixedBuildings = 4; // 0.3 MW
        _ = CreateLink(table, "canister", -0.02f); // 0.2 MW

        Assert.Null(await table.Solve(page));

        Assert.Equal(4f, row.buildingCount, precision: 4);
        AssertFuels(row, ("coal", 0.025f), ("canister", 0.02f));
    }

    [Fact]
    public async Task Solve_RowInANestedTable_UsesTheLinksOfTheParentTable() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        RecipeRow header = new(table);
        header.subgroup = new ProductionTable(header);
        table.recipes.Add(header);
        RecipeRow row = AddSmelter(header.subgroup, "coal", "canister");
        _ = CreateLink(table, "plate", 1f);
        ProductionLink coal = CreateLink(table, "coal", -0.1f);

        Assert.Null(await table.Solve(page));

        AssertFuels(row, ("coal", 0.1f), ("canister", 0.035f));
        Assert.Same(coal, row.FuelsInformation.First().Link);
    }

    // As in Solve_RecipeThatBurnsMoreOfItsProductThanItMakes_MarksTheDeadlockCandidate, but the loop goes through the energy link of the row.
    [Fact]
    public async Task Solve_RecipeThatBurnsMoreOfItsProductThanItMakes_MarksTheLinkOfTheFuel() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        CostAnalysis.Instance.cost[Goods("coal").target] = 1;
        RecipeRow row = AddRow(table, "dig-coal", null);
        row.SetFuels([Goods("coal"), Goods("wood")]);
        ProductionLink coal = CreateLink(table, "coal", 1f);
        _ = CreateLink(table, "wood", -0.001f); // Too little wood to replace the coal.

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableCostsIgnored.L(), error);
        Assert.True(coal.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.False(row.fuelEnergyLink!.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.True(row.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    // As ProductionTableImportCostsTests.BuildSolverModel_ImportedFuel_CostsOnlyWhenTheRecipeCostDoesNotIncludeTheEnergy, for the fuels that
    // the FuelConversions of a row with several fuels burn. The second fuel also has a tiny cost of its priority, 0.0001 here, which the
    // precision of 3 decimals ignores.
    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.5f, false)]
    public void BuildSolverModel_ImportedFuels_CostOnlyWhenTheRecipeCostDoesNotIncludeTheEnergy(float energyCost, bool fuelsCost) {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");
        Recipe recipe = (Recipe)row.recipe!.target; // null-forgiving: AddSmelter adds a recipe.
        CostAnalysis.Instance.recipeCostBreakdown[recipe] = CostAnalysis.Instance.recipeCostBreakdown[recipe] with { EnergyCost = energyCost };
        CostAnalysis.Instance.cost[Goods("coal").target] = 3f;
        CostAnalysis.Instance.cost[Goods("canister").target] = 5f;

        SolverModel model = table.BuildSolverModel();

        Assert.Equal(fuelsCost ? 3d : 0d, conversionCost("coal"), precision: 3);
        Assert.Equal(fuelsCost ? 5d : 0d, conversionCost("canister"), precision: 3);

        double conversionCost(string fuel)
            => model.columnCosts[model.recipes.FindIndex(r => r is FuelConversion c && c.burnedFuel.target.name == fuel)];
    }

    // Each build of the sheet creates the energy link of the row again, so a solve that changes nothing would otherwise start the analysis again.
    [Fact]
    public async Task RangeAnalysis_RowWithSeveralFuels_NotRestartedBySolveOfSameSheet() {
        RangeAnalysis.debounce = TimeSpan.Zero;
        (ProductionTable table, ProjectPage page) = CreatePage();
        _ = AddSmelter(table, "coal", "canister");
        ProductionLink plate = CreateLink(table, "plate", 1f);
        plate.amountMin = 0.5f;
        table.rangeAnalysisEnabled = true;

        Assert.Null(await table.Solve(page));
        RangeModel analysed = table.rangeAnalysis!.model;
        Assert.Null(await table.Solve(page));

        Assert.True(ReferenceEquals(analysed, table.rangeAnalysis.model)); // Assert.Same cannot format a RangeModel.
    }

    [Fact]
    public void ToggleFuel_AddsAndRemovesFuelsButKeepsTheLastOne() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal");

        row.ToggleFuel(Goods("canister"));
        Assert.Equal([Goods("coal"), Goods("canister")], row.fuels);
        Assert.True(row.hasSeveralFuels);

        row.ToggleFuel(Goods("coal"));
        Assert.Equal([Goods("canister")], row.fuels);
        Assert.False(row.hasSeveralFuels);

        row.ToggleFuel(Goods("canister"));
        Assert.Equal([Goods("canister")], row.fuels);
    }

    [Fact]
    public void SetFuels_RowWithFixedFuel_KeepsItsBuildingCount() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal");
        row.fixedBuildings = 4;
        row.fixedFuel = true;

        row.SetFuels([Goods("coal"), Goods("canister")]);

        Assert.False(row.fixedFuel);
        Assert.Equal(4f, row.fixedBuildings);

        // Going back to one fuel keeps the building count too.
        row.SetFuels([Goods("canister")]);

        Assert.Equal(4f, row.fixedBuildings);
        Assert.Empty(row.additionalFuels);
    }

    [Fact]
    public void CanFixProduct_RowWithSeveralFuels_OnlyTheProductsOfTheRecipe() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");

        Assert.True(row.CanFixProduct(Goods("plate")));
        Assert.True(row.CanFixProduct(Database.itemOutput));
        Assert.False(row.CanFixProduct(Goods("empty-canister")));

        row.SetFuels([Goods("canister")]);

        Assert.True(row.CanFixProduct(Goods("empty-canister")));
    }

    [Fact]
    public void UpdateFuelsForEntity_EntityThatAcceptsNoneOfTheFuels_SelectsItsFuel() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");
        row.entity = CrafterWithQuality("assembling-machine-e1");

        row.UpdateFuelsForEntity();

        Assert.Empty(row.additionalFuels);
        Assert.Contains(row.fuel!.target, row.entity.target.energy.fuels);
    }

    [Fact]
    public void CopyAsUnbuilt_RowWithSeveralFuels_KeepsTheFuels() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister", "wood");

        RecipeRow copy = row.CopyAsUnbuilt(new ErrorCollector());

        Assert.Equal(row.fuels, copy!.fuels);
    }

    // The fluid-burning row accepts only the gas, and the electric row none of the fuels.
    [Fact]
    public void SetFuelsOfAllRows_GivesEachRowTheFuelsThatItAccepts() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow smelter = AddSmelter(table, "fuel");
        RecipeRow fluidRow = AddRow(table, "smelt", "oil", "assembling-machine-g1");
        RecipeRow electricRow = AddRow(table, "smelt", null, "assembling-machine-e1");
        IObjectWithQuality<Goods>[] electricFuels = [.. electricRow.fuels];

        table.SetFuelsOfAllRows([Goods("wood"), Goods("gas"), Goods("coal")]);

        Assert.Equal([Goods("wood"), Goods("coal")], smelter.fuels);
        Assert.Equal([Goods("gas")], fluidRow.fuels);
        Assert.Equal(electricFuels, electricRow.fuels);
    }

    private static RecipeRow AddSmelter(ProductionTable table, params string[] fuels) {
        RecipeRow row = AddRow(table, "smelt", null);
        row.SetFuels(fuels.Select(Goods));

        return row;
    }

    private static void AssertFuels(RecipeRow row, params (string name, float amount)[] expected) {
        RecipeRowIngredient[] fuels = [.. row.FuelsInformation];
        Assert.Equal(expected.Select(e => e.name), fuels.Select(f => f.Goods!.target.name));

        for (int i = 0; i < expected.Length; i++) {
            Assert.Equal(expected[i].amount, fuels[i].Amount, precision: 4);
        }
    }

    private static void AssertFlow(ProductionTable table, string goodsName, float amount)
        => Assert.Equal(amount, table.flow.Single(f => f.goods.target.name == goodsName).amount, precision: 4);
}
