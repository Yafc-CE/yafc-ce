using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Yafc.Blueprints;
using Yafc.I18n;
using static Yafc.Model.Tests.ProductionTableTestHelper;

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
    public async Task Solve_FuelFromAnotherPageOfTheGroup_IsBurnedBeforeAnUnlinkedFuel() {
        Project project = LuaDependentTestHelper.GetProjectForLua();
        (ProductionTable table, ProjectPage page) = ProductionTableTestHelper.CreatePage(project);
        RecipeRow row = AddSmelter(table, "canister", "coal");
        _ = CreateLink(table, "plate", 1f);
        (ProductionTable coalTable, ProjectPage coalPage) = ProductionTableTestHelper.CreatePage(project);
        _ = AddRow(coalTable, "dig-coal", null, "assembling-machine-e1");
        _ = CreatePageGroup(page, coalPage);

        await page.RunSolveJob();

        Assert.Null(page.modelError);
        AssertFuels(row, ("canister", 0f), ("coal", 0.1875f));
        _ = Assert.IsType<GroupLink>(row.FuelsInformation.Last().Link);
        AssertFlow(table, "coal", -0.1875f);
        AssertFlow(coalTable, "coal", 0.1875f);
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
        (_, ProductionTable nested) = AddNestedTable(table);
        RecipeRow row = AddSmelter(nested, "coal", "canister");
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
        SetCost("coal", 1f);
        RecipeRow row = AddRow(table, "dig-coal", null);
        row.SetFuels([Goods("coal"), Goods("wood")]);
        ProductionLink coal = CreateLink(table, "coal", 1f);
        _ = CreateLink(table, "wood", -0.001f); // Too little wood to replace the coal.

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.True(coal.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.False(row.fuelEnergyLink!.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.True(row.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    // The smelters burn 75 MW, but the sheet gets less or more fuel than that. The user does not see the energy link of the row, so the
    // diagnostics must mark the link of a fuel. With a link of the ash, burning coal makes two linked goods, the energy and the ash.
    [Theory]
    [InlineData("coal", "canister", -10f, -1f, false)]
    [InlineData("canister", "coal", -1f, -10f, false)]
    [InlineData("coal", "canister", -20f, -5f, false)]
    [InlineData("canister", "coal", -5f, -20f, false)]
    [InlineData("coal", "canister", -20f, -5f, true)]
    [InlineData("canister", "coal", -5f, -20f, true)]
    public async Task Solve_FuelsThatDoNotFitTheFixedBuildings_MarksTheLinkOfAFuel(string first, string second, float firstAmount, float secondAmount,
        bool linkAsh) {

        (ProductionTable table, ProjectPage page) = CreatePage();
        SetCost("coal", 1f);
        SetCost("canister", 1f);
        RecipeRow row = AddSmelter(table, first, second);
        row.fixedBuildings = 1000f;
        ProductionLink firstLink = CreateLink(table, first, firstAmount);
        ProductionLink secondLink = CreateLink(table, second, secondAmount);

        if (linkAsh) {
            CreateLink(table, "ash", 1f).algorithm = LinkAlgorithm.AllowOverProduction;
        }

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.True((firstLink.flags | secondLink.flags).HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.False(row.fuelEnergyLink!.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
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
        SetCost("coal", 3f);
        SetCost("canister", 5f);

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

    // The fuel menu toggles fuels of normal quality, and "Set fuel for all recipes" can select other qualities.
    [Fact]
    public void ToggleFuel_FuelOfAnotherQuality_IsRemovedAndTheOthersKeepTheirQuality() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal");
        Quality uncommon = Database.qualities.all.Single(q => q.name == "uncommon");
        row.SetFuels([Goods("coal").target.With(uncommon), Goods("wood").target.With(uncommon)]);

        row.ToggleFuel(Goods("coal"));

        Assert.Equal([Goods("wood").target.With(uncommon)], row.fuels);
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

    [Fact]
    public void SetDefaultFuels_FuelSets_GiveARowTheFirstSetThatTheBuildingAccepts() {
        (ProductionTable table, _) = CreatePage();
        ProjectPreferences preferences = Project.current.preferences;
        _ = preferences.AddFuelSet([Goods("gas").target]);
        FuelSet set = preferences.AddFuelSet([Goods("coal").target, Goods("canister").target]);
        FuelSet wood = preferences.AddFuelSet([Goods("wood").target]);

        RecipeRow row = AddSmelterWithDefaultFuels(table);

        Assert.Equal([Goods("coal"), Goods("canister")], row.fuels);
        Assert.Same(set, row.fuelSet);
        // An electric building accepts none of the fuels of the sets.
        Assert.Null(DataUtils.DefaultFuelSet(Crafter("assembling-machine-e1")));

        preferences.RemoveFuelSet(set);

        Assert.Null(row.fuelSet);
        Assert.Same(wood, DataUtils.DefaultFuelSet(Crafter("assembling-machine-f1")));
    }

    [Fact]
    public void SetDefaultFuels_FavoriteFuel_HasPriorityOverTheSets() {
        (ProductionTable table, _) = CreatePage();
        ProjectPreferences preferences = Project.current.preferences;
        FuelSet set = preferences.AddFuelSet([Goods("coal").target, Goods("canister").target]);
        preferences.ToggleFavorite(Goods("gas").target); // The smelter does not accept it.

        Assert.Same(set, AddSmelterWithDefaultFuels(table).fuelSet);

        preferences.ToggleFavorite(Goods("wood").target);
        RecipeRow row = AddSmelterWithDefaultFuels(table);

        Assert.Null(row.fuelSet);
        Assert.Equal([Goods("wood")], row.fuels);
    }

    [Fact]
    public void AddFuelSet_SameFuels_AddsAnotherSet() {
        _ = CreatePage();
        ProjectPreferences preferences = Project.current.preferences;

        FuelSet first = preferences.AddFuelSet([Goods("coal").target]);
        FuelSet second = preferences.AddFuelSet([Goods("coal").target]);

        Assert.Equal(2, preferences.fuelSets.Count);
        Assert.NotEqual(first.id, second.id);
        Assert.NotEqual(first.number, second.number);
    }

    [Fact]
    public void RemoveFuelSet_SingleFavoriteFuel_StaysFavorite() {
        _ = CreatePage();
        ProjectPreferences preferences = Project.current.preferences;
        preferences.ToggleFavorite(Goods("wood").target);
        FuelSet set = preferences.AddFuelSet([Goods("wood").target]);

        preferences.RemoveFuelSet(set);

        Assert.Empty(preferences.fuelSets);
        Assert.Contains(Goods("wood").target, preferences.favorites);
        Assert.Equal([Goods("wood")], DataUtils.DefaultFuels(Crafter("assembling-machine-f1")));
    }

    [Fact]
    public void SetFuelSetFuels_GivesTheFuelsToTheRowsOfTheSetInAllSheetsAndOnlyToThem() {
        (ProductionTable table, _) = CreatePage();
        (ProductionTable otherTable, _) = ProductionTableTestHelper.CreatePage(Project.current);
        ProjectPreferences preferences = Project.current.preferences;
        FuelSet bus = preferences.AddFuelSet([Goods("coal").target]);
        FuelSet sameFuels = preferences.AddFuelSet([Goods("coal").target]);
        RecipeRow busRow = AddSmelterWithFuelSet(table, bus);
        RecipeRow otherSheetBusRow = AddSmelterWithFuelSet(otherTable, bus);
        RecipeRow sameFuelsRow = AddSmelterWithFuelSet(table, sameFuels);
        RecipeRow noSetRow = AddSmelter(table, "coal");
        int number = bus.number;

        preferences.SetFuelSetFuels(bus, [Goods("wood").target, Goods("canister").target]);

        Assert.Equal([bus, sameFuels], preferences.fuelSets);
        Assert.Equal(number, bus.number);
        Assert.Equal([Goods("wood").target, Goods("canister").target], bus.fuels);

        foreach (RecipeRow row in new[] { busRow, otherSheetBusRow }) {
            Assert.Same(bus, row.fuelSet);
            Assert.Equal([Goods("wood"), Goods("canister")], row.fuels);
        }

        Assert.Same(sameFuels, sameFuelsRow.fuelSet);
        Assert.Equal([Goods("coal")], sameFuelsRow.fuels);
        Assert.Null(noSetRow.fuelSet);
        Assert.Equal([Goods("coal")], noSetRow.fuels);
    }

    [Fact]
    public void Undo_SetFuelSetFuels_RestoresTheSetAndItsRows() {
        (ProductionTable table, _) = CreatePage();
        Project project = Project.current;
        FuelSet set = project.preferences.AddFuelSet([Goods("coal").target]);
        RecipeRow row = AddSmelterWithFuelSet(table, set);
        project.undo.FlushPendingChanges();

        project.preferences.SetFuelSetFuels(set, [Goods("wood").target, Goods("canister").target]);
        project.undo.FlushPendingChanges();
        project.undo.PerformUndo();

        Assert.Equal([Goods("coal").target], project.preferences.fuelSets.Single().fuels);
        Assert.Equal([Goods("coal")], row.fuels);
    }

    // The fluid-burning row accepts only the gas, and the electric row none of the fuels.
    [Fact]
    public void SetFuelsOfAllRows_GivesEachRowTheFuelsThatItAcceptsWithoutASet() {
        (ProductionTable table, _) = CreatePage();
        FuelSet set = Project.current.preferences.AddFuelSet([Goods("coal").target]);
        RecipeRow smelter = AddSmelterWithFuelSet(table, set);
        RecipeRow fluidRow = AddRow(table, "smelt", "oil", "assembling-machine-g1");
        RecipeRow electricRow = AddRow(table, "smelt", null, "assembling-machine-e1");
        IObjectWithQuality<Goods>[] electricFuels = [.. electricRow.fuels];

        table.SetFuelsOfAllRows([Goods("wood"), Goods("gas"), Goods("coal")]);

        Assert.Null(smelter.fuelSet);
        Assert.Equal([Goods("wood"), Goods("coal")], smelter.fuels);
        Assert.Equal([Goods("gas")], fluidRow.fuels);
        Assert.Equal(electricFuels, electricRow.fuels);
    }

    [Fact]
    public void SetFuelSetOfAllRows_GivesTheSetToTheRowsThatAcceptAnyOfItsFuels() {
        (ProductionTable table, _) = CreatePage();
        FuelSet set = Project.current.preferences.AddFuelSet([Goods("wood").target, Goods("gas").target]);
        RecipeRow smelter = AddSmelter(table, "coal");
        RecipeRow fluidRow = AddRow(table, "smelt", "oil", "assembling-machine-g1");
        RecipeRow electricRow = AddRow(table, "smelt", null, "assembling-machine-e1");

        table.SetFuelSetOfAllRows(set);

        Assert.Same(set, smelter.fuelSet);
        Assert.Equal([Goods("wood")], smelter.fuels);
        Assert.Same(set, fluidRow.fuelSet);
        Assert.Equal([Goods("gas")], fluidRow.fuels);
        Assert.Null(electricRow.fuelSet);
    }

    [Fact]
    public void Undo_NewFuelSetGivenToARow_RemovesTheSetAfterAnotherChangeOfTheFavorites() {
        (ProductionTable table, _) = CreatePage();
        Project project = Project.current;
        RecipeRow row = AddSmelter(table, "coal");
        project.preferences.ToggleFavorite(Goods("wood").target);
        project.undo.FlushPendingChanges();

        FuelSet set = project.preferences.AddFuelSet([Goods("coal").target, Goods("canister").target]);
        row.RecordUndo().SetFuelSet(set);
        project.undo.FlushPendingChanges();
        project.undo.PerformUndo();

        Assert.Empty(project.preferences.fuelSets);
        Assert.Null(row.fuelSet);
        Assert.Equal([Goods("coal")], row.fuels);
        Assert.Contains(Goods("wood").target, project.preferences.favorites);
    }

    [Fact]
    public void SetFuelSet_BuildingAcceptsNoneOfTheFuels_KeepsTheFuelsAndTheSet() {
        (ProductionTable table, _) = CreatePage();
        FuelSet set = Project.current.preferences.AddFuelSet([Goods("coal").target, Goods("wood").target]);
        RecipeRow row = AddSmelter(table, "coal");
        row.entity = CrafterWithQuality("assembling-machine-e1");
        row.UpdateFuelsForEntity();
        List<IObjectWithQuality<Goods>> electricFuels = [.. row.fuels];

        row.SetFuelSet(set);

        Assert.Equal(electricFuels, row.fuels);
        Assert.Same(set, row.fuelSet);

        // A building that accepts the fuels gets those of the set.
        row.entity = CrafterWithQuality("assembling-machine-f1");
        row.UpdateFuelsForEntity();

        Assert.Equal([Goods("coal"), Goods("wood")], row.fuels);
        Assert.Same(set, row.fuelSet);
    }

    [Fact]
    public void SetFuelSet_RowWithFuelsOfAnotherQuality_GetsThemInNormalQuality() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal");
        Quality uncommon = Database.qualities.all.Single(q => q.name == "uncommon");
        row.SetFuels([Goods("coal").target.With(uncommon), Goods("wood").target.With(uncommon)]);

        row.SetFuelSet(Project.current.preferences.AddFuelSet(row.fuels.Select(f => f.target)));

        Assert.Equal([Goods("coal"), Goods("wood")], row.fuels);
    }

    [Fact]
    public void UpdateFuelsForEntity_BuildingAcceptsNoneOfTheFuelsOfTheSet_KeepsTheSet() {
        (ProductionTable table, _) = CreatePage();
        FuelSet set = Project.current.preferences.AddFuelSet([Goods("coal").target, Goods("wood").target]);
        RecipeRow row = AddSmelterWithFuelSet(table, set);

        row.entity = CrafterWithQuality("assembling-machine-e1");
        row.UpdateFuelsForEntity();

        Assert.Contains(row.fuel!.target, row.entity.target.energy.fuels);
        Assert.Same(set, row.fuelSet);
    }

    [Fact]
    public async Task Solve_FuelsOfTheSetChanged_WarnsWhileTheBuildingAcceptsNoneOfThem() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        ProjectPreferences preferences = Project.current.preferences;
        FuelSet set = preferences.AddFuelSet([Goods("coal").target]);
        RecipeRow row = AddSmelterWithFuelSet(table, set);

        preferences.SetFuelSetFuels(set, [Goods("gas").target]);
        await AssertFuelSetWarning(table, page, row, true);

        preferences.SetFuelSetFuels(set, [Goods("gas").target, Goods("wood").target]);
        await AssertFuelSetWarning(table, page, row, false);
    }

    [Theory]
    [InlineData("assembling-machine-f1", false)]
    [InlineData("assembling-machine-g1", true)] // burns fluids
    [InlineData("assembling-machine-e1", false)] // electric, so there is no fuel to choose
    public async Task Solve_BuildingChanged_WarnsIfItHasFuelsButNoneOfTheSet(string building, bool expected) {
        (ProductionTable table, ProjectPage page) = CreatePage();
        FuelSet set = Project.current.preferences.AddFuelSet([Goods("coal").target]);
        RecipeRow row = AddSmelterWithFuelSet(table, set);

        row.entity = CrafterWithQuality(building);
        row.UpdateFuelsForEntity();

        await AssertFuelSetWarning(table, page, row, expected);
    }

    [Fact]
    public async Task RemoveFuelSet_BuildingAcceptsNoneOfTheFuels_RemovesTheWarningUntilUndo() {
        (ProductionTable table, ProjectPage page) = CreatePage();
        Project project = Project.current;
        FuelSet set = project.preferences.AddFuelSet([Goods("gas").target]);
        RecipeRow row = AddSmelter(table, "coal");
        row.SetFuelSet(set);
        project.undo.FlushPendingChanges();
        await AssertFuelSetWarning(table, page, row, true);

        project.preferences.RemoveFuelSet(set);
        project.undo.FlushPendingChanges();

        Assert.Equal(Guid.Empty, row.fuelSetId);
        Assert.Equal([Goods("coal")], row.fuels);
        await AssertFuelSetWarning(table, page, row, false);

        project.undo.PerformUndo();

        Assert.Equal(set.id, row.fuelSet?.id);
        await AssertFuelSetWarning(table, page, row, true);
    }

    [Theory]
    [InlineData("coal", "coal")] // the only fuel of the set
    [InlineData("coal", "coal", "wood")]
    [InlineData("canister", "coal", "wood")]
    public void ToggleFuel_RowWithFuelSet_LeavesTheSetAndSelectsOnlyTheFuel(string fuel, params string[] setFuels) {
        (ProductionTable table, _) = CreatePage();
        FuelSet set = Project.current.preferences.AddFuelSet(setFuels.Select(f => Goods(f).target));
        RecipeRow row = AddSmelterWithFuelSet(table, set);

        row.ToggleFuel(Goods(fuel));

        Assert.Null(row.fuelSet);
        Assert.Equal([Goods(fuel)], row.fuels);
    }

    [Fact]
    public void Save_FuelsAndFuelSets_AreLoadedAgain() {
        (ProductionTable table, _) = CreatePage();
        Project project = Project.current;
        _ = AddSmelter(table, "coal", "canister");
        FuelSet set = project.preferences.AddFuelSet([Goods("canister").target, Goods("wood").target]);
        _ = AddSmelterWithFuelSet(table, set);

        (Project loaded, ErrorSeverity severity) = project.SaveAndLoad();

        Assert.Equal(ErrorSeverity.None, severity);
        RecipeRow[] rows = [.. ((ProductionTable)loaded.pages.Single().content).recipes];
        Assert.Equal([Goods("coal"), Goods("canister")], rows[0].fuels);
        FuelSet loadedSet = Assert.Single(loaded.preferences.fuelSets);
        Assert.Equal([Goods("canister").target, Goods("wood").target], loadedSet.fuels);
        Assert.Equal((set.id, set.number), (loadedSet.id, loadedSet.number));
        Assert.Equal(set.id, rows[1].fuelSetId);
    }

    [Theory]
    [InlineData(new[] { "coal" }, "canister", "wood")]
    [InlineData(new[] { "coal", "canister" }, "wood")]
    public void Load_FirstFuelsAreMissing_KeepsTheOtherFuelsAndTheBuildingCount(string[] missing, params string[] expected) {
        (ProductionTable table, _) = CreatePage();
        AddSmelter(table, "coal", "canister", "wood").fixedBuildings = 4;

        (Project loaded, ErrorSeverity severity) = Project.current.SaveAndLoad(
            json => missing.Aggregate(json, (text, fuel) => text.Replace("Item." + fuel, "Item.removed")));

        Assert.Equal(ErrorSeverity.MinorDataLoss, severity);
        RecipeRow row = ((ProductionTable)loaded.pages.Single().content).recipes.Single();
        Assert.Equal(expected.Select(Goods), row.fuels);
        Assert.Equal(4f, row.fixedBuildings);
    }

    private static RecipeRow AddSmelterWithDefaultFuels(ProductionTable table) {
        RecipeRow row = AddSmelter(table);
        row.UpdateFuelsForEntity();

        return row;
    }

    private static RecipeRow AddSmelterWithFuelSet(ProductionTable table, FuelSet set) {
        RecipeRow row = AddSmelter(table, "fuel");
        row.SetFuelSet(set);

        return row;
    }

    private static RecipeRow AddSmelter(ProductionTable table, params string[] fuels) {
        RecipeRow row = AddRow(table, "smelt", null);
        row.SetFuels(fuels.Select(Goods));

        return row;
    }

    private static async Task AssertFuelSetWarning(ProductionTable table, ProjectPage page, RecipeRow row, bool expected) {
        Assert.Null(await table.Solve(page));
        Assert.Equal(expected, row.warningFlags.HasFlag(WarningFlags.FuelSetNotAccepted));
    }

    private static void AssertFuels(RecipeRow row, params (string name, float amount)[] expected) {
        RecipeRowIngredient[] fuels = [.. row.FuelsInformation];
        Assert.Equal(expected.Select(e => e.name), fuels.Select(f => f.Goods!.target.name));

        for (int i = 0; i < expected.Length; i++) {
            Assert.Equal(expected[i].amount, fuels[i].Amount, precision: 4);
        }
    }
}
