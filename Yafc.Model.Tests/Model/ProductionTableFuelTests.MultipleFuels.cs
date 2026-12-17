using System;
using System.Collections.Generic;
using System.IO;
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
        Assert.Equal(10f, row.buildingCount, 4);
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

        Assert.Equal(4f, row.buildingCount, 4);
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
    public void KeepAcceptedFuels_EntityThatAcceptsNoneOfTheFuels_SelectsItsFuel() {
        (ProductionTable table, _) = CreatePage();
        RecipeRow row = AddSmelter(table, "coal", "canister");
        row.entity = CrafterWithQuality("assembling-machine-e1");

        row.KeepAcceptedFuels();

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
    public void SetDefaultFuels_FavoriteFuelSets_GiveARowTheNewestSetThatTheBuildingAccepts() {
        (ProductionTable table, _) = CreatePage();
        ProjectPreferences preferences = Project.current.preferences;
        FavoriteFuelSet wood = preferences.AddFavoriteFuelSet([Goods("wood").target]);
        FavoriteFuelSet set = preferences.AddFavoriteFuelSet([Goods("coal").target, Goods("canister").target]);

        RecipeRow row = AddSmelterWithDefaultFuels(table);

        Assert.Equal([Goods("coal"), Goods("canister")], row.fuels);
        Assert.Same(set, row.fuelSet);
        // An electric building accepts none of the fuels of the sets.
        Assert.Null(DataUtils.DefaultFuelSet(Crafter("assembling-machine-e1")));

        preferences.RemoveFavoriteFuelSet(set);

        Assert.Null(row.fuelSet);
        Assert.Same(wood, DataUtils.DefaultFuelSet(Crafter("assembling-machine-f1")));
    }

    [Fact]
    public void AddFavoriteFuelSet_SingleFuel_IsAlsoAFavoriteObject() {
        _ = CreatePage();
        ProjectPreferences preferences = Project.current.preferences;

        FavoriteFuelSet first = preferences.AddFavoriteFuelSet([Goods("coal").target]);
        FavoriteFuelSet second = preferences.AddFavoriteFuelSet([Goods("coal").target]);
        Assert.Contains(Goods("coal").target, preferences.favorites);
        Assert.NotEqual(first.id, second.id);
        Assert.NotEqual(first.number, second.number);

        // Another set still has the fuel alone.
        preferences.RemoveFavoriteFuelSet(first);
        Assert.Contains(Goods("coal").target, preferences.favorites);

        preferences.RemoveFavoriteFuelSet(second);
        Assert.DoesNotContain(Goods("coal").target, preferences.favorites);
        Assert.Empty(preferences.favoriteFuelSets);

        // A favorite fuel from the versions without sets of fuels is still a default fuel.
        preferences.ToggleFavorite(Goods("wood").target);
        Assert.Equal([Goods("wood")], DataUtils.DefaultFuels(Crafter("assembling-machine-f1")));
    }

    [Fact]
    public void DefaultFuels_FuelSetsUsedInTheSession_PreferTheMostUsedAndThenTheLastOne() {
        _ = CreatePage();

        DataUtils.RecordFuelSetUse([Goods("wood").target]);
        DataUtils.RecordFuelSetUse([Goods("coal").target, Goods("canister").target]);
        Assert.Equal([Goods("coal"), Goods("canister")], DataUtils.DefaultFuels(Crafter("assembling-machine-f1")));

        DataUtils.RecordFuelSetUse([Goods("wood").target]);
        Assert.Equal([Goods("wood")], DataUtils.DefaultFuels(Crafter("assembling-machine-f1")));
    }

    [Fact]
    public void ReplaceFavoriteFuelSets_GivesTheFuelsToTheRowsOfTheSetsInAllSheetsAndOnlyToThem() {
        (ProductionTable table, _) = CreatePage();
        (ProductionTable otherTable, _) = CreatePage(Project.current);
        ProjectPreferences preferences = Project.current.preferences;
        FavoriteFuelSet bus = preferences.AddFavoriteFuelSet([Goods("coal").target]);
        FavoriteFuelSet sameFuels = preferences.AddFavoriteFuelSet([Goods("coal").target]);
        FavoriteFuelSet merged = preferences.AddFavoriteFuelSet([Goods("wood").target]);
        RecipeRow busRow = AddSmelterWithFuelSet(table, bus);
        RecipeRow otherSheetBusRow = AddSmelterWithFuelSet(otherTable, bus);
        RecipeRow mergedRow = AddSmelterWithFuelSet(otherTable, merged);
        RecipeRow sameFuelsRow = AddSmelterWithFuelSet(table, sameFuels);
        RecipeRow noSetRow = AddSmelter(table, "coal");
        int number = merged.number;

        preferences.ReplaceFavoriteFuelSets([bus, merged], [Goods("coal").target, Goods("canister").target]);

        // The newest of the sets keeps its place, identity and number.
        Assert.Equal([merged, sameFuels], preferences.favoriteFuelSets);
        Assert.Equal(number, merged.number);
        Assert.Equal([Goods("coal").target, Goods("canister").target], merged.fuels);

        foreach (RecipeRow row in new[] { busRow, otherSheetBusRow, mergedRow }) {
            Assert.Same(merged, row.fuelSet);
            Assert.Equal([Goods("coal"), Goods("canister")], row.fuels);
        }

        Assert.Same(sameFuels, sameFuelsRow.fuelSet);
        Assert.Equal([Goods("coal")], sameFuelsRow.fuels);
        Assert.Null(noSetRow.fuelSet);
        Assert.Equal([Goods("coal")], noSetRow.fuels);
    }

    [Fact]
    public void Undo_NewFavoriteFuelSetGivenToARow_RemovesTheSetAfterAnotherChangeOfTheFavorites() {
        (ProductionTable table, _) = CreatePage();
        Project project = Project.current;
        RecipeRow row = AddSmelter(table, "coal");
        project.preferences.ToggleFavorite(Goods("wood").target);
        project.undo.FlushPendingChanges();

        FavoriteFuelSet set = project.preferences.AddFavoriteFuelSet([Goods("coal").target, Goods("canister").target]);
        row.RecordUndo().SetFuelSet(set);
        project.undo.FlushPendingChanges();
        project.undo.PerformUndo();

        Assert.Empty(project.preferences.favoriteFuelSets);
        Assert.Null(row.fuelSet);
        Assert.Equal([Goods("coal")], row.fuels);
        Assert.Contains(Goods("wood").target, project.preferences.favorites);
    }

    [Fact]
    public void SetFuelSet_BuildingAcceptsNoneOfTheFuels_KeepsTheFuelsAndTheSet() {
        (ProductionTable table, _) = CreatePage();
        FavoriteFuelSet set = Project.current.preferences.AddFavoriteFuelSet([Goods("coal").target, Goods("wood").target]);
        RecipeRow row = AddSmelter(table, "coal");
        row.entity = CrafterWithQuality("assembling-machine-e1");
        row.KeepAcceptedFuels();
        List<IObjectWithQuality<Goods>> electricFuels = [.. row.fuels];

        row.SetFuelSet(set);

        Assert.Equal(electricFuels, row.fuels);
        Assert.Same(set, row.fuelSet);

        // A building that accepts the fuels gets those of the set.
        row.entity = CrafterWithQuality("assembling-machine-f1");
        row.KeepAcceptedFuels();

        Assert.Equal([Goods("coal"), Goods("wood")], row.fuels);
        Assert.Same(set, row.fuelSet);
    }

    [Fact]
    public void KeepAcceptedFuels_BuildingAcceptsNoneOfTheFuelsOfTheSet_KeepsTheSet() {
        (ProductionTable table, _) = CreatePage();
        FavoriteFuelSet set = Project.current.preferences.AddFavoriteFuelSet([Goods("coal").target, Goods("wood").target]);
        RecipeRow row = AddSmelterWithFuelSet(table, set);

        row.entity = CrafterWithQuality("assembling-machine-e1");
        row.KeepAcceptedFuels();

        Assert.Contains(row.fuel!.target, row.entity.target.energy.fuels);
        Assert.Same(set, row.fuelSet);
    }

    [Fact]
    public void SetFuels_RowWithFuelSet_LeavesTheSet() {
        (ProductionTable table, _) = CreatePage();
        FavoriteFuelSet set = Project.current.preferences.AddFavoriteFuelSet([Goods("coal").target, Goods("wood").target]);
        RecipeRow row = AddSmelterWithFuelSet(table, set);

        row.ToggleFuel(Goods("canister"));

        Assert.Null(row.fuelSet);
        Assert.Equal([Goods("coal"), Goods("wood"), Goods("canister")], row.fuels);
    }

    [Fact]
    public void Save_FuelsAndFavoriteFuelSets_AreLoadedAgain() {
        (ProductionTable table, _) = CreatePage();
        Project project = Project.current;
        _ = AddSmelter(table, "coal", "canister");
        FavoriteFuelSet set = project.preferences.AddFavoriteFuelSet([Goods("canister").target, Goods("wood").target]);
        _ = AddSmelterWithFuelSet(table, set);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".yafc");

        try {
            project.Save(path);
            Project loaded = Project.ReadFromFile(path, new ErrorCollector(), false);

            RecipeRow[] rows = [.. ((ProductionTable)loaded.pages.Single().content).recipes];
            Assert.Equal([Goods("coal"), Goods("canister")], rows[0].fuels);
            FavoriteFuelSet loadedSet = Assert.Single(loaded.preferences.favoriteFuelSets);
            Assert.Equal([Goods("canister").target, Goods("wood").target], loadedSet.fuels);
            Assert.Equal((set.id, set.number), (loadedSet.id, loadedSet.number));
            Assert.Equal(set.id, rows[1].fuelSetId);
        }
        finally {
            File.Delete(path);
        }
    }

    private static RecipeRow AddSmelterWithDefaultFuels(ProductionTable table) {
        RecipeRow row = AddSmelter(table);
        row.KeepAcceptedFuels();

        return row;
    }

    private static RecipeRow AddSmelterWithFuelSet(ProductionTable table, FavoriteFuelSet set) {
        RecipeRow row = AddSmelter(table, "fuel");
        row.SetFuelSet(set);

        return row;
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
            Assert.Equal(expected[i].amount, fuels[i].Amount, 4);
        }
    }

    private static void AssertFlow(ProductionTable table, string goodsName, float amount)
        => Assert.Equal(amount, table.flow.Single(f => f.goods.target.name == goodsName).amount, 4);
}
