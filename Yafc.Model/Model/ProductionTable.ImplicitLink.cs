using System.Collections.Generic;

namespace Yafc.Model;

public partial class ProductionTable {
    /// <summary>
    /// Returns <see langword="true"/> if two links from two builds of the sheet are the same link. Each build creates the implicit links and the
    /// links of the fuel energy again, so they are compared by their goods and owners, or by their rows.
    /// </summary>
    internal static bool SameLink(IProductionLink? a, IProductionLink? b)
        => a == b || (a is ImplicitLink x && b is ImplicitLink y && x.goods == y.goods && x.owner == y.owner && x.DisplayLink == y.DisplayLink)
        || (a is FuelEnergyLink f && b is FuelEnergyLink g && f.row == g.row && f.goods == g.goods);

    /// <summary>
    /// Returns the link of <paramref name="links"/>, from the current build of the sheet, that is the same link as <paramref name="link"/> from an
    /// earlier build (see <see cref="SameLink"/>), or <see langword="null"/> if the sheet no longer has it.
    /// </summary>
    private static IProductionLink? FindSameLink(List<IProductionLink> links, IProductionLink link) => links.Find(l => SameLink(l, link));

    /// <summary>
    /// An implicitly-created link, used to ensure synthetic recipes are properly connected to the rest of the production table.
    /// </summary>
    /// <param name="goods">The linked <see cref="IObjectWithQuality{T}"/>.</param>
    /// <param name="owner">The <see cref="ProductionTable"/> that owns this link.</param>
    /// <param name="displayLink">The ordinary link that caused the creation of this implicit link, and the link that will be displayed if the
    /// user requests the summary for this link.</param>
    private class ImplicitLink(IObjectWithQuality<Goods> goods, ProductionTable owner, ProductionLink displayLink) : IProductionLink {
        /// <summary>
        /// Always <see cref="LinkAlgorithm.Match"/>; implicit links never allow over/under production.
        /// </summary>
        public LinkAlgorithm algorithm => LinkAlgorithm.Match;

        public IObjectWithQuality<Goods> goods { get; } = goods;

        /// <summary>
        /// Always 0; implicit links never request additional production or consumption.
        /// </summary>
        public float amount => 0;

        public HashSet<ISolverRow> capturedRecipes { get; } = [];
        public int solverIndex { get; set; }
        public float linkFlow { set { } }
        public float notMatchedFlow { get; set; }

        public ProductionTable owner { get; } = owner;
        public ProductionLink.Flags flags { get; set; }

        /// <summary>
        /// Always empty; implicit links never have warnings.
        /// </summary>
        public IEnumerable<string> LinkWarnings { get; } = [];

        public ProductionLink DisplayLink { get; } = displayLink;
    }
}
