using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Google.OrTools.LinearSolver;
using Yafc.I18n;

namespace Yafc.Model;

public struct ProductionTableFlow(IObjectWithQuality<Goods> goods, float amount, IProductionLink? link) {
    public IObjectWithQuality<Goods> goods = goods;
    public float amount = amount;
    public IProductionLink? link = link;
}

[DeserializeWithNonPublicConstructor]
public sealed partial class ProductionTable : ProjectPageContents, IComparer<ProductionTableFlow>, IElementGroup<RecipeRow> {
    private ProductionTable rootTable => owner is RecipeRow row ? row.owner.rootTable : this;
    [SkipSerialization] public Dictionary<IObjectWithQuality<Goods>, IProductionLink> linkMap { get; } = [];
    List<RecipeRow> IElementGroup<RecipeRow>.elements => recipes;
    [NoUndo]
    public bool expanded { get; set; } = true;
    /// <summary>
    /// Gets the serialized links in this production table, both those created explicitly by the user and those created automatically when adding
    /// a production or consumption recipe.
    /// </summary>
    public List<ProductionLink> links { get; } = [];
    /// <summary>
    /// Gets all links in this production table, containing both <see cref="links"/> and <see cref="implicitLinks"/>.
    /// </summary>
    public IEnumerable<IProductionLink> allLinks => links.UnionBy(implicitLinks, l => l.goods);
    /// <summary>
    /// Gets the implicit links in this production table, created to link quality science pack production to the corresponding
    /// <see cref="ScienceDecomposition"/> recipes.
    /// </summary>
    internal List<IProductionLink> implicitLinks { get; } = [];
    public List<RecipeRow> recipes { get; } = [];
    public ProductionTableFlow[] flow { get; private set; } = [];
    public ModuleFillerParameters? modules { get; } // If you add a setter for this, ensure it calls RecipeRow.ModuleFillerParametersChanging().
    public bool containsDesiredProducts { get; private set; }

    /// <summary>
    /// Gets or sets the surface explicitly selected by this table, if any.
    /// </summary>
    public SelectedSurface selectedSurface { get; set; } = new();
    /// <summary>
    /// Gets the effective surface for this table, considering the ancestors' <see cref="selectedSurface"/>s if the current table doesn't have one.
    /// </summary>
    public SelectedSurface effectiveSurface => selectedSurface.planet == null && owner is RecipeRow row ? row.owner.effectiveSurface : selectedSurface;

    /// <summary>
    /// Gets or sets whether the range analysis mode is on for this sheet. Only the value of the root table is used. In this mode each desired
    /// product of the root table is an output chest that may be full (its amount is <see cref="ProductionLink.rangeMin"/>) or requesting (its
    /// <see cref="ProductionLink.amount"/>), fixed building counts are ignored, and <see cref="rangeAnalysis"/> looks for combinations of full
    /// chests that the sheet cannot balance. It is not saved and not recorded in the undo history.
    /// The mode is always off while the page is in a <see cref="PageGroup"/>, but the page keeps the value for when it leaves the group.
    /// </summary>
    [SkipSerialization]
    public bool rangeAnalysisEnabled {
        get => field && owner is not ProjectPage { group: not null };
        set {
            if (field != value) {
                field = value;
                (owner as ProjectPage)?.SetToRecalculate();
            }
        }
    }

    /// <summary>
    /// Gets the range analysis of this sheet, or <see langword="null"/> if it has not run since the sheet was loaded. Only the root table has one.
    /// </summary>
    [SkipSerialization] public RangeAnalysis? rangeAnalysis { get; private set; }

    /// <summary>
    /// Gets the chest scenario that the sheet shows instead of the nominal state (all chests requesting), or <see langword="null"/>. Only the root
    /// table uses it. It is not saved and not recorded in the undo history.
    /// </summary>
    [SkipSerialization] public ChestScenario? scenario { get; private set; }

    /// <summary>
    /// The scenarios that the player viewed, the most recent first. The analysis checks them first, so the player keeps working on scenarios
    /// they know. Only the root table uses it; it is not saved.
    /// </summary>
    [SkipSerialization] public IReadOnlyList<ChestScenario> scenarioHistory => history;

    private readonly List<ChestScenario> history = [];

    /// <summary>
    /// The base scenario whose imbalances the last solve marked, if it showed the base scenario.
    /// </summary>
    private ChestScenario? solvedBase;

    /// <summary>How many viewed scenarios <see cref="scenarioHistory"/> keeps.</summary>
    private const int ScenarioHistoryLength = 10;

    /// <summary>
    /// Returns the amount of a link in the state that the sheet shows: in a <see cref="scenario"/>, a full chest has its minimum.
    /// </summary>
    public float ShownAmount(IProductionLink link)
        => link is ProductionLink productionLink && rootTable.scenario?.IsFull(productionLink) == true ? productionLink.rangeMin : link.amount;

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="link"/> goes to an output chest: a desired product of this table in the range analysis mode.
    /// </summary>
    public bool IsChest(ProductionLink link) => rangeAnalysisEnabled && link.owner == this && link.amount > 0;

    /// <summary>
    /// Gets the desired products of this table whose chests can be full: their minimum is below their amount.
    /// </summary>
    public IEnumerable<ProductionLink> VariableChests() => links.Where(l => IsChest(l) && l.rangeMin < l.amount);

    /// <summary>
    /// Shows the nominal state (all chests requesting) instead of the <see cref="scenario"/>.
    /// </summary>
    public void ShowNominal() => SetScenario(null);

    /// <summary>
    /// Shows the scenario in which the chest of <paramref name="chest"/> is full if it requests in the shown state, or requests if it is full.
    /// The other chests stay as they are.
    /// </summary>
    public void ShowChestToggled(ProductionLink chest) {
        HashSet<ProductionLink> full = [.. scenario?.fullChests ?? []];

        if (!full.Remove(chest)) {
            _ = full.Add(chest);
        }

        ShowFullChests(full);
    }

    /// <summary>
    /// Shows the scenario in which only the chest of <paramref name="chest"/> requests: all other chests are full.
    /// </summary>
    public void ShowChestAlone(ProductionLink chest) => ShowFullChests(VariableChests().Where(l => l != chest));

    /// <summary>
    /// Shows the scenario in which the chests of <paramref name="fullChests"/> are full, or the nominal state if there are none.
    /// </summary>
    private void ShowFullChests(IEnumerable<ProductionLink> fullChests) {
        if (ScenarioWithFullChests(fullChests) is ChestScenario newScenario) {
            ShowScenario(newScenario);
        }
        else {
            ShowNominal();
        }
    }

    /// <summary>
    /// Returns a new scenario with the current chest amounts, in which those of <paramref name="fullChests"/> that can be full are full, or
    /// <see langword="null"/> if none of them can.
    /// </summary>
    private ChestScenario? ScenarioWithFullChests(IEnumerable<ProductionLink> fullChests) {
        HashSet<ProductionLink> variable = [.. VariableChests()];
        List<ProductionLink> full = [.. fullChests.Where(variable.Contains)];

        return full.Count == 0 ? null : new ChestScenario(full, links.Where(IsChest).Select(l => (l, l.rangeMin, l.amount)), []);
    }

    /// <summary>
    /// Returns <paramref name="old"/> after the player edited the chests: the same chests are full, with their new amounts, except those that
    /// can no longer be full; <see langword="null"/> if none is left. The unbalanced links belong to the old amounts, so they are dropped.
    /// </summary>
    private ChestScenario? WithCurrentChests(ChestScenario old) => old.IsStale() ? ScenarioWithFullChests(old.fullChests) : old;

    /// <summary>
    /// Shows a chest scenario instead of the nominal state, and adds it to the <see cref="scenarioHistory"/>.
    /// </summary>
    public void ShowScenario(ChestScenario newScenario) {
        _ = history.RemoveAll(newScenario.SameState);
        history.Insert(0, newScenario);

        if (history.Count > ScenarioHistoryLength) {
            history.RemoveAt(history.Count - 1);
        }

        SetScenario(newScenario);
    }

    private void SetScenario(ChestScenario? newScenario) {
        if (newScenario != scenario) {
            scenario = newScenario;
            (owner as ProjectPage)?.SetToRecalculate();
        }
    }

    /// <summary>
    /// Shows a witness of the <see cref="rangeAnalysis"/>, as the link of the banner does, and remembers it as the witness that the player viewed
    /// (<see cref="RangeAnalysis.viewedWitness"/>). A witness without full chests is the base scenario: the sheet shows the nominal state.
    /// </summary>
    public void ShowWitness(ChestScenario witness) {
        if (witness.fullChests.Count == 0) {
            ShowNominal();
        }
        else {
            ShowScenario(witness);
        }

        rangeAnalysis?.viewedWitness = witness;
    }

    /// <summary>
    /// Replaces the shown scenario with its evaluation by the <see cref="rangeAnalysis"/>, if the sheet still shows it: with the unbalanced links
    /// if it is unbalanced, or without them if it is balanced.
    /// </summary>
    internal void ApplyScenarioEvaluation(ChestScenario? evaluated) {
        if (evaluated is { analysed: true } && scenario?.SameState(evaluated) == true) {
            SetScenario(evaluated);
        }
    }

    /// <summary>
    /// Returns the base scenario as the <see cref="rangeAnalysis"/> describes it, with its imbalances if it is unbalanced, or
    /// <see langword="null"/> if the analysis does not describe it yet.
    /// </summary>
    public ChestScenario? AnalysedBaseScenario() {
        ChestScenario? witness = rangeAnalysis?.viewedWitness ?? rangeAnalysis?.finishedResult?.witness;

        return rangeAnalysis?.finishedResult?.baseScenario ?? (witness?.fullChests.Count == 0 ? witness : null);
    }

    /// <summary>
    /// Solves the sheet again if it shows the base scenario, and the <see cref="rangeAnalysis"/> now describes it with other imbalances than the
    /// last solve marked.
    /// </summary>
    internal void ApplyBaseEvaluation() {
        ChestScenario? analysed = AnalysedBaseScenario();

        if (scenario == null && !(sameImbalances(analysed?.imbalances, solvedBase?.imbalances)
            && sameImbalances(analysed?.solveImbalances, solvedBase?.solveImbalances))) {

            (owner as ProjectPage)?.SetToRecalculate();
        }

        static bool sameImbalances(IReadOnlyList<RangeImbalance>? a, IReadOnlyList<RangeImbalance>? b) => (a ?? []).SequenceEqual(b ?? []);
    }

    // For deserialization
    private ProductionTable(ModelObject owner) : base(owner) {
        if (owner is not RecipeRow) {
            modules = new ModuleFillerParameters(this);
        }
    }

    // For the ProjectPage constructor
    public ProductionTable(ProjectPage owner) : base(owner) => modules = new ModuleFillerParameters(this);

    // For creating nested tables
    public ProductionTable(RecipeRow owner) : base(owner) { }

    protected internal override void ThisChanged(bool visualOnly) {
        RebuildLinkMap();
        if (owner is ProjectPage page) {
            page.ContentChanged(visualOnly);
        }
        else if (owner is RecipeRow recipe) {
            recipe.ThisChanged(visualOnly);
        }
    }

    public void RebuildLinkMap() {
        linkMap.Clear();

        foreach (var link in allLinks) {
            linkMap[link.goods] = link;
        }
    }

    /// <summary>
    /// Prepares this <see cref="ProductionTable"/>, its header recipe (if not the root table), and its children for the solver.
    /// </summary>
    /// <param name="allRecipes">A list to be populated with all recipes (both implicit and explicit) in this production table. When
    /// <see cref="ModelObject{TOwner}.owner"/> is a <see cref="RecipeRow"/>, it is processed as part of this table.</param>
    /// <param name="allLinks">A list to be populated with all links (both implicit and explicit) in this production table.</param>
    /// <param name="extraLinks">A collection to be populated with all implicit links created for this production table, for use when recipes
    /// search for quality science pack links or other implicit links.</param>
    /// <returns>A tuple containing (1) the normal science packs links for science recipes at this or a deeper level, and (2) the quality science
    /// packs produced at this or a deeper level, but not linked.</returns>
    private (Dictionary<Goods, IProductionLink> linkedConsumption, HashSet<IObjectWithQuality<Goods>> unlinkedProduction)
        Setup(List<ISolverRow> allRecipes, List<IProductionLink> allLinks,
            Dictionary<(ProductionTable, IObjectWithQuality<Goods>), IProductionLink> extraLinks) {

        containsDesiredProducts = false;
        implicitLinks.Clear();
        RebuildLinkMap();

        // Science packs need special treatment:
        // If the normal pack is consumed by research at this or a deeper level,
        //   and unlinked quality packs are produced at this or a deeper level,
        //   and there is a normal science pack link at this level,
        // then create recipes decomposing the quality science packs,
        //   and links for the quality packs.
        // These track which science packs match the "if" condition:
        Dictionary<Goods, IProductionLink> linkedConsumption = [], locallyLinkedConsumption = [];
        HashSet<IObjectWithQuality<Goods>> unlinkedProduction = [], locallyLinkedGoods = [];

        foreach (var link in this.allLinks) {
            if (link.amount != 0f) {
                containsDesiredProducts = true;
            }

            allLinks.Add(link);
            link.capturedRecipes.Clear();
            locallyLinkedGoods.Add(link.goods);
        }

        IEnumerable<RecipeRow> recipes = this.recipes;
        if (owner is RecipeRow include) {
            recipes = recipes.Prepend(include);
        }

        foreach (var recipe in recipes) {
            if (!recipe.enabled) {
                ClearDisabledRecipeContents(recipe);
                continue;
            }

            recipe.parameters = RecipeParameters.CalculateParameters(recipe);

            recipe.hierarchyEnabled = true;
            if (recipe.subgroup != null && recipe != owner) {
                // This recipe is the header for a nested table. Analyze it with its children, instead of with its siblings.
                var (nestedConsumption, nestedProduction) = recipe.subgroup.Setup(allRecipes, allLinks, extraLinks);
                foreach (var (goods, link) in nestedConsumption) {
                    linkedConsumption[goods] = link;
                }
                unlinkedProduction.UnionWith(nestedProduction);
            }
            else if (recipe.recipe != null) {
                // The header recipe for this table, and all recipes that are not part of a nested table.
                GenuineRecipe column = new(recipe, extraLinks);
                allRecipes.Add(column);
                recipe.AddFuelConversions(column, allRecipes, allLinks);

                if (recipe.recipe.Is<Technology>()) {
                    foreach (Ingredient scienceIngredient in recipe.recipe.target.ingredients) {
                        if (Database.allSciencePacks.Contains(scienceIngredient.goods)
                            && recipe.FindLink(scienceIngredient.goods.With(Quality.Normal), out var link)) {

                            locallyLinkedConsumption[scienceIngredient.goods] = link;
                        }
                    }
                }

                foreach (var product in recipe.ProductsForSolver) {
                    if (Database.allSciencePacks.Contains(product.Goods.target)) {
                        unlinkedProduction.Add(product.Goods);
                    }
                }
            }
        }

        foreach (var (goods, link) in locallyLinkedConsumption) {
            // The local (normal quality) link overrides any nested links, regardless of walk order
            linkedConsumption[goods] = link;
        }

        // Remove quality packs that were unlinked in nested tables but are now linked.
        unlinkedProduction.RemoveWhere(locallyLinkedGoods.Contains);

        foreach (var (goods, link) in linkedConsumption) {
            // If the link is at the current level,
            if (link.owner == this) {
                foreach (var quality in Database.qualities.all) {
                    IObjectWithQuality<Goods> pack = goods.With(quality);
                    // and there is unlinked production here or anywhere deeper: (This test only succeeds for non-normal qualities)
                    if (unlinkedProduction.Remove(pack)) { // Remove the quality pack, since it's about to be linked,
                        // and create the decomposition.
                        ImplicitLink implicitLink = new(pack, this, (ProductionLink)link);
                        allLinks.Add(implicitLink);
                        extraLinks[(this, pack)] = implicitLink;
                        implicitLinks.Add(implicitLink);
                        linkMap[pack] = implicitLink;
                        allRecipes.Add(new ScienceDecomposition(goods, quality, link, implicitLink));
                    }
                }
            }
        }

        return (linkedConsumption, unlinkedProduction);
    }

    private static void ClearDisabledRecipeContents(RecipeRow recipe) {
        recipe.recipesPerSecond = 0;
        recipe.ClearFuelConversions();
        recipe.parameters = RecipeParameters.Empty;
        recipe.hierarchyEnabled = false;
        var subgroup = recipe.subgroup;

        if (subgroup != null) {
            subgroup.flow = [];

            foreach (var link in subgroup.allLinks) {
                link.flags = 0;
                link.linkFlow = 0;
            }
            foreach (var sub in subgroup.recipes) {
                ClearDisabledRecipeContents(sub);
            }
        }
    }

    public bool Search(SearchQuery query) {
        bool hasMatch = false;

        foreach (var recipe in recipes) {
            recipe.visible = false;

            if (recipe.subgroup != null && recipe.subgroup.Search(query)) {
                goto match;
            }

            if (recipe.recipe.Match(query) || recipe.fuels.Any(f => f.Match(query)) || (recipe.entity?.target).Match(query)) {
                goto match;
            }

            foreach (var ingr in recipe.Ingredients) {
                if (ingr.Goods.Match(query)) {
                    goto match;
                }
            }

            foreach (var product in recipe.Products) {
                if (product.Goods.Match(query)) {
                    goto match;
                }
            }

            continue; // no match;
match:
            hasMatch = true;
            recipe.visible = true;
        }

        if (hasMatch) {
            return true;
        }

        foreach (var link in allLinks) {
            if (link.goods.Match(query)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Add a recipe or technology to this table, and configure the crafter and fuel to reasonable values.
    /// </summary>
    /// <param name="recipe">The recipe or technology to add.</param>
    /// <param name="ingredientVariantComparer">The comparer to use when deciding which fluid variants to use.</param>
    /// <param name="selectedFuel">If not <see langword="null"/>, this method will select a crafter or lab that can use this fuel, assuming such an entity exists.
    /// For example, if the selected fuel is coal, the recipe will be configured with a burner assembler/lab if any are available.</param>
    /// <param name="spentFuel"></param>
    public void AddRecipe(IObjectWithQuality<RecipeOrTechnology> recipe, IComparer<Goods> ingredientVariantComparer,
        IObjectWithQuality<Goods>? selectedFuel = null, IObjectWithQuality<Goods>? spentFuel = null) {

        RecipeRow recipeRow = new RecipeRow(this, recipe);
        this.RecordUndo().recipes.Add(recipeRow);
        EntityCrafter? selectedFuelCrafter = GetSelectedFuelCrafter(recipe.target, selectedFuel);
        EntityCrafter? spentFuelRecipeCrafter = GetSpentFuelCrafter(recipe.target, spentFuel);

        recipeRow.entity = (selectedFuelCrafter ?? spentFuelRecipeCrafter ?? recipe.target.crafters.AutoSelect(DataUtils.FavoriteCrafter)).With(Quality.Normal);

        if (recipeRow.entity != null) {
            if ((GetSelectedFuel(selectedFuel, recipeRow) ?? GetFuelForSpentFuel(spentFuel, recipeRow)) is IObjectWithQuality<Goods> fuel) {
                recipeRow.fuel = fuel;
            }
            else {
                recipeRow.SetDefaultFuels();
            }
        }

        foreach (RecipeRowIngredient ingredient in recipeRow.Ingredients) {
            List<Fluid>? variants = ingredient.Goods?.target.fluid?.variants;
            if (variants != null) {
                _ = recipeRow.variants.Add(variants.AutoSelect(ingredientVariantComparer)!); // null-forgiving: variants is never empty, and AutoSelect never returns null from a non-empty collection (of non-null items).
            }
        }

        recipeRow.AutoApplyModuleTemplate(Project.current.sharedModuleTemplates);
        recipeRow.AutoApplySingleCategoryModule();
    }

    /// <summary>
    /// Add the recipe row in a share string to this table. Nothing is added if the string does not contain a row, or if the row would be blank because
    /// its recipe does not exist in this project.
    /// </summary>
    /// <param name="shareString">The text to load, which does not need to be a valid share string.</param>
    /// <param name="collector">Receives all problems that occurred while loading the row.</param>
    /// <param name="index">The index to insert the row at, or <see langword="null"/> to add it to the end of this table.</param>
    /// <returns>The added row, or <see langword="null"/> if nothing was added.</returns>
    public RecipeRow? PasteRecipeRow(string shareString, ErrorCollector collector, int? index = null) {
        RecipeRow? row = ShareString.Decode<RecipeRow>(shareString, this, collector);

        if (row is { recipe: null, subgroup: null, description: null, icon: null }) {
            collector.Error(LSs.ProductionTablePasteRowMissingRecipe, ErrorSeverity.Critical);
            return null;
        }

        if (row != null) {
            this.RecordUndo().recipes.Insert(index ?? recipes.Count, row);
        }

        return row;
    }

    private static EntityCrafter? GetSelectedFuelCrafter(RecipeOrTechnology recipe, IObjectWithQuality<Goods>? selectedFuel) =>
        selectedFuel?.target.fuelFor.OfType<EntityCrafter>()
            .Where(e => e.recipes.Contains(recipe))
            .AutoSelect(DataUtils.FavoriteCrafter);

    private static EntityCrafter? GetSpentFuelCrafter(RecipeOrTechnology recipe, IObjectWithQuality<Goods>? spentFuel) {
        if (spentFuel is null) {
            return null;
        }

        return recipe.crafters
            .Where(c => c.energy.fuels.OfType<Item>().Any(e => e.fuelResult == spentFuel.target))
            .AutoSelect(DataUtils.FavoriteCrafter);
    }

    private static IObjectWithQuality<Goods>? GetFuelForSpentFuel(IObjectWithQuality<Goods>? spentFuel, [NotNull] RecipeRow recipeRow) {
        if (spentFuel is null) {
            return null;
        }

        return recipeRow.entity?.target.energy.fuels.Where(e => spentFuel.target.miscSources.Contains(e))
            .AutoSelect(DataUtils.FavoriteFuel).With(spentFuel.quality);
    }

    private static IObjectWithQuality<Goods>? GetSelectedFuel(IObjectWithQuality<Goods>? selectedFuel, [NotNull] RecipeRow recipeRow) =>
        // Skipping AutoSelect since there will only be one result at most.
        recipeRow.entity?.target.energy?.fuels.FirstOrDefault(e => e == selectedFuel?.target)?.With(selectedFuel!.quality);

    /// <summary>
    /// Get all <see cref="RecipeRow"/>s contained in this <see cref="ProductionTable"/>, in a depth-first ordering. (The same as in the UI when all nested tables are expanded.)
    /// </summary>
    /// <param name="skip">Filter out all these recipes and do not step into their childeren.</param>
    public IEnumerable<RecipeRow> GetAllRecipes(ProductionTable? skip = null) => this == skip ? [] : recipes
        .SelectMany<RecipeRow, RecipeRow>(row => [row, .. row?.subgroup?.GetAllRecipes(skip) ?? []]);

    private static void AddFlow(RecipeRow recipe, Dictionary<IObjectWithQuality<Goods>, (double prod, double cons)> summer) {
        foreach (var product in recipe.Products) {
            _ = summer.TryGetValue(product.Goods!, out var prev); // Null-forgiving: recipe is always enabled, so products are never blank.
            double amount = product.Amount;
            prev.prod += amount;
            summer[product.Goods!] = prev;
        }

        foreach (var ingredient in recipe.Ingredients) {
            var linkedGoods = ingredient.Goods;

            if (linkedGoods is not null) {
                _ = summer.TryGetValue(linkedGoods, out var prev);
                prev.cons += ingredient.Amount;
                summer[linkedGoods] = prev;
            }
            else {
                Debug.WriteLine("linkedGoods should not have been null here.");
            }
        }

        if (!float.IsNaN(recipe.parameters.fuelUsagePerSecondPerBuilding)) {
            foreach ((IObjectWithQuality<Goods>? fuel, float fuelUsage, _, _) in recipe.FuelsInformation) {
                if (fuel != null) {
                    _ = summer.TryGetValue(fuel, out (double prod, double cons) prev);
                    prev.cons += fuelUsage;
                    summer[fuel] = prev;
                }
            }
        }
    }

    private void CalculateFlow(RecipeRow? include) {
        Dictionary<IObjectWithQuality<Goods>, (double prod, double cons)> flowDict = [];

        if (include != null) {
            AddFlow(include, flowDict);
        }

        foreach (var recipe in recipes) {
            if (!recipe.enabled) {
                continue;
            }

            if (recipe.subgroup != null) {
                recipe.subgroup.CalculateFlow(recipe);
                foreach (var elem in recipe.subgroup.flow) {
                    _ = flowDict.TryGetValue(elem.goods, out var prev);

                    if (elem.amount > 0f) {
                        prev.prod += elem.amount;
                    }
                    else {
                        prev.cons -= elem.amount;
                    }

                    flowDict[elem.goods] = prev;
                }
            }
            else {
                AddFlow(recipe, flowDict);
            }
        }

        foreach (IProductionLink link in allLinks) {
            (double prod, double cons) flowParams;

            if (!link.flags.HasFlagAny(ProductionLink.Flags.LinkNotMatched)) {
                _ = flowDict.Remove(link.goods, out flowParams);
            }
            else {
                _ = flowDict.TryGetValue(link.goods, out flowParams);
                if (Math.Abs(flowParams.prod - flowParams.cons) > 1e-8f && FindParentLink(link.goods, out IProductionLink? parent)) {
                    parent.flags |= ProductionLink.Flags.ChildNotMatched | ProductionLink.Flags.LinkNotMatched;
                }
            }

            link.linkFlow = (float)flowParams.prod;
        }

        ProductionTableFlow[] flowArr = new ProductionTableFlow[flowDict.Count];
        int index = 0;

        foreach (var (k, (prod, cons)) in flowDict) {
            _ = FindLink(k, out var link);
            flowArr[index++] = new ProductionTableFlow(k, (float)(prod - cons), link);
        }

        Array.Sort(flowArr, 0, flowArr.Length, this);
        flow = [.. flowArr.Where(shouldBeReported)];

        bool shouldBeReported(ProductionTableFlow flow) {
            // Check low-throughput (< 1/hr) goods to see if they have production or consumption outside this table.

            if (MathF.Abs(flow.amount) > 1 / 3600f || !FindLink(flow.goods, out IProductionLink? l) || l is not ProductionLink link
                || owner is not RecipeRow parent || link.flags != ProductionLink.Flags.HasProductionAndConsumption || link.amount != 0) {

                return true;
            }

            HashSet<RecipeRow> recipes = [.. GetAllRecipes(), parent];
            foreach (ISolverRow row in link.capturedRecipes) {
                if (row.RecipeRow is not RecipeRow recipe || (!recipes.Contains(recipe) && recipe.DetermineFlow(flow.goods) != 0)) {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// Add the coefficient for the recipe (the <paramref name="column"/> of the <paramref name="model"/>) and the link to the <paramref name="model"/>,
    /// and store the recipe to the production link.
    /// </summary>
    /// <param name="amount">The production (positive) or consumption (negative) of one run of the recipe.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AddLinkCoefficient(SolverModel model, IProductionLink link, int column, ISolverRow recipe, float amount) {
        _ = link.capturedRecipes.Add(recipe);
        model.AddCoefficient(link.solverIndex, column, amount);
    }

    /// <summary>
    /// Prepares this table, and the tables nested in it, for solving, and creates the <see cref="SolverModel"/> that describes the problem. This updates
    /// the recipe rows and links with the information that does not depend on the solution, so it must be called on the model thread.
    /// </summary>
    internal SolverModel BuildSolverModel() {
        List<ISolverRow> allRecipes = [];
        List<IProductionLink> allLinks = [];
        Setup(allRecipes, allLinks, []);
        UpdateScenarios();
        SolverModel model = CreateSolverModel(allRecipes, allLinks, rangeAnalysisEnabled);

        foreach (ProductionLink link in links.Where(IsChest)) {
            model.chests.Add(new SolverModel.Chest(((IProductionLink)link).solverIndex, link.rangeMin, link.amount, link));
        }

        return model;
    }

    /// <summary>
    /// Updates the shown and the viewed scenarios after an edit, or forgets them if the range analysis mode is off.
    /// </summary>
    private void UpdateScenarios() {
        if (!rangeAnalysisEnabled) {
            scenario = null;
            history.Clear();

            return;
        }

        // An edit never switches the view: after an edit of the chests, the shown and the viewed scenarios keep their full chests,
        // with the new amounts.
        if (scenario != null) {
            scenario = WithCurrentChests(scenario);
        }

        List<ChestScenario> viewed = [];

        foreach (ChestScenario old in history) {
            if (WithCurrentChests(old) is ChestScenario current && !viewed.Exists(current.SameState)) {
                viewed.Add(current.SameState(scenario) ? scenario! : current); // null-forgiving: SameState(null) is false.
            }
        }

        history.Clear();
        history.AddRange(viewed);
    }

    /// <summary>
    /// Creates the <see cref="SolverModel"/> of the recipes and links that <see cref="Setup"/> collected, and updates the links with the
    /// recipes that use them. A link without production or without consumption does not constrain the solution, and is removed if nothing
    /// refers to it anymore.
    /// </summary>
    /// <param name="ignoreFixedBuildings">If <see langword="true"/>, the fixed building counts do not fix the rates of the recipes.</param>
    private static SolverModel CreateSolverModel(List<ISolverRow> allRecipes, List<IProductionLink> allLinks, bool ignoreFixedBuildings) {
        SolverModel model = new(allRecipes, allLinks);

        for (int i = 0; i < allRecipes.Count; i++) {
            var recipe = allRecipes[i];
            model.columnNames[i] = recipe.SolverName;

            if (recipe.fixedBuildings > 0f && !ignoreFixedBuildings) {
                model.fixedRecipesPerSecond[i] = (double)recipe.fixedBuildings / recipe.parameters.recipeTime;
            }
        }

        for (int i = 0; i < allLinks.Count; i++) {
            var link = allLinks[i];
            // In a scenario, a full chest has its minimum amount. Its link keeps the flags of the nominal amount, so it stays a constraint even
            // when the minimum is 0, and it is not removed below.
            float amount = link.owner?.ShownAmount(link) ?? link.amount;
            model.rowMin[i] = link.algorithm == LinkAlgorithm.AllowOverConsumption ? double.NegativeInfinity : amount;
            model.rowMax[i] = link.algorithm == LinkAlgorithm.AllowOverProduction ? double.PositiveInfinity : amount;
            model.rowNames[i] = link.goods.QualityName() + "_recipe";
            link.solverIndex = i;
            link.flags = link.amount > 0 ? ProductionLink.Flags.HasConsumption : link.amount < 0 ? ProductionLink.Flags.HasProduction : 0;
        }

        for (int i = 0; i < allRecipes.Count; i++) {
            var recipe = allRecipes[i];
            var links = recipe.links;

            foreach (var product in recipe.ProductsForSolver) {
                if (product.Amount <= 0f) {
                    continue;
                }

                if (recipe.FindLink(product.Goods, out var link)) {
                    link.flags |= ProductionLink.Flags.HasProduction;
                    AddLinkCoefficient(model, link, i, recipe, product.Amount);
                }

                links.products[product.LinkIndex, product.Goods.quality] = link;
            }

            foreach (var ingredient in recipe.IngredientsForSolver) {
                if (recipe.FindLink(ingredient.Goods, out var link)) {
                    link.flags |= ProductionLink.Flags.HasConsumption;
                    AddLinkCoefficient(model, link, i, recipe, -ingredient.Amount);
                }

                links.ingredients[ingredient.LinkIndex] = link;
            }

            links.fuel = null;

            if (recipe.fuel != null) {
                float fuelAmount = recipe.parameters.fuelUsagePerSecondPerRecipe;

                if (recipe.FindLink(recipe.fuel, out var link)) {
                    links.fuel = link;
                    link.flags |= ProductionLink.Flags.HasConsumption;
                    AddLinkCoefficient(model, link, i, recipe, -fuelAmount);
                }
            }

            if (recipe.fuelEnergy is (IProductionLink energyLink, float energyAmount)) {
                energyLink.flags |= energyAmount > 0 ? ProductionLink.Flags.HasProduction : ProductionLink.Flags.HasConsumption;
                AddLinkCoefficient(model, energyLink, i, recipe, energyAmount);
            }
        }

        // The costs of the fuel conversions depend on the links of the fuels, which the loop above finds.
        for (int i = 0; i < allRecipes.Count; i++) {
            model.columnCosts[i] = allRecipes[i].BaseCost;
        }

        foreach (var link in allLinks) {
            link.notMatchedFlow = 0f;

            if (!link.flags.HasFlags(ProductionLink.Flags.HasProductionAndConsumption)) {
                // A link of a group is not saved, so there is nothing to remove.
                if (link.owner is ProductionTable owner && !link.flags.HasFlagAny(ProductionLink.Flags.HasProductionAndConsumption)
                    && !owner.HasDisabledRecipeReferencing(link.goods)) {

                    _ = owner.RecordUndo(true).links.Remove((link as ProductionLink)!); // null-forgiving: removing null from a non-null collection is a no-op.
                    owner.RebuildLinkMap();
                }

                link.flags |= ProductionLink.Flags.LinkNotMatched;
                // remove link constraints
                model.rowMin[link.solverIndex] = double.NegativeInfinity;
                model.rowMax[link.solverIndex] = double.PositiveInfinity;
            }
        }

        AddImportCosts(model);

        return model;
    }

    /// <summary>
    /// Adds the cost of the goods that the recipes import to the costs of the recipes, so that a recipe that imports intermediate goods does not
    /// look cheaper than one that makes them. The goods of a link that does not constrain them, or of no link, are imported. A link that allows
    /// overconsumption imports what its producers do not make, so its producers save that cost.
    /// A recipe pays only for the net amount of each goods, including its fuel, so it does not pay for the ingredients that it gives back.
    /// </summary>
    private static void AddImportCosts(SolverModel model) {
        for (int i = 0; i < model.recipes.Count; i++) {
            ISolverRow recipe = model.recipes[i];
            Dictionary<IObjectWithQuality<Goods>, float> netConsumption = [];

            // The only ingredient of a FuelConversion is a fuel of its row.
            if (recipe is not FuelConversion || paysForFuel(recipe)) {
                foreach (SolverIngredient ingredient in recipe.IngredientsForSolver) {
                    netConsumption[ingredient.Goods] = netConsumption.GetValueOrDefault(ingredient.Goods) + ingredient.Amount;
                }
            }

            foreach (SolverProduct product in recipe.ProductsForSolver) {
                netConsumption[product.Goods] = netConsumption.GetValueOrDefault(product.Goods) - product.Amount;
            }

            if (recipe.fuel != null && paysForFuel(recipe)) {
                netConsumption[recipe.fuel] = netConsumption.GetValueOrDefault(recipe.fuel) + recipe.parameters.fuelUsagePerSecondPerRecipe;
            }

            foreach ((IObjectWithQuality<Goods> goods, float amount) in netConsumption) {
                if (!recipe.FindLink(goods, out IProductionLink? link) || !isConstraint(link)) {
                    model.columnCosts[i] += Math.Max(0f, amount) * price(goods);
                }
                else if (link.algorithm == LinkAlgorithm.AllowOverConsumption) {
                    // Not clamped at 0: the producers save the cost of what they make.
                    model.columnCosts[i] += amount * price(goods);
                }
            }
        }

        static bool isConstraint(IProductionLink link) => link.flags.HasFlags(ProductionLink.Flags.HasProductionAndConsumption);

        // A negative cost would reward imports, so a recipe that voids imported goods could run without limit. Goods that cannot be
        // automated have an infinite cost.
        static float price(IObjectWithQuality<Goods> goods) {
            float cost = goods.target.Cost();

            return float.IsFinite(cost) && cost > 0 ? cost : 0;
        }

        // The cost of a recipe that pays the flat price for its energy already includes the energy, so paying for its fuel would count
        // the energy twice.
        static bool paysForFuel(ISolverRow recipe)
            => recipe.RecipeRow?.recipe?.target is not Recipe r || CostAnalysis.Instance.recipeCostBreakdown[r].EnergyCost <= 0;
    }

    public override async Task<string?> Solve(ProjectPage page) {
        SolverModel model = BuildSolverModel();

        if (rangeAnalysisEnabled) {
            rangeAnalysis ??= new RangeAnalysis();
            rangeAnalysis.Update(RangeModel.Create(model), this, page);
        }
        else {
            rangeAnalysis?.Stop();
        }

        // The scenario may change on the model thread while this solve runs in the background. The base scenario has the imbalances that the
        // analysis describes; after an edit, Update has forgotten the old ones.
        ChestScenario? builtScenario = scenario ?? AnalysedBaseScenario();
        solvedBase = scenario == null ? builtScenario : null;

        if (builtScenario != null) {
            // Allow the imbalances of the banner, so that the sheet shows them instead of accepting a small one within its tolerance, or
            // describing it by other links in the diagnostics of an infeasible solve.
            foreach (RangeImbalance imbalance in builtScenario.solveImbalances) {
                if (FindSameLink(model.links, imbalance.link) is IProductionLink link) {
                    model.rowAllowedImbalance[link.solverIndex] = imbalance.amount;
                }
            }
        }

        await page.owner.modelThreadSwitcher.SwitchToBackground();

        SolverModel.Solution solution = model.Solve();

        // Everything below updates the model, so it runs on the foreground thread, whether or not the solver needed the infeasibility diagnostics.
        await page.owner.modelThreadSwitcher.SwitchToForeground();

        // The page joined a group during this solve, and the group solves it now.
        if (page.group != null) {
            return page.modelError;
        }

        return ApplySolution(model, solution, builtScenario, out string? error) ? FinishSolve(error) : error;
    }

    /// <summary>
    /// Updates the recipes and links of <paramref name="model"/> with its <paramref name="solution"/>.
    /// </summary>
    /// <param name="builtScenario">The scenario that the model was built for, if any.</param>
    /// <param name="error">The error to report for every page of the model, or <see langword="null"/>.</param>
    /// <returns><see langword="false"/> if there is no solution, so nothing was updated.</returns>
    internal static bool ApplySolution(SolverModel model, SolverModel.Solution solution, ChestScenario? builtScenario, out string? error) {
        if (!solution.hasSolution) {
            error = solution.status switch {
                Solver.ResultStatus.INFEASIBLE => LSs.ProductionTableNoSolutionAndNoDeadlocks,
                Solver.ResultStatus.ABNORMAL => LSs.ProductionTableNumericalErrors,
                _ => LSs.ProductionTableUnexpectedError.L(solution.status),
            };

            return false;
        }

        if (solution.diagnosticsRan) {
            ApplyInfeasibilityDiagnostics(model, solution);
        }

        if (builtScenario != null) {
            // The solve allowed these imbalances (rowAllowedImbalance), so it does not report them itself.
            ApplyScenarioImbalances(model, builtScenario);
        }

        for (int i = 0; i < model.links.Count; i++) {
            IProductionLink link = model.links[i];
            Solver.BasisStatus basisStatus = solution.rowBasisStatus[i];

            if ((basisStatus == Solver.BasisStatus.BASIC || basisStatus == Solver.BasisStatus.FREE) && (link.notMatchedFlow != 0 || link.algorithm != LinkAlgorithm.Match)) {
                link.flags |= ProductionLink.Flags.LinkNotMatched;
            }
        }

        for (int i = 0; i < model.recipes.Count; i++) {
            model.recipes[i].recipesPerSecond = solution.recipesPerSecond[i];
        }

        // If the solve ignored the recipe costs, every result is unreliable.
        error = !solution.diagnosticsRan ? null : solution.costsIgnored ? LSs.ProductionTableCostsIgnored : LSs.ProductionTableLeastImbalance;

        return true;
    }

    /// <summary>
    /// Updates this root table after <see cref="ApplySolution"/> updated its recipes and links, and returns the error to report for its page.
    /// </summary>
    /// <param name="modelError">The error that <see cref="ApplySolution"/> returned.</param>
    internal string? FinishSolve(string? modelError) {
        bool builtCountExceeded = CheckBuiltCountExceeded();

        CalculateFlow(null);

        // A model without an exact solution matters more than the built buildings.
        return modelError ?? (builtCountExceeded ? LSs.ProductionTableRequiresMoreBuildings : null);
    }

    /// <summary>
    /// Updates the links and recipe rows with the likely reason the <paramref name="model"/> had no solution without the slack variables.
    /// </summary>
    private static void ApplyInfeasibilityDiagnostics(SolverModel model, SolverModel.Solution solution) {
        List<IProductionLink> allLinks = model.links;
        List<IProductionLink> linkList = [];

        for (int i = 0; i < allLinks.Count; i++) {
            if (solution.positiveSlack[i] is double posSlack) {
                linkList.Add(allLinks[i]);
                allLinks[i].notMatchedFlow += (float)posSlack;
            }

            if (solution.negativeSlack[i] is double negSlack) {
                linkList.Add(allLinks[i]);
                allLinks[i].notMatchedFlow -= (float)negSlack;
            }
        }

        MarkNotMatchedLinks(model, linkList);
    }

    /// <summary>
    /// In an unbalanced scenario of the range analysis, marks the links that the analysis found unbalanced, like
    /// <see cref="ApplyInfeasibilityDiagnostics"/> does.
    /// </summary>
    private static void ApplyScenarioImbalances(SolverModel model, ChestScenario scenario) {
        List<IProductionLink> linkList = [];

        foreach (RangeImbalance imbalance in scenario.imbalances) {
            if (FindSameLink(model.links, imbalance.link) is IProductionLink link) {
                // Added to what the infeasibility diagnostics found, if the solve needed them in addition to the allowed imbalance.
                link.notMatchedFlow += imbalance.amount;
                linkList.Add(link);
            }
        }

        MarkNotMatchedLinks(model, linkList);
    }

    /// <summary>
    /// Flags the links of <paramref name="linkList"/> with a non-zero <see cref="IProductionLink.notMatchedFlow"/> as not matched, and adds the
    /// matching warnings to the recipes that use them and to the recipes of the nested tables that contain them.
    /// </summary>
    private static void MarkNotMatchedLinks(SolverModel model, List<IProductionLink> linkList) {
        foreach (IProductionLink link in linkList) {
            if (link.notMatchedFlow == 0f) {
                continue;
            }

            link.flags |= ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched;
            RecipeRow? ownerRecipe = link.owner?.owner as RecipeRow;

            while (ownerRecipe != null) {
                if (link.notMatchedFlow > 0f) {
                    ownerRecipe.parameters.warningFlags |= WarningFlags.OverproductionRequired;
                }
                else {
                    ownerRecipe.parameters.warningFlags |= WarningFlags.DeadlockCandidate;
                }

                ownerRecipe = ownerRecipe.owner.owner as RecipeRow;
            }
        }

        foreach (ISolverRow recipe in model.recipes) {
            FindAllRecipeLinks(recipe, linkList, linkList);

            foreach (IProductionLink link in linkList) {
                if (link.flags.HasFlags(ProductionLink.Flags.LinkRecursiveNotMatched)) {
                    if (link.notMatchedFlow > 0f) {
                        recipe.parameters.warningFlags |= WarningFlags.OverproductionRequired;
                    }
                    else {
                        recipe.parameters.warningFlags |= WarningFlags.DeadlockCandidate;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Search the disabled recipes in this table and see if any of them produce or consume <paramref name="goods"/>. If they do, the corresponding <see cref="ProductionLink"/> should not be deleted.
    /// </summary>
    /// <param name="goods">The <see cref="Goods"/> that might have its link removed.</param>
    /// <returns><see langword="true"/> if the link should be preserved, or <see langword="false"/> if it is ok to delete the link.</returns>
    private bool HasDisabledRecipeReferencing(IObjectWithQuality<Goods> goods)
        => GetAllRecipes().Any(row => !row.hierarchyEnabled
        && (row.fuels.Contains(goods)
        || (row.recipe?.target.ingredients.Any(i => i.goods == goods.target) ?? false)
        || (row.recipe?.target.products.Any(p => p.goods == goods.target) ?? false)));

    private bool CheckBuiltCountExceeded() {
        bool builtCountExceeded = false;

        for (int i = 0; i < recipes.Count; i++) {
            var recipe = recipes[i];

            if (recipe.buildingCount > recipe.builtBuildings) {
                recipe.parameters.warningFlags |= WarningFlags.ExceedsBuiltCount;
                builtCountExceeded = true;
            }
            else if (recipe.subgroup != null) {
                if (recipe.subgroup.CheckBuiltCountExceeded()) {
                    recipe.parameters.warningFlags |= WarningFlags.ExceedsBuiltCount;
                    builtCountExceeded = true;
                }
            }
        }

        return builtCountExceeded;
    }

    private static void FindAllRecipeLinks(ISolverRow recipe, List<IProductionLink> sources, List<IProductionLink> targets) {
        sources.Clear();
        targets.Clear();

        foreach (var link in recipe.links.products) {
            if (link != null) {
                targets.Add(link);
            }
        }

        foreach (var link in recipe.links.ingredients) {
            if (link != null) {
                sources.Add(link);
            }
        }

        if (recipe.links.fuel != null) {
            sources.Add(recipe.links.fuel);
        }

        if (recipe.fuelEnergy is (IProductionLink energyLink, float energyAmount)) {
            (energyAmount > 0 ? targets : sources).Add(energyLink);
        }
    }

    internal static (List<IProductionLink> merges, List<IProductionLink> splits) GetInfeasibilityCandidates(List<ISolverRow> recipes) {
        Graph<IProductionLink> graph = new Graph<IProductionLink>();
        List<IProductionLink> sources = [];
        List<IProductionLink> targets = [];
        List<IProductionLink> splits = [];

        foreach (var recipe in recipes) {
            FindAllRecipeLinks(recipe, sources, targets);

            foreach (var src in sources) {
                foreach (var tgt in targets) {
                    graph.Connect(src, tgt);
                }
            }

            if (targets.Count > 1) {
                splits.AddRange(targets);
            }
        }

        var loops = graph.MergeStrongConnectedComponents();
        sources.Clear();

        foreach (var possibleLoop in loops) {
            if (possibleLoop.userData.list != null) {
                var list = possibleLoop.userData.list;
                var last = list[^1];
                sources.Add(last);

                for (int i = 0; i < list.Length - 1; i++) {
                    for (int j = i + 2; j < list.Length; j++) {
                        if (graph.HasConnection(list[i], list[j])) {
                            sources.Add(list[i]);
                            break;
                        }
                    }
                }
            }
        }

        // Several recipes can make the same linked products.
        return (sources, [.. splits.Distinct()]);
    }

    /// <summary>
    /// Finds the link of <paramref name="goods"/> that the recipes of this table use: the link of this table, or of the closest table that contains
    /// it, or of the group of the page.
    /// </summary>
    public bool FindLink(IObjectWithQuality<Goods> goods, [MaybeNullWhen(false)] out IProductionLink link) {
        if (goods == null) {
            link = null;
            return false;
        }

        return linkMap.TryGetValue(goods, out link) || FindParentLink(goods, out link);
    }

    /// <summary>
    /// Finds the link of <paramref name="goods"/> outside this table: the link of the closest table that contains it, or of the group of the page.
    /// </summary>
    private bool FindParentLink(IObjectWithQuality<Goods> goods, [MaybeNullWhen(false)] out IProductionLink link) {
        switch (owner) {
            case RecipeRow row:
                return row.owner.FindLink(goods, out link);
            case ProjectPage { group: PageGroup group }:
                return group.FindLink(goods, out link);
            default:
                link = null;
                return false;
        }
    }

    public int Compare(ProductionTableFlow x, ProductionTableFlow y) {
        float amt1 = x.goods.target.fluid != null ? x.amount / 50f : x.amount;
        float amt2 = y.goods.target.fluid != null ? y.amount / 50f : y.amount;

        return amt1.CompareTo(amt2);
    }

    /// <summary>
    /// Returns <see langword="true"/> if this table (including its parent recipe, if applicable) contains the specified recipe at the specified quality.
    /// </summary>
    public bool Contains(IObjectWithQuality<RecipeOrTechnology> obj) {
        if (owner is RecipeRow { recipe: IObjectWithQuality<RecipeOrTechnology> recipe } && recipe == obj) {
            return true;
        }
        return recipes.Any(r => r.recipe == obj);
    }

    /// <summary>
    /// Returns <see langword="true"/> if this table (including its parent recipe, if applicable) contains the specified recipe at any quality.
    /// </summary>
    /// <remarks>This is most commonly used for deciding whether to draw a green checkmark.</remarks>
    public bool Contains(RecipeOrTechnology obj) {
        if (owner is RecipeRow { recipe.target: RecipeOrTechnology recipe } && recipe == obj) {
            return true;
        }
        return recipes.Any(r => r.recipe?.target == obj);
    }

    /// <summary>
    /// Returns <see langword="true"/> if the specified recipe appears at the specified quality anywhere on this table's <see cref="ProjectPage"/>.
    /// </summary>
    public bool ContainsAnywhere(IObjectWithQuality<RecipeOrTechnology> obj) => rootTable.GetAllRecipes().Any(r => r.recipe == obj);

    /// <summary>
    /// Returns <see langword="true"/> if the specified recipe appears at any quality anywhere on this table's <see cref="ProjectPage"/>.
    /// </summary>
    /// <remarks>This is most commonly used for deciding whether to draw a yellow checkmark.</remarks>
    public bool ContainsAnywhere(RecipeOrTechnology obj) => rootTable.GetAllRecipes().Any(r => r.recipe?.target == obj);

    public bool CreateLink(IObjectWithQuality<Goods> goods) {
        if (linkMap.GetValueOrDefault(goods) is ProductionLink || !goods.target.isLinkable) {
            return false;
        }

        ProductionLink link = new(this, goods.target.With(goods.quality));
        this.RecordUndo().links.Add(link);
        linkMap[link.goods] = link;
        return true;
    }
}
