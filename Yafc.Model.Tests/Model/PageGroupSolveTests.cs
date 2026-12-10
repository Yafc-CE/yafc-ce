using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Yafc.I18n;
using static Yafc.Model.Tests.ProductionTableTestHelper;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests the solve of a <see cref="PageGroup"/>, with the recipes of ProductionTableTests.InfeasibleLink.lua: "recipe" makes 5 dummy_3 and 3 ash,
/// and "recipe2" makes 5 dummy_3 from 5 dummy_3 and 10 ash.
/// </summary>
/// <remarks>
/// The producer page has 10 buildings of "recipe", which make 4.5 ash per second. It links its dummy_3 itself, so only the ash flows to "recipe2"
/// on the consumer page.
/// </remarks>
[Collection("LuaDependentTests")]
public class PageGroupSolveTests {
    private const string SheetLua = "Yafc.Model.Tests.Model.ProductionTableTests.InfeasibleLink.lua";
    private const float RunsPerBuilding = 0.75f / 5; // The crafting speed of assembling-machine-e1 / the time of both recipes.
    private const float AshPerProducerRun = 3;
    private const float AshPerConsumerRun = 10;
    private const float AshPerBuilding = RunsPerBuilding * AshPerProducerRun;

    [Fact]
    public void Solve_LinksTheFlowsThatThePagesDoNotLink() {
        GroupPages pages = CreateGroup();

        pages.producerPage.SetActive();

        Assert.Equal(10 * AshPerBuilding / AshPerConsumerRun, pages.consumer.recipesPerSecond, 6);
        Assert.Null(pages.producerPage.modelError);
        Assert.Null(pages.consumerPage.modelError);
        Assert.False(pages.producerPage.IsSolutionStale());
        Assert.False(pages.consumerPage.IsSolutionStale());
        GroupLink ash = GetGroupLink(pages.group, Ash());
        AssertFlow(pages.producerTable, "ash", 10 * AshPerBuilding);
        AssertFlow(pages.consumerTable, "ash", -10 * AshPerBuilding);
        Assert.Same(ash, Assert.Single(pages.producerTable.flow, f => f.goods == ash.goods).link);
        Assert.True(pages.consumerTable.FindLink(ash.goods, out IProductionLink found));
        Assert.Same(ash, found);
        Assert.Same(ash, pages.consumer.Ingredients.Single(i => i.Goods == ash.goods).Link);
        Assert.Same(ash, pages.producer.Products.Single(p => p.Goods == ash.goods).Link);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, ash.flags);
        Assert.Equal(["ash", "dummy_1", "dummy_2", "dummy_3", "electricity"], pages.group.links.Select(l => l.goods.target.name).Order());
    }

    [Fact]
    public void Solve_FuelThatThePageDoesNotLink_GetsAGroupLink() {
        GroupPages pages = CreateGroup();
        RecipeRow row = AddRecipe(pages.producerTable, "recipe", 1f, "assembling-machine-f1");
        row.fuel = GetGoods("fuel");
        pages.consumer.fuel = Database.voidEnergy; // This cannot be linked.

        pages.producerPage.SetActive();

        GroupLink fuel = GetGroupLink(pages.group, GetGoods("fuel"));
        Assert.Same(fuel, row.FuelInformation.Link);
        Assert.Equal(ProductionLink.Flags.HasConsumption | ProductionLink.Flags.LinkNotMatched, fuel.flags);
        Assert.DoesNotContain(pages.group.links, l => l.goods == Database.voidEnergy);
    }

    [Fact]
    public void Solve_GoodsLinkedOnAPage_StayOutOfTheGroup() {
        GroupPages pages = CreateGroup();
        ProductionLink localAsh = CreateLink(pages.consumerTable, "ash");

        pages.producerPage.SetActive();

        // The local link has no production, and the group's ash link has no consumption, so neither limits the solution.
        Assert.Equal(0, pages.consumer.recipesPerSecond, 6);
        Assert.True(pages.consumerTable.FindLink(localAsh.goods, out IProductionLink found));
        Assert.Same(localAsh, found);
        Assert.IsType<GroupLink>(Assert.Single(pages.producerTable.flow, f => f.goods == localAsh.goods).link);
    }

    [Fact]
    public void Edit_OfOnePage_SolvesTheWholeGroup() {
        GroupPages pages = CreateGroup();
        pages.producerPage.SetActive();
        int consumerChanges = 0;
        pages.consumerPage.contentChanged += _ => consumerChanges++;

        pages.producer.RecordUndo().fixedBuildings = 20f;
        pages.project.undo.FlushPendingChanges();

        Assert.Equal(20 * AshPerBuilding / AshPerConsumerRun, pages.consumer.recipesPerSecond, 6);
        Assert.False(pages.consumerPage.IsSolutionStale());
        Assert.Equal(1, consumerChanges); // The other page shows the new solution.
    }

    [Fact]
    public void VisualEdit_OfTheGroup_DoesNotSolveIt() {
        (GroupPages pages, HoldingModelThreadSwitcher switcher) = CreateGroupWithSwitcher();
        pages.producerPage.SetActive();

        pages.group.RecordUndo(true).name = "Nauvis";
        pages.project.undo.FlushPendingChanges();

        Assert.Equal(1, switcher.solves);
        Assert.False(pages.producerPage.IsSolutionStale());
    }

    [Fact]
    public async Task SolvePage_OfEachPage_SolvesTheGroupOnce() {
        (GroupPages pages, HoldingModelThreadSwitcher switcher) = CreateGroupWithSwitcher();

        await pages.producerPage.SolvePage();
        await pages.consumerPage.SolvePage();

        Assert.Equal(1, switcher.solves);
        Assert.Equal(10 * AshPerBuilding / AshPerConsumerRun, pages.consumer.recipesPerSecond, 6);
    }

    [Fact]
    public void ProjectChange_SolvesAnActiveGroupOnce() {
        (GroupPages pages, HoldingModelThreadSwitcher switcher) = CreateGroupWithSwitcher();
        pages.producerPage.SetActive();

        _ = pages.project.RecordUndo();
        pages.project.undo.FlushPendingChanges();

        Assert.Equal(2, switcher.solves);
    }

    [Fact]
    public void RecalculateDisplayPages_SolvesAnActiveGroupOnce() {
        (GroupPages pages, HoldingModelThreadSwitcher switcher) = CreateGroupWithSwitcher();
        pages.project.RecordUndo().displayPages.AddRange([pages.producerPage.guid, pages.consumerPage.guid]);
        pages.project.undo.FlushPendingChanges();
        pages.producerPage.SetActive();

        pages.project.RecalculateDisplayPages();

        Assert.Equal(2, switcher.solves);
    }

    // The page left the group during the solve of the group, so the result of this solve must not overwrite the page.
    [Fact]
    public void SetPageGroup_LeavingDuringTheSolveOfTheGroup_IgnoresItsResult() {
        (GroupPages pages, HoldingModelThreadSwitcher switcher) = CreateGroupWithSwitcher();
        switcher.hold = true;
        pages.producerPage.SetActive();

        pages.project.SetPageGroup(pages.consumerPage, null);
        pages.project.undo.FlushPendingChanges();
        switcher.Release();

        Assert.Equal(0, pages.consumer.recipesPerSecond);
        Assert.True(pages.consumerPage.IsSolutionStale());
        Assert.Equal(2, switcher.solves); // The group is solved again without the page.
        Assert.False(pages.producerPage.IsSolutionStale());
    }

    // The page joined the group during its own solve, so the result of this solve must not overwrite the result of the group.
    [Fact]
    public void SetPageGroup_JoiningDuringTheSolveOfThePage_IgnoresItsResult() {
        (GroupPages pages, HoldingModelThreadSwitcher switcher) = CreateGroupWithSwitcher();
        pages.project.SetPageGroup(pages.producerPage, null);
        pages.project.undo.FlushPendingChanges();
        switcher.hold = true;
        pages.producerPage.SetActive();
        switcher.hold = false;
        pages.producer.RecordUndo().fixedBuildings = 20f;
        pages.project.undo.FlushPendingChanges();

        pages.project.SetPageGroup(pages.producerPage, pages.group);
        pages.project.undo.FlushPendingChanges();
        switcher.Release();

        Assert.Equal(2, switcher.solves); // One solve of the page and one of the group.
        Assert.Equal(20 * RunsPerBuilding, pages.producer.recipesPerSecond, 6);
        Assert.Equal(20 * AshPerBuilding / AshPerConsumerRun, pages.consumer.recipesPerSecond, 6);
        _ = Assert.IsType<GroupLink>(Assert.Single(pages.producerTable.flow, f => f.goods == Ash()).link);
    }

    // The solve of the first page updates both pages, so the summary must read the flows of both.
    [Fact]
    public async Task LegacySummary_ShowsTheNewFlowsOfAllPagesOfAGroup() {
        GroupPages pages = CreateGroup();
        ProjectPage summaryPage = new(pages.project, typeof(ProductionSummary));
        ProductionSummaryGroup entries = ((ProductionSummary)summaryPage.content).group;
        entries.elements.Add(new ProductionSummaryEntry(entries) { page = new PageReference(pages.producerPage) });
        entries.elements.Add(new ProductionSummaryEntry(entries) { page = new PageReference(pages.consumerPage) });
        await summaryPage.SolvePage();
        Assert.Equal(-10 * AshPerBuilding, entries.elements[1].GetAmount(Ash()), 4);

        pages.producer.RecordUndo().fixedBuildings = 20f;
        pages.project.undo.FlushPendingChanges();
        summaryPage.SetToRecalculate();
        await summaryPage.SolvePage();

        Assert.Equal(20 * AshPerBuilding, entries.elements[0].GetAmount(Ash()), 4);
        Assert.Equal(-20 * AshPerBuilding, entries.elements[1].GetAmount(Ash()), 4);
    }

    // The consumer needs 15 ash per second, but the producer makes only 4.5.
    [Fact]
    public void Solve_GroupWithoutSolution_ReportsTheErrorOnEveryPageAndMarksTheGroupLink() {
        GroupPages pages = CreateGroup();
        pages.consumer.fixedBuildings = 10f;

        pages.producerPage.SetActive();

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), pages.producerPage.modelError);
        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), pages.consumerPage.modelError);
        GroupLink ash = Assert.IsType<GroupLink>(pages.consumer.Ingredients.Single(i => i.Goods == Ash()).Link);
        Assert.True(ash.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.True(pages.consumer.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    // The solver cannot use rates this large, with or without the diagnostics.
    [Fact]
    public void Solve_GroupThatTheSolverCannotSolve_ReportsTheErrorOnEveryPageAndKeepsTheirFlows() {
        GroupPages pages = CreateGroup();
        pages.producerPage.SetActive();
        ProductionTableFlow[] flow = pages.producerTable.flow;
        SetCost("ash", 1f);

        pages.producer.RecordUndo().fixedBuildings = float.MaxValue;
        pages.project.undo.FlushPendingChanges();

        Assert.Equal(LSs.ProductionTableNumericalErrors.L(), pages.producerPage.modelError);
        Assert.Equal(LSs.ProductionTableNumericalErrors.L(), pages.consumerPage.modelError);
        Assert.Same(flow, pages.producerTable.flow);
    }

    [Fact]
    public void Solve_PageThatNeedsMoreThanItsBuiltBuildings_ReportsItOnlyOnThatPage() {
        GroupPages pages = CreateGroup();
        pages.producer.builtBuildings = 5;

        pages.producerPage.SetActive();

        Assert.Equal(LSs.ProductionTableRequiresMoreBuildings.L(), pages.producerPage.modelError);
        Assert.Null(pages.consumerPage.modelError);
    }

    // The nested table links its ash, but nothing in it uses the ash, so the ash flows out of the page past the group's link.
    [Fact]
    public void Solve_NestedLinkThatIsNotMatched_MarksTheGroupLink() {
        GroupPages pages = CreateGroup();
        (_, ProductionTable nested) = AddNestedTable(pages.producerTable);
        _ = AddRecipe(nested, "recipe", 10f);
        _ = CreateLink(nested, "ash");

        pages.producerPage.SetActive();

        GroupLink ash = GetGroupLink(pages.group, Ash());
        Assert.True(ash.flags.HasFlag(ProductionLink.Flags.ChildNotMatched));
        Assert.Equal(10 * AshPerBuilding / AshPerConsumerRun, pages.consumer.recipesPerSecond, 6);
    }

    // One page links its ash itself, but it only makes or only uses it, so its ash flows past the group's link.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Solve_PageLinkThatIsNotMatched_MarksTheGroupLink(bool linkOnProducerPage) {
        GroupPages pages = CreateGroup();
        pages.consumer.fixedBuildings = 3f;
        ProductionLink pageAsh = CreateLink(linkOnProducerPage ? pages.producerTable : pages.consumerTable, "ash");

        pages.producerPage.SetActive();

        ProductionLink.Flags pageFlow = linkOnProducerPage ? ProductionLink.Flags.HasProduction : ProductionLink.Flags.HasConsumption;
        ProductionLink.Flags groupFlow = linkOnProducerPage ? ProductionLink.Flags.HasConsumption : ProductionLink.Flags.HasProduction;
        Assert.Equal(pageFlow | ProductionLink.Flags.LinkNotMatched, pageAsh.flags);
        GroupLink ash = GetGroupLink(pages.group, Ash());
        Assert.Equal(groupFlow | ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.ChildNotMatched, ash.flags);
    }

    // The producer page uses all of its ash itself, so the ash of the group only goes from the new page to the consumer page.
    [Fact]
    public void Solve_PageLinkThatIsMatched_DoesNotMarkTheGroupLink() {
        GroupPages pages = CreateGroup();
        _ = AddRecipe(pages.producerTable, "recipe2", 3f);
        ProductionLink pageAsh = CreateLink(pages.producerTable, "ash");
        (ProductionTable otherTable, ProjectPage otherPage) = CreatePage(pages.project);
        _ = AddRecipe(otherTable, "recipe", 10f);
        pages.project.SetPageGroup(otherPage, pages.group);
        pages.project.undo.FlushPendingChanges();

        pages.producerPage.SetActive();

        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, pageAsh.flags);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, GetGroupLink(pages.group, Ash()).flags);
        Assert.Equal(10 * AshPerBuilding / AshPerConsumerRun, pages.consumer.recipesPerSecond, 6);
    }

    [Fact]
    public void Solve_ProductWithoutAmount_DoesNotGetAGroupLink() {
        GroupPages pages = CreateGroup();
        RecipeOrTechnology recipe = pages.producer.recipe.target;
        recipe.products = [.. recipe.products, new Product(Database.science.target, 0f)];

        pages.producerPage.SetActive();

        Assert.DoesNotContain(pages.group.links, l => l.goods.target == Database.science.target);
    }

    // On one page, an implicit link would convert the uncommon packs to the normal packs that the research uses.
    [Fact]
    public void Solve_QualitySciencePacksFromAnotherPage_AreNotConverted() {
        Project project = LuaDependentTestHelper.GetProjectForLua("Yafc.Model.Tests.Model.ProductionTableSolveTests.ScienceDecomposition.lua");
        (ProductionTable packTable, ProjectPage packPage) = CreatePage(project);
        IObjectWithQuality<Goods> uncommonPack = GetGoods("pack").target.With(Database.qualities.all.Single(q => q.name == "uncommon"));
        packTable.AddRecipe(Database.recipes.all.Single(r => r.name == "make-pack").With(uncommonPack.quality), DataUtils.DeterministicComparer);
        packTable.recipes[0].fixedBuildings = 1f;
        (ProductionTable researchTable, ProjectPage researchPage) = CreatePage(project);
        researchTable.AddRecipe(Database.technologies.all.Single().With(Quality.Normal), DataUtils.DeterministicComparer);
        PageGroup group = CreatePageGroup(packPage, researchPage);

        packPage.SetActive();

        Assert.Equal(ProductionLink.Flags.HasProduction | ProductionLink.Flags.LinkNotMatched, GetGroupLink(group, uncommonPack).flags);
        Assert.Equal(ProductionLink.Flags.HasConsumption | ProductionLink.Flags.LinkNotMatched, GetGroupLink(group, GetGoods("pack")).flags);
        Assert.Empty(packTable.implicitLinks);
        Assert.Empty(researchTable.implicitLinks);
    }

    [Fact]
    public void SetPageGroup_ToNull_SolvesThePageAlone() {
        GroupPages pages = CreateGroup();
        pages.producerPage.SetActive();
        pages.consumerPage.SetActive();

        pages.project.SetPageGroup(pages.consumerPage, null);
        pages.project.undo.FlushPendingChanges();

        Assert.Equal(0, pages.consumer.recipesPerSecond, 6);
        Assert.False(pages.consumerTable.FindLink(Ash(), out _));
    }

    // The producer page makes 4.5 ash per second and uses 3 of them itself.
    [Fact]
    public void Solve_PageThatMakesAndUsesTheGoods_ExchangesOnlyTheDifference() {
        GroupPages pages = CreateGroup();
        _ = AddRecipe(pages.producerTable, "recipe2", 2f);

        pages.producerPage.SetActive();

        const float exchangedAsh = (10 * AshPerBuilding) - (2 * RunsPerBuilding * AshPerConsumerRun);
        AssertFlow(pages.producerTable, "ash", exchangedAsh);
        AssertFlow(pages.consumerTable, "ash", -exchangedAsh);
        Assert.Equal(exchangedAsh / AshPerConsumerRun, pages.consumer.recipesPerSecond, 6);
    }

    // Each run of "recipe" imports 5 dummy_1 and 10 dummy_2, which no page makes. The ash of "recipe2" comes from the group's link, so it
    // imports nothing. The recipes cost 1 per run without their imports.
    [Fact]
    public void BuildGroupSolverModel_AddsTheCostOfTheGoodsThatTheGroupImports() {
        GroupPages pages = CreateGroup();
        SetCosts();

        SolverModel model = ProductionTable.BuildGroupSolverModel(pages.group, [pages.producerTable, pages.consumerTable]);

        Assert.Equal(1d + (5 * 2) + (10 * 1), ColumnCost(model, pages.producer), 4);
        Assert.Equal(1d, ColumnCost(model, pages.consumer), 4);
    }

    private static void SetCosts() {
        SetRecipeCost("recipe", 1f);
        SetCost("dummy_1", 2f);
        SetCost("dummy_2", 1f);
        SetCost("ash", 5f);
        SetCost("electricity", 0f);
    }

    private static IObjectWithQuality<Goods> Ash() => GetGoods("ash");

    private static GroupLink GetGroupLink(PageGroup group, IObjectWithQuality<Goods> goods) => Assert.Single(group.links, l => l.goods == goods);

    private sealed record GroupPages(Project project, PageGroup group, ProjectPage producerPage, ProductionTable producerTable, RecipeRow producer,
        ProjectPage consumerPage, ProductionTable consumerTable, RecipeRow consumer);

    private static GroupPages CreateGroup() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetRecipeCost("recipe2", 1f);
        (ProductionTable producerTable, ProjectPage producerPage) = CreatePage(project);
        RecipeRow producer = AddRecipe(producerTable, "recipe", 10f);
        _ = CreateLink(producerTable, "dummy_3", algorithm: LinkAlgorithm.AllowOverProduction);
        (ProductionTable consumerTable, ProjectPage consumerPage) = CreatePage(project);
        RecipeRow consumer = AddRecipe(consumerTable, "recipe2");
        PageGroup group = CreatePageGroup(producerPage, consumerPage);

        return new GroupPages(project, group, producerPage, producerTable, producer, consumerPage, consumerTable, consumer);
    }

    /// <summary>Creates the group of <see cref="CreateGroup"/>, and a switcher that counts its solves and can hold them.</summary>
    private static (GroupPages pages, HoldingModelThreadSwitcher switcher) CreateGroupWithSwitcher() {
        GroupPages pages = CreateGroup();
        HoldingModelThreadSwitcher switcher = new();
        pages.project.modelThreadSwitcher = switcher;

        return (pages, switcher);
    }
}
