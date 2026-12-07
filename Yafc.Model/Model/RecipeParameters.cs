using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

[Flags]
public enum WarningFlags {
    // Non-errors
    AssumesNauvisSolarRatio = 1 << 0,
    ReactorsNeighborsFromPrefs = 1 << 1,
    FuelUsageInputLimited = 1 << 2,
    AsteroidCollectionNotModelled = 1 << 3,
    AssumesFulgoraAndModel = 1 << 4,
    UselessQuality = 1 << 5,
    ExcessProductivity = 1 << 6,

    MaximumForMessage = RecipeNotAllowed - 1,
    // Warnings
    RecipeNotAllowed = 1 << 11,
    EntityNotAllowed = 1 << 12,
    FuelSetNotAccepted = 1 << 13,

    MaximumForWarning = EntityNotSpecified - 1,
    // Static errors
    EntityNotSpecified = 1 << 17,
    FuelNotSpecified = 1 << 18,
    FuelTemperatureExceedsMaximum = 1 << 19,
    FuelDoesNotProvideEnergy = 1 << 20,
    FuelWithTemperatureNotLinked = 1 << 21,

    // Solution errors
    DeadlockCandidate = 1 << 26,
    OverproductionRequired = 1 << 27,
    ExceedsBuiltCount = 1 << 28,
}

public class UsedModule {
    public (IObjectWithQuality<Module> module, int count, bool beacon)[] modules { get; internal set; } = [];
    public IObjectWithQuality<EntityBeacon>? beacon { get; internal set; }
    public int beaconCount { get; internal set; }
}

internal class RecipeParameters(float recipeTime, float fuelUsagePerSecondPerBuilding, WarningFlags warningFlags, ModuleEffects activeEffects, UsedModule modules) {
    public float recipeTime { get; } = recipeTime;
    public float fuelUsagePerSecondPerBuilding { get; } = fuelUsagePerSecondPerBuilding;
    public float productivity => activeEffects.productivity;
    public WarningFlags warningFlags { get; internal set; } = warningFlags;
    public ModuleEffects activeEffects { get; } = activeEffects;
    public UsedModule modules { get; } = modules;

    public static RecipeParameters Empty = new(0, 0, 0, default, new());

    public float fuelUsagePerSecondPerRecipe => recipeTime * fuelUsagePerSecondPerBuilding;

    public static RecipeParameters CalculateParameters(RecipeRow row) {
        WarningFlags warningFlags = 0;
        IObjectWithQuality<EntityCrafter>? entity = row.entity;
        IObjectWithQuality<RecipeOrTechnology>? recipe = row.recipe;
        IObjectWithQuality<Goods>? fuel = row.fuel;
        float recipeTime, fuelUsagePerSecondPerBuilding = 0, productivity, speed, consumption;
        ModuleEffects activeEffects = default;
        UsedModule modules = new();

        if (recipe == null) {
            recipeTime = 1;
        }
        else if (entity == null) {
            warningFlags |= WarningFlags.EntityNotSpecified;
            recipeTime = recipe.target.time;
        }
        else {
            recipeTime = recipe.target.time / entity.GetCraftingSpeed();
            productivity = entity.target.effectReceiver.baseEffect.productivity;
            speed = entity.target.effectReceiver.baseEffect.speed;
            consumption = entity.target.effectReceiver.baseEffect.consumption;
            EntityEnergy energy = entity.target.energy;
            float energyUsage = entity.GetPower();
            float energyPerUnitOfFuel = 0f;

            // Special case for fuel
            if (energy != null && fuel != null) {
                energyPerUnitOfFuel = EnergyPerUnitOfFuel(energy, fuel.target, ref warningFlags);

                if (energyPerUnitOfFuel > 0f) {
                    fuelUsagePerSecondPerBuilding = energyUsage <= 0f ? 0f : energyUsage / (energyPerUnitOfFuel * energy.effectivity);
                }
                else {
                    fuelUsagePerSecondPerBuilding = 0;
                    warningFlags |= WarningFlags.FuelDoesNotProvideEnergy;
                }
            }
            else {
                fuelUsagePerSecondPerBuilding = energyUsage;
                warningFlags |= WarningFlags.FuelNotSpecified;
                energy ??= new EntityEnergy { type = EntityEnergyType.Void };
            }

            if (row.hasUnacceptedFuelSet) {
                warningFlags |= WarningFlags.FuelSetNotAccepted;
            }

            // Special case for generators
            if (recipe.target.flags.HasFlags(RecipeFlags.ScaleProductionWithPower) && energyPerUnitOfFuel > 0 && entity.target.energy.type != EntityEnergyType.Void) {
                if (energyUsage == 0) {
                    fuelUsagePerSecondPerBuilding = energy.FuelConsumptionLimit(entity.quality);
                    recipeTime = 1f / (energy.FuelConsumptionLimit(entity.quality) * energyPerUnitOfFuel * energy.effectivity);
                }
                else {
                    recipeTime = 1f / energyUsage;
                }
            }

            bool isMining = recipe.target.flags.HasFlags(RecipeFlags.UsesMiningProductivity);
            activeEffects = new ModuleEffects();

            if (isMining) {
                productivity += Project.current.settings.miningProductivity;
            }
            else if (recipe.target is Technology) {
                productivity += Project.current.settings.researchProductivity;
            }
            else if (recipe.target is Recipe actualRecipe) {
                Dictionary<Technology, int> levels = Project.current.settings.productivityTechnologyLevels;
                foreach ((Technology productivityTechnology, float changePerLevel) in actualRecipe.technologyProductivity) {
                    if (!levels.TryGetValue(productivityTechnology, out int productivityTechLevel)) {
                        continue;
                    }

                    productivity += changePerLevel * productivityTechLevel;
                }
            }

            if (entity.target is EntityReactor reactor && reactor.reactorNeighborBonus > 0f) {
                productivity += reactor.reactorNeighborBonus * Project.current.settings.GetReactorBonusMultiplier();
                warningFlags |= WarningFlags.ReactorsNeighborsFromPrefs;
            }

            if (entity.target.factorioType == "solar-panel") {
                warningFlags |= WarningFlags.AssumesNauvisSolarRatio;
            }
            else if (entity.target.factorioType == "lightning-attractor") {
                warningFlags |= WarningFlags.AssumesFulgoraAndModel;
            }
            else if (entity.target.factorioType == "asteroid-collector") {
                warningFlags |= WarningFlags.AsteroidCollectionNotModelled;
            }

            if (entity.target.allowedEffects != AllowedEffects.None && entity.target.allowedModuleCategories is not []) {
                row.GetModulesInfo((recipeTime, fuelUsagePerSecondPerBuilding), entity.target, ref activeEffects, modules);
            }

            if (activeEffects.qualityMod > 0) {
                if (recipe.target.products.All(i => i.goods is Fluid || i.goods == Database.science.target) || recipe.quality.nextQuality == null
                    || !Milestones.Instance.IsAccessibleWithCurrentMilestones(recipe.quality.nextQuality)) {

                    // All recipe products are fluids/science, or the next quality is nonexistent/inaccessible. You don't need quality modules
                    warningFlags |= WarningFlags.UselessQuality;
                }
            }

            activeEffects.productivity += productivity;
            activeEffects.speed += speed;
            activeEffects.consumption += consumption;
            activeEffects.quality += entity.target.effectReceiver.baseEffect.quality;

            if (recipe.target is Recipe { maximumProductivity: float maxProd } && activeEffects.productivity > maxProd) {
                warningFlags |= WarningFlags.ExcessProductivity;
                activeEffects.productivity = maxProd;
            }

            if (row.linkRoot.effectiveSurface.CraftingSurface is { } surface) {
                if (recipe.target is Recipe { craftingSurfaces: { } surfaces } && !surfaces.Contains(surface)) {
                    warningFlags |= WarningFlags.RecipeNotAllowed;
                }
                else if (recipe.target is { sourceEntity.factorioType: "asteroid-chunk" }) {
                    if (surface.factorioType is not "surface") {
                        warningFlags |= WarningFlags.RecipeNotAllowed;
                    }
                }
                else if (recipe.target is { sourceEntity.spawnLocations: { } spawns } && !spawns.Contains(surface)) {
                    warningFlags |= WarningFlags.RecipeNotAllowed;
                }

                if (row.entity?.target.buildSurfaces is { } buildSurfaces && !buildSurfaces.Contains(surface)) {
                    warningFlags |= WarningFlags.EntityNotAllowed;
                }
            }

            recipeTime /= activeEffects.speedMod;
            fuelUsagePerSecondPerBuilding *= activeEffects.energyUsageMod;

            if (energy.drain > 0f) {
                fuelUsagePerSecondPerBuilding += energy.drain / energyPerUnitOfFuel;
            }

            if (fuelUsagePerSecondPerBuilding > energy.FuelConsumptionLimit(entity.quality)) {
                recipeTime *= fuelUsagePerSecondPerBuilding / energy.FuelConsumptionLimit(entity.quality);
                fuelUsagePerSecondPerBuilding = energy.FuelConsumptionLimit(entity.quality);
                warningFlags |= WarningFlags.FuelUsageInputLimited;
            }
        }

        return new RecipeParameters(recipeTime, fuelUsagePerSecondPerBuilding, warningFlags, activeEffects, modules);
    }

    /// <summary>
    /// Returns the energy that an entity with this <paramref name="energy"/> source gets from one unit of the <paramref name="fuel"/>, and adds
    /// the warnings about the fuel to <paramref name="warningFlags"/>.
    /// </summary>
    internal static float EnergyPerUnitOfFuel(EntityEnergy energy, Goods fuel, ref WarningFlags warningFlags) {
        Fluid? fluid = fuel.fluid;
        float energyPerUnitOfFuel = fuel.fuelValue;

        if (energy.type == EntityEnergyType.FluidHeat) {
            if (fluid == null) {
                warningFlags |= WarningFlags.FuelWithTemperatureNotLinked;
            }
            else {
                int temperature = fluid.temperature;

                if (temperature > energy.workingTemperature.max) {
                    temperature = energy.workingTemperature.max;
                    warningFlags |= WarningFlags.FuelTemperatureExceedsMaximum;
                }

                float heatCap = fluid.heatCapacity;
                energyPerUnitOfFuel = (temperature - energy.workingTemperature.min) * heatCap;
            }
        }

        if (fluid != null && !energy.acceptedTemperature.Contains(fluid.temperature)) {
            warningFlags |= WarningFlags.FuelDoesNotProvideEnergy;
        }

        return energyPerUnitOfFuel;
    }
}
