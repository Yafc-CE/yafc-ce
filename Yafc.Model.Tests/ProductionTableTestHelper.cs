using System.Linq;
using Xunit;

namespace Yafc.Model.Tests;

/// <summary>
/// Creates the sheets that tests solve, sets the costs that the solver uses, and checks the results.
/// </summary>
internal static class ProductionTableTestHelper {
    public static (ProductionTable table, ProjectPage page) CreatePage(Project project) {
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);

        return ((ProductionTable)page.content, page);
    }

    /// <summary>Creates a group of <paramref name="pages"/>, which are pages of one project.</summary>
    public static PageGroup CreatePageGroup(params ProjectPage[] pages) {
        Project project = pages[0].owner;
        PageGroup group = new(project);

        foreach (ProjectPage page in pages) {
            project.SetPageGroup(page, group);
        }

        project.undo.FlushPendingChanges();

        return group;
    }

    /// <summary>
    /// Adds a recipe to the table. Unless the test selects another crafter, every row uses the same electric crafter, so the rate of a fixed
    /// number of buildings does not depend on the crafter that would be selected automatically.
    /// </summary>
    /// <param name="fixedBuildings">The number of buildings to fix, or 0 to let the solver choose the rate.</param>
    public static RecipeRow AddRecipe(ProductionTable table, string recipeName, float fixedBuildings = 0f, string crafterName = "assembling-machine-e1") {
        table.AddRecipe(Database.recipes.all.Single(r => r.name == recipeName).With(Quality.Normal), DataUtils.DeterministicComparer);
        RecipeRow row = table.recipes[^1];
        row.entity = Database.allCrafters.Single(c => c.name == crafterName).With(Quality.Normal);
        row.fixedBuildings = fixedBuildings;

        return row;
    }

    public static (RecipeRow header, ProductionTable nested) AddNestedTable(ProductionTable table) {
        RecipeRow header = new(table);
        header.subgroup = new ProductionTable(header);
        table.recipes.Add(header);

        return (header, header.subgroup);
    }

    public static ProductionLink CreateLink(ProductionTable table, string goodsName, float amount = 0f, LinkAlgorithm algorithm = LinkAlgorithm.Match) {
        IObjectWithQuality<Goods> goods = GetGoods(goodsName);
        Assert.True(table.CreateLink(goods));
        ProductionLink link = table.links.Single(l => l.goods == goods);
        link.amount = amount;
        link.algorithm = algorithm;

        return link;
    }

    public static IObjectWithQuality<Goods> GetGoods(string name) => Database.goods.all.Single(g => g.name == name).With(Quality.Normal);

    /// <summary>Asserts how much of the goods the table makes (positive) or uses (negative) per second.</summary>
    public static void AssertFlow(ProductionTable table, string goodsName, float amount)
        => Assert.Equal(amount, Assert.Single(table.flow, f => f.goods.target.name == goodsName).amount, 4);

    /// <summary>
    /// Sets the cost of the goods. The solver weights its slack variables by it, so the goods of a loop need a cost for the diagnostics to find
    /// them.
    /// </summary>
    public static void SetCost(string goodsName, float cost) => CostAnalysis.Instance.cost[GetGoods(goodsName).target] = cost;

    /// <summary>
    /// Sets the cost of one run of the recipe. The solver minimizes the sum of these costs, weighted by the rates of the recipes. The cost analysis
    /// skips a recipe with an ingredient that has no source, so such a recipe costs nothing until a test sets its cost.
    /// </summary>
    public static void SetRecipeCost(string recipeName, float cost)
        => CostAnalysis.Instance.recipeCost[Database.recipes.all.OfType<Recipe>().Single(r => r.name == recipeName)] = cost;

    /// <summary>Returns the cost of one run per second of the recipe of <paramref name="row"/> in the <paramref name="model"/>.</summary>
    public static double ColumnCost(SolverModel model, RecipeRow row) => model.columnCosts[model.recipes.FindIndex(r => r.RecipeRow == row)];
}
