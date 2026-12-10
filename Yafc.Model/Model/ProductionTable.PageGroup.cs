using System.Collections.Generic;

namespace Yafc.Model;

public partial class ProductionTable {
    /// <summary>
    /// Prepares the root tables of the pages of <paramref name="group"/> for solving, and creates one <see cref="SolverModel"/> for all of them,
    /// with a <see cref="GroupLink"/> for all linkable goods that a page makes or uses without linking them itself.
    /// </summary>
    /// <param name="tables">The root tables of all pages of <paramref name="group"/>.</param>
    internal static SolverModel BuildGroupSolverModel(PageGroup group, List<ProductionTable> tables) {
        List<ISolverRow> allRecipes = [];
        List<IProductionLink> allLinks = [];
        Dictionary<(ProductionTable, IObjectWithQuality<Goods>), IProductionLink> extraLinks = [];
        // The links of the last solve must not be found while the pages are set up.
        group.ClearLinks();

        foreach (ProductionTable table in tables) {
            // The range analysis mode is off in a group, so this forgets the analysis and the scenarios.
            table.rangeAnalysis?.Stop();
            table.UpdateScenarios();
            _ = table.Setup(allRecipes, allLinks, extraLinks);
        }

        foreach (ISolverRow recipe in allRecipes) {
            foreach (SolverProduct product in recipe.ProductsForSolver) {
                if (product.Amount > 0f) {
                    addGroupLink(product.Goods);
                }
            }

            foreach (SolverIngredient ingredient in recipe.IngredientsForSolver) {
                addGroupLink(ingredient.Goods);
            }

            if (recipe.fuel != null) {
                addGroupLink(recipe.fuel);
            }

            void addGroupLink(IObjectWithQuality<Goods> goods) {
                if (goods.target.isLinkable && !recipe.FindLink(goods, out _)) {
                    allLinks.Add(group.AddLink(goods));
                }
            }
        }

        return CreateSolverModel(allRecipes, allLinks, ignoreFixedBuildings: false);
    }
}
