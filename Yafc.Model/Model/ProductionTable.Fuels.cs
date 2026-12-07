using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

public partial class ProductionTable {
    /// <summary>
    /// Gives each row of this table and its nested tables the <paramref name="fuels"/> that its building accepts, in their order, and records
    /// their undo. Rows that accept none of the fuels do not change.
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
