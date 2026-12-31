using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Google.OrTools.LinearSolver;
using Xunit;
using Yafc.I18n;
using static Yafc.Model.Tests.ProductionTableTestHelper;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests what <see cref="ProductionTable.Solve"/> reports on small sheets: the solution, the flags of the links, the warnings of the recipe rows,
/// and the returned error. They describe the behavior of the solver, so they must stay the same when the way Solve builds the linear program changes.
/// </summary>
/// <remarks>
/// The sheets use the recipes of ProductionTableTests.InfeasibleLink.lua: "recipe" makes 5 dummy_3 and 3 ash, and "recipe2" makes 5 dummy_3 from
/// 5 dummy_3 and 10 ash. Rows with fixed buildings have a fixed rate, so their results do not depend on the costs that the solver minimizes.
/// </remarks>
[Collection("LuaDependentTests")]
public class ProductionTableSolveTests {
    private const string SheetLua = "Yafc.Model.Tests.Model.ProductionTableTests.InfeasibleLink.lua";
    private const string ScienceLua = "Yafc.Model.Tests.Model.ProductionTableSolveTests.ScienceDecomposition.lua";

    [Fact]
    public async Task Solve_MatchLinkWithBalancedFlow_SolvesWithoutMarkingTheLinkNotMatched() {
        // 10 buildings of "recipe" make as much ash as 3 buildings of "recipe2" use.
        (ProductionTable table, ProjectPage page, RecipeRow producer, RecipeRow consumer, ProductionLink link) = CreateAshSheet(LinkAlgorithm.Match, 0f, 10f, 3f);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(producer.fixedBuildings / producer.parameters.recipeTime, producer.recipesPerSecond, 6);
        Assert.Equal(consumer.fixedBuildings / consumer.parameters.recipeTime, consumer.recipesPerSecond, 6);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, link.flags);
        Assert.Equal(0f, link.notMatchedFlow);
    }

    // A link of a root table has no parent link, so it does not suggest to link with the parent instead.
    [Theory]
    [InlineData(ProductionLink.Flags.HasConsumption, 0f, "link-warning-no-production")]
    [InlineData(ProductionLink.Flags.HasProduction, 0f, "link-warning-no-consumption")]
    [InlineData(ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.ChildNotMatched, 0f, "link-warning-unmatched-nested-link")]
    [InlineData(ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkRecursiveNotMatched, -1f, "link-warning-negative-feedback")]
    [InlineData(ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkRecursiveNotMatched, 0f, "link-warning-negative-feedback")]
    [InlineData(ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkRecursiveNotMatched, 1f, "link-warning-needs-overproduction")]
    public void LinkWarnings_ExplainWhyTheLinkIsNotMatched(ProductionLink.Flags flags, float notMatchedFlow, string expectedKey) {
        (_, _, _, _, ProductionLink link) = CreateAshSheet(LinkAlgorithm.Match, 0f, 1f, 1f);
        link.flags = flags;
        link.notMatchedFlow = notMatchedFlow;

        Assert.Equal([new LocalizableString0("yafc." + expectedKey).L()], link.LinkWarnings);
    }

    [Fact]
    public void LinkWarnings_OfANestedLinkWithoutConsumption_SuggestToLinkWithTheParentLast() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, _) = CreatePage(project);
        (_, ProductionTable nested) = AddNestedTable(table);
        _ = CreateLink(table, "ash");
        ProductionLink link = CreateLink(nested, "ash");
        link.flags = ProductionLink.Flags.HasProduction | ProductionLink.Flags.ChildNotMatched;

        Assert.Equal([LSs.LinkWarningNoConsumption.L(), LSs.LinkWarningUnmatchedNestedLink.L(), LSs.LinkMessageRemoveToLinkWithParent.L()], link.LinkWarnings);
    }

    // An assembling-machine-e1 makes 0.15 runs of a 5 second recipe per second, so the producer makes 0.45 ash per second per building and
    // the consumer uses 1.5 ash per second per building.
    [Theory]
    [InlineData(LinkAlgorithm.AllowOverProduction, 1f, 10f, 1f)] // 4.5 - 1.5 = 3 ash per second is made, and at least 1 is requested.
    [InlineData(LinkAlgorithm.AllowOverConsumption, -5f, 1f, 10f)] // 0.45 - 15 = -14.55 ash per second is made, and at most -5 is requested.
    public async Task Solve_LinkThatAllowsTheImbalance_SolvesAndMarksTheLinkNotMatched(LinkAlgorithm algorithm, float amount, float producerBuildings, float consumerBuildings) {
        (ProductionTable table, ProjectPage page, RecipeRow producer, RecipeRow consumer, ProductionLink link) = CreateAshSheet(algorithm, amount, producerBuildings, consumerBuildings);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(producerBuildings / producer.parameters.recipeTime, producer.recipesPerSecond, 6);
        Assert.Equal(consumerBuildings / consumer.parameters.recipeTime, consumer.recipesPerSecond, 6);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkNotMatched, link.flags);
        Assert.Equal(0f, link.notMatchedFlow);
    }

    // A building count this large makes the solver fail numerically, so Solve has no solution to apply.
    [Fact]
    public async Task Solve_ModelThatTheSolverCannotSolve_ReportsTheErrorOnTheModelThread() {
        (ProductionTable table, ProjectPage page, _, _, _) = CreateAshSheet(LinkAlgorithm.Match, 0f, float.MaxValue, 1f);
        SetCost("ash", 1f);
        CountingModelThreadSwitcher switcher = new();
        page.owner.modelThreadSwitcher = switcher;

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableNumericalErrors.L(), error);
        // Solve returns on the model thread, also when it returns early.
        Assert.Equal([CountingModelThreadSwitcher.SwitchEvent.Background, CountingModelThreadSwitcher.SwitchEvent.Foreground], switcher.events);
    }

    // No known sheet makes the solver return these statuses, so this test only checks how they are reported.
    [Fact]
    public void ApplySolution_WithoutASolution_ReturnsTheErrorOfTheStatus() {
        (ProductionTable table, _, _, _, _) = CreateAshSheet(LinkAlgorithm.Match, 0f, 10f, 3f);
        SolverModel model = table.BuildSolverModel();

        Assert.Equal(LSs.ProductionTableNoSolutionAndNoDeadlocks.L(), errorOf(Solver.ResultStatus.INFEASIBLE));
        Assert.Equal(LSs.ProductionTableUnexpectedError.L(Solver.ResultStatus.UNBOUNDED), errorOf(Solver.ResultStatus.UNBOUNDED));

        string errorOf(Solver.ResultStatus status) {
            SolverModel.Solution solution = new(status, diagnosticsRan: true);
            Assert.False(ProductionTable.ApplySolution(model, solution, builtScenario: null, out string error));

            return error;
        }
    }

    // The ash link is not part of a loop and "recipe" does not make two linked products, so the likely reasons do not explain the imbalance.
    // The diagnostics allow the slack on every link, and the ash link shows the imbalance that it cannot avoid: positive for unneeded production,
    // negative for missing production. An assembling-machine-e1 makes 0.45 ash per second per building of "recipe", and uses 1.5 per building of
    // "recipe2".
    [Theory]
    [InlineData(LinkAlgorithm.Match, 0f, 10f, 1f, 3f)] // 3 ash per second is made, and exactly 0 is requested.
    [InlineData(LinkAlgorithm.AllowOverProduction, 100f, 10f, 1f, -97f)] // 3 ash per second is made, and at least 100 is requested.
    [InlineData(LinkAlgorithm.AllowOverProduction, 0f, 1f, 10f, -14.55f)] // -14.55 ash per second is made: this link does not allow overconsumption.
    [InlineData(LinkAlgorithm.AllowOverConsumption, -20f, 1f, 10f, 5.45f)] // -14.55 ash per second is made, and at most -20 is requested.
    [InlineData(LinkAlgorithm.AllowOverConsumption, 0f, 10f, 1f, 3f)] // 3 ash per second is made: this link does not allow overproduction.
    public async Task Solve_LinkThatDoesNotAllowTheImbalance_MarksTheLinkWithTheImbalance(LinkAlgorithm algorithm, float amount, float producerBuildings,
        float consumerBuildings, float expectedNotMatchedFlow) {

        (ProductionTable table, ProjectPage page, _, _, ProductionLink link) = CreateAshSheet(algorithm, amount, producerBuildings, consumerBuildings);
        SetCost("ash", 1f);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(expectedNotMatchedFlow, link.notMatchedFlow, 3);
        Assert.True(link.flags.HasFlag(ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched));
    }

    // The slack of the 3 ash per second that is not needed is 3 divided by the cost. Goods with a cost of 0, like the science of technologies, use
    // the smallest cost of the linked goods, which is 0.5, and goods with an infinite cost use the largest, which is 2.
    [Theory]
    [InlineData(0f, 6f)]
    [InlineData(float.PositiveInfinity, 1.5f)]
    public async Task Solve_ImbalanceOfGoodsWithoutUsableCost_WeightsItsSlackByTheCostOfOtherGoods(float ashCost, float expectedNotMatchedFlow) {
        (ProductionTable table, ProjectPage page, _, _, ProductionLink link) = CreateAshSheet(LinkAlgorithm.Match, 0f, 10f, 1f);
        _ = CreateLink(table, "dummy_1", 0f, LinkAlgorithm.Match);
        _ = CreateLink(table, "dummy_2", 0f, LinkAlgorithm.Match);
        SetCost("ash", ashCost);
        SetCost("dummy_1", 2f);
        SetCost("dummy_2", 0.5f);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(expectedNotMatchedFlow, link.notMatchedFlow, 3);
    }

    // The same for the slack of a likely reason: the loop of "recipe2" cannot supply the 1 dummy_3 per second.
    [Theory]
    [InlineData(0f, -2f)]
    [InlineData(float.PositiveInfinity, -0.5f)]
    public async Task Solve_LoopOfGoodsWithoutUsableCost_WeightsItsSlackByTheCostOfOtherGoods(float dummy3Cost, float expectedNotMatchedFlow) {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", dummy3Cost);
        SetCost("dummy_1", 2f);
        SetCost("dummy_2", 0.5f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow consumer = AddRecipe(table, "recipe2");
        ProductionLink link = CreateLink(table, "dummy_3", 1f, LinkAlgorithm.Match);
        _ = CreateLink(table, "dummy_1", 0f, LinkAlgorithm.Match);
        _ = CreateLink(table, "dummy_2", 0f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(expectedNotMatchedFlow, link.notMatchedFlow, 5);
        Assert.True(consumer.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    // Making the requested 10 dummy_3 per second also makes ash that "recipe2" cannot use, so either the dummy_3 has a shortage or the ash a
    // surplus. The requested goods have a cost of 0, like the science of technologies, so the solver must not give up their production, although
    // expensive goods are linked too.
    [Fact]
    public async Task Solve_RequestedGoodsWithoutCost_MarksTheOtherGoods() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 0f);
        SetCost("ash", 1f);
        SetCost("dummy_1", 100f);
        SetCost("dummy_2", 0.02f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow producer = AddRecipe(table, "recipe");
        _ = AddRecipe(table, "recipe2", 0.01f);
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 10f, LinkAlgorithm.Match);
        ProductionLink ash = CreateLink(table, "ash", 0f, LinkAlgorithm.Match);
        _ = CreateLink(table, "dummy_1", 0f, LinkAlgorithm.Match);
        _ = CreateLink(table, "dummy_2", 0f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(2d, producer.recipesPerSecond, 6);
        Assert.Equal(0f, dummy3.notMatchedFlow);
        Assert.True(ash.notMatchedFlow > 0f);
    }

    // "recipe2" makes as much dummy_3 as it uses, so it cannot supply the requested dummy_3. The solver finds that by relaxing the link with
    // a slack variable that is weighted by the cost of the goods, so the missing flow is the requested amount of 1 divided by the cost.
    [Theory]
    [InlineData(1f, -1f)]
    [InlineData(2f, -0.5f)]
    public async Task Solve_LoopThatCannotSupplyTheRequestedFlow_MarksTheDeadlockCandidate(float cost, float expectedNotMatchedFlow) {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", cost);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow consumer = AddRecipe(table, "recipe2");
        ProductionLink link = CreateLink(table, "dummy_3", 1f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        // The model has no exact solution, so Solve reports that before anything else.
        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(expectedNotMatchedFlow, link.notMatchedFlow, 5);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched, link.flags);
        Assert.True(consumer.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
        Assert.False(consumer.warningFlags.HasFlag(WarningFlags.OverproductionRequired));
    }

    [Fact]
    public async Task Solve_NestedTableWithoutSolution_WarnsTheRowsThatContainIt() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 1f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow sibling = AddRecipe(table, "recipe");
        (RecipeRow outerHeader, ProductionTable outerNested) = AddNestedTable(table);
        (RecipeRow innerHeader, ProductionTable innerNested) = AddNestedTable(outerNested);
        RecipeRow consumer = AddRecipe(innerNested, "recipe2");
        ProductionLink link = CreateLink(innerNested, "dummy_3", 1f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(-1f, link.notMatchedFlow, 5);
        // The warning reaches the recipe, and every row that contains the table with the link.
        Assert.True(consumer.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
        Assert.True(innerHeader.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
        Assert.True(outerHeader.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
        // It does not reach the rows next to them.
        Assert.False(sibling.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    // "recipe2" makes 5 dummy_3 and uses 5 dummy_3, so it adds 0 to the dummy_3 link. The solver must add its production and consumption together:
    // if it kept only the last one, each run of "recipe2" would count as 5 dummy_3 consumed, and "recipe" would have to make more.
    [Fact]
    public async Task Solve_RecipeThatMakesAndUsesTheSameGoods_AddsItsCoefficientsForTheLink() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow producer = AddRecipe(table, "recipe");
        RecipeRow loop = AddRecipe(table, "recipe2", 3f);
        ProductionLink link = CreateLink(table, "dummy_3", 1f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        double loopRate = 3f / loop.parameters.recipeTime;
        Assert.Null(error);
        Assert.Equal(loopRate, loop.recipesPerSecond, 6);
        // "recipe" alone has to make the requested 1 dummy_3 per second, whatever "recipe2" does.
        Assert.Equal(1d / 5, producer.recipesPerSecond, 6);
        // The link flow is the total production of dummy_3: 5 per run of "recipe" and 5 per run of "recipe2".
        Assert.Equal(5 * ((1d / 5) + loopRate), link.linkFlow, 5);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, link.flags);
        Assert.Equal(2, link.capturedRecipes.Count);
        Assert.Contains(link.capturedRecipes, r => r.RecipeRow == producer);
        Assert.Contains(link.capturedRecipes, r => r.RecipeRow == loop);
    }

    // The ash link is only produced (or only consumed) by the recipes, so it cannot be matched. The solver does not constrain such a link,
    // even though its amount of 0 would force the recipe to stop. The recipe keeps its fixed rate, and the link is marked as not matched.
    [Theory]
    [InlineData("recipe", 10f, ProductionLink.Flags.HasProduction)]
    [InlineData("recipe2", 3f, ProductionLink.Flags.HasConsumption)]
    public async Task Solve_LinkThatIsOnlyProducedOrOnlyConsumed_DoesNotConstrainTheRecipe(string recipeName, float buildings, ProductionLink.Flags expectedFlag) {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow row = AddRecipe(table, recipeName, buildings);
        ProductionLink link = CreateLink(table, "ash", 0f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(buildings / row.parameters.recipeTime, row.recipesPerSecond, 6);
        Assert.Equal(expectedFlag | ProductionLink.Flags.LinkNotMatched, link.flags);
        // The link is still used by the recipe, so it is kept.
        Assert.Same(link, Assert.Single(table.links));
    }

    // A link without an amount (which would make it a request to produce or consume something) and without any recipe that uses it does nothing,
    // so the solver removes it.
    [Fact]
    public async Task Solve_LinkWithoutAmountThatNoRecipeUses_IsRemovedFromTheTable() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow row = AddRecipe(table, "recipe", 10f);
        ProductionLink link = CreateLink(table, "coal", 0f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(10f / row.parameters.recipeTime, row.recipesPerSecond, 6);
        Assert.Empty(table.links);
        Assert.True(link.flags.HasFlag(ProductionLink.Flags.LinkNotMatched));
    }

    // The solve removes the link itself, so this is not an edit that needs another solve.
    [Fact]
    public void Solve_LinkRemovedOnTheActivePage_DoesNotSolveAgain() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        HoldingModelThreadSwitcher switcher = new();
        project.modelThreadSwitcher = switcher;
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        _ = AddRecipe(table, "recipe", 1f);
        _ = CreateLink(table, "fuel");
        project.undo.FlushPendingChanges();

        page.SetActive();
        project.undo.FlushPendingChanges();

        Assert.Empty(table.links);
        Assert.Equal(1, switcher.solves);
    }

    // An assembling-machine-f1 uses 75 kW, and one "fuel" has 15 MJ, so each building uses 0.005 fuel per second. A link amount of -0.1 means the
    // sheet takes 0.1 fuel per second from outside, so the recipe must run in 20 buildings.
    [Fact]
    public async Task Solve_FuelLink_ScalesTheRecipeToTheFuelUsage() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow row = AddRecipe(table, "recipe", crafterName: "assembling-machine-f1");
        row.fuel = GetGoods("fuel");
        ProductionLink link = CreateLink(table, "fuel", -0.1f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(20f, row.buildingCount, 3);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, link.flags);
        Assert.Equal(row, Assert.Single(link.capturedRecipes).RecipeRow);
    }

    // With dummy_3 requested, "recipe" must run at 0.2 runs per second, and it makes 0.6 ash per second. That ash lets "recipe2" run at up to 0.06 runs per
    // second. The ash link allows overproduction, so the costs of the recipes decide how much ash "recipe2" uses. Recipes normally have a positive cost.
    // The negative costs only make the solver prefer running "recipe2" for as long as the ash allows it.
    [Theory]
    [InlineData(-1f, 1f, 0.06)]
    [InlineData(1f, -1f, 0d)]
    public async Task Solve_RecipeCosts_DecideTheRateOfTheRecipeThatIsNotRequired(float consumerCost, float producerCost, double expectedConsumerRate) {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow producer = AddRecipe(table, "recipe");
        RecipeRow consumer = AddRecipe(table, "recipe2");
        SetRecipeCost("recipe", producerCost);
        SetRecipeCost("recipe2", consumerCost);
        _ = CreateLink(table, "dummy_3", 1f, LinkAlgorithm.Match);
        _ = CreateLink(table, "ash", 0f, LinkAlgorithm.AllowOverProduction);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(0.2, producer.recipesPerSecond, 6);
        Assert.Equal(expectedConsumerRate, consumer.recipesPerSecond, 6);
    }

    // "recipe" runs 1.5 times per second, and "recipe2" uses all its ash. "recipe2" makes as much dummy_3 as it uses. The 13 buildings use
    // 0.155 MW each, with the drain.
    [Fact]
    public async Task Solve_SheetWithALink_ReportsTheUnlinkedFlowsAndTheRecipesOfTheLink() {
        (ProductionTable table, ProjectPage page, RecipeRow producer, RecipeRow consumer, ProductionLink link) = CreateAshSheet(LinkAlgorithm.Match, 0f, 10f, 3f);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal([("dummy_2", -1.5 * 10), ("dummy_1", -1.5 * 5), ("electricity", -13 * 0.155), ("dummy_3", 1.5 * 5)],
            table.flow.Select(f => (f.goods.target.name, Math.Round(f.amount, 4))));
        Assert.All(table.flow, f => Assert.Null(f.link));
        Assert.Equal(1.5f * 3, link.linkFlow, 4);
        Assert.True(link.capturedRecipes.Select(r => r.RecipeRow).ToHashSet().SetEquals([producer, consumer]));
        Assert.Same(link, producer.Products.Single(p => p.Goods.target.name == "ash").Link);
        Assert.Same(link, consumer.Ingredients.Single(i => i.Goods.target.name == "ash").Link);
        Assert.Null(consumer.Ingredients.Single(i => i.Goods.target.name == "dummy_3").Link);
        Assert.False(table.containsDesiredProducts);
    }

    [Fact]
    public async Task Solve_SheetWithADesiredProduct_ContainsDesiredProducts() {
        (ProductionTable table, ProjectPage page, _, _, _) = CreateAshSheet(LinkAlgorithm.AllowOverProduction, 1f, 10f, 1f);

        _ = await table.Solve(page);

        Assert.True(table.containsDesiredProducts);
    }

    // Nothing makes the fuel, so its link only has consumption and does not constrain the solution.
    [Fact]
    public async Task Solve_LinkedFuel_IsTheFuelLinkOfTheRecipe() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow row = AddRecipe(table, "recipe", 1f, "assembling-machine-f1");
        row.fuel = GetGoods("fuel");
        ProductionLink fuelLink = CreateLink(table, "fuel");

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Same(fuelLink, row.FuelInformation.Link);
        Assert.Equal(ProductionLink.Flags.HasConsumption | ProductionLink.Flags.LinkNotMatched, fuelLink.flags);
        Assert.True(fuelLink.capturedRecipes.Select(r => r.RecipeRow).ToHashSet().SetEquals([row]));
        // A link that is not matched keeps its goods in the flows, with the link. One assembling-machine-f1 burns 0.075 MW of 15 MJ fuel.
        ProductionTableFlow fuelFlow = Assert.Single(table.flow, f => f.goods == fuelLink.goods);
        Assert.Same(fuelLink, fuelFlow.link);
        Assert.Equal(-0.075f / 15, fuelFlow.amount, 6);
    }

    // The nested "recipe" runs 1.5 times per second. Nothing in the nested table uses its ash, so the nested link is not matched, and the ash flows
    // out of the nested table. The parent's ash link is marked, because it does not capture that ash.
    [Fact]
    public async Task Solve_NestedLinkThatIsNotMatched_MarksTheParentLinkAndFlowsOut() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        (_, ProductionTable nested) = AddNestedTable(table);
        _ = AddRecipe(nested, "recipe", 10f);
        _ = AddRecipe(table, "recipe2", 3f);
        ProductionLink nestedAsh = CreateLink(nested, "ash");
        ProductionLink parentAsh = CreateLink(table, "ash");

        _ = await table.Solve(page);

        Assert.Equal(ProductionLink.Flags.HasProduction | ProductionLink.Flags.LinkNotMatched, nestedAsh.flags);
        Assert.True(parentAsh.flags.HasFlag(ProductionLink.Flags.ChildNotMatched));
        Assert.True(parentAsh.flags.HasFlag(ProductionLink.Flags.LinkNotMatched));
        AssertFlow(nested, "ash", 1.5f * 3);
        // The unlinked dummy_3 of the nested table flows to the parent.
        AssertFlow(nested, "dummy_3", 1.5f * 5);
        AssertFlow(table, "dummy_3", 1.5f * 5);
    }

    // 10 buildings of "recipe" make as much ash as 3 buildings of "recipe2" use, in both tables. The nested link allows overproduction, so it counts
    // as not matched, but no ash flows past it.
    [Fact]
    public async Task Solve_NestedLinkThatIsNotMatchedButBalanced_DoesNotMarkTheParentLink() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        (_, ProductionTable nested) = AddNestedTable(table);
        ProductionLink nestedAsh = CreateLink(nested, "ash", algorithm: LinkAlgorithm.AllowOverProduction);
        ProductionLink parentAsh = CreateLink(table, "ash");

        foreach (ProductionTable currentTable in new[] { table, nested }) {
            _ = AddRecipe(currentTable, "recipe", 10f);
            _ = AddRecipe(currentTable, "recipe2", 3f);
        }

        Assert.Null(await table.Solve(page));

        Assert.True(nestedAsh.flags.HasFlag(ProductionLink.Flags.LinkNotMatched));
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, parentAsh.flags);
    }

    // "recipe" makes 5 dummy_3 and 3 ash. To make the requested 10 dummy_3 per second it must run at 2 runs per second, which makes 6 ash per second.
    // The ash link must match, but "recipe2" can use only a little of it, so the solver reports the ash that must be overproduced.
    [Fact]
    public async Task Solve_RecipeWithTwoLinkedProductsThatCannotBeUsed_ReportsTheOverproduction() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 1f);
        SetCost("ash", 1f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow producer = AddRecipe(table, "recipe");
        RecipeRow consumer = AddRecipe(table, "recipe2", 0.01f);
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 10f, LinkAlgorithm.Match);
        ProductionLink ash = CreateLink(table, "ash", 0f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(2d, producer.recipesPerSecond, 6);
        Assert.Equal(6f - (10f * (float)consumer.recipesPerSecond), ash.notMatchedFlow, 3);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched, ash.flags);
        Assert.Equal(0f, dummy3.notMatchedFlow);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, dummy3.flags);
        // Both recipes use the ash link.
        Assert.True(producer.warningFlags.HasFlag(WarningFlags.OverproductionRequired));
        Assert.True(consumer.warningFlags.HasFlag(WarningFlags.OverproductionRequired));
        Assert.False(producer.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    // Three rows of "recipe" make 22.5 dummy_3 and 13.5 ash per second, but only 1 dummy_3 and 1.5 ash are used. Each row makes both linked
    // products, and the diagnostics must still find the whole overproduction of each link.
    [Fact]
    public async Task Solve_SeveralRecipesWithTheSameLinkedProducts_ReportsTheOverproductionOfEachLink() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 1f);
        SetCost("ash", 1f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        _ = AddRecipe(table, "recipe", 10f);
        _ = AddRecipe(table, "recipe", 10f);
        _ = AddRecipe(table, "recipe", 10f);
        _ = AddRecipe(table, "recipe2", 1f);
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 1f, LinkAlgorithm.Match);
        ProductionLink ash = CreateLink(table, "ash", 0f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(21.5f, dummy3.notMatchedFlow, 4);
        Assert.Equal(12f, ash.notMatchedFlow, 4);
        Assert.True(dummy3.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.True(ash.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
    }

    // The fixed building counts balance the ash, except for the rounding of floats: 1 building of "recipe" makes 0.45 ash per second, and 0.3
    // buildings of "recipe2" use as much. Only the dummy_3 has an imbalance: 0.75 per second is made, but 0.1 is requested.
    [Fact]
    public async Task Solve_LinkThatIsBalancedExceptForRounding_IsNotMarked() {
        (ProductionTable table, ProjectPage page, _, _, ProductionLink ash) = CreateAshSheet(LinkAlgorithm.Match, 0f, 1f, 0.3f);
        SetCost("ash", 1f);
        SetCost("dummy_3", 1f);
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 0.1f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(0.65f, dummy3.notMatchedFlow, 5);
        Assert.Equal(0f, ash.notMatchedFlow);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, ash.flags);
    }

    // With such large building counts, the rounding of floats is larger than the tolerance of the solver, so it finds no solution without slack.
    // The slack that it needs is only this rounding, so the sheet has no imbalance to report.
    [Fact]
    public async Task Solve_ModelThatIsBalancedExceptForRounding_ReportsNoError() {
        (ProductionTable table, ProjectPage page, RecipeRow producer, _, ProductionLink ash) =
            CreateAshSheet(LinkAlgorithm.Match, 0f, 12345678f, 3703703.4f);
        SetCost("ash", 1f);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(12345678f, producer.buildingCount);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, ash.flags);
    }

    // The slack is the amount divided by the cost of the goods, so an imbalance of expensive goods is a tiny slack. 3 of the 4.5 ash per second
    // is not used, which must be marked, no matter how small the slack is.
    [Fact]
    public async Task Solve_ImbalanceOfVeryExpensiveGoods_IsMarked() {
        (ProductionTable table, ProjectPage page, _, _, ProductionLink ash) = CreateAshSheet(LinkAlgorithm.Match, 0f, 10f, 1f);
        SetCost("ash", 1e10f);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(3e-10f, ash.notMatchedFlow, 1e-14f);
        Assert.True(ash.flags.HasFlag(ProductionLink.Flags.LinkRecursiveNotMatched));
    }

    // 10 buildings of "recipe" make 7.5 dummy_3 per second, but exactly 1 is requested, so the solver reports 6.5 that must be overproduced.
    // "recipe2" does not change that slack, so only the recipe costs decide its rate: its negative cost makes the cheapest solution run it as
    // fast as the 4.5 ash per second allows.
    [Fact]
    public async Task Solve_ModelWithoutExactSolution_FindsTheCheapestSolutionWithTheLeastSlack() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 1f);
        SetCost("ash", 1f);
        SetRecipeCost("recipe2", -1f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        _ = AddRecipe(table, "recipe", 10f);
        RecipeRow consumer = AddRecipe(table, "recipe2");
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 1f, LinkAlgorithm.Match);
        _ = CreateLink(table, "ash", 0f, LinkAlgorithm.AllowOverProduction);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(6.5f, dummy3.notMatchedFlow, 4);
        Assert.Equal(0.45, consumer.recipesPerSecond, 6);
    }

    // The same sheet, but the ash link allows overconsumption, so nothing limits "recipe2", whose cost stays negative with the cost of its
    // imported ash. The cheapest solution does not exist, so Solve reports the solution that only minimized the slack.
    [Fact]
    public async Task Solve_ModelWithoutCheapestSolutionWithTheLeastSlack_ReportsThatTheCostsWereIgnored() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 1f);
        SetCost("ash", 1f);
        SetRecipeCost("recipe2", -20f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        _ = AddRecipe(table, "recipe", 10f);
        _ = AddRecipe(table, "recipe2");
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 1f, LinkAlgorithm.Match);
        _ = CreateLink(table, "ash", 0f, LinkAlgorithm.AllowOverConsumption);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableCostsIgnored.L(), error);
        Assert.Equal(6.5f, dummy3.notMatchedFlow, 4);
    }

    // The nested table makes 3 ash per second that it cannot use, which is a slack of 3e12 with an ash cost of 1e-12. In the main table,
    // "recipe" may make only as much ash as one building of "recipe2" uses, so it runs 0.5 times per second, and 7.5 of the 10 requested
    // dummy_3 are missing. Its cost makes running it slower cheaper, but the slack of the dummy_3 link may not grow, although it is tiny
    // compared to the ash slack.
    [Fact]
    public async Task Solve_SlacksOfVeryDifferentSizes_KeepsTheImbalanceOfEachLink() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 1f);
        SetCost("ash", 1e-12f);
        SetRecipeCost("recipe", 1f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow producer = AddRecipe(table, "recipe");
        _ = AddRecipe(table, "recipe2", 1f);
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 10f, LinkAlgorithm.Match);
        _ = CreateLink(table, "ash", 0f, LinkAlgorithm.AllowOverConsumption);
        (_, ProductionTable nested) = AddNestedTable(table);
        _ = AddRecipe(nested, "recipe", 10f);
        _ = AddRecipe(nested, "recipe2", 1f);
        _ = CreateLink(nested, "ash", 0f, LinkAlgorithm.Match);
        _ = CreateLink(nested, "dummy_3", 0f, LinkAlgorithm.AllowOverProduction);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(0.5, producer.recipesPerSecond, 5);
        Assert.Equal(-7.5f, dummy3.notMatchedFlow, 4);
    }

    // The main table makes dummy_3 that it cannot use, so the solver looks for the least slack. The nested table can make the requested 10 dummy_3
    // per second. They are so expensive that missing all of them is only a slack of 1e-11, but they must still be made.
    [Fact]
    public async Task Solve_ImbalanceInAnotherTable_StillMakesVeryExpensiveGoods() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 1e12f);
        SetCost("ash", 1f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        _ = AddRecipe(table, "recipe", 10f);
        _ = AddRecipe(table, "recipe2");
        ProductionLink surplus = CreateLink(table, "dummy_3", 0f, LinkAlgorithm.Match);
        (_, ProductionTable nested) = AddNestedTable(table);
        RecipeRow producer = AddRecipe(nested, "recipe");
        _ = AddRecipe(nested, "recipe2", 0.01f);
        ProductionLink requested = CreateLink(nested, "dummy_3", 10f, LinkAlgorithm.AllowOverProduction);
        _ = CreateLink(nested, "ash", 0f, LinkAlgorithm.AllowOverProduction);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.Equal(2d, producer.recipesPerSecond, 6);
        Assert.Equal(0f, requested.notMatchedFlow);
        Assert.True(surplus.notMatchedFlow > 0f);
    }

    [Fact]
    public async Task Solve_RowThatNeedsMoreThanTheBuiltBuildings_ReportsRequiresMoreBuildings() {
        (ProductionTable table, ProjectPage page, RecipeRow producer, RecipeRow consumer, _) = CreateAshSheet(LinkAlgorithm.Match, 0f, 10f, 3f);
        producer.builtBuildings = 5;
        consumer.builtBuildings = 3;

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableRequiresMoreBuildings.L(), error);
        Assert.True(producer.warningFlags.HasFlag(WarningFlags.ExceedsBuiltCount));
        Assert.False(consumer.warningFlags.HasFlag(WarningFlags.ExceedsBuiltCount));
    }

    // Solve starts on the model thread, switches to the background thread for the solver, and switches back to the model thread before it updates the
    // model, whether or not the infeasibility diagnostics ran. The state of the model at the second switch shows that nothing was updated by then.
    [Fact]
    public async Task Solve_WithSolution_SwitchesBackToTheModelThreadBeforeUpdatingTheModel() {
        (ProductionTable table, ProjectPage page, RecipeRow producer, _, ProductionLink link) = CreateAshSheet(LinkAlgorithm.AllowOverProduction, 1f, 10f, 1f);
        double rateWhenSwitching = double.NaN;
        int flowsWhenSwitching = -1;
        ProductionLink.Flags flagsWhenSwitching = 0;
        RecordingModelThreadSwitcher switcher = new(() => {
            rateWhenSwitching = producer.recipesPerSecond;
            flowsWhenSwitching = table.flow.Length;
            flagsWhenSwitching = link.flags;
        });
        page.owner.modelThreadSwitcher = switcher;

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal([CountingModelThreadSwitcher.SwitchEvent.Background, CountingModelThreadSwitcher.SwitchEvent.Foreground], switcher.events);
        // When Solve switched back, the model did not have the solution yet...
        Assert.Equal(0d, rateWhenSwitching);
        Assert.Equal(0, flowsWhenSwitching);
        Assert.False(flagsWhenSwitching.HasFlag(ProductionLink.Flags.LinkNotMatched));
        // ... and Solve applied it afterwards.
        Assert.True(producer.recipesPerSecond > 0);
        Assert.NotEmpty(table.flow);
        Assert.True(link.flags.HasFlag(ProductionLink.Flags.LinkNotMatched));
    }

    [Fact]
    public async Task Solve_WithDiagnostics_SwitchesBackToTheModelThreadBeforeUpdatingTheModel() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        SetCost("dummy_3", 1f);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow consumer = AddRecipe(table, "recipe2");
        ProductionLink link = CreateLink(table, "dummy_3", 1f, LinkAlgorithm.Match);
        float notMatchedFlowWhenSwitching = float.NaN;
        WarningFlags warningsWhenSwitching = 0;
        RecordingModelThreadSwitcher switcher = new(() => {
            notMatchedFlowWhenSwitching = link.notMatchedFlow;
            warningsWhenSwitching = consumer.warningFlags;
        });
        page.owner.modelThreadSwitcher = switcher;

        _ = await table.Solve(page);

        Assert.Equal([CountingModelThreadSwitcher.SwitchEvent.Background, CountingModelThreadSwitcher.SwitchEvent.Foreground], switcher.events);
        // When Solve switched back, the diagnostics were not applied yet...
        Assert.Equal(0f, notMatchedFlowWhenSwitching);
        Assert.False(warningsWhenSwitching.HasFlag(WarningFlags.DeadlockCandidate));
        // ... and Solve applied them afterwards.
        Assert.Equal(-1f, link.notMatchedFlow, 5);
        Assert.True(consumer.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    [Fact]
    public async Task Solve_TableWithoutRecipes_SolvesWithoutError() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Empty(table.flow);
    }

    // A quality science pack is not linked, so the solver converts it with a ScienceDecomposition recipe and an implicit link: one uncommon pack is
    // worth two normal packs, and the (linked) research uses normal packs.
    [Fact]
    public async Task Solve_QualitySciencePack_IsConvertedToNormalPacksByTheDecomposition() {
        Project project = LuaDependentTestHelper.GetProjectForLua(ScienceLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        table.AddRecipe(Database.recipes.all.Single(r => r.name == "make-pack").With(Database.qualities.all.Single(q => q.name == "uncommon")),
            DataUtils.DeterministicComparer);
        RecipeRow packMaker = table.recipes[^1];
        table.AddRecipe(Database.technologies.all.Single().With(Quality.Normal), DataUtils.DeterministicComparer);
        RecipeRow research = table.recipes[^1];
        research.fixedBuildings = 3f;
        ProductionLink link = CreateLink(table, "pack", 0f, LinkAlgorithm.Match);

        string error = await table.Solve(page);

        Assert.Null(error);
        Assert.Equal(3f / research.parameters.recipeTime, research.recipesPerSecond, 6);
        Assert.Equal(research.recipesPerSecond / 2, packMaker.recipesPerSecond, 6);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, link.flags);
        // The implicit link joins the pack maker and the decomposition. The (genuine) link joins the decomposition and the research.
        Assert.Equal(2, Assert.Single(table.implicitLinks).capturedRecipes.Count);
        Assert.Equal(2, link.capturedRecipes.Count);
        Assert.Contains(link.capturedRecipes, r => r.RecipeRow == research);
    }

    [Fact]
    public async Task Solve_ImplicitLink_IsTheLinkOfTheProductAndOfTheIngredient() {
        (ProductionTable table, ProjectPage page, RecipeRow producer, RecipeRow consumer) = CreateImplicitLinkSheet();

        string error = await table.Solve(page);

        Assert.Null(error);
        IProductionLink implicitLink = Assert.Single(table.implicitLinks);
        Assert.Same(implicitLink, Assert.Single(producer.Products).Link);
        Assert.Same(implicitLink, Assert.Single(consumer.Ingredients).Link);
    }

    // The consumer needs more uncommon packs than the producer makes. The user does not see the implicit link, so the rows must warn.
    [Fact]
    public async Task Solve_ImplicitLinkThatIsNotMatched_MarksTheRecipesThatUseIt() {
        (ProductionTable table, ProjectPage page, RecipeRow producer, RecipeRow consumer) = CreateImplicitLinkSheet();
        producer.fixedBuildings = 1f;
        consumer.fixedBuildings = 2f;
        SetCost("pack", 1f);

        string error = await table.Solve(page);

        Assert.Equal(LSs.ProductionTableLeastImbalance.L(), error);
        Assert.True(Assert.Single(table.implicitLinks).notMatchedFlow < 0f);
        Assert.True(producer.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
        Assert.True(consumer.warningFlags.HasFlag(WarningFlags.DeadlockCandidate));
    }

    /// <summary>
    /// Records the thread switches, and runs <paramref name="onForeground"/> when the solve switches back to the foreground thread.
    /// </summary>
    private sealed class RecordingModelThreadSwitcher(Action onForeground) : IModelThreadSwitcher {
        public List<CountingModelThreadSwitcher.SwitchEvent> events { get; } = [];

        public ModelThreadSwitch SwitchToBackground() {
            events.Add(CountingModelThreadSwitcher.SwitchEvent.Background);

            return default;
        }

        public ModelThreadSwitch SwitchToForeground() {
            events.Add(CountingModelThreadSwitcher.SwitchEvent.Foreground);
            onForeground();

            return default;
        }
    }

    /// <summary>
    /// Creates a sheet where "recipe" and "recipe2" are fixed to the specified number of buildings, and ash is the only linked goods. Ash is the
    /// product of "recipe" and the ingredient of "recipe2".
    /// </summary>
    private static (ProductionTable table, ProjectPage page, RecipeRow producer, RecipeRow consumer, ProductionLink link) CreateAshSheet(
        LinkAlgorithm algorithm, float amount, float producerBuildings, float consumerBuildings) {

        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        RecipeRow producer = AddRecipe(table, "recipe", producerBuildings);
        RecipeRow consumer = AddRecipe(table, "recipe2", consumerBuildings);
        ProductionLink link = CreateLink(table, "ash", amount, algorithm);

        return (table, page, producer, consumer, link);
    }

    /// <summary>
    /// Creates a sheet where "make-pack" makes the uncommon packs that "use-pack" uses. The research needs normal packs, so the uncommon packs get
    /// an implicit link.
    /// </summary>
    private static (ProductionTable table, ProjectPage page, RecipeRow producer, RecipeRow consumer) CreateImplicitLinkSheet() {
        Project project = LuaDependentTestHelper.GetProjectForLua(ScienceLua);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        Quality uncommon = Database.qualities.all.Single(q => q.name == "uncommon");
        table.AddRecipe(Database.recipes.all.Single(r => r.name == "make-pack").With(uncommon), DataUtils.DeterministicComparer);
        table.AddRecipe(Database.recipes.all.Single(r => r.name == "use-pack").With(uncommon), DataUtils.DeterministicComparer);
        table.AddRecipe(Database.technologies.all.Single().With(Quality.Normal), DataUtils.DeterministicComparer);
        _ = CreateLink(table, "pack");

        return (table, page, table.recipes[0], table.recipes[1]);
    }
}
