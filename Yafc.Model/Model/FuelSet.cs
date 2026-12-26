using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

public partial class ProjectPreferences {
    /// <summary>
    /// Returns the fuel set with the <paramref name="id"/>, or <see langword="null"/> if there is none.
    /// </summary>
    public FuelSet? FindFuelSet(Guid id) => id == Guid.Empty ? null : fuelSets.Find(s => s.id == id);

    /// <summary>
    /// Adds the <paramref name="fuels"/> as the newest fuel set. Sets with the same fuels are allowed; they are different fuel buses.
    /// </summary>
    public FuelSet AddFuelSet(IEnumerable<Goods> fuels) {
        // Not visual only, like the other changes of the sets: a visual-only change can be merged into the previous undo batch, and then undoing
        // the rows that got the set would not undo the set.
        _ = this.RecordUndo();
        FuelSet set = new(this) { number = fuelSets.Select(s => s.number).DefaultIfEmpty().Max() + 1 };
        set.fuels.AddRange(fuels.Distinct());
        fuelSets.Insert(0, set);
        UpdateFavoriteSingleFuels(null, set);

        return set;
    }

    /// <summary>
    /// Removes the fuel <paramref name="set"/>. The rows that burn it keep their fuels.
    /// </summary>
    public void RemoveFuelSet(FuelSet set) {
        _ = this.RecordUndo();
        _ = fuelSets.Remove(set);
        UpdateFavoriteSingleFuels(SingleFuel(set), null);
    }

    /// <summary>
    /// Changes the fuels of the <paramref name="set"/> to the <paramref name="fuels"/>, and gives them to all rows of the project that burn
    /// the set (see <see cref="RecipeRow.SetFuelSet"/>).
    /// </summary>
    public void SetFuelSetFuels(FuelSet set, IEnumerable<Goods> fuels) {
        Goods? oldSingleFuel = SingleFuel(set);

        _ = this.RecordUndo();
        _ = set.RecordUndo();
        set.fuels.Clear();
        set.fuels.AddRange(fuels.Distinct());
        UpdateFavoriteSingleFuels(oldSingleFuel, set);

        foreach (RecipeRow row in owner.GetAllRecipes().Where(r => r.fuelSetId == set.id)) {
            row.RecordUndo().SetFuelSet(set);
        }
    }

    private static Goods? SingleFuel(FuelSet set) => set.fuels is [Goods fuel] ? fuel : null;

    /// <summary>
    /// Keeps the fuel of each set with a single fuel in <see cref="favorites"/>, so that it stays first in the lists of fuels as a favorite fuel.
    /// The <paramref name="oldSingleFuel"/> stops being favorite unless a single-fuel set still has it.
    /// </summary>
    private void UpdateFavoriteSingleFuels(Goods? oldSingleFuel, FuelSet? newSet) {
        if (oldSingleFuel is not null && !fuelSets.Any(s => SingleFuel(s) == oldSingleFuel)) {
            _ = favorites.Remove(oldSingleFuel);
        }

        if (newSet?.fuels is [Goods newFuel]) {
            _ = favorites.Add(newFuel);
        }
    }
}

/// <summary>
/// A set of fuels that the user saved with the star in the fuel menu of a recipe or in the Fuel sets screen (see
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
