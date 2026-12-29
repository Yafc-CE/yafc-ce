using System;
using System.Collections.Generic;

namespace Yafc.Model;

/// <summary>
/// A set of fuels that the user saved with the favorite button in the fuel menu of a recipe or in the Fuel sets window (see
/// <see cref="ProjectPreferences.fuelSets"/>). It acts as a fuel bus: the rows that burn it (see <see cref="RecipeRow.fuelSetId"/>) get
/// its new fuels when its fuels change (see <see cref="ProjectPreferences.SetFuelSetFuels"/>).
/// </summary>
public class FuelSet(ProjectPreferences owner) : ModelObject<ProjectPreferences>(owner) {
    /// <summary>
    /// The identifier that the rows that burn this set store.
    /// </summary>
    public Guid id { get; set; } = Guid.NewGuid();
    /// <summary>
    /// The number that the user sees, to tell apart sets with the same fuels.
    /// </summary>
    public int number { get; set; }
    /// <summary>
    /// The fuels of the set, in the order that recipe rows get them.
    /// </summary>
    public List<Goods> fuels { get; } = [];
}
