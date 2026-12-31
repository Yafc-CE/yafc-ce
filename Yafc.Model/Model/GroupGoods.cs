using System;
using Yafc.I18n;

namespace Yafc.Model;

/// <summary>
/// The settings of a <see cref="PageGroup"/> for one goods: the algorithm and the goal of its <see cref="GroupLink"/>. Goods without settings
/// use <see cref="LinkAlgorithm.Match"/> and no goal.
/// </summary>
public class GroupGoods(PageGroup group, IObjectWithQuality<Goods> goods) : ModelObject<PageGroup>(group) {
    public IObjectWithQuality<Goods> goods { get; } = goods ?? throw new ArgumentNullException(nameof(goods), LSs.LoadErrorObjectDoesNotExist);
    public LinkAlgorithm algorithm { get; set; }
    /// <summary>
    /// The goal of the group: a positive amount is requested from outside the group, like a desired product, and a negative amount is
    /// imported, like a desired ingredient.
    /// </summary>
    public float amount { get; set; }
}
