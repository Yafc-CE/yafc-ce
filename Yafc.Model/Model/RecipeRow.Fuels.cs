using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

// Several fuels of a recipe row.
public sealed partial class RecipeRow {
    /// <summary>
    /// The fuels that this row can burn in addition to <see cref="fuel"/>. The solver chooses how much of each fuel the row burns.
    /// Use <see cref="SetFuels"/> to change them.
    /// </summary>
    public List<IObjectWithQuality<Goods>> additionalFuels { get; } = [];

    /// <summary>
    /// All fuels of this row: <see cref="fuel"/>, followed by the <see cref="additionalFuels"/>.
    /// </summary>
    [SkipSerialization]
    public IEnumerable<IObjectWithQuality<Goods>> fuels => fuel is null ? [] : [fuel, .. additionalFuels];

    /// <summary>
    /// <see langword="true"/> if this row can burn several fuels.
    /// </summary>
    public bool hasSeveralFuels => fuel is not null && additionalFuels.Count > 0;

    /// <summary>
    /// Sets the fuels of this row: the first one becomes the <see cref="fuel"/>, the others the <see cref="additionalFuels"/>. Duplicates are
    /// ignored. The caller records the undo.
    /// </summary>
    public void SetFuels(IEnumerable<IObjectWithQuality<Goods>> newFuels) {
        List<IObjectWithQuality<Goods>> list = [.. newFuels.Distinct()];

        // The order matters: while additionalFuels is not empty, setting the fuel keeps the fixed building count.
        if (list.Count > 1) {
            // The fuel consumption of a row with several fuels depends on the solution, so a fixed one becomes a fixed building count.
            fixedFuel = false;
            additionalFuels.Clear();
            additionalFuels.AddRange(list.Skip(1));
            fuel = list[0];
        }
        else {
            fuel = list.FirstOrDefault();
            additionalFuels.Clear();
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> if the <see cref="entity"/> of this row can burn the <paramref name="fuel"/>.
    /// </summary>
    public bool AcceptsFuel(Goods fuel) => entity?.target.energy.fuels.Contains(fuel) ?? false;

    /// <summary>
    /// Removes the fuels that the <see cref="entity"/> does not accept. If none remains, selects its default fuel. The caller records the undo.
    /// </summary>
    public void UpdateFuelsForEntity() {
        if (entity is null) {
            return;
        }

        EntityEnergy energy = entity.target.energy;
        List<IObjectWithQuality<Goods>> accepted = [.. fuels.Where(f => energy.fuels.Contains(f.target))];

        if (accepted.Count == 0 && energy.fuels.AutoSelect(DataUtils.FavoriteFuel) is Goods defaultFuel) {
            accepted.Add(defaultFuel.With(Quality.Normal));
        }

        if (!accepted.SequenceEqual(fuels)) {
            SetFuels(accepted);
        }
    }

    /// <summary>
    /// Adds the <paramref name="newFuel"/> to the fuels of this row, or removes it if the row already has it and it is not its only fuel. The
    /// caller records the undo.
    /// </summary>
    public void ToggleFuel(IObjectWithQuality<Goods> newFuel) {
        List<IObjectWithQuality<Goods>> list = [.. fuels];

        if (!list.Remove(newFuel)) {
            list.Add(newFuel);
        }

        if (list.Count > 0) {
            SetFuels(list);
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> if the amount of the <paramref name="goods"/> can be fixed as a product of this row. In a row with several
    /// fuels, only the products of the recipe can be fixed, because the spent fuels depend on the solution.
    /// </summary>
    public bool CanFixProduct(IObjectWithQuality<Goods> goods)
        => !hasSeveralFuels || goods == Database.itemOutput || (recipe?.target.products.Any(p => p.goods.With(recipe.quality) == goods) ?? false);

    /// <summary>
    /// The fuel that blueprints request for the buildings of this row, or <see langword="null"/>. A row with several fuels may get any of them,
    /// so it requests none.
    /// </summary>
    public IObjectWithQuality<Goods>? blueprintFuel => fuel is null || fuel.target.isPower || hasSeveralFuels ? null : fuel;

    /// <summary>
    /// For a row with several fuels, the solver rows that burn each of its fuels, from the last solve.
    /// </summary>
    internal List<FuelConversion> fuelConversions { get; } = [];
    /// <summary>
    /// For a row with several fuels, the link of the energy that its fuels give it, from the last solve.
    /// </summary>
    internal FuelEnergyLink? fuelEnergyLink { get; private set; }

    /// <summary>
    /// For a row that can burn several fuels, adds the link of its energy and a <see cref="FuelConversion"/> for each fuel that gives energy to its
    /// building. The row takes its energy, in units of its first fuel, from that link. The <paramref name="column"/> is the solver row of this row.
    /// </summary>
    internal void AddFuelConversions(ISolverRow column, List<ISolverRow> allRecipes, List<IProductionLink> allLinks) {
        ClearFuelConversions();

        if (!hasSeveralFuels || entity?.target.energy is not EntityEnergy energy) {
            return;
        }

        WarningFlags ignored = 0; // The parameters of the row report the warnings about its first fuel.
        float firstEnergy = RecipeParameters.EnergyPerUnitOfFuel(energy, fuel!.target, ref ignored); // null-forgiving: the row has fuels.

        if (firstEnergy <= 0) {
            return;
        }

        FuelEnergyLink link = new(this);

        foreach (IObjectWithQuality<Goods> burnedFuel in fuels) {
            float fuelEnergy = RecipeParameters.EnergyPerUnitOfFuel(energy, burnedFuel.target, ref ignored);

            if (fuelEnergy > 0) {
                FuelConversion conversion = new(this, column, burnedFuel, link, fuelEnergy / firstEnergy, fuelEnergy);
                fuelConversions.Add(conversion);
                allRecipes.Add(conversion);
            }
        }

        fuelEnergyLink = link;
        allLinks.Add(link);
    }

    internal void ClearFuelConversions() {
        fuelConversions.Clear();
        fuelEnergyLink = null;
    }

    /// <summary>
    /// Each of the <see cref="fuels"/> with its consumption and link. A row with one fuel (or none) has one entry, the <see cref="FuelInformation"/>.
    /// </summary>
    public IEnumerable<RecipeRowIngredient> FuelsInformation {
        get {
            if (!hasSeveralFuels) {
                return [FuelInformation];
            }

            return fuels.Select(f => {
                FuelConversion? conversion = fuelConversions.Find(c => c.burnedFuel == f);

                return new RecipeRowIngredient(f, (float)(conversion?.fuelPerSecond ?? 0), conversion?.fuelLink, (f.target as Fluid)?.variants?.ToArray());
            });
        }
    }

    /// <summary>
    /// The entries of <see cref="FuelsInformation"/> of the fuels that this row burns, or the first entry if it burns none.
    /// </summary>
    public IReadOnlyList<RecipeRowIngredient> BurnedFuelsInformation {
        get {
            List<RecipeRowIngredient> all = [.. FuelsInformation];
            List<RecipeRowIngredient> burnedFuels = [.. all.Where(f => f.Amount > 0)];

            return burnedFuels.Count > 0 ? burnedFuels : all[..1];
        }
    }

    /// <summary>
    /// Returns the spent fuels of one run of the recipe. For a row with several fuels, they come with their links from the
    /// <see cref="fuelConversions"/> of the last solve. For a row with one fuel, the link is <see langword="null"/>: the spent fuel is a product
    /// of the row.
    /// </summary>
    private List<(IObjectWithQuality<Item> goods, float amount, IProductionLink? link)> SpentFuelsPerRecipe() {
        if (!(entity?.target.hasBurntInventory ?? true)) {
            // Only generate spent fuels if there's an inventory slot to put them in. If the entity is not set, assume there's a slot.
            return [];
        }

        if (!hasSeveralFuels) {
            return fuel.FuelResult() is IObjectWithQuality<Item> spentFuel ? [(spentFuel, parameters.fuelUsagePerSecondPerRecipe, null)] : [];
        }

        List<(IObjectWithQuality<Item> goods, float amount, IProductionLink? link)> result = [];

        foreach (FuelConversion conversion in fuelConversions) {
            if (conversion.spentFuel is not IObjectWithQuality<Item> spentFuel) {
                continue;
            }

            float amount = recipesPerSecond > 0 ? (float)(conversion.fuelPerSecond / recipesPerSecond) : 0;
            int index = result.FindIndex(s => s.goods == spentFuel);

            if (index >= 0) {
                result[index] = (spentFuel, result[index].amount + amount, result[index].link);
            }
            else {
                result.Add((spentFuel, amount, conversion.spentFuelLink));
            }
        }

        return result;
    }
}
