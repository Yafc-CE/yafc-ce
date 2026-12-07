using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

public partial class ProductionTable {
    /// <summary>
    /// Makes each row of this table and its nested tables whose building accepts any fuel of the <paramref name="set"/> burn the set (see
    /// <see cref="RecipeRow.SetFuelSet"/>), and records their undo.
    /// </summary>
    public void SetFuelSetOfAllRows(FuelSet set) {
        foreach (RecipeRow row in GetAllRecipes().Where(r => set.fuels.Any(r.AcceptsFuel))) {
            row.RecordUndo().SetFuelSet(set);
        }
    }

    /// <summary>
    /// Gives each row of this table and its nested tables the <paramref name="fuels"/> that its building accepts, in their order, without a fuel
    /// set, and records their undo. Rows that accept none of the fuels do not change.
    /// </summary>
    public void SetFuelsOfAllRows(IReadOnlyCollection<IObjectWithQuality<Goods>> fuels) {
        foreach (RecipeRow row in GetAllRecipes()) {
            List<IObjectWithQuality<Goods>> acceptedFuels = [.. fuels.Where(f => row.AcceptsFuel(f.target))];

            if (acceptedFuels.Count > 0) {
                row.RecordUndo().SetFuels(acceptedFuels);
            }
        }
    }
}
