using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

// Several fuels and fuel sets of a recipe row.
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
    /// The <see cref="FuelSet.id"/> of the fuel set (fuel bus) that this row burns, or <see cref="Guid.Empty"/>. The row burns the fuels of the
    /// set that its building accepts. <see cref="SetFuels"/> clears it.
    /// </summary>
    public Guid fuelSetId { get; set; }

    /// <summary>
    /// The fuel set that this row burns, or <see langword="null"/> if it burns none, or the set is not in this project.
    /// </summary>
    [SkipSerialization]
    public FuelSet? fuelSet => (GetRoot() as Project)?.preferences.FindFuelSet(fuelSetId);

    /// <summary>
    /// <see langword="true"/> if the <see cref="entity"/> accepts none of the fuels of the <see cref="fuelSet"/>, so this row burns other fuels.
    /// <see langword="false"/> for an entity without a choice of fuels, such as an electric one; the set then waits for another entity.
    /// </summary>
    internal bool hasUnacceptedFuelSet
        => entity?.target.energy is { fuels.Length: > 1 } && fuelSet is FuelSet set && !set.fuels.Any(AcceptsFuel);

    protected internal override void AfterDeserialize() {
        base.AfterDeserialize();

        // The first fuel can be missing, for example because its mod was removed. The row then burns the others. Loading has already left
        // the missing ones out of additionalFuels.
        if (fuel is null && additionalFuels.Count > 0) {
            fuel = additionalFuels[0];
            additionalFuels.RemoveAt(0);
        }
    }

    /// <summary>
    /// Sets the fuels of this row: the first one becomes the <see cref="fuel"/>, the others the <see cref="additionalFuels"/>. Duplicates are
    /// ignored. The row stops burning its <see cref="fuelSet"/>. The caller records the undo.
    /// </summary>
    public void SetFuels(IEnumerable<IObjectWithQuality<Goods>> newFuels) {
        fuelSetId = Guid.Empty;
        ApplyFuels(newFuels);
    }

    /// <summary>
    /// Makes this row burn the fuel <paramref name="set"/>: the fuels of the set that the <see cref="entity"/> accepts. If it accepts none of
    /// them, the row keeps its fuels. The caller records the undo.
    /// </summary>
    public void SetFuelSet(FuelSet set) {
        fuelSetId = set.id;

        if (AcceptedFuels(set.fuels) is { Count: > 0 } fuels) {
            ApplyFuels(fuels);
        }
    }

    /// <summary>
    /// Gives this row the default fuels of its <see cref="entity"/>: the <see cref="DataUtils.DefaultFuelSet"/>, or else the
    /// <see cref="DataUtils.DefaultFuels"/>. The caller records the undo.
    /// </summary>
    public void SetDefaultFuels() {
        if (entity is null) {
            return;
        }

        if (DataUtils.DefaultFuelSet(entity.target) is FuelSet set) {
            SetFuelSet(set);
        }
        else {
            SetFuels(DataUtils.DefaultFuels(entity.target));
        }
    }

    private void ApplyFuels(IEnumerable<IObjectWithQuality<Goods>> newFuels) {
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

    private List<IObjectWithQuality<Goods>> AcceptedFuels(IEnumerable<Goods> candidates)
        => [.. candidates.Where(AcceptsFuel).Select(f => f.With(Quality.Normal))];

    /// <summary>
    /// Removes the fuels that the <see cref="entity"/> does not accept; a row that burns a <see cref="fuelSet"/> gets the fuels of the set that the
    /// entity accepts. If none remains, selects its default fuels (<see cref="SetDefaultFuels"/>); a row that burns a set keeps it. The caller
    /// records the undo.
    /// </summary>
    public void UpdateFuelsForEntity() {
        if (entity is null) {
            return;
        }

        List<IObjectWithQuality<Goods>> acceptedFuels = fuelSet is FuelSet set ? AcceptedFuels(set.fuels) : [];

        if (acceptedFuels.Count == 0) {
            acceptedFuels = [.. fuels.Where(f => AcceptsFuel(f.target))];
        }

        if (acceptedFuels.Count > 0) {
            if (!acceptedFuels.SequenceEqual(fuels)) {
                ApplyFuels(acceptedFuels);
            }
        }
        else if (fuelSet is null) {
            SetDefaultFuels();
        }
        else {
            // The row gets the fuels of its set again when its building accepts them.
            ApplyFuels(DataUtils.DefaultFuels(entity.target));
        }
    }

    /// <summary>
    /// Adds the <paramref name="newFuel"/> to the fuels of this row, or removes it if the row already has it, of any quality, and it is not its
    /// only fuel. A row that burns a <see cref="fuelSet"/> stops burning it and gets only the <paramref name="newFuel"/>. The caller records the
    /// undo.
    /// </summary>
    public void ToggleFuel(IObjectWithQuality<Goods> newFuel) {
        // The fuel menu does not mark the fuels of a set as selected.
        List<IObjectWithQuality<Goods>> list = fuelSet is null ? [.. fuels] : [];

        if (list.RemoveAll(f => f.target == newFuel.target) == 0) {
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
