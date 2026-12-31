using System.Threading.Tasks;
using Xunit;
using Yafc.I18n;
using static Yafc.Model.Tests.ProductionTableTestHelper;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests the Legacy Summary, with "recipe" of ProductionTableTests.InfeasibleLink.lua: 10 buildings make 4.5 ash per second.
/// </summary>
[Collection("LuaDependentTests")]
public class ProductionSummaryTests {
    private const string SheetLua = "Yafc.Model.Tests.Model.ProductionTableTests.InfeasibleLink.lua";
    private const float AshPerBuilding = 0.75f / 5 * 3; // The crafting speed of assembling-machine-e1 / the time of "recipe" * its ash.

    [Fact]
    public async Task Solve_AddsTheFlowsOfThePagesTimesTheirMultipliers() {
        LegacySummary summary = CreateSummary();

        await summary.page.SolvePage();

        AssertAsh(summary, 2 * 10 * AshPerBuilding, 3 * 10 * AshPerBuilding);
        Assert.Equal(10 * AshPerBuilding, Assert.Single(summary.subgroupEntry.subgroup.elements).GetAmount(GetGoods("ash")), 4);
    }

    [Fact]
    public async Task Solve_WaitsForTheSolvesOfThePages() {
        LegacySummary summary = CreateSummary();
        await ((ProjectPage)summary.subgroupProducer.owner.owner).SolvePage(); // Only the other page is still stale.
        HoldingModelThreadSwitcher switcher = new() { hold = true };
        summary.page.owner.modelThreadSwitcher = switcher;

        Task solve = summary.page.SolvePage();

        Assert.False(solve.IsCompleted);

        switcher.Release();
        await solve;

        AssertAsh(summary, 2 * 10 * AshPerBuilding, 3 * 10 * AshPerBuilding);
    }

    [Fact]
    public async Task Solve_AfterEditsOfThePages_UpdatesTheFlows() {
        LegacySummary summary = CreateSummary();
        await summary.page.SolvePage();

        summary.producer.RecordUndo().fixedBuildings = 20f;
        summary.subgroupProducer.RecordUndo().fixedBuildings = 30f;
        summary.page.owner.undo.FlushPendingChanges();
        summary.page.SetToRecalculate();
        await summary.page.SolvePage();

        AssertAsh(summary, 2 * 20 * AshPerBuilding, 3 * 30 * AshPerBuilding);
    }

    [Fact]
    public async Task SetMultiplier_UpdatesTheFlows() {
        LegacySummary summary = CreateSummary();
        await summary.page.SolvePage();

        summary.entry.SetMultiplier(4f);
        summary.page.owner.undo.FlushPendingChanges();
        await summary.page.SolvePage();

        AssertAsh(summary, 4 * 10 * AshPerBuilding, 3 * 10 * AshPerBuilding);
    }

    [Fact]
    public async Task Undo_OfAMultiplier_RestoresTheFlows() {
        LegacySummary summary = CreateSummary();
        UndoSystem undo = summary.page.owner.undo;
        undo.FlushPendingChanges();
        summary.entry.SetMultiplier(4f);
        undo.FlushPendingChanges();
        await summary.page.SolvePage();
        AssertAsh(summary, 4 * 10 * AshPerBuilding, 3 * 10 * AshPerBuilding);

        undo.PerformUndo();
        await summary.page.SolvePage();

        AssertAsh(summary, 2 * 10 * AshPerBuilding, 3 * 10 * AshPerBuilding);
    }

    [Fact]
    public async Task Solve_AfterThePagesSolvedThemselves_UpdatesTheFlows() {
        LegacySummary summary = CreateSummary();
        await summary.page.SolvePage();
        summary.producer.RecordUndo().fixedBuildings = 20f;
        summary.subgroupProducer.RecordUndo().fixedBuildings = 30f;
        summary.page.owner.undo.FlushPendingChanges();
        await ((ProjectPage)summary.producer.owner.owner).SolvePage();
        await ((ProjectPage)summary.subgroupProducer.owner.owner).SolvePage();

        summary.page.SetToRecalculate();
        await summary.page.SolvePage();

        AssertAsh(summary, 2 * 20 * AshPerBuilding, 3 * 30 * AshPerBuilding);
    }

    // Nothing uses the ash, so the link needs exactly the 4.5 ash per second that the page makes.
    [Fact]
    public async Task Solve_StoresTheErrorOfThePage() {
        LegacySummary summary = CreateSummary();
        ProductionTable table = summary.producer.owner;
        ProjectPage page = (ProjectPage)table.owner;
        ProductionLink ash = CreateLink(table, "ash", 10f);

        await summary.page.SolvePage();

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), page.modelError);

        ash.RecordUndo().amount = 10 * AshPerBuilding;
        summary.page.owner.undo.FlushPendingChanges();
        summary.page.SetToRecalculate();
        await summary.page.SolvePage();

        Assert.Null(page.modelError);
    }

    private static void AssertAsh(LegacySummary summary, float entryAmount, float subgroupAmount) {
        IObjectWithQuality<Goods> ash = GetGoods("ash");
        Assert.Equal(entryAmount, summary.entry.GetAmount(ash), 4);
        Assert.Equal(subgroupAmount, summary.subgroupEntry.GetAmount(ash), 4);
        Assert.Equal(entryAmount + subgroupAmount, ((ProductionSummary)summary.page.content).GetTotalFlow(ash), 4);
    }

    private sealed record LegacySummary(ProjectPage page, ProductionSummaryEntry entry, RecipeRow producer, ProductionSummaryEntry subgroupEntry,
        RecipeRow subgroupProducer);

    /// <summary>
    /// Creates two pages with 10 buildings of "recipe" each, and a summary with the multiplier 2 for the first page, and with the second page in
    /// a subgroup with the multiplier 3.
    /// </summary>
    private static LegacySummary CreateSummary() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        (ProductionTable subgroupTable, ProjectPage subgroupPage) = CreatePage(project);
        ProjectPage summaryPage = new(project, typeof(ProductionSummary));
        project.pages.Add(summaryPage);
        ProductionSummaryGroup group = ((ProductionSummary)summaryPage.content).group;
        ProductionSummaryEntry entry = new(group) { page = new PageReference(page), multiplier = 2f };
        ProductionSummaryEntry subgroupEntry = new(group) { multiplier = 3f };
        subgroupEntry.subgroup = new ProductionSummaryGroup(subgroupEntry);
        subgroupEntry.subgroup.elements.Add(new ProductionSummaryEntry(subgroupEntry.subgroup) { page = new PageReference(subgroupPage) });
        group.elements.AddRange([entry, subgroupEntry]);

        return new LegacySummary(summaryPage, entry, AddRecipe(table, "recipe", 10f), subgroupEntry, AddRecipe(subgroupTable, "recipe", 10f));
    }
}
