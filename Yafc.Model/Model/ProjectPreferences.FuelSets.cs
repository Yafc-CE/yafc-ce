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
    /// Adds the <paramref name="fuels"/> as the last fuel set, so that the set that new recipes get stays the same. Sets with the same fuels
    /// are allowed; they are different fuel buses.
    /// </summary>
    public FuelSet AddFuelSet(IEnumerable<Goods> fuels) {
        // Not visual only, like the other changes of the sets: a visual-only change can be merged into the previous undo batch, and then undoing
        // the rows that got the set would not undo the set.
        _ = this.RecordUndo();
        FuelSet set = new(this) { number = fuelSets.Select(s => s.number).DefaultIfEmpty().Max() + 1 };
        set.fuels.AddRange(fuels.Distinct());
        fuelSets.Add(set);

        return set;
    }

    /// <summary>
    /// Removes the fuel <paramref name="set"/>. The rows that burn it keep their fuels, without a set.
    /// </summary>
    public void RemoveFuelSet(FuelSet set) {
        _ = this.RecordUndo();
        _ = fuelSets.Remove(set);

        // The change of the rows also updates their warnings.
        foreach (RecipeRow row in GetRows(set)) {
            row.RecordUndo().fuelSetId = Guid.Empty;
        }
    }

    /// <summary>
    /// Changes the fuels of the <paramref name="set"/> to the <paramref name="fuels"/>, and gives them to all rows of the project that burn
    /// the set (see <see cref="RecipeRow.SetFuelSet"/>).
    /// </summary>
    public void SetFuelSetFuels(FuelSet set, IEnumerable<Goods> fuels) {
        _ = set.RecordUndo();
        set.fuels.Clear();
        set.fuels.AddRange(fuels.Distinct());

        foreach (RecipeRow row in GetRows(set)) {
            row.RecordUndo().SetFuelSet(set);
        }
    }

    private IEnumerable<RecipeRow> GetRows(FuelSet set) => owner.GetAllRecipes().Where(r => r.fuelSetId == set.id);
}
