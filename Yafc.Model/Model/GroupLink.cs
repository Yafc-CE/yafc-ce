using System.Collections.Generic;

namespace Yafc.Model;

/// <summary>
/// Links the flows of goods that the pages of a <see cref="PageGroup"/> do not link themselves. The group creates these links for each solve;
/// they are not saved.
/// </summary>
public sealed class GroupLink : IProductionLink {
    internal GroupLink(IObjectWithQuality<Goods> goods) => this.goods = goods;

    public IObjectWithQuality<Goods> goods { get; }
    public LinkAlgorithm algorithm => LinkAlgorithm.Match;
    public float amount => 0;
    public ProductionLink.Flags flags { get; internal set; }
    public float notMatchedFlow { get; internal set; }
    public HashSet<ISolverRow> capturedRecipes { get; } = [];
    public IEnumerable<string> LinkWarnings => [];

    ProductionLink.Flags IProductionLink.flags { get => flags; set => flags = value; }
    float IProductionLink.notMatchedFlow { get => notMatchedFlow; set => notMatchedFlow = value; }
    float IProductionLink.linkFlow { set { } }
    int IProductionLink.solverIndex { get; set; }
    ProductionTable? IProductionLink.owner => null;
    ProductionLink? IProductionLink.DisplayLink => null;
}
