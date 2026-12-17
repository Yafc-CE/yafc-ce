using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Yafc.Core;
using Yafc.I18n;

namespace Yafc.Model;

public struct ModuleEffects {
    public float speed;
    public float productivity;
    public float consumption;
    public float quality;

    public readonly float speedMod => MathF.Max(1f + speed, 0.2f);
    public readonly float energyUsageMod => MathF.Max(1f + consumption, 0.2f);
    public readonly float qualityMod => MathF.Max(quality, 0);
    public void AddModules(IObjectWithQuality<Module> module, float count, AllowedEffects allowedEffects = AllowedEffects.All) {
        ModuleSpecification spec = module.target.moduleSpecification;
        Quality quality = module.quality;
        if (allowedEffects.HasFlags(AllowedEffects.Speed)) {
            speed += spec.Speed(quality) * count;
        }

        if (allowedEffects.HasFlags(AllowedEffects.Productivity) && spec.baseProductivity > 0f) {
            productivity += spec.Productivity(quality) * count;
        }

        if (allowedEffects.HasFlags(AllowedEffects.Consumption)) {
            consumption += spec.Consumption(quality) * count;
        }

        if (allowedEffects.HasFlags(AllowedEffects.Quality)) {
            this.quality += spec.Quality(quality) * count;
        }
    }

    public readonly int GetModuleSoftLimit(IObjectWithQuality<Module> module, int hardLimit) {
        ModuleSpecification spec = module.target.moduleSpecification;
        Quality quality = module.quality;

        if (spec.baseProductivity > 0f || spec.baseSpeed > 0f || spec.basePollution < 0f) {
            return hardLimit;
        }

        if (spec.baseConsumption < 0f) {
            return MathUtils.Clamp(MathUtils.Ceil(-(consumption + 0.8f) / spec.Consumption(quality)), 0, hardLimit);
        }

        return 0;
    }
}

/// <summary>
/// One module that is (or will be) applied to a <see cref="RecipeRow"/>, and the number of times it should appear.
/// </summary>
/// <remarks>Immutable. To modify, modify the owning <see cref="ModuleTemplate"/>.</remarks>
public class RecipeRowCustomModule(ModuleTemplate owner, IObjectWithQuality<Module> module, int fixedCount = 0) : ModelObject<ModuleTemplate>(owner) {
    public IObjectWithQuality<Module> module { get; } = module ?? throw new ArgumentNullException(nameof(module));
    public int fixedCount { get; } = fixedCount;
}

/// <summary>
/// The template that determines what modules are (or will be) applied to a <see cref="RecipeRow"/>.
/// </summary>
/// <remarks>Immutable. To modify, call <see cref="GetBuilder"/>, modify the builder, and call <see cref="ModuleTemplateBuilder.Build"/>.</remarks>
[DeserializeWithNonPublicConstructor]
public class ModuleTemplate : ModelObject<ModelObject> {
    /// <summary>
    /// The beacon to use, if any, for the associated <see cref="RecipeRow"/>.
    /// </summary>
    public IObjectWithQuality<EntityBeacon>? beacon { get; }
    /// <summary>
    /// The modules, if any, to directly insert into the crafting entity.
    /// </summary>
    public ReadOnlyCollection<RecipeRowCustomModule> list { get; private set; } = new([]); // Must be a distinct collection object to accommodate the deserializer.
    /// <summary>
    /// The modules, if any, to insert into beacons that affect the crafting entity.
    /// </summary>
    public ReadOnlyCollection<RecipeRowCustomModule> beaconList { get; private set; } = new([]); // Must be a distinct collection object to accommodate the deserializer.

    private ModuleTemplate(ModelObject owner, IObjectWithQuality<EntityBeacon>? beacon) : base(owner) => this.beacon = beacon;

    public bool IsCompatibleWith([NotNullWhen(true)] RecipeRow? row) {
        if (row?.entity == null) {
            return false;
        }

        bool hasFloodfillModules = false;
        bool hasCompatibleFloodfill = false;
        int totalModules = 0;

        foreach (var module in list) {
            bool isCompatibleWithModule = row.recipe.CanAcceptModule(module.module) && row.entity.target.CanAcceptModule(module.module);

            if (module.fixedCount == 0) {
                hasFloodfillModules = true;
                hasCompatibleFloodfill |= isCompatibleWithModule;
            }
            else {
                if (!isCompatibleWithModule) {
                    return false;
                }

                totalModules += module.fixedCount;
            }
        }

        return (!hasFloodfillModules || hasCompatibleFloodfill) && row.entity.target.moduleSlots >= totalModules;
    }

    internal void GetModulesInfo(RecipeRow row, EntityCrafter entity, ref ModuleEffects effects, UsedModule used, ModuleFillerParameters? filler) {
        if (row.recipe is null) { return; }

        List<(IObjectWithQuality<Module> module, int count, bool beacon)> buffer = [];
        int beaconedModules = 0;
        IObjectWithQuality<Module>? nonBeacon = null;
        int remaining = entity.moduleSlots;

        foreach (var module in list) {
            if (!entity.CanAcceptModule(module.module) || !row.recipe.CanAcceptModule(module.module)) {
                continue;
            }

            if (remaining <= 0) {
                break;
            }

            int count = Math.Min(module.fixedCount == 0 ? int.MaxValue : module.fixedCount, remaining);
            remaining -= count;
            nonBeacon ??= module.module;
            buffer.Add((module.module, count, false));
            effects.AddModules(module.module, count);
        }

        if (beacon != null) {
            int beaconCount = CalculateBeaconCount();
            if (beaconCount > 0) {
                float beaconEfficiency = beacon.GetBeaconEfficiency() * beacon.target.GetProfile(beaconCount);
                foreach (var module in beaconList) {
                    beaconedModules += module.fixedCount;
                    buffer.Add((module.module, module.fixedCount, true));
                    effects.AddModules(module.module, beaconEfficiency * module.fixedCount);
                }

                used.beacon = beacon;
                used.beaconCount = beaconCount;
            }
        }
        else {
            filler?.AutoFillBeacons(row.recipe.target, entity, ref effects, used);
        }

        used.modules = [.. buffer, .. used.modules];
    }

    public int CalculateBeaconCount() {
        if (beacon is null) {
            throw new InvalidOperationException($"Must not call {nameof(CalculateBeaconCount)} when {nameof(beacon)} is null.");
        }

        int moduleCount = 0;

        foreach (var element in beaconList) {
            moduleCount += element.fixedCount;
        }

        return IntegerMath.CeilingDivide(moduleCount, beacon.target.moduleSlots);
    }

    /// <summary>
    /// Get a <see cref="ModuleTemplateBuilder"/> initialized to rebuild the contents of this <see cref="ModuleTemplate"/>.
    /// </summary>
    public ModuleTemplateBuilder GetBuilder() => new() {
        beacon = beacon,
        list = [.. list.Select(m => (m.module, m.fixedCount))],
        beaconList = [.. beaconList.Select(m => (m.module, m.fixedCount))]
    };

    internal static ModuleTemplate Build(ModelObject owner, ModuleTemplateBuilder builder) {
#pragma warning disable IDE0017 // False positive: convertList cannot be called before the assignment completes
        ModuleTemplate modules = new(owner, builder.beacon);
#pragma warning restore IDE0017
        modules.list = convertList(builder.list);
        modules.beaconList = convertList(builder.beaconList);

        return modules;

        ReadOnlyCollection<RecipeRowCustomModule> convertList(List<(IObjectWithQuality<Module> module, int fixedCount)> list)
            => list.Select(m => new RecipeRowCustomModule(modules, m.module, m.fixedCount)).ToList().AsReadOnly();
    }
}

/// <summary>
/// An object that can be used to configure and build a <see cref="ModuleTemplate"/>.
/// </summary>
public class ModuleTemplateBuilder {
    /// <summary>
    /// The beacon to be stored in <see cref="ModuleTemplate.beacon"/> after building.
    /// </summary>
    public IObjectWithQuality<EntityBeacon>? beacon { get; set; }
    /// <summary>
    /// The list of <see cref="Module"/>s and counts to be stored in <see cref="ModuleTemplate.list"/> after building.
    /// </summary>
    public List<(IObjectWithQuality<Module> module, int fixedCount)> list { get; set; } = [];
    /// <summary>
    /// The list of <see cref="Module"/>s and counts to be stored in <see cref="ModuleTemplate.beaconList"/> after building.
    /// </summary>
    public List<(IObjectWithQuality<Module> module, int fixedCount)> beaconList { get; set; } = [];

    /// <summary>
    /// Builds a <see cref="ModuleTemplate"/> from this <see cref="ModuleTemplateBuilder"/>.
    /// </summary>
    /// <param name="owner">The <see cref="RecipeRow"/> or <see cref="ProjectModuleTemplate"/> that will own the built <see cref="ModuleTemplate"/>.</param>
    public ModuleTemplate Build(ModelObject owner) => ModuleTemplate.Build(owner, this);
}

// Stores collection on ProductionLink recipe was linked to the previous computation
internal class RecipeLinks {
    public required ProductionLink?[] ingredients;
    public ProductionQualityLink products = new();
    public ProductionLink? fuel;
}

/// <summary>
/// Stores the production links for each pair of (a) index into <see cref="RecipeOrTechnology.products"/> and (b) quality level.
/// The index is the same value as the index into the old <c><see cref="ProductionLink"/>?[]</c> field.
/// If the recipe row has a linked spent fuel, that link is after all recipe-declared products.
/// </summary>
internal sealed class ProductionQualityLink {
    private readonly Dictionary<(int, Quality), IProductionLink?> _links = [];
    public IProductionLink? this[int idx, Quality quality] {
        get {
            _ = _links.TryGetValue((idx, quality), out IProductionLink? link);
            return link;
        }
        set => _links[(idx, quality)] = value;
    }

    public IEnumerator<IProductionLink?> GetEnumerator() => _links.Values.GetEnumerator();
}

public interface IElementGroup<TElement> {
    List<TElement> elements { get; }
    bool expanded { get; set; }
}

public interface IGroupedElement<TGroup> {
    void SetOwner(TGroup newOwner);
    TGroup? subgroup { get; }
    bool visible { get; }
}

/// <summary>
/// Represents an object that can be treated by the solver as one row from a production table.
/// An <see cref="ISolverRow"/> may or may not be visible to the user, and may or may not be saved in the project file.
/// </summary>
public interface ISolverRow {
    // Variable (user-configured, for RecipeRow) properties
    internal IObjectWithQuality<Goods>? fuel { get; }
    /// <summary>
    /// The link of the energy of a row that can burn several fuels (<see cref="FuelEnergyLink"/>), and the energy that one run of this solver row
    /// gives to it (positive) or takes from it (negative); <see langword="null"/> if this solver row does not use such a link.
    /// </summary>
    internal (IProductionLink link, float amount)? fuelEnergy { get; }
    /// <summary>
    /// If not zero, the fixed building count to be used by the solver.
    /// </summary>
    internal float fixedBuildings { get; }

    // Fixed properties
    /// <summary>
    /// The ingredients, reported and scaled as required by the solver. This always reports non-zero values and real <see cref="Goods"/>, even if
    /// the UI would show zero consumption and/or empty boxes.
    /// </summary>
    internal IEnumerable<SolverIngredient> IngredientsForSolver { get; }
    /// <summary>
    /// The products, reported and scaled as required by the solver. This always reports non-zero values and real <see cref="Goods"/>, even if
    /// the UI would show zero production and/or empty boxes. For a row that can burn several fuels, it does not include the spent fuels, which
    /// the <see cref="FuelConversion"/>s produce.
    /// </summary>
    internal IEnumerable<SolverProduct> ProductsForSolver { get; }
    /// <summary>
    /// A name the solver can use to identify this row
    /// </summary>
    internal string SolverName { get; }
    internal double BaseCost { get; }
    /// <summary>
    /// The <see cref="Model.RecipeRow"/> that corresponds to this object, if applicable.
    /// </summary>
    RecipeRow? RecipeRow { get; }

    // Properties computed (directly or indirectly) by ProductionTable.Solve
    internal RecipeParameters parameters { get; }
    internal double recipesPerSecond { set; }
    /// <summary>
    /// Storage for the <see cref="ProductionLink"/>s that affect each of this row's ingredients and products (including fuel)
    /// </summary>
    internal RecipeLinks links { get; }

    // Helper methods used by ProductionTable.Solve
    internal bool FindLink(IObjectWithQuality<Goods> goods, [MaybeNullWhen(false)] out IProductionLink link);
}

/// <summary>
/// Represents a row in a production table that can be configured by the user.
/// </summary>
public sealed class RecipeRow : ModelObject<ProductionTable>, IGroupedElement<ProductionTable> {
    public IObjectWithQuality<RecipeOrTechnology>? recipe { get; }
    public FactorioObject? icon { get; set; }
    public string? description { get; set; }

    // Variable parameters
    public IObjectWithQuality<EntityCrafter>? entity {
        get;
        set {
            if (field == value || recipe is null) {
                // Nothing to do
                return;
            }

            if (SerializationMap.IsDeserializing) {
                // Just apply the deserialized entity and stop further processing
                field = value;
                return;
            }

            // By default show the total item consumption and production signals for unloading crafters (miners, recyclers, etc) when they output multiple products.
            // Don't turn the setting on when just changing the quality, though.
            showTotalIO |= (value?.target != field?.target) && value?.target.hasVectorToPlaceResult == true && recipe.target.products.Length > 1;

            if (fixedBuildings == 0 || (fixedFuel && !(value?.target.energy.fuels ?? []).Contains(fuel?.target))) {
                // We're either changing both the entity and the fuel (changing between electric, fluid-burning, item-burning, heat-powered, and steam-powered crafter categories),
                // or fixedBuilding is zero.
                // Don't try to preserve fuel consumption in these cases.
                fixedBuildings = 0;
                field = value;
            }
            else {
                using (new ChangeModulesOrEntity(this)) {
                    field = value;
                }
            }
        }
    }
    /// <summary>
    /// The fuel of this row. If the row can burn several fuels, this is the first of them (see <see cref="fuels"/>).
    /// </summary>
    public IObjectWithQuality<Goods>? fuel {
        get;
        set {
            // The building count does not depend on the fuels that a row with several fuels burns, so it does not change with them.
            if (SerializationMap.IsDeserializing || fixedBuildings == 0 || field == value || additionalFuels.Count > 0) {
                field = value;
            }
            else if (fixedProduct != null) {
                // We're changing the fuel and there's a fixed product. Make sure the amount doesn't change.
                // (This usually has no effect, but the test for "will it have an effect?" isn't worth the extra effort.)

                if (Products.SingleOrDefault(p => p.Goods == fixedProduct, false) is not RecipeRowProduct product) {
                    fixedBuildings = 0; // We couldn't find the Product corresponding to fixedProduct. Just clear the fixed amount.
                    field = value;
                }
                else {
                    float oldAmount = product.Amount;

                    field = value;
                    parameters = RecipeParameters.CalculateParameters(this);
                    float newAmount = Products.First(p => p.Goods == fixedProduct).Amount;

                    fixedBuildings *= oldAmount / newAmount;
                }
            }
            else if (fixedFuel) {
                if (value == null || field == null || field.target.fuelValue == 0) {
                    fixedBuildings = 0;
                }
                else {
                    fixedBuildings *= value.target.fuelValue / field.target.fuelValue;
                }
                field = value;
            }
            else {
                field = value;
            }
        }
    }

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
    /// The <see cref="FavoriteFuelSet.id"/> of the favorite set of fuels (fuel bus) that this row burns, or <see cref="Guid.Empty"/>. The row burns
    /// the fuels of the set that its building accepts. <see cref="SetFuels"/> clears it.
    /// </summary>
    public Guid fuelSetId { get; set; }

    /// <summary>
    /// The favorite set of fuels that this row burns, or <see langword="null"/> if it burns none, or the set was removed.
    /// </summary>
    [SkipSerialization]
    public FavoriteFuelSet? fuelSet => (GetRoot() as Project)?.preferences.FindFavoriteFuelSet(fuelSetId);

    /// <summary>
    /// Sets the fuels of this row: the first one becomes the <see cref="fuel"/>, the others the <see cref="additionalFuels"/>. Duplicates are
    /// ignored. The row stops burning its <see cref="fuelSet"/>. The caller records the undo.
    /// </summary>
    public void SetFuels(IEnumerable<IObjectWithQuality<Goods>> newFuels) {
        fuelSetId = Guid.Empty;
        ApplyFuels(newFuels);
    }

    /// <summary>
    /// Makes this row burn the favorite <paramref name="set"/> of fuels: the fuels of the set that the <see cref="entity"/> accepts. If it accepts
    /// none of them, the row keeps its fuels. The caller records the undo.
    /// </summary>
    public void SetFuelSet(FavoriteFuelSet set) {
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

        if (DataUtils.DefaultFuelSet(entity.target) is FavoriteFuelSet set) {
            SetFuelSet(set);
        }
        else {
            SetFuels(DataUtils.DefaultFuels(entity.target));
        }
    }

    private List<IObjectWithQuality<Goods>> AcceptedFuels(IEnumerable<Goods> candidates)
        => [.. candidates.Where(f => entity?.target.energy.fuels.Contains(f) ?? false).Select(f => f.With(Quality.Normal))];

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
    /// Removes the fuels that the <see cref="entity"/> does not accept; a row that burns a <see cref="fuelSet"/> gets the fuels of the set that the
    /// entity accepts. If none remains, selects its default fuels (<see cref="SetDefaultFuels"/>); a row that burns a set keeps it. The caller
    /// records the undo.
    /// </summary>
    public void KeepAcceptedFuels() {
        if (entity is null) {
            return;
        }

        List<IObjectWithQuality<Goods>> accepted = fuelSet is FavoriteFuelSet set ? AcceptedFuels(set.fuels) : [];

        if (accepted.Count == 0) {
            accepted = [.. fuels.Where(f => entity.target.energy.fuels.Contains(f.target))];
        }

        if (accepted.Count > 0) {
            if (!accepted.SequenceEqual(fuels)) {
                ApplyFuels(accepted);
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

    internal RecipeLinks links { get; set; }
    /// <summary>
    /// If not zero, the fixed building count entered by the user, or the number of buildings required to generate the specified fixed consumption/production.
    /// Read <see cref="fixedFuel"/>, <see cref="fixedIngredient"/>, and <see cref="fixedProduct"/> to determine which value was fixed in the UI.
    /// This property is set/modified so the solver gets the correct answer without testing the values of those properties.
    /// </summary>
    public float fixedBuildings {
        get;
        set {
            field = value;
            if (value == 0) {
                fixedFuel = false;
                fixedIngredient = null;
                fixedProduct = null;
            }
        }
    }
    /// <summary>
    /// If <see langword="true"/>, <see cref="fixedBuildings"/> is set to control the fuel consumption.
    /// </summary>
    public bool fixedFuel { get; set; }
    /// <summary>
    /// If not <see langword="null"/>, <see cref="fixedBuildings"/> is set to control the consumption of this ingredient.
    /// </summary>
    public IObjectWithQuality<Goods>? fixedIngredient { get; set; }
    /// <summary>
    /// If not <see langword="null"/>, <see cref="fixedBuildings"/> is set to control the production of this product.
    /// </summary>
    public IObjectWithQuality<Goods>? fixedProduct {
        get;
        set {
            if (value == null) {
                field = null;
            }
            else if (recipe != null) {
                // This takes advantage of the fact that ObjectWithQuality automatically downgrades high-quality fluids (etc.) to normal.
                var products = recipe.target.products.AsEnumerable().Select(p => p.goods.With(recipe.quality));
                if (value != Database.itemOutput && products.All(p => p != value)) {
                    // The UI doesn't know the difference between a product and a spent fuel, but we care about the difference
                    field = null;
                    fixedFuel = true;
                }
                else {
                    field = value;
                }
            }
        }
    }
    public int? builtBuildings { get; set; }
    /// <summary>
    /// If <see langword="true"/>, the total item consumption and production signals are shown.
    /// </summary>
    public bool showTotalIO { get; set; } = false;
    /// <summary>
    /// If <see langword="true"/>, the enabled checkbox for this recipe is checked.
    /// </summary>
    public bool enabled { get; set; } = true;
    /// <summary>
    /// If <see langword="true"/>, the enabled checkboxes for this recipe and all its parent recipes are checked.
    /// If <see langword="false"/>, at least one enabled checkbox for this recipe or its ancestors is unchecked.
    /// </summary>
    public bool hierarchyEnabled { get; internal set; }
    public int tag { get; set; }

    public RowHighlighting highlighting =>
        tag switch {
            1 => RowHighlighting.Green,
            2 => RowHighlighting.Yellow,
            3 => RowHighlighting.Red,
            4 => RowHighlighting.Blue,
            _ => RowHighlighting.None
        };

    [Obsolete("Deprecated", true)]
    public Module module {
        set {
            if (value != null) {
                modules = new ModuleTemplateBuilder { list = { (value.With(Quality.Normal), 0) } }.Build(this);
            }
        }
    }

    public ModuleTemplate? modules {
        get;
        set {
            if (SerializationMap.IsDeserializing || fixedBuildings == 0 || field == value || recipe is null) {
                field = value;
            }
            else {
                using (new ChangeModulesOrEntity(this)) {
                    field = value;
                }
            }
        }
    }

    public ProductionTable? subgroup { get; set; }
    public HashSet<FactorioObject> variants { get; } = [];
    [SkipSerialization] public ProductionTable linkRoot => subgroup ?? owner;

    /// <summary>
    /// The <see cref="fuel"/> with its consumption and link. For a row with several fuels, this is the first entry of <see cref="FuelsInformation"/>.
    /// </summary>
    public RecipeRowIngredient FuelInformation
        => hasSeveralFuels ? FuelsInformation.First() : new(fuel, fuelUsagePerSecond, links.fuel, (fuel?.target as Fluid)?.variants?.ToArray());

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
            List<RecipeRowIngredient> burned = [.. all.Where(f => f.Amount > 0)];

            return burned.Count > 0 ? burned : all[..1];
        }
    }

    public IEnumerable<RecipeRowIngredient> Ingredients {
        get {
            if (recipe is null) {
                return [];
            }
            else if (hierarchyEnabled) {
                var result = BuildIngredients(false).Select(RecipeRowIngredient.FromSolver);
                if (fixedIngredient == Database.itemInput || showTotalIO) {
                    result = result.Append(new(Database.itemInput, result.Where(i => i.Goods.Is<Item>()).Sum(i => i.Amount), null, null));
                }
                return result;
            }
            else {
                return Enumerable.Repeat(new RecipeRowIngredient(null, 0, null, null), recipe.target.ingredients.Length);
            }
        }
    }

    internal IEnumerable<SolverIngredient> IngredientsForSolver => BuildIngredients(true);

    private IEnumerable<SolverIngredient> BuildIngredients(bool forSolver) {
        if (recipe is null) {
            yield break;
        }

        float factor = forSolver ? 1 : (float)recipesPerSecond; // The solver needs the ingredients for one recipe, to produce recipesPerSecond.
        for (int i = 0; i < recipe.target.ingredients.Length; i++) {
            Ingredient ingredient = recipe.target.ingredients[i];
            IObjectWithQuality<Goods> option = (ingredient.variants == null ? ingredient.goods : GetVariant(ingredient.variants)).With(recipe.quality);
            yield return (option, ingredient.amount * factor, links.ingredients[i], i, ingredient.variants);
        }
    }

    public IEnumerable<RecipeRowProduct> Products {
        get {
            if (recipe is null) {
                return [];
            }
            else if (hierarchyEnabled) {
                var result = BuildProducts(false).Select(RecipeRowProduct.FromSolver);
                if (fixedProduct == Database.itemOutput || showTotalIO) {
                    result = result.Append(new(Database.itemOutput, result.Where(p => p.Goods.Is<Item>()).Sum(p => p.Amount), null, null));
                }
                return result;
            }
            else {
                return Enumerable.Repeat(new RecipeRowProduct(null, 0, null, null), recipe.target.products.Length);
            }
        }
    }

    internal IEnumerable<SolverProduct> ProductsForSolver => BuildProducts(true);

    private IEnumerable<SolverProduct> BuildProducts(bool forSolver) {
        if (recipe is null) {
            yield break;
        }

        float factor = forSolver ? 1 : (float)recipesPerSecond; // The solver needs the products for one recipe, to produce recipesPerSecond.
        List<(IObjectWithQuality<Item> goods, float amount, IProductionLink? link)> spentFuels = forSolver && hasSeveralFuels ? [] : SpentFuelsPerRecipe();

        List<float> upgradeProbabilities = [1];
        if (parameters.activeEffects.qualityMod > 0) {
            Quality? quality = recipe.quality;
            float runningProbability = 1;
            // Fill upgradeProbabilities with "this quality or better" probabilities.
            while (quality != null && quality < Quality.MaxAccessible) {
                bool isInitialUpgrade = quality == recipe.quality;
                runningProbability *= isInitialUpgrade ? quality.UpgradeChance : quality.ChainChance;
                upgradeProbabilities.Add(Math.Min(1, runningProbability * parameters.activeEffects.qualityMod));
                quality = quality.nextQuality;
            }
            // Subtract the "next quality or better" probabilities to get just the "exactly this quality" probability.
            for (int j = 0; j < upgradeProbabilities.Count - 1; j++) {
                upgradeProbabilities[j] -= upgradeProbabilities[j + 1];
            }
        }

        int i = 0;
        for (; i < recipe.target.products.Length; i++) {
            Product product = recipe.target.products[i];

            Quality quality = recipe.quality;
            float baseAmount = product.GetAmountPerRecipe(parameters.productivity);
            if (product.goods is Fluid || product.goods == Database.science.target) {
                // Upgrade chances don't affect fluids or science
                yield return (product.goods.With(Quality.Normal), baseAmount * factor, links.products[i, Quality.Normal], i, product.percentSpoiled);
            }
            else {
                for (int j = 0; j < upgradeProbabilities.Count; j++) {
                    // The result amount for this quality is the normal output amount times the probability of this quality,
                    float amount = baseAmount * upgradeProbabilities[j];
                    int spent = spentFuels.FindIndex(s => s.goods == product.goods.With(quality));
                    if (spent >= 0) {
                        // ... plus the spent fuel, if applicable.
                        amount += spentFuels[spent].amount;
                        spentFuels.RemoveAt(spent); // Done thinking about this spent fuel
                    }

                    if (amount > 0) {
                        yield return (product.goods.With(quality), amount * factor, links.products[i, quality], i, product.percentSpoiled);
                    }
                    quality = quality.nextQuality!; // null-forgiving: upgradeProbabilities does not contain values for null qualities.
                }
            }
        }

        foreach ((IObjectWithQuality<Item> spentFuel, float amount, IProductionLink? link) in spentFuels) {
            yield return (spentFuel, amount * factor, link ?? links.products[i, spentFuel.quality], i, null);
            i++;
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

    // Computed variables
    internal RecipeParameters parameters { get; set; } = RecipeParameters.Empty;
    public double recipesPerSecond { get; internal set; }
    internal float fuelUsagePerSecond => (float)(parameters.fuelUsagePerSecondPerRecipe * recipesPerSecond);
    /// <summary>
    /// For a row with several fuels, the solver rows that burn each of its fuels, from the last solve.
    /// </summary>
    internal List<FuelConversion> fuelConversions { get; } = [];
    /// <summary>
    /// For a row with several fuels, the link of the energy that its fuels give it, from the last solve.
    /// </summary>
    internal FuelEnergyLink? fuelEnergyLink { get; set; }
    public UsedModule usedModules => parameters.modules;
    public WarningFlags warningFlags => parameters.warningFlags;
    public bool FindLink(IObjectWithQuality<Goods> goods, [MaybeNullWhen(false)] out IProductionLink link) => linkRoot.FindLink(goods, out link);

    public T GetVariant<T>(T[] options) where T : FactorioObject {
        foreach (var option in options) {
            if (variants.Contains(option)) {
                return option;
            }
        }

        return options[0];
    }

    public void ChangeVariant<T>(T was, T now) where T : FactorioObject {
        _ = variants.Remove(was);
        _ = variants.Add(now);
    }

    [MemberNotNullWhen(true, nameof(subgroup))]
    public bool isOverviewMode => subgroup != null && !subgroup.expanded;
    public float buildingCount => (float)(recipesPerSecond * parameters.recipeTime);
    public bool visible { get; internal set; } = true;

    public RecipeRow(ProductionTable owner, IObjectWithQuality<RecipeOrTechnology>? recipe = null) : base(owner) {
        this.recipe = recipe;

        links = new RecipeLinks {
            ingredients = recipe is null ? [] : new ProductionLink[recipe.target.ingredients.Length],
        };
    }

    protected internal override void ThisChanged(bool visualOnly) => owner.ThisChanged(visualOnly);

    public void SetOwner(ProductionTable parent) => owner = parent;

    /// <summary>
    /// Get the table and index where a row must be inserted to be shown directly below this row. If this row has an expanded nested table, that is the
    /// start of the nested table.
    /// </summary>
    public (ProductionTable table, int index) GetPositionBelow()
        => subgroup is { expanded: true } ? (subgroup, 0) : (owner, owner.recipes.IndexOf(this) + 1);

    /// <summary>
    /// Create a copy of this row, including its nested table, without the information about what the user already built: the row markers
    /// (<see cref="tag"/>) and <see cref="builtBuildings"/>.
    /// </summary>
    /// <param name="collector">Receives all problems that occurred while copying the row.</param>
    /// <returns>The copy, which has the same owner as this row but is not part of its recipes, or <see langword="null"/> if the row could not be copied.</returns>
    public RecipeRow? CopyAsUnbuilt(ErrorCollector collector) {
        using MemoryStream stream = JsonUtils.SaveToJson(this);
        // Not JsonUtils.Copy, because that notifies the owner, and making a copy does not change the owner.
        RecipeRow? copy = JsonUtils.LoadFromJson<RecipeRow>(new ReadOnlySpan<byte>(stream.GetBuffer(), 0, (int)stream.Length), owner, collector, false);

        if (copy != null) {
            foreach (RecipeRow row in copy.subgroup?.GetAllRecipes().Prepend(copy) ?? [copy]) {
                // The copy is not visible to the user (yet), so these changes don't need an undo record.
                row.tag = 0;
                row.builtBuildings = null;
            }
        }

        return copy;
    }

    public void RemoveFixedModules() {
        if (modules == null) {
            return;
        }

        CreateUndoSnapshot();
        modules = null;
    }
    public void SetFixedModule(IObjectWithQuality<Module> module) {
        ModuleTemplateBuilder builder = modules?.GetBuilder() ?? new();
        builder.list = [(module, 0)];
        this.RecordUndo().modules = builder.Build(this);
    }

    public ModuleFillerParameters? GetModuleFiller() {
        var table = linkRoot;
        while (table != null) {
            if (table.modules != null) {
                return table.modules;
            }

            table = (table.owner as RecipeRow)?.owner;
        }

        return null;
    }

    internal void GetModulesInfo((float recipeTime, float fuelUsagePerSecondPerBuilding) recipeParams, EntityCrafter entity, ref ModuleEffects effects, UsedModule used) {
        ModuleFillerParameters? filler = null;
        var useModules = modules;
        if (useModules == null || useModules.beacon == null) {
            filler = GetModuleFiller();
        }

        if (useModules == null) {
            filler?.GetModulesInfo(recipeParams, this, entity, ref effects, used);
        }
        else {
            useModules.GetModulesInfo(this, entity, ref effects, used, filler);
        }
    }

    /// <summary>
    /// Call to inform this <see cref="RecipeRow"/> that the applicable <see cref="ModuleFillerParameters"/> are about to change.
    /// </summary>
    /// <returns>If not <see langword="null"/>, an <see cref="Action"/> to perform after the change has completed
    /// that will update <see cref="fixedBuildings"/> to account for the new modules.</returns>
    internal Action? ModuleFillerParametersChanging() {
        if ((fixedFuel || fixedIngredient != null || fixedProduct != null) && recipe is not null) {
            return new ChangeModulesOrEntity(this).Dispose;
        }
        return null;
    }

    /// <summary>
    /// Handle the <see cref="fixedBuildings"/> changes needed when changing modules or entity, including any bonus work required when the fixed product is also a spent fuel.
    /// </summary>
    private class ChangeModulesOrEntity : IDisposable {
        private readonly RecipeRow row;
        private readonly IObjectWithQuality<Goods>? oldFuel;
        private readonly RecipeParameters oldParameters;

        public ChangeModulesOrEntity(RecipeRow row) {
            if (row.recipe is null) {
                throw new ArgumentException("Cannot change modules or entity for a non-recipe row.", nameof(row));
            }

            this.row = row;
            _ = row.RecordUndo(); // Unnecessary (but not harmful) when called by set_modules or set_entity. Required when called by ModuleFillerParametersChanging.

            // Changing the modules or entity requires up to four steps:
            // (1) Change the fuel to void (boosting fixedBuildings in RecipeRow.set_fuel to account for lost fuel consumption)
            // (2) Change the actual target value (in the caller)
            // (3) Update fixedBuildings to account for the value the caller intended to change (in Dispose)
            // (4) Restore the fuel (row.fuel = oldFuel in Dispose, reducing fixedBuildings in RecipeRow.set_fuel to account for regained fuel consumption)
            // Step 1 is only performed when the fixed product is the sum of spent fuel and recipe production.
            // Step 4 is only performed after step 1 and when the possibly-changed entity accepts the old fuel.
            //      If the entity does not accept the old fuel, a caller must set an appropriate fuel.

            // A row with several fuels has no spent fuel in its own production (the FuelConversions produce it).
            if (!row.hasSeveralFuels && row.fixedProduct != null && (row.fixedProduct == row.fuel.FuelResult() || row.fixedProduct == Database.itemOutput)) {
                oldFuel = row.fuel;
                row.fuel = Database.voidEnergy; // step 1
            }
            // Store the current state of the target RecipeRow for the calculations in Dispose
            oldParameters = RecipeParameters.CalculateParameters(row);
        }

        public void Dispose() {
            row.parameters = RecipeParameters.CalculateParameters(row);

            if (row.fixedFuel) {
                row.fixedBuildings *= oldParameters.fuelUsagePerSecondPerBuilding / row.parameters.fuelUsagePerSecondPerBuilding; // step 3, for fixed fuels
            }
            else if (row.fixedIngredient != null) {
                row.fixedBuildings *= row.parameters.recipeTime / oldParameters.recipeTime; // step 3, for fixed ingredient consumption
            }
            else if (row.fixedProduct != null) {
                // null-forgiving: The constructor throws if row.recipe was null.
                if (row.fixedProduct == Database.itemOutput) {
                    float oldAmount = row.recipe!.target.products.Where(p => p.goods is Item).Sum(p => p.GetAmountPerRecipe(oldParameters.productivity)) / oldParameters.recipeTime;
                    float newAmount = row.recipe.target.products.Where(p => p.goods is Item).Sum(p => p.GetAmountPerRecipe(row.parameters.productivity)) / row.parameters.recipeTime;
                    row.fixedBuildings *= oldAmount / newAmount; // step 3, for fixed combined production amount
                }
                else if (row.recipe!.target.products.SingleOrDefault(p => p.goods == row.fixedProduct.target, false) is not Product product) {
                    row.fixedBuildings = 0; // We couldn't find the Product corresponding to fixedProduct. Just clear the fixed amount.
                }
                else {
                    float oldAmount = product.GetAmountPerRecipe(oldParameters.productivity) / oldParameters.recipeTime;
                    float newAmount = product.GetAmountPerRecipe(row.parameters.productivity) / row.parameters.recipeTime;
                    row.fixedBuildings *= oldAmount / newAmount; // step 3, for fixed individual production amount
                }
            }

            if (oldFuel != null && (row.entity?.target.energy.fuels ?? []).Contains(oldFuel.target)) {
                row.fuel = oldFuel; // step 4
            }
        }
    }

    /// <summary>
    /// Search through <paramref name="moduleTemplates"/> to find a module template that can be used on this recipe. Apply the first one found.
    /// </summary>
    /// <param name="moduleTemplates">The templates to potentially use for this row.</param>
    public void AutoApplyModuleTemplate(List<ProjectModuleTemplate> moduleTemplates) {
        foreach (ProjectModuleTemplate template in moduleTemplates) {
            if (template.autoApplyToNewRows && template.AcceptsEntity(entity?.target)) {
                if (template.autoApplyIfIncompatible || template.template.IsCompatibleWith(this)) {
                    modules = template.template;
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Apply a default module when this row uses a single-category module building and no template was selected.
    /// The chosen module is based upon the unlock order and what milestones are currently unlocked. No secondary sort on prod/speed to keep the code simpler
    /// </summary>
    public void AutoApplySingleCategoryModule() {
        //Don't change anything if existing modules are set
        if (modules != null) {
            return;
        }

        //Basic safety checks
        if (recipe is null || entity is null || entity.target.moduleSlots <= 0) {
            return;
        }

        if (recipe.target is not Recipe) {
            return;
        }

        //We have a working module, fill all the module slots
        if (DefaultModules.GetSingleCategoryModule(entity.target, recipe.target) is Module bestModule) {
            modules = new ModuleTemplateBuilder {
                list = [(bestModule.With(Quality.MaxAccessible), 0)]
            }.Build(this);
        }
    }

    public float DetermineFlow(IObjectWithQuality<Goods> goods) {
        if (recipe is null) {
            throw new InvalidOperationException("Cannot determine flow when no recipe is selected.");
        }

        float production = getProduction(goods);
        float consumption = getConsumption(goods);
        float fuelUsage = FuelsInformation.Where(f => f.Goods == goods).Sum(f => f.Amount);
        float localFlow = production - consumption - fuelUsage;
        return localFlow;

        float getProduction(IObjectWithQuality<Goods> product) {
            float amount = 0f;

            foreach (var p in Products) {
                if (p.Goods == product) {
                    amount += p.Amount;
                }
            }
            return amount;
        }

        float getConsumption(IObjectWithQuality<Goods> ingredient) {
            float amount = 0f;

            foreach (var i in recipe.target.ingredients) {
                if (i.goods.With(recipe.quality) == ingredient || (ingredient.quality == Quality.Normal && i.ContainsVariant(ingredient.target))) {
                    amount += i.amount * (float)recipesPerSecond;
                }
            }
            return amount;
        }
    }
}

public enum RowHighlighting {
    None,
    Green,
    Yellow,
    Red,
    Blue
}

public enum LinkAlgorithm {
    Match,
    AllowOverProduction,
    AllowOverConsumption,
}

/// <summary>
/// Represents an object that can be treated by the solver as one link from a production table.
/// An <see cref="IProductionLink"/> may or may not be visible to the user, and may or may not be saved in the project file.
/// </summary>
public interface IProductionLink {
    internal LinkAlgorithm algorithm { get; }
    IObjectWithQuality<Goods> goods { get; }
    float amount { get; }
    internal int solverIndex { get; set; }
    ProductionLink.Flags flags { get; internal set; }
    /// <summary>
    /// The recipes belonging to this production link
    /// </summary>
    internal HashSet<ISolverRow> capturedRecipes { get; }
    internal float notMatchedFlow { get; set; }
    ProductionTable owner { get; }
    IEnumerable<string> LinkWarnings { get; }
    internal float linkFlow { set; }

    /// <summary>
    /// The link that should be displayed when the user requests a link summary; <see langword="null"/> for a link that the user does not see.
    /// </summary>
    ProductionLink? DisplayLink { get; }
}

/// <summary>
/// A Link is goods whose production and consumption is attempted to be balanced by YAFC across the sheet.
/// </summary>
public class ProductionLink(ProductionTable group, IObjectWithQuality<Goods> goods) : ModelObject<ProductionTable>(group), IProductionLink {
    [Flags]
    public enum Flags {
        // This enum uses powers of two to represent its state.
        // 1 << 0 = 1. 1 << 1 = 2. 1 << 2 = 4. 1 << 3 = 8. An so on.
        // That allows to check Flags state with bit operations. Like a | b.
        // That is a legit and conventional way to do that.
        // https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/enum#designing-flag-enums

        LinkNotMatched = 1 << 0,
        /// <summary>
        /// Indicates if there is a feedback loop that could not get balanced.
        /// It doesn't mean that this link is the problem, but it's a part of the loop.
        /// </summary>
        LinkRecursiveNotMatched = 1 << 1,
        HasConsumption = 1 << 2,
        HasProduction = 1 << 3,
        /// <summary>
        /// The links of a nested table have unmatched production/consumption. These unmatched products are not captured by this link.
        /// </summary>
        /// <remarks> This info was taken from ProductionTableView#dropDownContent.</remarks>
        ChildNotMatched = 1 << 4,
        HasProductionAndConsumption = HasProduction | HasConsumption,
    }

    public IObjectWithQuality<Goods> goods { get; } = goods ?? throw new ArgumentNullException(nameof(goods), LSs.LoadErrorLinkedProductDoesNotExist);
    public float amount { get; set; }
    public LinkAlgorithm algorithm { get; set; }
    public UnitOfMeasure flowUnitOfMeasure => goods.target.flowUnitOfMeasure;

    // computed variables
    public Flags flags { get; internal set; }
    /// <summary>
    /// Probably the total production of the goods in the link. TODO: Needs to be investigated if it is indeed so.
    /// </summary>
    public float linkFlow { get; internal set; }
    public float notMatchedFlow { get; internal set; }
    /// <inheritdoc/>
    public HashSet<ISolverRow> capturedRecipes { get; } = [];

    // To avoid leaking these properties (or setters) into public context, these explicit interface implementations connect to internal members,
    // instead of using implicit implementation via public members
    Flags IProductionLink.flags { get => flags; set => flags = value; }
    float IProductionLink.notMatchedFlow { get => notMatchedFlow; set => notMatchedFlow = value; }
    float IProductionLink.linkFlow { set => linkFlow = value; }
    int IProductionLink.solverIndex { get; set; }
    ProductionLink? IProductionLink.DisplayLink => this;

    public IEnumerable<string> LinkWarnings {
        get {
            if (!flags.HasFlags(Flags.HasProduction)) {
                yield return LSs.LinkWarningNoProduction;
            }

            if (!flags.HasFlags(Flags.HasConsumption)) {
                yield return LSs.LinkWarningNoConsumption;
            }

            if (flags.HasFlags(Flags.ChildNotMatched)) {
                yield return LSs.LinkWarningUnmatchedNestedLink;
            }

            if (!flags.HasFlags(Flags.HasProductionAndConsumption) && owner.owner is RecipeRow recipeRow && recipeRow.FindLink(goods, out _)) {
                yield return LSs.LinkMessageRemoveToLinkWithParent;
            }

            if (flags.HasFlags(Flags.LinkRecursiveNotMatched)) {
                if (notMatchedFlow <= 0f) {
                    yield return LSs.LinkWarningNegativeFeedback;
                }
                else {
                    yield return LSs.LinkWarningNeedsOverproduction;
                }
            }
        }
    }

    public bool Destroy() {
        if (owner.links.Contains(this)) {
            _ = owner.RecordUndo().links.Remove(this);
            owner.RebuildLinkMap();
            return true;
        }
        return false;
    }
}

[Serializable]
public sealed record SelectedSurface {
    public Location? planet { get; set; }
    public Surface? platform { get; set; }
    /// <summary>
    /// Gets the appropriate object for testing <see cref="Recipe.craftingSurfaces"/> and <see cref="Entity.buildSurfaces"/>.
    /// </summary>
    public Location? CraftingSurface => platform ?? planet;
}

/// <summary>
/// An ingredient for a recipe row, as reported to the UI.
/// </summary>
public record RecipeRowIngredient(IObjectWithQuality<Goods>? Goods, float Amount, ProductionLink? Link, Goods[]? Variants) {
    /// <summary>
    /// Convert from a <see cref="SolverIngredient"/> (the form initially generated when reporting ingredients) to a
    /// <see cref="RecipeRowIngredient"/>.
    /// </summary>
    internal static RecipeRowIngredient FromSolver(SolverIngredient value)
        => new(value.Goods, value.Amount, value.Link as ProductionLink, value.Variants);
}

/// <summary>
/// A product from a recipe row, as reported to the UI.
/// </summary>
public record RecipeRowProduct(IObjectWithQuality<Goods>? Goods, float Amount, IProductionLink? Link, float? PercentSpoiled) {
    /// <summary>
    /// Convert from a <see cref="SolverProduct"/> (the form initially generated when reporting products) to a <see cref="RecipeRowProduct"/>.
    /// </summary>
    internal static RecipeRowProduct FromSolver(SolverProduct value)
        => new(value.Goods, value.Amount, value.Link, value.PercentSpoiled);
}

/// <summary>
/// An ingredient for a recipe row, as reported to the solver.
/// Alternatively, an intermediate value that will be used by the UI after conversion using <see cref="RecipeRowIngredient.FromSolver"/>.
/// </summary>
internal record SolverIngredient(IObjectWithQuality<Goods> Goods, float Amount, IProductionLink? Link, int LinkIndex, Goods[]? Variants) {
    public static implicit operator SolverIngredient((IObjectWithQuality<Goods> Goods, float Amount, IProductionLink? Link, int LinkIndex, Goods[]? Variants) value)
        => new(value.Goods, value.Amount, value.Link, value.LinkIndex, value.Variants);
}

/// <summary>
/// A product for a recipe row, as reported to the solver.
/// Alternatively, an intermediate value that will be used by the UI after conversion using <see cref="RecipeRowProduct.FromSolver"/>.
/// </summary>
internal record SolverProduct(IObjectWithQuality<Goods> Goods, float Amount, IProductionLink? Link, int LinkIndex, float? PercentSpoiled) {
    public static implicit operator SolverProduct((IObjectWithQuality<Goods> Goods, float Amount, IProductionLink? Link, int LinkIndex, float? PercentSpoiled) value)
        => new(value.Goods, value.Amount, value.Link, value.LinkIndex, value.PercentSpoiled);
}
