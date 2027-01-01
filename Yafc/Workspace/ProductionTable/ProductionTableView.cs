using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SDL2;
using Yafc.Blueprints;
using Yafc.Core;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;
using Yafc.Windows;

namespace Yafc;

public partial class ProductionTableView : ProjectPageView<ProductionTable> {
    private readonly FlatHierarchy<RecipeRow, ProductionTable> flatHierarchyBuilder;
    private readonly RecipeRowFocusManager _focusManager = new();
    // The rows that show all their fuels, not only the burned ones.
    private readonly HashSet<RecipeRow> _rowsShowingAllFuels = [];

    // The size of the elements in the grids of goods.
    private const float ElementWidth = 3f;
    private const float ElementSpacing = 1f;
    private const float GoodsDropdownWidth = 25f;

    /// <summary>
    /// Setting a building or fuel for all recipes counts as this many more uses of it in the order of the selection lists, no
    /// matter how many recipes it changes.
    /// </summary>
    private const int MassSetUseWeight = 10;

    public override void SetModel(ProjectPage? page) {
        _focusManager.Clear();
        // Keep the rows of the other pages, but not those of a closed project.
        _ = _rowsShowingAllFuels.RemoveWhere(r => r.GetRoot() != Project.current);
        base.SetModel(page);
    }

    public ProductionTableView() {
        DataGrid<RecipeRow> grid = new DataGrid<RecipeRow>(new RecipePadColumn(this), new RecipeColumn(this), new EntityColumn(this),
            new IngredientsColumn(this), new ProductsColumn(this), new ModulesColumn(this));

        flatHierarchyBuilder = new FlatHierarchy<RecipeRow, ProductionTable>(grid, BuildSummary,
            LSs.ProductionTableNestedGroup);
    }

    /// <param name="widthStorage">If not <see langword="null"/>, names an instance property in <see cref="Preferences"/> that will be used to store the width of this column.
    /// If the current value of the property is out of range, the initial width will be <paramref name="initialWidth"/>.</param>
    private abstract class ProductionTableDataColumn(ProductionTableView view, string header, float initialWidth, float minWidth = 0, float maxWidth = 0, bool hasMenu = true, string? widthStorage = null)
        : TextDataColumn<RecipeRow>(header, initialWidth, minWidth, maxWidth, hasMenu, widthStorage) {

        protected readonly ProductionTableView view = view;
    }

    private class RecipePadColumn(ProductionTableView view) : ProductionTableDataColumn(view, "", 3f, hasMenu: false) {
        public override void BuildHeader(ImGui gui) => view.BuildRangeAnalysisButton(gui);

        public override void BuildElement(ImGui gui, RecipeRow row) {
            gui.allocator = RectAllocator.Center;
            gui.spacing = 0f;

            if (row.subgroup != null) {
                if (gui.BuildButton(row.subgroup.expanded ? Icon.ChevronDown : Icon.ChevronRight)) {
                    if (InputSystem.Instance.control) {
                        toggleAll(!row.subgroup.expanded, view.model);
                    }
                    else {
                        row.subgroup.RecordChange().expanded = !row.subgroup.expanded;
                    }

                    view.flatHierarchyBuilder.SetData(view.model);
                }
            }

            if (row.warningFlags != 0) {
                bool isWarning = row.warningFlags > WarningFlags.MaximumForMessage;
                bool isError = row.warningFlags > WarningFlags.MaximumForWarning;
                ButtonEvent evt;

                if (isError) {
                    evt = gui.BuildIconButton(Icon.Error, SchemeColor.Background, SchemeColor.Error);
                }
                else if (isWarning) {
                    evt = gui.BuildIconButton(Icon.Warning, SchemeColor.Background, SchemeColor.WarningAlt);
                }
                else {
                    using (gui.EnterGroup(ImGuiUtils.DefaultIconPadding)) {
                        gui.BuildIcon(Icon.Help);
                    }

                    evt = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.Grey);
                }

                if (evt == ButtonEvent.MouseOver) {
                    gui.ShowTooltip(g => {
                        if (isError) {
                            g.boxColor = SchemeColor.Error;
                            g.textColor = SchemeColor.ErrorText;
                        }
                        else if (isWarning) {
                            g.boxColor = SchemeColor.WarningAlt;
                            g.textColor = SchemeColor.WarningText;
                        }
                        foreach (var (flag, key) in WarningsMeaning) {
                            if ((row.warningFlags & flag) != 0) {
                                g.BuildText(key, TextBlockDisplayStyle.WrappedText);
                            }
                        }
                    });
                }
                else if (evt == ButtonEvent.Click) {
                    if (row.warningFlags.HasFlag(WarningFlags.FuelSetNotAccepted)) {
                        FuelSetsScreen.Show(row.fuelSet);
                    }
                    else if (row.warningFlags.HasFlag(WarningFlags.ReactorsNeighborsFromPrefs)) {
                        PreferencesScreen.ShowGeneral();
                    }
                    else if (row.warningFlags.HasFlag(WarningFlags.UselessQuality)) {
                        MainScreen.Instance.ShowPseudoScreen(new MilestonesPanel());
                    }
                    else if (row.warningFlags.HasFlag(WarningFlags.ExcessProductivity)) {
                        PreferencesScreen.ShowProgression();
                    }
                }
            }
            else {
                if (row.tag != 0) {
                    BuildRowMarker(gui, row);
                }
            }

            static void toggleAll(bool state, ProductionTable table) {
                foreach (var subgroup in table.recipes.Select(r => r.subgroup).WhereNotNull()) {
                    subgroup.RecordChange().expanded = state;
                    toggleAll(state, subgroup);
                }
            }
        }

        private static void BuildRowMarker(ImGui gui, RecipeRow row) {
            int markerId = row.tag;

            if (markerId < 0 || markerId >= tagIcons.Length) {
                markerId = 0;
            }

            var (icon, color) = tagIcons[markerId];
            gui.BuildIcon(icon, color: color);

            if (gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.BackgroundAlt)) {
                gui.ShowDropDown(imGui => DrawRecipeTagSelect(imGui, row));
            }
        }
    }

    private class RecipeColumn(ProductionTableView view) : ProductionTableDataColumn(view, LSs.ProductionTableHeaderRecipe, 13f, 13f, 30f, widthStorage: nameof(Preferences.recipeColumnWidth)) {
        private bool canPasteFromMenu;

        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            gui.spacing = 0.5f;
            IFactorioObjectWrapper? display = (IFactorioObjectWrapper?)recipe.recipe ?? recipe.icon;
            ObjectTooltipOptions tooltip = new() { Hide = recipe.recipe == null };

            switch (gui.BuildFactorioObjectButton(display, ButtonDisplayStyle.ProductionTableUnscaled, tooltip)) {
                case Click.Left:
                    bool canPaste = recipe.subgroup != null && RecipeRowClipboard.CanPaste();

                    gui.ShowDropDown(delegate (ImGui imgui) {
                        DrawRecipeTagSelect(imgui, recipe);

                        if (recipe.subgroup != null && imgui.BuildSurfaceButton(recipe.subgroup.effectiveSurface, LSs.ProductionTableCraftHeader)
                            && imgui.CloseDropdown()) {

                            SelectSurfaceScreen.Show(recipe.subgroup.effectiveSurface, LSs.ClearChildSurfaceSelection,
                                result => recipe.subgroup.RecordUndo().selectedSurface = result);
                        }

                        if (recipe.recipe == null && imgui.BuildButton(LSs.EditPageProperties) && imgui.CloseDropdown()) {
                            HeaderRowSettingsPanel.Show(recipe);
                        }

                        if (recipe.subgroup == null && imgui.BuildButton(LSs.ProductionTableCreateNested) && imgui.CloseDropdown()) {
                            recipe.RecordUndo().subgroup = new ProductionTable(recipe);
                        }

                        if (recipe.subgroup != null && imgui.BuildButton(LSs.ProductionTableAddNestedProduct) && imgui.CloseDropdown()) {
                            AddDesiredProductAtLevel(recipe.subgroup);
                        }

                        if (recipe.subgroup != null) {
                            BuildRecipeButtons(imgui, recipe.subgroup);
                        }

                        if (recipe.subgroup != null && imgui.BuildButton(LSs.ProductionTableUnpackNested).WithTooltip(imgui, recipe.subgroup.expanded ? LSs.ProductionTableShortcutRightClick : LSs.ProductionTableShortcutExpandAndRightClick) && imgui.CloseDropdown()) {
                            unpackNestedTable();
                        }

                        if (recipe.subgroup != null && imgui.BuildButton(LSs.ShoppingList) && imgui.CloseDropdown()) {
                            view.BuildShoppingList(recipe);
                        }

                        if (imgui.BuildButton(LSs.ProductionTableCopyRow)
                            .WithTooltip(imgui, LSs.ProductionTableCopyRowHint.L(ImGuiUtils.ScanToString(SDL.SDL_Scancode.SDL_SCANCODE_C)))
                            && imgui.CloseDropdown()) {

                            view.CopyRecipe(recipe);
                        }

                        if (imgui.BuildButton(LSs.ProductionTableCutRow)
                            .WithTooltip(imgui, LSs.ProductionTableCutRowHint.L(ImGuiUtils.ScanToString(SDL.SDL_Scancode.SDL_SCANCODE_X)))
                            && imgui.CloseDropdown()) {

                            view.CutRecipe(recipe);
                        }

                        if (recipe.subgroup != null) {
                            BuildPasteButton(imgui, recipe.subgroup, canPaste);
                        }

                        if (recipe.recipe != null && imgui.BuildCheckBox(LSs.ProductionTableShowTotalIo, recipe.showTotalIO, out bool newShowTotalIO)) {
                            recipe.RecordUndo().showTotalIO = newShowTotalIO;
                        }

                        if (imgui.BuildCheckBox(LSs.Enabled, recipe.enabled, out bool newEnabled)) {
                            recipe.RecordUndo().enabled = newEnabled;
                        }

                        if (recipe.recipe != null) {
                            BuildFavorites(imgui, recipe.recipe.target, LSs.AddRecipeToFavorites);
                        }

                        if (recipe.subgroup != null && imgui.BuildRedButton(LSs.ProductionTableDeleteNested).WithTooltip(imgui, recipe.subgroup.expanded ? LSs.ProductionTableShortcutCollapseAndRightClick : LSs.ProductionTableShortcutRightClick) && imgui.CloseDropdown()) {
                            view.RemoveRecipe(recipe);
                        }

                        if (recipe.subgroup == null && imgui.BuildRedButton(LSs.ProductionTableDeleteRecipe).WithTooltip(imgui, LSs.ProductionTableShortcutRightClick) && imgui.CloseDropdown()) {
                            view.RemoveRecipe(recipe);
                        }
                    }, 25);
                    break;
                case Click.Right when recipe.subgroup?.expanded ?? false: // With expanded subgroup
                    unpackNestedTable();
                    break;
                case Click.Right: // With collapsed or no subgroup
                    view.RemoveRecipe(recipe);
                    break;
            }

            if (!recipe.enabled) {
                gui.textColor = SchemeColor.BackgroundTextFaint;
            }
            else if (view.flatHierarchyBuilder.nextRowIsHighlighted) {
                gui.textColor = view.flatHierarchyBuilder.nextRowTextColor;
            }
            else {
                gui.textColor = recipe.hierarchyEnabled ? SchemeColor.BackgroundText : SchemeColor.BackgroundTextFaint;
            }

            gui.BuildText(recipe.recipe?.target.locName ?? recipe.description, recipe.recipe != null || recipe.isOverviewMode ? TextBlockDisplayStyle.WrappedText : TextBlockDisplayStyle.Default());

            void unpackNestedTable() {
                var evacuate = recipe.subgroup.recipes;
                _ = recipe.subgroup.RecordUndo();
                recipe.RecordUndo().subgroup = null;
                int index = recipe.owner.recipes.IndexOf(recipe);

                foreach (var evacRecipe in evacuate) {
                    evacRecipe.SetOwner(recipe.owner);
                }

                recipe.owner.RecordUndo().recipes.InsertRange(index + 1, evacuate);
            }
        }

        private static void RemoveZeroRecipes(ProductionTable productionTable) {
            _ = productionTable.RecordUndo().recipes.RemoveAll(x => x.subgroup == null && x.recipesPerSecond == 0);

            foreach (var recipe in productionTable.recipes) {
                if (recipe.subgroup != null) {
                    RemoveZeroRecipes(recipe.subgroup);
                }
            }
        }

        protected override void MenuOpening() => canPasteFromMenu = RecipeRowClipboard.CanPaste();

        public override void BuildMenu(ImGui gui) {
            var model = view.model;

            BuildRecipeButtons(gui, model);

            if (gui.BuildButton(LSs.ProductionTableRemoveZeroBuildingRecipes) && gui.CloseDropdown()) {
                RemoveZeroRecipes(model);
            }

            BuildPasteButton(gui, model, canPasteFromMenu);
            gui.BuildText(LSs.ProductionTableExportToBlueprint, TextBlockDisplayStyle.WrappedText);
            using (gui.EnterRow()) {
                gui.BuildText(LSs.ExportBlueprintAmountPer);

                if (gui.BuildLink(LSs.ExportBlueprintAmountPerSecond) && gui.CloseDropdown()) {
                    ExportIo(1f);
                }

                if (gui.BuildLink(LSs.ExportBlueprintAmountPerMinute) && gui.CloseDropdown()) {
                    ExportIo(60f);
                }

                if (gui.BuildLink(LSs.ExportBlueprintAmountPerHour) && gui.CloseDropdown()) {
                    ExportIo(3600f);
                }
            }

            if (gui.BuildRedButton(LSs.ProductionTableClearRecipes) && gui.CloseDropdown()) {
                view._focusManager.Clear();
                model.RecordUndo().recipes.Clear();
            }

            if (InputSystem.Instance.control && gui.BuildButton(LSs.ProductionTableAddAllRecipes) && gui.CloseDropdown()) {
                foreach (var recipe in Database.recipes.all) {
                    if (!recipe.IsAccessible()) {
                        continue;
                    }

                    foreach (var ingredient in recipe.ingredients) {
                        if (ingredient.goods.production.Length == 0) {
                            // 'goto' is a readable way to break out of a nested loop.
                            // See https://stackoverflow.com/questions/324831/breaking-out-of-a-nested-loop
                            goto goodsHaveNoProduction;
                        }
                    }

                    foreach (var quality in Database.qualities.all) {
                        foreach (var product in recipe.products) {
                            view.RebuildIf(model.CreateLink(product.goods.With(quality)));
                        }

                        model.AddRecipe(recipe.With(quality), DefaultVariantOrdering);
                    }
goodsHaveNoProduction:;
                }
            }
        }

        /// <summary>
        /// Build the "Add raw recipe" and "Add table header" buttons and handle their clicks.
        /// </summary>
        /// <param name="table">The table that will receive the new recipes or technologies, if any are selected</param>
        private static void BuildRecipeButtons(ImGui gui, ProductionTable table) {
            if (gui.BuildButton(LSs.ProductionTableAddRawRecipe).WithTooltip(gui, LSs.ProductionTableAddTechnologyHint) && gui.CloseDropdown()) {
                if (InputSystem.Instance.control) {
                    SelectMultiObjectPanel.Select(Database.technologies.all, new(LSs.ProductionTableAddTechnology, Multiple: true,
                        Checkmark: table.Contains, YellowMark: table.ContainsAnywhere),
                        r => table.AddRecipe(r.With(Quality.Normal), DefaultVariantOrdering));
                }
                else {
                    SelectMultiObjectPanel.SelectWithQuality(Database.recipes.explorable, new(LSs.ProductionTableAddRawRecipe, Multiple: true,
                        Checkmark: table.Contains, YellowMark: table.ContainsAnywhere, SelectedQuality: Quality.Normal),
                        r => table.AddRecipe(r, DefaultVariantOrdering));
                }
            }

            if (gui.BuildButton(LSs.ProductionTableAddTableHeader) && gui.CloseDropdown()) {
                HeaderRowSettingsPanel.Show(null, (description, icon) => {
                    RecipeRow newRow = new(table, null) {
                        description = description,
                        icon = icon,
                    };
                    newRow.subgroup = new(newRow);
                    table.RecordUndo().recipes.Add(newRow);
                });
            }
        }

        /// <summary>
        /// Build the "Paste" button and handle its click.
        /// </summary>
        /// <param name="table">The table that will receive the pasted row</param>
        /// <param name="canPaste">If <see langword="true"/>, there was a recipe row on the clipboard when the menu was opened, so the button is active</param>
        private void BuildPasteButton(ImGui gui, ProductionTable table, bool canPaste) {
            if (gui.BuildButton(LSs.ProductionTablePasteRow, active: canPaste)
                .WithTooltip(gui, LSs.ProductionTablePasteRowHint.L(ImGuiUtils.ScanToString(SDL.SDL_Scancode.SDL_SCANCODE_V)))
                && gui.CloseDropdown()) {

                view.PasteRecipe(table);
            }
        }

        private void ExportIo(float multiplier) {
            List<(IObjectWithQuality<Goods>, int)> goods = [];
            foreach (var link in view.model.allLinks) {
                int rounded = MathUtils.Round(link.amount * multiplier);

                if (rounded == 0) {
                    continue;
                }

                goods.Add((link.goods, rounded));
            }

            foreach (var flow in view.model.flow) {
                int rounded = MathUtils.Round(flow.amount * multiplier);

                if (rounded == 0) {
                    continue;
                }

                goods.Add((flow.goods, rounded));
            }
            _ = SDL.SDL_SetClipboardText(BlueprintUtilities.ExportConstantCombinators(
                view.projectPage!.name, // null-forgiving: An active view always has an active page.
                goods,
                format: BlueprintClipboardContext.RequestedFormat));
        }
    }

    private class EntityColumn(ProductionTableView view) : ProductionTableDataColumn(view, LSs.ProductionTableHeaderEntity, ColumnWidth) {
        // The building and two fuels; more fuels wrap to the next line.
        private const int ElementsPerRow = 3;
        // Wider than the space between the elements, to separate the fuels from the ingredients.
        private const float RightMargin = 1.5f * ElementSpacing;
        private const float ColumnWidth = (ElementsPerRow * ElementWidth) + ((ElementsPerRow - 1) * ElementSpacing) + RightMargin;

        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            if (recipe.isOverviewMode || recipe.recipe is null) {
                return;
            }

            Click click;
            // The building and its fuels are spaced like the goods of the other columns.
            using ImGuiUtils.InlineGridBuilder grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing, ElementsPerRow);
            grid.Next();

            using (gui.EnterGroup(default, RectAllocator.Stretch, spacing: 0f)) {
                if (recipe is { fixedBuildings: > 0, fixedFuel: false, fixedIngredient: null, fixedProduct: null, hierarchyEnabled: true }) {
                    DisplayAmount amount = recipe.fixedBuildings;
                    GoodsWithAmountEvent evt = gui.BuildFactorioObjectWithEditableAmount(recipe.entity, amount, ButtonDisplayStyle.ProductionTableUnscaled,
                        setKeyboardFocus: view._focusManager.ConsumeFocus(recipe, RecipeRowFocusTarget.FixedCount));

                    if (evt == GoodsWithAmountEvent.TextEditing && amount.Value >= 0) {
                        recipe.RecordUndo().fixedBuildings = amount.Value;
                    }

                    click = (Click)evt;
                }
                else {
                    click = gui.BuildFactorioObjectWithAmount(recipe.entity, recipe.buildingCount, ButtonDisplayStyle.ProductionTableUnscaled);
                }

                if (recipe.builtBuildings != null) {
                    DisplayAmount amount = recipe.builtBuildings.Value;

                    if (gui.BuildFloatInput(amount, TextBoxDisplayStyle.FactorioObjectInput with { ColorGroup = SchemeColorGroup.Grey }, view._focusManager.ConsumeFocus(recipe, RecipeRowFocusTarget.BuiltCount))
                        && amount.Value >= 0) {

                        recipe.RecordUndo().builtBuildings = (int)amount.Value;
                    }
                }
            }

            if (recipe.recipe?.target.crafters.Length is null or 0) {
                // ignore all clicks
            }
            else if (click == Click.Left) {
                ShowEntityDropdown(gui, recipe, view._focusManager);
            }
            else if (click == Click.Right) {
                // null-forgiving: We know recipe.recipe.crafters is not empty, so AutoSelect can't return null.
                EntityCrafter favoriteCrafter = recipe.recipe.target.crafters.AutoSelect(DataUtils.FavoriteCrafter)!;

                if (favoriteCrafter != null && recipe.entity?.target != favoriteCrafter) {
                    _ = recipe.RecordUndo();
                    recipe.entity = favoriteCrafter.With(recipe.entity?.quality ?? Quality.MaxAccessible);

                    recipe.UpdateFuelsForEntity();
                }
                else if (recipe.fixedBuildings > 0) {
                    recipe.RecordUndo().fixedBuildings = 0;
                    // Clear the keyboard focus: If we hide and then recreate the edit box without removing the focus, the UI system will restore the old value.
                    // (If the focus was on a text box we aren't hiding, other code also removes the focus.)
                    // To observe (prior to this fix), add a fixed or built count with a non-default value, clear it with right-click, and then click the "Set ... building count" button again.
                    // The old behavior is that the non-default value is restored.
                    InputSystem.Instance.currentKeyboardFocus?.FocusChanged(false);
                }
                else if (recipe.builtBuildings != null) {
                    recipe.RecordUndo().builtBuildings = null;
                    // Clear the keyboard focus: as above
                    InputSystem.Instance.currentKeyboardFocus?.FocusChanged(false);
                }
            }

            if (recipe.fuel != Database.voidEnergy || recipe.entity == null || recipe.entity.target.energy.type != EntityEnergyType.Void) {
                IReadOnlyList<RecipeRowIngredient> burnedFuels = recipe.BurnedFuelsInformation;
                bool showAllFuels = view._rowsShowingAllFuels.Contains(recipe);

                // All fuels keep the order of the row, so that an icon does not move when the row starts or stops burning its fuel.
                IEnumerable<RecipeRowIngredient> shownFuels = showAllFuels ? recipe.FuelsInformation : burnedFuels;

                foreach ((IObjectWithQuality<Goods>? fuel, float fuelAmount, ProductionLink? fuelLink, _) in shownFuels) {
                    grid.Next();
                    view.BuildGoodsIcon(gui, fuel, fuelLink, fuelAmount, ProductDropdownType.Fuel, recipe, recipe.linkRoot, HintLocations.OnProducingRecipes);
                }

                RecipeRowIngredient[] otherFuels = [.. recipe.FuelsInformation.Where(f => !burnedFuels.Any(b => b.Goods == f.Goods))];

                if (otherFuels.Length > 0) {
                    // As high as the last fuel with its amount.
                    float height = gui.lastRect.Height;
                    grid.Next();
                    view.BuildOtherFuelsButton(gui, recipe, otherFuels, showAllFuels, height);
                }
            }
            else if (recipe.recipe == Database.electricityGeneration && recipe.entity.target.factorioType is "solar-panel" or "lightning-attractor") {
                grid.Next();
                BuildAccumulatorView(gui, recipe);
            }
        }

        private static void BuildAccumulatorView(ImGui gui, RecipeRow recipe) {
            var accumulator = recipe.GetVariant(Database.allAccumulators);
            Quality accumulatorQuality = recipe.GetVariant(Database.qualities.all.OrderBy(q => q.level).ToArray());
            float requiredAccumulators = 0;
            if (recipe.entity?.target.factorioType == "solar-panel") {
                float requiredMj = recipe.entity?.GetCraftingSpeed() * recipe.buildingCount * (70 / 0.7f) ?? 0; // 70 seconds of charge time to last through the night
                requiredAccumulators = requiredMj / accumulator.AccumulatorCapacity(accumulatorQuality);
            }
            else if (recipe.entity is IObjectWithQuality<EntityAttractor> attractor) {
                // Model the storm as rising from 0% to 100% over 30 seconds, staying at 100% for 24 seconds, and decaying over 30 seconds.
                // I adjusted these until the right answers came out of my Excel model.
                // TODO(multi-planet): Adjust these numbers based on day length.
                const int stormRiseTicks = 30 * 60, stormPlateauTicks = 24 * 60, stormFallTicks = 30 * 60;
                const int stormTotalTicks = stormRiseTicks + stormPlateauTicks + stormFallTicks;

                // Don't try to model the storm with less than 1 attractor (6 lightning strikes for a normal rod)
                float stormMjPerTick = attractor.StormPotentialPerTick() * (recipe.buildingCount < 1 ? 1 : recipe.buildingCount);
                // TODO(multi-planet): Use the appropriate LightningPrototype::energy instead of hardcoding the 1000 of Fulgoran lightning.
                // Tick numbers will be wrong if the first and last strike don't happen in the rise and fall periods. This is okay because
                // a single normal rod has the first strike at 23 seconds, and the _second_ at 32.
                float totalStormEnergy = stormMjPerTick * 3 * 60 * 60 /*TODO(multi-planet): ticks per day*/ * 0.3f;
                float lostStormEnergy = totalStormEnergy % 1000;
                float firstStrikeTick = (MathF.Sqrt(1 + 8 * 1000 * stormRiseTicks / stormMjPerTick) + 1) / 2;
                float lastStrikeTick = stormTotalTicks - (MathF.Sqrt(1 + 8 * lostStormEnergy * stormFallTicks / stormMjPerTick) + 1) / 2;
                int strikeCount = (int)(totalStormEnergy / 1000);

                float requiredPower = attractor.GetCraftingSpeed() * recipe.buildingCount;

                // Two different conditions need to be tested here. The first test is for capacity when discharging: the accumulators must have
                // a capacity of requiredPower * timeBetween(lastStrikeDischarged, firstStrike + 1 day)
                // As simplifying assumptions for this calculation, (1) the accumulators are fully charged when the last strike hits, and
                // (2) the attractor's internal buffer is empty when the last strike hits.
                // If incorrect, these cause errors in opposite directions.
                float lastStrikeDrainedTick = lastStrikeTick + 1000 * attractor.GetAttractorEfficiency() / (requiredPower + attractor.target.drain) * 60;
                float requiredTicks = 3 * 60 * 60 /*TODO(multi-planet): ticks per day*/ - lastStrikeDrainedTick + firstStrikeTick;
                float requiredMj = requiredPower * requiredTicks / 60;

                // The second test is for capacity when charging: The accumulators must draw at least requiredMj out of the attractors.
                // Solve: chargeTimePerStrike = 1000MJ * effectiveness / (150MW + chargePower + requiredPower)
                // And: chargePower * chargeTimePerStrike * #strikes - requiredPower * nonStrikeStormTime = requiredMj
                // Not fun (see Fulgora lightning model.md), but the result is:
                float stormLengthSeconds = (lastStrikeDrainedTick - firstStrikeTick) / 60;
                float stormEnergy = 1000 * attractor.GetAttractorEfficiency() * strikeCount;
                float numerator = requiredMj * attractor.target.drain + requiredPower * (requiredMj + stormLengthSeconds * (attractor.target.drain + requiredPower) - stormEnergy);
                float denominator = stormEnergy - requiredPower * stormLengthSeconds - requiredMj;
                float requiredChargeMw = numerator / denominator;

                requiredAccumulators = Math.Max(requiredMj / accumulator.AccumulatorCapacity(accumulatorQuality),
                    requiredChargeMw / accumulator.Power(accumulatorQuality));
            }

            IObjectWithQuality<Entity> accumulatorWithQuality = accumulator.With(accumulatorQuality);
            if (gui.BuildFactorioObjectWithAmount(accumulatorWithQuality, requiredAccumulators, ButtonDisplayStyle.ProductionTableUnscaled) == Click.Left) {
                ShowAccumulatorDropdown(gui, recipe, accumulator, accumulatorQuality);
            }
        }

        private static void ShowAccumulatorDropdown(ImGui gui, RecipeRow recipe, Entity currentAccumulator, Quality accumulatorQuality) {
            QualitySelectOptions<EntityAccumulator> options = new(LSs.ProductionTableSelectAccumulator, ExtraText: extraText) { SelectedQuality = accumulatorQuality };
            options.SelectedQualitiesChanged += gui => {
                gui.CloseDropdown();
                recipe.RecordUndo().ChangeVariant(accumulatorQuality, options.SelectedQuality);
            };
            gui.BuildObjectQualitySelectDropDown(Database.allAccumulators,
                newAccumulator => recipe.RecordUndo().ChangeVariant(currentAccumulator, newAccumulator.target),
                options);

            string extraText(EntityAccumulator x) => DataUtils.FormatAmount(x.AccumulatorCapacity(accumulatorQuality), UnitOfMeasure.Megajoule);
        }

        private static void ShowEntityDropdown(ImGui gui, RecipeRow recipe, RecipeRowFocusManager focusManager) {
            Quality quality = recipe.entity?.quality ?? Quality.Normal;

            QualitySelectOptions<EntityCrafter> options = null!;
            options = new(LSs.ProductionTableSelectCraftingEntity, DataUtils.FavoriteCrafter, ExtraText: extraText) { SelectedQuality = quality };
            string extraText(EntityCrafter x) => DataUtils.FormatAmount(x.CraftingSpeed(options.SelectedQuality!), UnitOfMeasure.Percent);

            if (recipe.entity != null) {
                options.SelectedQualitiesChanged += gui => {
                    _ = gui.CloseDropdown();
                    recipe.RecordUndo().entity = recipe.entity.With(options.SelectedQuality);
                };
            }

            gui.ShowDropDown(gui => {
                EntityCrafter? favoriteCrafter = recipe.recipe!.target.crafters.AutoSelect(DataUtils.FavoriteCrafter);
                if (favoriteCrafter == recipe.entity?.target) { favoriteCrafter = null; }
                bool willResetFixed = favoriteCrafter == null, willResetBuilt = willResetFixed && recipe.fixedBuildings == 0;

                gui.BuildInlineObjectListAndButton(recipe.recipe.target.crafters, (EntityCrafter sel) => {
                    if (recipe.entity?.target == sel) {
                        return;
                    }

                    _ = recipe.RecordUndo();
                    recipe.entity = sel.With(options.SelectedQuality);
                    recipe.UpdateFuelsForEntity();
                }, options);

                gui.AllocateSpacing(0.5f);

                if (recipe.fixedBuildings > 0f && (recipe.fixedFuel || recipe.fixedIngredient != null || recipe.fixedProduct != null || !recipe.hierarchyEnabled)) {
                    ButtonEvent evt = gui.BuildButton(LSs.ProductionTableClearFixedMultiplier);
                    if (willResetFixed) {
                        _ = evt.WithTooltip(gui, LSs.ProductionTableShortcutRightClick);
                    }
                    if (evt && gui.CloseDropdown()) {
                        recipe.RecordUndo().fixedBuildings = 0f;
                    }
                }

                if (recipe.hierarchyEnabled) {
                    using (gui.EnterRowWithHelpIcon(LSs.ProductionTableFixedBuildingsHint)) {
                        gui.allocator = RectAllocator.RemainingRow;
                        if (recipe.fixedBuildings > 0f && !recipe.fixedFuel && recipe.fixedIngredient == null && recipe.fixedProduct == null) {
                            ButtonEvent evt = gui.BuildButton(LSs.ProductionTableClearFixedBuildingCount);

                            if (willResetFixed) {
                                _ = evt.WithTooltip(gui, LSs.ProductionTableShortcutRightClick);
                            }

                            if (evt && gui.CloseDropdown()) {
                                recipe.RecordUndo().fixedBuildings = 0f;
                            }
                        }
                        else if (gui.BuildButton(LSs.ProductionTableSetFixedBuildingCount) && gui.CloseDropdown()) {
                            recipe.RecordUndo().fixedBuildings = recipe.buildingCount <= 0f ? 1f : recipe.buildingCount;
                            recipe.fixedFuel = false;
                            recipe.fixedIngredient = null;
                            recipe.fixedProduct = null;
                            focusManager.RequestFocus(recipe, RecipeRowFocusTarget.FixedCount);
                        }
                    }
                }

                using (gui.EnterRowWithHelpIcon(LSs.ProductionTableBuiltBuildingCountHint)) {
                    gui.allocator = RectAllocator.RemainingRow;

                    if (recipe.builtBuildings != null) {
                        ButtonEvent evt = gui.BuildButton(LSs.ProductionTableClearBuiltBuildingCount);

                        if (willResetBuilt) {
                            _ = evt.WithTooltip(gui, LSs.ProductionTableShortcutRightClick);
                        }

                        if (evt && gui.CloseDropdown()) {
                            recipe.RecordUndo().builtBuildings = null;
                        }
                    }
                    else if (gui.BuildButton(LSs.ProductionTableSetBuiltBuildingCount) && gui.CloseDropdown()) {
                        recipe.RecordUndo().builtBuildings = Math.Max(0, Convert.ToInt32(Math.Ceiling(recipe.buildingCount)));
                        focusManager.RequestFocus(recipe, RecipeRowFocusTarget.BuiltCount);
                    }
                }

                if (recipe.entity != null) {
                    using (gui.EnterRowWithHelpIcon(LSs.ProductionTableGenerateBuildingBlueprintHint)) {
                        gui.allocator = RectAllocator.RemainingRow;

                        if (gui.BuildButton(LSs.ProductionTableGenerateBuildingBlueprint) && gui.CloseDropdown()) {
                            BlueprintEntity entity = new BlueprintEntity { index = 1, name = recipe.entity.target.name };

                            if (!recipe.recipe.Is<Mechanics>()) {
                                entity.recipe = recipe.recipe.target.name;
                                entity.recipe_quality = recipe.recipe.quality.name;
                            }

                            var modules = recipe.usedModules.modules;

                            int idx = 0;
                            foreach (var (module, count, beacon) in modules) {
                                if (!beacon) {
                                    BlueprintItem item = new BlueprintItem {
                                        item = module.target.name,
                                        count = count,
                                        id = { name = module.target.name, quality = module.quality.name }
                                    };
                                    item.items.inInventory.AddRange(Enumerable.Range(idx, count).Select(i => new BlueprintInventoryItem { inventory = recipe.entity.target.BlueprintModuleInventory, stack = i }));
                                    entity.items.Add(item);
                                    idx += count;
                                }
                            }

                            if (Preferences.Instance.exportEntitiesWithFuelFilter && recipe.blueprintFuel is IObjectWithQuality<Goods> fuel) {
                                entity.SetFuel(fuel.target.name, fuel.quality.name);
                            }

                            BlueprintString bp = new BlueprintString(recipe.recipe.target.locName) { blueprint = { entities = { entity } } };
                            BlueprintFormat bpFormat = BlueprintClipboardContext.RequestedFormat;
                            _ = SDL.SDL_SetClipboardText(bp.ToBpString(bpFormat));
                        }
                    }

                    if (recipe.recipe.target.crafters.Length > 1) {
                        BuildFavorites(gui, recipe.entity.target, LSs.ProductionTableAddBuildingToFavorites);
                    }
                }
            });
        }

        public override void BuildMenu(ImGui gui) {
            if (gui.BuildButton(LSs.ProductionTableMassSetAssembler) && gui.CloseDropdown()) {
                SelectSingleObjectPanel.Select(Database.allCrafters, new(LSs.ProductionTableMassSetAssembler, DataUtils.FavoriteCrafter), set => {
                    DataUtils.FavoriteCrafter.RecordUse(set, MassSetUseWeight);

                    foreach (var recipe in view.GetRecipesRecursive()) {
                        if (recipe.recipe?.target.crafters.Contains(set) ?? false) {
                            _ = recipe.RecordUndo();
                            recipe.entity = set.With(recipe.entity?.quality ?? Quality.Normal);

                            recipe.UpdateFuelsForEntity();
                        }
                    }
                });
            }

            QualitySelectOptions<FactorioObject> options = new(null) { QualityHeader = LSs.ProductionTableMassSetQuality, SelectedQuality = null };
            if (gui.BuildQualityList(options) && gui.CloseDropdown()) {
                foreach (RecipeRow recipe in view.GetRecipesRecursive()) {
                    // null-forgiving: When options.Multiple is false and BuildQualityList returns true, SelectedQuality is not null.
                    recipe.RecordUndo().entity = recipe.entity?.With(options.SelectedQuality!);
                }
            }

            if (gui.BuildButton(LSs.ProductionTableMassSetFuel) && gui.CloseDropdown()) {
                view.MassSetFuel();
            }

            if (gui.BuildButton(LSs.ShoppingList) && gui.CloseDropdown()) {
                view.BuildShoppingList(null);
            }

            if (gui.BuildButton(LSs.ProductionTableExportEntitiesToBlueprint) && gui.CloseDropdown()) {
                bool includeFuel = Preferences.Instance.exportEntitiesWithFuelFilter;
                var uniqueEntites = view
                    .GetRecipesRecursive()
                    .DistinctBy(row => (row.entity, row.recipe, includeFuel ? row.blueprintFuel : null));

                _ = SDL.SDL_SetClipboardText(BlueprintUtilities.ExportRecipiesAsBlueprint(
                    view.projectPage!.name, // null-forgiving: An active view always has an active page.
                    uniqueEntites,
                    includeFuel,
                    format: BlueprintClipboardContext.RequestedFormat));
            }
        }
    }

    private class IngredientsColumn(ProductionTableView view) : ProductionTableDataColumn(view, LSs.ProductionTableHeaderIngredients, 32f, 16f, 100f, hasMenu: false, nameof(Preferences.ingredientsColumWidth)) {
        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            ImGuiUtils.InlineGridBuilder grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing);

            if (recipe.isOverviewMode) {
                view.BuildTableIngredients(gui, recipe.subgroup, recipe.owner, ref grid);
            }
            else if (recipe.recipe != null) {
                foreach (var (goods, amount, link, variants) in recipe.Ingredients) {
                    grid.Next();
                    view.BuildGoodsIcon(gui, goods, link, amount, ProductDropdownType.Ingredient, recipe, recipe.linkRoot, HintLocations.OnProducingRecipes, variants);
                }
            }
            grid.Dispose();
        }
    }

    private class ProductsColumn(ProductionTableView view) : ProductionTableDataColumn(view, LSs.ProductionTableHeaderProducts, 12f, 10f, 70f, hasMenu: false, nameof(Preferences.productsColumWidth)) {
        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            ImGuiUtils.InlineGridBuilder grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing);
            if (recipe.isOverviewMode) {
                view.BuildTableProducts(gui, recipe.subgroup, recipe.owner, ref grid, false);
            }
            else if (recipe.recipe != null) {
                foreach (var (goods, amount, link, percentSpoiled) in recipe.Products) {
                    grid.Next();
                    // Spoilage only makes sense for perishable products; non-spoilable items have no freshness to report.
                    if (goods?.target is not Item { spoilResult: not null }) {
                        view.BuildGoodsIcon(gui, goods, link, amount, ProductDropdownType.Product, recipe, recipe.linkRoot, HintLocations.OnConsumingRecipes);
                    }
                    else if (recipe.recipe.target is Recipe { preserveProducts: true }) {
                        view.BuildGoodsIcon(gui, goods, link, amount, ProductDropdownType.Product, recipe, recipe.linkRoot, new() {
                            HintLocations = HintLocations.OnConsumingRecipes,
                            ExtraSpoilInformation = gui => gui.BuildText(LSs.ProductionTableOutputPreservedInMachine, TextBlockDisplayStyle.WrappedText)
                        });
                    }
                    else if (percentSpoiled == null) {
                        view.BuildGoodsIcon(gui, goods, link, amount, ProductDropdownType.Product, recipe, recipe.linkRoot, HintLocations.OnConsumingRecipes);
                    }
                    else if (percentSpoiled == 0) {
                        view.BuildGoodsIcon(gui, goods, link, amount, ProductDropdownType.Product, recipe, recipe.linkRoot,
                            new() { HintLocations = HintLocations.OnConsumingRecipes, ExtraSpoilInformation = gui => gui.BuildText(LSs.ProductionTableOutputAlwaysFresh) });
                    }
                    else {
                        view.BuildGoodsIcon(gui, goods, link, amount, ProductDropdownType.Product, recipe, recipe.linkRoot, new() {
                            HintLocations = HintLocations.OnConsumingRecipes,
                            ExtraSpoilInformation = gui => gui.BuildText(LSs.ProductionTableOutputFixedSpoilage.L(DataUtils.FormatAmount(percentSpoiled.Value, UnitOfMeasure.Percent)))
                        });
                    }
                }
            }
            grid.Dispose();
        }
    }

    private class ModulesColumn : ProductionTableDataColumn {
        private readonly VirtualScrollList<ProjectModuleTemplate> moduleTemplateList;
        private RecipeRow editingRecipeModules = null!; // null-forgiving: This is set as soon as we open a module dropdown.

        public ModulesColumn(ProductionTableView view) : base(view, LSs.ProductionTableHeaderModules, 10f, 7f, 16f, widthStorage: nameof(Preferences.modulesColumnWidth))
            => moduleTemplateList = new VirtualScrollList<ProjectModuleTemplate>(15f, new Vector2(20f, 2.5f), ModuleTemplateDrawer, collapsible: true);

        private void ModuleTemplateDrawer(ImGui gui, ProjectModuleTemplate element, int index) {
            var evt = gui.BuildContextMenuButton(element.name, icon: element.icon?.GetIcon() ?? default, disabled: !element.template.IsCompatibleWith(editingRecipeModules));

            if (evt == ButtonEvent.Click && gui.CloseDropdown()) {
                var copied = JsonUtils.Copy(element.template, editingRecipeModules, null);
                editingRecipeModules.RecordUndo().modules = copied;
                view.Rebuild();
            }
            else if (evt == ButtonEvent.MouseOver) {
                ShowModuleTemplateTooltip(gui, element.template);
            }
        }

        public override void BuildElement(ImGui gui, RecipeRow recipe) {
            if (recipe.isOverviewMode || recipe.recipe is null) {
                return;
            }

            if (recipe.entity == null || recipe.entity.target.allowedEffects == AllowedEffects.None || recipe.entity.target.allowedModuleCategories is []) {
                return;
            }

            using var grid = gui.EnterInlineGrid(3f);
            if (recipe.usedModules.modules is []) {
                drawItem(gui, null, 0);
            }
            else {
                bool wasBeacon = false;

                foreach (var (module, count, beacon) in recipe.usedModules.modules) {
                    if (beacon && !wasBeacon) {
                        wasBeacon = true;

                        if (recipe.usedModules.beacon != null) {
                            drawItem(gui, recipe.usedModules.beacon, recipe.usedModules.beaconCount);
                        }
                    }
                    drawItem(gui, module, count);
                }
            }

            void drawItem(ImGui gui, IObjectWithQuality<FactorioObject>? item, int count) {
                grid.Next();
                switch (gui.BuildFactorioObjectWithAmount(item, count, ButtonDisplayStyle.ProductionTableUnscaled)) {
                    case Click.Left:
                        ShowModuleDropDown(gui, recipe);
                        break;
                    case Click.Right when recipe.modules != null:
                        recipe.RecordUndo().RemoveFixedModules();
                        break;
                }
            }
        }

        private void ShowModuleTemplateTooltip(ImGui gui, ModuleTemplate template) => gui.ShowTooltip(imGui => {
            if (!template.IsCompatibleWith(editingRecipeModules)) {
                imGui.BuildText(LSs.ProductionTableModuleTemplateIncompatible, TextBlockDisplayStyle.WrappedText);
            }

            using var grid = imGui.EnterInlineGrid(3f, 1f);
            foreach (var module in template.list) {
                grid.Next();
                _ = imGui.BuildFactorioObjectWithAmount(module.module, module.fixedCount, ButtonDisplayStyle.ProductionTableUnscaled);
            }

            if (template.beacon != null) {
                grid.Next();
                _ = imGui.BuildFactorioObjectWithAmount(template.beacon, template.CalculateBeaconCount(), ButtonDisplayStyle.ProductionTableUnscaled);
                foreach (var module in template.beaconList) {
                    grid.Next();
                    _ = imGui.BuildFactorioObjectWithAmount(module.module, module.fixedCount, ButtonDisplayStyle.ProductionTableUnscaled);
                }
            }
        });

        private void ShowModuleDropDown(ImGui gui, RecipeRow recipe) {
            Module[] modules = [.. Database.allModules.Where(x => recipe.recipe.CanAcceptModule(x) && (recipe.entity?.target.CanAcceptModule(x.moduleSpecification) ?? false))];
            editingRecipeModules = recipe;
            moduleTemplateList.data = [.. Project.current.sharedModuleTemplates
                // null-forgiving: non-nullable collections are happy to report they don't contain null values.
                .Where(x => x.filterEntities.Count == 0 || x.filterEntities.Contains(recipe.entity?.target!))
                .OrderByDescending(x => x.template.IsCompatibleWith(recipe))];

            QualitySelectOptions<Module> options = new(LSs.ProductionTableSelectModules, DataUtils.FavoriteModule) { SelectedQuality = Quality.Normal };

            if (recipe.modules?.list.Count > 0) {
                options.SelectedQuality = recipe.modules.list[0].module.quality;
                options.SelectedQualitiesChanged += gui => {
                    _ = gui.CloseDropdown();
                    ModuleTemplateBuilder builder = recipe.modules.GetBuilder();
                    builder.list[0] = builder.list[0] with { module = builder.list[0].module.With(options.SelectedQuality) };
                    recipe.RecordUndo().modules = builder.Build(recipe);
                };
            }

            gui.ShowDropDown(dropGui => {
                if (recipe.modules != null && dropGui.BuildButton(LSs.ProductionTableUseDefaultModules).WithTooltip(dropGui, LSs.ProductionTableShortcutRightClick) && dropGui.CloseDropdown()) {
                    recipe.RemoveFixedModules();
                }

                if (recipe.entity?.target.moduleSlots > 0) {
                    dropGui.BuildInlineObjectListAndButton(modules, (Module m) => recipe.SetFixedModule(m.With(options.SelectedQuality)), options);
                }

                if (moduleTemplateList.data.Count > 0) {
                    dropGui.BuildText(LSs.ProductionTableUseModuleTemplate, Font.subheader);
                    moduleTemplateList.Build(dropGui);
                }
                if (dropGui.BuildButton(LSs.ProductionTableConfigureModuleTemplates) && dropGui.CloseDropdown()) {
                    ModuleTemplateConfiguration.Show();
                }

                if (dropGui.BuildButton(LSs.ProductionTableCustomizeModules) && dropGui.CloseDropdown()) {
                    ModuleCustomizationScreen.Show(recipe);
                }
            });
        }

        public override void BuildMenu(ImGui gui) {
            var model = view.model;

            gui.BuildText(LSs.ProductionTableAutoModules, Font.subheader);
            ModuleFillerParametersScreen.BuildSimple(gui, model.modules!); // null-forgiving: owner is a ProjectPage, so modules is not null.
            if (gui.BuildButton(LSs.ProductionTableModuleSettings) && gui.CloseDropdown()) {
                ModuleFillerParametersScreen.Show(model.modules!);
            }
        }
    }

    public static void BuildFavorites(ImGui imgui, FactorioObject? obj, LocalizableString0 prompt) {
        if (obj == null) {
            return;
        }

        bool isFavorite = Project.current.preferences.favorites.Contains(obj);
        using (imgui.EnterRow(0.5f, RectAllocator.LeftRow)) {
            imgui.BuildIcon(isFavorite ? Icon.StarFull : Icon.StarEmpty);
            imgui.RemainingRow().BuildText(isFavorite ? LSs.Favorite : prompt);
        }
        if (imgui.OnClick(imgui.lastRect)) {
            Project.current.preferences.ToggleFavorite(obj);
        }
    }

    public override float CalculateWidth() => flatHierarchyBuilder.width;

    public static void CreateProductionSheet() => ProjectPageSettingsPanel.ShowCreate(true, (name, icon, surface) => {
        var page = MainScreen.Instance.AddProjectPage(name, icon, typeof(ProductionTable), true, true);
        ((ProductionTable)(page.content)).selectedSurface = surface;
    });

    private static readonly IComparer<Goods> DefaultVariantOrdering =
        new DataUtils.FactorioObjectComparer<Goods>((x, y) => (y.ApproximateFlow() / MathF.Abs(y.Cost())).CompareTo(x.ApproximateFlow() / MathF.Abs(x.Cost())));

    private enum ProductDropdownType {
        DesiredProduct,
        Fuel,
        Ingredient,
        Product,
        DesiredIngredient,
    }

    private void RebuildIf(bool rebuild) {
        if (rebuild) {
            Rebuild();
        }
    }

    private static void CreateNewProductionTable(IObjectWithQuality<Goods> goods, float amount) {
        var page = MainScreen.Instance.AddProjectPage(goods.target.locName, goods.target, typeof(ProductionTable), true, false);
        ProductionTable content = (ProductionTable)page.content;
        ProductionLink link = new ProductionLink(content, goods) { amount = amount > 0 ? amount : 1 };
        content.links.Add(link);
        content.RebuildLinkMap();
    }

    /// <param name="recipe">If not <see langword="null"/>, the source icon for this dropdown is associated with this <see cref="RecipeRow"/>.
    /// If <see langword="null"/>, the icon is from a non-<see cref="RecipeRow"/> location, such as the desired products box or a collapsed
    /// sub-table.</param>
    /// <param name="variants">If not <see langword="null"/>, the fluid variants (temperatures) that are valid for this particular ingredient.
    /// This may exclude some fluid temperatures that aren't acceptable for the current <paramref name="recipe"/>. This is always
    /// <see cref="null"/> if the source icon is not directly owned by a <see cref="RecipeRow"/>.</param>
    private void OpenProductDropdown(ImGui targetGui, Rect rect, IObjectWithQuality<Goods> goods, float amount, IProductionLink? iLink,
        ProductDropdownType type, RecipeRow? recipe, ProductionTable context, Goods[]? variants = null) {

        if (InputSystem.Instance.control && InputSystem.Instance.shift) {
            var bestRecipe = goods.target.production
                // Only currently available recipes are considered.
                .Where(r => r.IsAccessible() && r.IsAutomatableWithCurrentMilestones())
                // Barreling recipes should be the last resort, so we sort them to the end. There's too many to weight them by cost.
                .OrderBy(r => r.name.Contains("barrel", StringComparison.OrdinalIgnoreCase))
                // Sort by recipe waste percentage, then cost at current milestones.
                .ThenBy(r => CostAnalysis.InstanceAtMilestones.recipeWastePercentage[r])
                .ThenBy(r => r.Cost(true))
                .FirstOrDefault();

            if (bestRecipe != null) {
                RebuildIf(context.CreateLink(goods));
                context.AddRecipe(bestRecipe.With(goods.quality), DefaultVariantOrdering);
            }
            return;
        }

        if (InputSystem.Instance.shift) {
            Project.current.preferences.SetSourceResource(goods.target, !goods.IsSourceResource());
            targetGui.Rebuild();
            return;
        }

        var comparer = DataUtils.GetRecipeComparerFor(goods.target);

        IObjectWithQuality<Goods>? selectedFuel = null;
        IObjectWithQuality<Goods>? spentFuel = null;

        async void addRecipe(RecipeOrTechnology rec) {
            IObjectWithQuality<RecipeOrTechnology> qualityRecipe = rec.With(goods.quality);
            RebuildIf(context.CreateLink(goods));

            if (!context.Contains(qualityRecipe) || (await MessageBox.Show(LSs.ProductionTableAlertRecipeExists,
                LSs.ProductionTableQueryAddCopy.L(rec.locName), LSs.ProductionTableAddCopy, LSs.Cancel)).GetValueOrDefault()) {

                context.AddRecipe(qualityRecipe, DefaultVariantOrdering, selectedFuel, spentFuel);
            }
        }

        if (InputSystem.Instance.control) {
            bool isInput = type <= ProductDropdownType.Ingredient;
            var recipeList = isInput ? goods.target.production : goods.target.usages;

            if (recipeList.SelectSingle(out _) is Recipe selected) {
                addRecipe(selected);
                return;
            }
        }

        Recipe[] fuelUseList = [.. goods.target.fuelFor.OfType<EntityCrafter>()
            .SelectMany(e => e.recipes).OfType<Recipe>()
            .Distinct().OrderBy(e => e, DataUtils.DefaultRecipeOrdering)];

        Recipe[] spentFuelRecipes = [.. goods   .target.miscSources.OfType<Item>()
            .SelectMany(e => e.fuelFor.OfType<EntityCrafter>())
            .SelectMany(e => e.recipes).OfType<Recipe>()
            .Distinct().OrderBy(e => e, DataUtils.DefaultRecipeOrdering)];

        targetGui.ShowDropDown(rect, dropDownContent, new Padding(1f), GoodsDropdownWidth);

        void dropDownContent(ImGui gui) {
            if (type == ProductDropdownType.Fuel && recipe != null) {
                BuildFuelMenu(gui, targetGui, rect, recipe);
            }

            if (variants != null) {
                gui.BuildText(LSs.ProductionTableAcceptedFluids);
                using (var grid = gui.EnterInlineGrid(3f)) {
                    foreach (var variant in variants) {
                        grid.Next();

                        if (gui.BuildFactorioObjectButton(variant, ButtonDisplayStyle.ProductionTableScaled(variant == goods.target ? SchemeColor.Primary : SchemeColor.None),
                            tooltipOptions: HintLocations.OnProducingRecipes) == Click.Left && variant != goods.target) {

                            // null-forgiving: If variants is not null, neither is recipe: Only the call from BuildGoodsIcon sets variants,
                            // and the only call to BuildGoodsIcon that sets variants also sets recipe.
                            recipe!.RecordUndo().ChangeVariant(goods.target, variant);

                            if (recipe!.fixedIngredient == goods) {
                                // variants are always fluids, so all recipes take normal quality.
                                recipe.fixedIngredient = variant.With(Quality.Normal);
                            }

                            goods = variant.With(Quality.Normal);
                            comparer = DataUtils.GetRecipeComparerFor(goods.target);
                            if (recipe.FindLink(goods, out iLink) && iLink.flags.HasFlag(ProductionLink.Flags.HasProduction)) {
                                _ = gui.CloseDropdown();
                            }
                        }
                    }
                }

                gui.allocator = RectAllocator.Stretch;
            }

            if (iLink != null) {
                foreach (string warning in iLink.LinkWarnings) {
                    gui.BuildText(warning, TextBlockDisplayStyle.ErrorText);
                }
            }

            #region Recipe selection
            int numberOfShownRecipes = 0;

            Recipe[] allProduction = goods.target.production;

            if (goods == Database.science) {
                if (gui.BuildButton(LSs.ProductionTableAddTechnology) && gui.CloseDropdown()) {
                    SelectMultiObjectPanel.Select(Database.technologies.all, new(LSs.ProductionTableAddTechnology, Multiple: true, Checkmark: context.Contains, YellowMark: context.ContainsAnywhere),
                        r => context.AddRecipe(r.With(Quality.Normal), DefaultVariantOrdering));
                }
            }
            else if (type <= ProductDropdownType.Ingredient && allProduction.Length > 0) {
                gui.BuildInlineObjectListAndButton(allProduction, addRecipe, new(LSs.ProductionTableAddProductionRecipe, comparer, 6, true, context.Contains, context.ContainsAnywhere));
                numberOfShownRecipes += allProduction.Length;

                if (iLink == null) {
                    Rect iconRect = new Rect(gui.lastRect.Right - 2f, gui.lastRect.Top, 2f, 2f);
                    gui.DrawIcon(iconRect.Expand(-0.2f), Icon.OpenNew, gui.textColor);
                    var evt = gui.BuildButton(iconRect, SchemeColor.None, SchemeColor.Grey);

                    if (evt == ButtonEvent.Click && gui.CloseDropdown()) {
                        CreateNewProductionTable(goods, amount);
                    }
                    else if (evt == ButtonEvent.MouseOver) {
                        gui.ShowTooltip(iconRect, LSs.ProductionTableCreateTableFor.L(goods.target.locName));
                    }
                }
            }

            if (type <= ProductDropdownType.Ingredient && spentFuelRecipes.Length > 0) {
                gui.BuildInlineObjectListAndButton(
                    spentFuelRecipes,
                    (x) => { spentFuel = goods; addRecipe(x); },
                    new(LSs.ProductionTableProduceAsSpentFuel,
                    DataUtils.AlreadySortedRecipe,
                    3,
                    true,
                    context.Contains,
                    context.ContainsAnywhere));
                numberOfShownRecipes += spentFuelRecipes.Length;
            }

            if (type >= ProductDropdownType.Product && goods.target.usages.Length > 0) {
                gui.BuildInlineObjectListAndButton(
                    goods.target.usages,
                    addRecipe,
                    new(LSs.ProductionTableAddConsumptionRecipe,
                    DataUtils.DefaultRecipeOrdering,
                    6,
                    true,
                    context.Contains,
                    context.ContainsAnywhere));
                numberOfShownRecipes += goods.target.usages.Length;
            }

            if (type >= ProductDropdownType.Product && fuelUseList.Length > 0) {
                gui.BuildInlineObjectListAndButton(
                    fuelUseList,
                    (x) => { selectedFuel = goods; addRecipe(x); },
                    new(LSs.ProductionTableAddFuelUsage,
                    DataUtils.AlreadySortedRecipe,
                    6,
                    true,
                    context.Contains,
                    context.ContainsAnywhere));
                numberOfShownRecipes += fuelUseList.Length;
            }

            if (type >= ProductDropdownType.Product && Database.allSciencePacks.Contains(goods.target)
                && gui.BuildButton(LSs.ProductionTableAddConsumptionTechnology) && gui.CloseDropdown()) {
                // Select from the technologies that consume this science pack.
                SelectMultiObjectPanel.Select(Database.technologies.all.Where(t => t.ingredients.Select(i => i.goods).Contains(goods.target)),
                    new(LSs.ProductionTableAddTechnology, Multiple: true, Checkmark: context.Contains, YellowMark: context.ContainsAnywhere), addRecipe);
            }

            if (type >= ProductDropdownType.Product && allProduction.Length > 0) {
                gui.BuildInlineObjectListAndButton(allProduction, addRecipe, new(LSs.ProductionTableAddProductionRecipe, comparer, 1, true, context.Contains, context.ContainsAnywhere));
                numberOfShownRecipes += allProduction.Length;
            }

            if (numberOfShownRecipes > 1) {
                gui.BuildText(LSs.ProductionTableAddMultipleHint, TextBlockDisplayStyle.HintText);
            }
            #endregion

            #region Link management
            ProductionLink? link = iLink as ProductionLink;

            if (link != null && gui.BuildCheckBox(LSs.ProductionTableAllowOverproduction, link.algorithm == LinkAlgorithm.AllowOverProduction, out bool newValue)) {
                link.RecordUndo().algorithm = newValue ? LinkAlgorithm.AllowOverProduction : LinkAlgorithm.Match;
            }

            if (type == ProductDropdownType.DesiredProduct && link != null && model.IsChest(link)) {
                using (gui.EnterRowWithHelpIcon(LSs.RangeAnalysisMinimumHint)) {
                    gui.BuildText(LSs.RangeAnalysisMinimum, topOffset: 0.5f);
                    DisplayAmount minimum = new(link.rangeMin, goods.target.flowUnitOfMeasure);

                    if (gui.BuildFloatInput(minimum, TextBoxDisplayStyle.DefaultTextInput) && minimum.Value >= 0) {
                        link.RecordUndo().amountMin = Math.Min(minimum.Value, link.amount);
                        // Show the new value (formatted) at once, in this field and in the amount under the chest, not after the analysis.
                        gui.Rebuild();
                        targetGui.Rebuild();
                    }
                }

                // A chest with a fixed target (minimum = amount) is the same when full, so it has no scenarios of its own.
                if (link.rangeMin < link.amount) {
                    bool full = model.scenario?.IsFull(link) == true;

                    if (gui.BuildButton(full ? LSs.RangeAnalysisShowChestRequesting : LSs.RangeAnalysisShowChestFull)
                        .WithTooltip(gui, LSs.RangeAnalysisShowChestToggledHint) && gui.CloseDropdown()) {

                        model.ShowChestToggled(link);
                    }

                    // With one chest that can be full, it requests alone in the nominal state.
                    if (model.VariableChests().Skip(1).Any()
                        && gui.BuildButton(LSs.RangeAnalysisShowAlone).WithTooltip(gui, LSs.RangeAnalysisShowAloneHint) && gui.CloseDropdown()) {

                        model.ShowChestAlone(link);
                    }
                }
            }

            if (iLink?.DisplayLink is ProductionLink displayLink && gui.BuildButton(LSs.ProductionTableViewLinkSummary) && gui.CloseDropdown()) {
                ProductionLinkSummaryScreen.Show(displayLink);
            }

            if (link != null && link.owner == context) {
                if (link.amount != 0) {
                    gui.BuildText(LSs.ProductionTableCannotUnlink.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
                }
                else {
                    gui.BuildText(LSs.ProductionTableCurrentlyLinked.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
                }

                if (type is ProductDropdownType.DesiredIngredient or ProductDropdownType.DesiredProduct) {
                    if (gui.BuildButton(LSs.ProductionTableRemoveDesiredProduct) && gui.CloseDropdown()) {
                        link.RecordUndo().amount = 0;
                    }

                    if (gui.BuildButton(LSs.ProductionTableRemoveAndUnlinkDesiredProduct).WithTooltip(gui, LSs.ProductionTableShortcutRightClick) && gui.CloseDropdown()) {
                        RebuildIf(link.Destroy());
                    }
                }
                else if (link.amount == 0 && gui.BuildButton(LSs.ProductionTableUnlink).WithTooltip(gui, LSs.ProductionTableShortcutRightClick) && gui.CloseDropdown()) {
                    RebuildIf(link.Destroy());
                }
            }
            else if (goods != null) {
                if (link != null) {
                    gui.BuildText(LSs.ProductionTableLinkedInParent.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
                }
                else if (iLink != null) {
                    string implicitLink = LSs.ProductionTableImplicitlyLinked.L(goods.target.locName, goods.quality.locName);
                    gui.BuildText(implicitLink, TextBlockDisplayStyle.WrappedText);
                    if (gui.BuildButton(LSs.ProductionTableCreateLink).WithTooltip(gui, LSs.ProductionTableShortcutRightClick) && gui.CloseDropdown()) {
                        RebuildIf(context.CreateLink(goods));
                    }
                }
                else if (goods.target.isLinkable) {
                    gui.BuildText(LSs.ProductionTableNotLinked.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
                    if (gui.BuildButton(LSs.ProductionTableCreateLink).WithTooltip(gui, LSs.ProductionTableShortcutRightClick) && gui.CloseDropdown()) {
                        RebuildIf(context.CreateLink(goods));
                    }
                }
            }
            #endregion

            #region Fixed production/consumption
            if (goods != null && recipe != null && recipe.hierarchyEnabled && CanFixAmount(recipe, goods, type)) {
                if (recipe.fixedBuildings == 0
                    || (type == ProductDropdownType.Fuel && !recipe.fixedFuel)
                    || (type == ProductDropdownType.Ingredient && recipe.fixedIngredient != goods)
                    || (type == ProductDropdownType.Product && recipe.fixedProduct != goods)) {
                    string? prompt = type switch {
                        ProductDropdownType.Fuel => LSs.ProductionTableSetFixedFuel,
                        ProductDropdownType.Ingredient => LSs.ProductionTableSetFixedIngredient,
                        ProductDropdownType.Product => LSs.ProductionTableSetFixedProduct,
                        _ => null
                    };
                    if (prompt != null) {
                        ButtonEvent evt;
                        if (recipe.fixedBuildings == 0) {
                            evt = gui.BuildButton(prompt);
                        }
                        else {
                            using (gui.EnterRowWithHelpIcon(LSs.ProductionTableSetFixedWillReplace)) {
                                gui.allocator = RectAllocator.RemainingRow;
                                evt = gui.BuildButton(prompt);
                            }
                        }
                        if (evt && gui.CloseDropdown()) {
                            recipe.RecordUndo().fixedBuildings = recipe.buildingCount <= 0 ? 1 : recipe.buildingCount;
                            switch (type) {
                                case ProductDropdownType.Fuel:
                                    recipe.fixedFuel = true;
                                    recipe.fixedIngredient = null;
                                    recipe.fixedProduct = null;
                                    break;
                                case ProductDropdownType.Ingredient:
                                    recipe.fixedFuel = false;
                                    recipe.fixedIngredient = goods;
                                    recipe.fixedProduct = null;
                                    break;
                                case ProductDropdownType.Product:
                                    recipe.fixedFuel = false;
                                    recipe.fixedIngredient = null;
                                    recipe.fixedProduct = goods;
                                    break;
                                default:
                                    break;
                            }
                            _focusManager.RequestFocus(recipe, RecipeRowFocusTarget.FixedCount);
                            targetGui.Rebuild();
                        }
                    }
                }

                if (recipe.fixedBuildings != 0
                    && ((type == ProductDropdownType.Fuel && recipe.fixedFuel)
                    || (type == ProductDropdownType.Ingredient && recipe.fixedIngredient == goods)
                    || (type == ProductDropdownType.Product && recipe.fixedProduct == goods))) {
                    string? prompt = type switch {
                        ProductDropdownType.Fuel => LSs.ProductionTableClearFixedFuel,
                        ProductDropdownType.Ingredient => LSs.ProductionTableClearFixedIngredient,
                        ProductDropdownType.Product => LSs.ProductionTableClearFixedProduct,
                        _ => null
                    };
                    if (prompt != null && gui.BuildButton(prompt) && gui.CloseDropdown()) {
                        recipe.RecordUndo().fixedBuildings = 0;
                    }
                    targetGui.Rebuild();
                }
            }
            #endregion

            if (goods is { target: Item item }) {
                BuildBeltInserterInfo(gui, item, amount, recipe?.buildingCount ?? 0);
            }
        }
    }

    public override void SetSearchQuery(SearchQuery query) {
        _ = model.Search(query);
        bodyContent.Rebuild();
    }

    private void DrawDesiredProduct(ImGui gui, ProductionLink element) {
        gui.allocator = RectAllocator.Stretch;
        gui.spacing = 0f;
        SchemeColor iconColor = SchemeColor.Primary;

        if (element.flags.HasFlags(ProductionLink.Flags.LinkNotMatched)) {
            if (element.linkFlow > element.amount && CheckPossibleOverproducing(element)) {
                // Actual overproduction occurred for this product
                iconColor = SchemeColor.Magenta;
            }
            else {
                // There is not enough production (most likely none at all, otherwise the analyzer will have a deadlock)
                iconColor = SchemeColor.Error;
            }
        }

        ObjectTooltipOptions tooltipOptions = element.amount < 0 ? HintLocations.OnConsumingRecipes : HintLocations.OnProducingRecipes;
        if (element.LinkWarnings is IEnumerable<string> warnings) {
            tooltipOptions.DrawBelowHeader = gui => {
                foreach (string warning in warnings) {
                    gui.BuildText(warning, TextBlockDisplayStyle.ErrorText);
                }
            };
        }

        if (model.IsChest(element)) {
            DrawChest(gui, element, iconColor, tooltipOptions);

            return;
        }

        DisplayAmount amount = new(element.amount, element.goods.target.flowUnitOfMeasure);
        switch (gui.BuildFactorioObjectWithEditableAmount(element.goods, amount, ButtonDisplayStyle.ProductionTableScaled(iconColor), tooltipOptions: tooltipOptions)) {
            case GoodsWithAmountEvent.LeftButtonClick:
                OpenProductDropdown(gui, gui.lastRect, element.goods, element.amount, element,
                    element.amount < 0 ? ProductDropdownType.DesiredIngredient : ProductDropdownType.DesiredProduct, null, element.owner);
                break;
            case GoodsWithAmountEvent.RightButtonClick:
                RebuildIf(element.Destroy());
                break;
            case GoodsWithAmountEvent.TextEditing when amount.Value != 0:
                element.RecordUndo().amount = amount.Value;
                break;
        }
    }

    /// <summary>
    /// Draws a desired product of the root table in the range analysis mode: an output chest with the range "min–max". In a chest
    /// scenario, a full chest shows its minimum in grey.
    /// </summary>
    private void DrawChest(ImGui gui, ProductionLink element, SchemeColor iconColor, ObjectTooltipOptions tooltipOptions) {
        UnitOfMeasure unit = element.goods.target.flowUnitOfMeasure;
        string text = DataUtils.FormatAmountRange(element.rangeMin, element.amount, unit);

        if (model.scenario?.IsFull(element) == true) {
            // A full chest is grey, unless its link is unbalanced: then the red of the imbalance is more important.
            if (!element.flags.HasFlags(ProductionLink.Flags.LinkNotMatched)) {
                iconColor = SchemeColor.Grey;
            }

            string full = LSs.RangeAnalysisFullChest.L(DataUtils.FormatAmount(element.rangeMin, unit), DataUtils.FormatAmount(element.amount, unit));
            tooltipOptions.DrawBelowHeader += gui => gui.BuildText(full, TextBlockDisplayStyle.WrappedText);
        }

        if ((model.scenario ?? model.rangeAnalysis?.finishedResult?.baseScenario) is { stall: true } stalled && stalled.slowestGoals.Contains(element)) {
            tooltipOptions.DrawBelowHeader += gui => gui.BuildText(LSs.RangeAnalysisChestStalled, TextBlockDisplayStyle.WrappedText);
        }

        switch (gui.BuildFactorioObjectWithEditableText(element.goods, text, out string newText, ButtonDisplayStyle.ProductionTableScaled(iconColor),
            tooltipOptions)) {

            case GoodsWithAmountEvent.LeftButtonClick:
                OpenProductDropdown(gui, gui.lastRect, element.goods, element.amount, element, ProductDropdownType.DesiredProduct, null, element.owner);
                break;
            case GoodsWithAmountEvent.RightButtonClick:
                RebuildIf(element.Destroy());
                break;
            case GoodsWithAmountEvent.TextEditing when DataUtils.TryParseAmountRange(newText, out float? min, out float max, unit) && max != 0:
                // A single amount changes the maximum and keeps the minimum (limited to the new maximum).
                element.RecordUndo().amount = max;

                if (min != null || element.amountMin > max) {
                    element.amountMin = min ?? max;
                }

                break;
        }
    }

    public override void Rebuild(bool visualOnly = false) {
        flatHierarchyBuilder.SetData(model);
        base.Rebuild(visualOnly);
    }

    /// <summary>
    /// The row that keeps its place on the screen when the heights above it change (scroll anchoring), for example when a nested table above it
    /// is expanded or collapsed, or when a click changes the heights of the rows and the banner above. <see cref="PositionContent"/> chooses
    /// the row and stores its top in the content and the header's height; <see cref="AdjustScroll"/> keeps the row in place in the next build.
    /// </summary>
    private (RecipeRow row, float top, float headerHeight)? scrollAnchor;

    /// <summary>
    /// The row that the player clicked last (with any mouse button), or <see langword="null"/> after a click outside the rows. A click usually
    /// changes the sheet, so this row keeps its place, also when the change comes from a menu opened from the row.
    /// </summary>
    private RecipeRow? clickedRow;

    /// <summary>
    /// Moves the view by as much as the <see cref="scrollAnchor"/> row moved, so a scroll by the player since the previous build is kept. At
    /// the top of the sheet the view stays at the top.
    /// </summary>
    protected override Vector2 AdjustScroll(Vector2 scroll) {
        if (scroll.Y > 0 && scrollAnchor is (RecipeRow row, float top, float oldHeaderHeight) && flatHierarchyBuilder.FindRowPosition(row) is (float newTop, _)) {
            scroll.Y += newTop - top + headerHeight - oldHeaderHeight;
        }

        return scroll;
    }

    /// <summary>
    /// Chooses the <see cref="scrollAnchor"/> row: the <see cref="clickedRow"/> while it is in view, otherwise the row at the top of the view.
    /// While a row is dragged, nothing is anchored, because the dragged row moves under the mouse.
    /// </summary>
    protected override void PositionContent(ImGui gui, Rect viewport) {
        scrollAnchor = null;

        if (!bodyContent.isDragging) {
            float bodyHeight = visibleSize.Y - headerHeight;

            if (clickedRow != null && flatHierarchyBuilder.FindRowPosition(clickedRow) is (float top, float bottom) && bottom > scrollY && top < scrollY + bodyHeight) {
                scrollAnchor = (clickedRow, top, headerHeight);
            }
            else if (flatHierarchyBuilder.FindRowAt(scrollY) is RecipeRow row && flatHierarchyBuilder.FindRowPosition(row) is (float rowTop, _)) {
                scrollAnchor = (row, rowTop, headerHeight);
            }
        }

        base.PositionContent(gui, viewport);
    }

    private void RemoveRecipe(RecipeRow recipe) {
        _focusManager.CancelFocus(recipe);
        _ = recipe.owner.RecordUndo().recipes.Remove(recipe);
    }

    private void CopyRecipe(RecipeRow recipe) {
        if (RecipeRowClipboard.Copy(recipe)) {
            flatHierarchyBuilder.Flash(recipe);
            bodyContent.Rebuild();
        }
    }

    private void CutRecipe(RecipeRow recipe) {
        if (RecipeRowClipboard.Cut(recipe)) {
            RemoveRecipe(recipe);
            Rebuild(); // Don't find this row again before the change is committed.
        }
    }

    private void PasteRecipe(ProductionTable table, int? index = null) {
        if (RecipeRowClipboard.Paste(table, index) is RecipeRow recipe) {
            flatHierarchyBuilder.Flash(recipe);
            Rebuild(); // Don't use the old positions of the rows before the change is committed.
        }
    }

    /// <summary>
    /// Handles the shortcuts to copy, cut and paste recipe rows. Copy and cut use the row under the mouse. Paste adds the row directly below the row
    /// under the mouse, or at the end of the page if the mouse is not over a row.
    /// </summary>
    public override void ControlKey(SDL.SDL_Scancode code) {
        if (model == null || bodyContent.isDragging || InputSystem.Instance.isKeyRepeat) {
            return;
        }

        RecipeRow? row = InputSystem.Instance.HitTest() == bodyContent ? flatHierarchyBuilder.FindRowAt(bodyContent.mousePosition.Y) : null;

        switch (code) {
            case SDL.SDL_Scancode.SDL_SCANCODE_C when row != null:
                closeDropdown();
                CopyRecipe(row);
                break;
            case SDL.SDL_Scancode.SDL_SCANCODE_X when row != null:
                closeDropdown();
                CutRecipe(row);
                break;
            case SDL.SDL_Scancode.SDL_SCANCODE_V when RecipeRowClipboard.CanPaste():
                closeDropdown();
                (ProductionTable table, int index) = row?.GetPositionBelow() ?? (model, model.recipes.Count);
                PasteRecipe(table, index);
                break;
        }

        // Dropdowns stay open until the mouse is clicked elsewhere, but an open one could be for a row that is being removed or moved.
        static void closeDropdown() => InputSystem.Instance.SetMouseFocus(null);
    }

    /// <param name="recipe">If not <see langword="null"/>, this icon is directly associated with this <see cref="RecipeRow"/>.
    /// If <see langword="null"/>, the icon is from a non-<see cref="RecipeRow"/> location, such as the desired products box or a collapsed
    /// sub-table.</param>
    /// <param name="variants">If not <see langword="null"/>, the fluid variants (temperatures) that are valid for this particular ingredient.
    /// This may exclude some fluid temperatures that aren't acceptable for the current <paramref name="recipe"/>. This is always
    /// <see cref="null"/> if <paramref name="recipe"/> is <see cref="null"/>.</param>
    private void BuildGoodsIcon(ImGui gui, IObjectWithQuality<Goods>? goods, IProductionLink? link, float amount, ProductDropdownType dropdownType,
        RecipeRow? recipe, ProductionTable context, ObjectTooltipOptions tooltipOptions, Goods[]? variants = null) {

        IProductionLink? currentLink = link;

        if (dropdownType == ProductDropdownType.Fuel && goods is not null) {
            // The link of a fuel comes from the last solution, but a click needs the current one.
            _ = context.FindLink(goods, out currentLink);

            if (recipe is { hierarchyEnabled: false }) {
                // A disabled recipe still shows its fuels, but the solution does not include it.
                link = currentLink;
            }
        }

        SchemeColor iconColor;
        bool drawTransparent = false;

        if (link != null) {
            // The icon is part of a production link
            if ((link.flags & (ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkRecursiveNotMatched | ProductionLink.Flags.ChildNotMatched)) != ProductionLink.Flags.HasProductionAndConsumption) {
                // The link has production and consumption sides, but either the production and consumption is not matched, or 'child was not matched'
                iconColor = SchemeColor.Error;
            }
            // TODO (Yafc-CE/yafc-ce/issues/269): refactor enum check into explicit instead of ordinal instructions
            else if (dropdownType >= ProductDropdownType.Product && CheckPossibleOverproducing(link as ProductionLink)) {
                // Actual overproduction occurred in the recipe
                iconColor = SchemeColor.Magenta;
            }
            else if (link.owner != context) {
                // It is a foreign link (e.g. not part of the sub group)
                iconColor = SchemeColor.Secondary;
            }
            else {
                // Regular (nothing going on) linked icon
                iconColor = SchemeColor.Primary;
            }
            drawTransparent = link is not ProductionLink;
        }
        else {
            // The icon is not part of a production link
            iconColor = goods.IsSourceResource() ? SchemeColor.Green : SchemeColor.None;
        }

        // TODO: See https://github.com/Yafc-CE/yafc-ce/issues/91
        //       and https://github.com/Yafc-CE/yafc-ce/pull/86#discussion_r1550377021
        SchemeColor textColor = flatHierarchyBuilder.nextRowTextColor;

        if (!flatHierarchyBuilder.nextRowIsHighlighted) {
            textColor = SchemeColor.None;
        }
        else if (recipe is { enabled: false }) {
            textColor = SchemeColor.BackgroundTextFaint;
        }

        GoodsWithAmountEvent evt;
        DisplayAmount displayAmount = new(amount, goods?.target.flowUnitOfMeasure ?? UnitOfMeasure.None);

        if (link?.LinkWarnings is IEnumerable<string> warnings) {
            tooltipOptions.DrawBelowHeader += gui => {
                foreach (string warning in warnings) {
                    gui.BuildText(warning, TextBlockDisplayStyle.ErrorText);
                }
            };
        }

        if (recipe != null && recipe.fixedBuildings > 0 && recipe.hierarchyEnabled
            && ((dropdownType == ProductDropdownType.Fuel && recipe.fixedFuel)
            || (dropdownType == ProductDropdownType.Ingredient && recipe.fixedIngredient == goods)
            || (dropdownType == ProductDropdownType.Product && recipe.fixedProduct == goods))) {

            evt = gui.BuildFactorioObjectWithEditableAmount(goods, displayAmount, ButtonDisplayStyle.ProductionTableScaled(iconColor, drawTransparent), tooltipOptions: tooltipOptions,
                setKeyboardFocus: _focusManager.ConsumeFocus(recipe, RecipeRowFocusTarget.FixedCount));
        }
        else {
            evt = (GoodsWithAmountEvent)gui.BuildFactorioObjectWithAmount(goods, displayAmount, ButtonDisplayStyle.ProductionTableScaled(iconColor, drawTransparent),
                TextBlockDisplayStyle.Centered with { Color = textColor }, tooltipOptions: tooltipOptions);
        }

        switch (evt) {
            case GoodsWithAmountEvent.LeftButtonClick when goods is not null:
                OpenProductDropdown(gui, gui.lastRect, goods, amount, currentLink, dropdownType, recipe, context, variants);
                break;
            case GoodsWithAmountEvent.RightButtonClick when goods is not null and { target.isLinkable: true } && (currentLink is not ProductionLink || currentLink.owner != context):
                RebuildIf(context.CreateLink(goods));
                break;
            case GoodsWithAmountEvent.RightButtonClick when currentLink is ProductionLink { amount: 0 } pLink && currentLink.owner == context:
                RebuildIf(pLink.Destroy());
                break;
            case GoodsWithAmountEvent.TextEditing when displayAmount.Value >= 0:
                // The amount is always stored in fixedBuildings. Scale it to match the requested change to this item.
                recipe!.RecordUndo().fixedBuildings *= displayAmount.Value / amount;
                break;
        }
    }

    /// <summary>
    /// Checks some criteria that are necessary but not sufficient to consider something overproduced.
    /// </summary>
    private static bool CheckPossibleOverproducing(ProductionLink? link) => link?.algorithm == LinkAlgorithm.AllowOverProduction && link.flags.HasFlag(ProductionLink.Flags.LinkNotMatched);

    /// <param name="isForSummary">If <see langword="true"/>, this call is for a summary box, at the top of a root-level or nested table.
    /// If <see langword="false"/>, this call is for collapsed recipe row.</param>
    /// <param name="initializeDrawArea">If not <see langword="null"/>, this will be called before drawing the first element. This method may choose not to draw
    /// some or all of a table's extra products, and this lets the caller suppress the surrounding UI elements if no product end up being drawn.</param>
    private void BuildTableProducts(ImGui gui, ProductionTable table, ProductionTable context, ref ImGuiUtils.InlineGridBuilder grid,
        bool isForSummary, Action<ImGui>? initializeDrawArea = null) {

        var flow = table.flow;
        int firstProduct = Array.BinarySearch(flow, new ProductionTableFlow(Database.voidEnergy, 1e-9f, null), model);

        if (firstProduct < 0) {
            firstProduct = ~firstProduct;
        }

        for (int i = firstProduct; i < flow.Length; i++) {
            float amt = flow[i].amount;

            if (isForSummary && flow[i].link is IProductionLink link) {
                amt -= table.ShownAmount(link);
            }

            if (amt <= 0f) {
                continue;
            }

            initializeDrawArea?.Invoke(gui);
            initializeDrawArea = null;

            grid.Next();
            BuildGoodsIcon(gui, flow[i].goods, flow[i].link, amt, ProductDropdownType.Product, null, context, HintLocations.OnConsumingRecipes);
        }
    }

    private static void FillRecipeList(ProductionTable table, List<RecipeRow> list) {
        foreach (var recipe in table.recipes) {
            list.Add(recipe);

            if (recipe.subgroup != null) {
                FillRecipeList(recipe.subgroup, list);
            }
        }
    }

    private static void FillLinkList(ProductionTable table, List<IProductionLink> list) {
        list.AddRange(table.allLinks);
        foreach (var recipe in table.recipes) {
            if (recipe.subgroup != null) {
                FillLinkList(recipe.subgroup, list);
            }
        }
    }

    private List<RecipeRow> GetRecipesRecursive() {
        List<RecipeRow> list = [];
        FillRecipeList(model, list);
        return list;
    }

    private static List<RecipeRow> GetRecipesRecursive(RecipeRow recipeRoot) {
        List<RecipeRow> list = [recipeRoot];

        if (recipeRoot.subgroup != null) {
            FillRecipeList(recipeRoot.subgroup, list);
        }

        return list;
    }

    private void BuildShoppingList(RecipeRow? recipeRoot) => ShoppingListScreen.Show(recipeRoot == null ? GetRecipesRecursive() : GetRecipesRecursive(recipeRoot));

    private static void BuildBeltInserterInfo(ImGui gui, Item item, float amount, float buildingCount) {
        var preferences = Project.current.preferences;
        var belt = preferences.defaultBelt;
        var inserter = preferences.defaultInserter;

        if (belt == null || inserter == null) {
            return;
        }

        float beltCount = amount / belt.beltItemsPerSecond;
        float buildingsPerHalfBelt = belt.beltItemsPerSecond * buildingCount / (amount * 2f);
        bool click = false;

        using (gui.EnterRow()) {
            click |= gui.BuildFactorioObjectButton(belt, ButtonDisplayStyle.Default) == Click.Left;
            gui.BuildText(DataUtils.FormatAmount(beltCount, UnitOfMeasure.None));

            if (buildingsPerHalfBelt > 0f) {
                gui.BuildText(LSs.ProductionTableBuildingsPerHalfBelt.L(DataUtils.FormatAmount(buildingsPerHalfBelt, UnitOfMeasure.None)));
            }
        }

        using (gui.EnterRow()) {
            int capacity = Math.Min(item.stackSize, preferences.inserterCapacity);
            float inserterBase = inserter.inserterSwingTime * amount / capacity;
            click |= gui.BuildFactorioObjectButton(inserter, ButtonDisplayStyle.Default) == Click.Left;
            string text = DataUtils.FormatAmount(inserterBase, UnitOfMeasure.None);

            if (buildingCount > 1) {
                text = LSs.ProductionTableInsertersPerBuilding.L(DataUtils.FormatAmount(inserterBase, UnitOfMeasure.None),
                    DataUtils.FormatAmount(inserterBase / buildingCount, UnitOfMeasure.None));
            }

            gui.BuildText(text);

            if (capacity > 1) {
                float withBeltSwingTime = inserter.inserterSwingTime + (2f * (capacity - 1.5f) / belt.beltItemsPerSecond);
                float inserterToBelt = amount * withBeltSwingTime / capacity;
                click |= gui.BuildFactorioObjectButton(belt, ButtonDisplayStyle.Default) == Click.Left;
                gui.AllocateSpacing(-1.5f);
                click |= gui.BuildFactorioObjectButton(inserter, ButtonDisplayStyle.Default) == Click.Left;
                text = LSs.ProductionTableApproximateInserters.L(DataUtils.FormatAmount(inserterToBelt, UnitOfMeasure.None));

                if (buildingCount > 1) {
                    text = LSs.ProductionTableApproximateInsertersPerBuilding.L(DataUtils.FormatAmount(inserterToBelt, UnitOfMeasure.None),
                        DataUtils.FormatAmount(inserterToBelt / buildingCount, UnitOfMeasure.None));
                }

                gui.BuildText(text);
            }
        }

        if (click && gui.CloseDropdown()) {
            PreferencesScreen.ShowProgression();
        }
    }

    private void BuildTableIngredients(ImGui gui, ProductionTable table, ProductionTable context, ref ImGuiUtils.InlineGridBuilder grid) {
        foreach (var flow in table.flow) {
            if (flow.amount >= 0f) {
                break;
            }

            grid.Next();
            BuildGoodsIcon(gui, flow.goods, flow.link, -flow.amount, ProductDropdownType.Ingredient, null, context, HintLocations.OnProducingRecipes);
        }
    }

    private static void DrawRecipeTagSelect(ImGui gui, RecipeRow recipe) {
        using (gui.EnterRow()) {
            for (int i = 0; i < tagIcons.Length; i++) {
                var (icon, color) = tagIcons[i];
                bool selected = i == recipe.tag;
                gui.BuildIcon(icon, color: selected ? SchemeColor.Background : color);

                if (selected) {
                    gui.DrawRectangle(gui.lastRect, color);
                }
                else {
                    var evt = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.BackgroundAlt, SchemeColor.BackgroundAlt);

                    if (evt) {
                        recipe.RecordUndo(true).tag = i;
                    }
                }
            }
        }
    }

    protected override void BuildHeader(ImGui gui) {
        base.BuildHeader(gui);
        BuildRangeAnalysisHeader(gui);
        flatHierarchyBuilder.BuildHeader(gui);
    }

    /// <summary>
    /// Builds the banner of the range analysis, shown whenever the mode is on. It describes the scenario that the sheet shows and the latest
    /// result of the analysis: red if the shown scenario stalls, orange if it slows down, yellow if it is balanced but another scenario is
    /// unbalanced or the balance is not proven, grey while the analysis runs and found nothing, and green when the balance is proven. The base
    /// scenario has the light version of the color. The banner links to the witness that the player opened (or else the best one), and to a
    /// worse witness found later; the details are in the tooltip of its text.
    /// </summary>
    private void BuildRangeAnalysisHeader(ImGui gui) {
        if (model == null || !model.rangeAnalysisEnabled) {
            return;
        }

        ChestScenario? shown = model.scenario;
        RangeAnalysis? analysis = model.rangeAnalysis;
        RangeAnalysisResult? latest = analysis?.finishedResult;
        ChestScenario? best = latest?.witness;
        ChestScenario? viewed = analysis?.viewedWitness;
        ChestScenario? target = viewed ?? best;
        ChestScenario? worse = viewed != null && best != null && best.IsWorseThan(viewed) ? best : null;
        bool updating = analysis?.result.isRunning ?? true;
        ChestScenario? described = shown ?? model.AnalysedBaseScenario();
        bool unbalanced;

        if (shown != null) {
            // While the analysis runs again after an edit, the scenario keeps the imbalances of the previous analysis. A scenario that the
            // player picked or changed is not analysed yet: until it is, the banner assumes that only the witnesses are unbalanced, and
            // describes the scenario as the witness with the same full chests.
            updating |= !shown.analysed;

            if (!shown.analysed && (viewed?.SameState(shown) == true ? viewed : best?.SameState(shown) == true ? best : null) is ChestScenario known) {
                described = known;
                unbalanced = true;
            }
            else {
                unbalanced = shown.analysed && shown.imbalances.Count > 0;
            }
        }
        else {
            unbalanced = described?.imbalances.Count > 0;
        }

        // The links to the witness, unless the sheet shows it, or it is milder than the unbalanced scenario that the sheet shows, and to a worse
        // witness. Each has the description of its target. Side by side, the link to the viewed witness is the rightmost, where the button that
        // leads to the previous view was: a double click then does not lose it.
        List<(ChestScenario scenario, bool worse, BannerButton button)> links = [];

        if (target != null && !target.SameState(shown ?? described) && !(unbalanced && described?.IsWorseThan(target) == true)) {
            links.Add((target, false, new(ShowLabel(target, false), () => model.ShowWitness(target))));
        }

        if (worse != null && !worse.SameState(shown ?? described)) {
            links.Add((worse, true, new(ShowLabel(worse, true), () => model.ShowWitness(worse))));
        }

        if (links.Count == 2) {
            // Two links side by side: say how they differ.
            links[0] = links[0] with { button = links[0].button with { tooltip = LSs.RangeAnalysisViewedHint } };
            links[1] = links[1] with { button = links[1].button with { tooltip = worse!.stall ? LSs.RangeAnalysisWorseStallHint : LSs.RangeAnalysisWorseSlowdownHint } };
        }

        BannerButton[] back = shown != null ? [new(LSs.RangeAnalysisBackToNominal, model.ShowNominal)] : [];

        if (unbalanced && described != null) {
            // The shown scenario, or the base scenario, is unbalanced: the first row describes it, and each link has a row of its own, with
            // the description of its target. The details of the shown scenario are the tooltip of the first row.
            List<BannerRow> rows = [new(UnbalancedText(described, shown != null), UnbalancedDetails(described), back)];
            rows.AddRange(links.Select(l => new BannerRow(l.worse ? WorseScenarioText(l.scenario) : OtherScenarioText(l.scenario), UnbalancedDetails(l.scenario),
                [l.button])));
            // An imbalance of unknown kind may be a stall.
            BannerColor color = described.stall || double.IsNaN(described.share) ? BannerColor.Red : BannerColor.Orange;
            BuildRangeAnalysisBanner(gui, color, shown == null, updating, UnbalancedHelp(described), [.. rows]);
        }
        else if (target != null) {
            string clause = OtherScenarioClause(target);
            string text = (shown != null ? LSs.RangeAnalysisScenarioBalancedBut : LSs.RangeAnalysisNominalBalanced).L(clause);

            BuildRangeAnalysisBanner(gui, BannerColor.Yellow, shown == null, updating, LSs.RangeAnalysisConversionHint,
                new BannerRow(text, UnbalancedDetails(target), [.. links.Select(l => l.button).Reverse(), .. back]));
        }
        else if (shown != null) {
            BuildRangeAnalysisBanner(gui, updating ? BannerColor.Grey : StatusColor(analysis?.result), false, updating, null,
                new BannerRow(LSs.RangeAnalysisScenarioBalanced, ChestsDetails(shown), back));
        }
        else {
            // No unbalanced scenario (yet): the status of the analysis, which the button of the mode also shows.
            (string status, string? hint, _) = DescribeRangeAnalysis(model);

            if (analysis?.result.status is RangeAnalysisStatus.BalanceProven or RangeAnalysisStatus.BalanceNotProven) {
                // Not in the hint itself: the tooltip of the mode button adds the hint of the mode, which already says this.
                hint += "\n\n" + LSs.RangeAnalysisExtraProductsHint;
            }

            BuildRangeAnalysisBanner(gui, StatusColor(analysis?.result), true, false, null, new BannerRow(status, hint, []));
        }
    }

    /// <summary>The color of the banner, by the state of the shown scenario and the result of the analysis.</summary>
    private enum BannerColor { Red, Orange, Yellow, Grey, Green }

    /// <summary>Returns the color of the banner that shows the status of the analysis, when no unbalanced scenario is known.</summary>
    private static BannerColor StatusColor(RangeAnalysisResult? result) => result switch {
        null or { isRunning: true } => BannerColor.Grey,
        { status: RangeAnalysisStatus.BalanceProven } => BannerColor.Green,
        { status: RangeAnalysisStatus.BalanceNotProven } => BannerColor.Yellow,
        { status: RangeAnalysisStatus.SlowdownFound } => BannerColor.Orange,
        _ => BannerColor.Red,
    };

    /// <summary>Returns the background and text colors of a banner: <paramref name="light"/> for the base scenario.</summary>
    private static (SchemeColor background, SchemeColor text) BannerSchemeColors(BannerColor color, bool light) => color switch {
        BannerColor.Red => light ? (SchemeColor.BannerRed, SchemeColor.BackgroundText) : (SchemeColor.Error, SchemeColor.ErrorText),
        BannerColor.Orange => light ? (SchemeColor.BannerOrange, SchemeColor.BackgroundText) : (SchemeColor.BannerOrangeStrong, SchemeColor.PureForeground),
        BannerColor.Yellow => light ? (SchemeColor.BannerYellow, SchemeColor.BackgroundText) : (SchemeColor.BannerYellowStrong, SchemeColor.PureForeground),
        BannerColor.Grey => light ? (SchemeColor.BannerGrey, SchemeColor.BackgroundText) : (SchemeColor.BannerGreyStrong, SchemeColor.PureForeground),
        _ => light ? (SchemeColor.BannerGreen, SchemeColor.BackgroundText) : (SchemeColor.BannerGreenStrong, SchemeColor.PureForeground),
    };

    /// <summary>Returns the label of the button that shows <paramref name="scenario"/> (<paramref name="worse"/>: than the one shown).</summary>
    private static string ShowLabel(ChestScenario scenario, bool worse) => scenario.stall ? LSs.RangeAnalysisShowStall
        : worse ? LSs.RangeAnalysisShowWorse
        : double.IsNaN(scenario.share) ? LSs.RangeAnalysisShowUnbalanced : LSs.RangeAnalysisShowSlowdown;

    /// <summary>
    /// Returns the description of the unbalanced scenario that the sheet shows (<paramref name="inScenario"/>) or of the base scenario: a stall,
    /// or a slowdown and the share at an equal split. Its full chests, the goals and the unbalanced links are in
    /// <see cref="UnbalancedDetails"/>.
    /// </summary>
    private static string UnbalancedText(ChestScenario scenario, bool inScenario) {
        if (scenario.stall) {
            return inScenario ? LSs.RangeAnalysisStallThis : LSs.RangeAnalysisStallAllRequesting;
        }

        if (!double.IsNaN(scenario.share)) {
            string share = DataUtils.FormatAmount((float)scenario.share, UnitOfMeasure.Percent);

            return inScenario ? LSs.RangeAnalysisSlowdownThis.L(share) : LSs.RangeAnalysisSlowdownAllRequesting.L(share);
        }

        return inScenario ? LSs.RangeAnalysisUnbalancedThis : LSs.RangeAnalysisUnbalancedAllRequesting;
    }

    /// <summary>Returns the text of the link to a witness that is worse than the one that the player viewed.</summary>
    private static string WorseScenarioText(ChestScenario scenario) => scenario.stall ? LSs.RangeAnalysisFoundStall : LSs.RangeAnalysisFoundBiggerSlowdown;

    /// <summary>Returns <see cref="OtherScenarioText"/> as a clause for "…, but __1__.".</summary>
    private static string OtherScenarioClause(ChestScenario scenario) => scenario.stall
        ? ByChests(scenario, LSs.RangeAnalysisClauseStallBase, LSs.RangeAnalysisClauseStallFullChests)
        : !double.IsNaN(scenario.share) ? ByChests(scenario, LSs.RangeAnalysisClauseSlowdownBase, LSs.RangeAnalysisClauseSlowdownFullChests)
        : ByChests(scenario, LSs.RangeAnalysisClauseUnbalancedBase, LSs.RangeAnalysisClauseUnbalancedFullChests);

    /// <summary>Returns the short description of an unbalanced scenario that the sheet does not show (it has no share).</summary>
    private static string OtherScenarioText(ChestScenario scenario) => scenario.stall
        ? ByChests(scenario, LSs.RangeAnalysisStallBase, LSs.RangeAnalysisStallFullChests)
        : !double.IsNaN(scenario.share) ? ByChests(scenario, LSs.RangeAnalysisSlowdownBase, LSs.RangeAnalysisSlowdownFullChests)
        : ByChests(scenario, LSs.RangeAnalysisUnbalancedBase, LSs.RangeAnalysisUnbalancedFullChests);

    /// <summary>Returns the text for the chests of the scenario: the base scenario, or some chests full.</summary>
    private static string ByChests(ChestScenario scenario, string baseScenario, string fullChests) => scenario.fullChests.Count == 0 ? baseScenario : fullChests;

    private static string GoodsNames(IEnumerable<IProductionLink> links) => string.Join(LSs.ListSeparator, links.Select(l => l.goods.target.locName));

    /// <summary>
    /// Returns the full chests of a scenario, for the tooltip of the banner, or <see langword="null"/> if it has none. When all chests or all but
    /// one are full, it names only the requesting chest, if any.
    /// </summary>
    private static string? ChestsDetails(ChestScenario scenario) => scenario.fullChests.Count == 0 ? null
        : scenario.requestingChests switch {
            [] => LSs.RangeAnalysisAllChestsFullHint,
            [ProductionLink alone] => LSs.RangeAnalysisOnlyChestRequestingHint.L(alone.goods.target.locName),
            _ => LSs.RangeAnalysisFullChestsHint.L(GoodsNames(scenario.fullChests)),
        };

    /// <summary>
    /// Returns the details of an unbalanced scenario for the tooltip of the banner: its full chests, the goals that stall or are the slowest,
    /// and all links that cannot be balanced, as paragraphs.
    /// </summary>
    private static string UnbalancedDetails(ChestScenario scenario) {
        List<string> paragraphs = [];

        if (ChestsDetails(scenario) is string chests) {
            paragraphs.Add(chests);
        }

        if (scenario.slowestGoals.Count > 0) {
            string goals = GoodsNames(scenario.slowestGoals);
            paragraphs.Add(scenario.stall ? LSs.RangeAnalysisStalledHint.L(goals) : LSs.RangeAnalysisSlowestHint.L(goals));
        }

        if (scenario.imbalances.Count > 0) {
            paragraphs.Add(string.Join("\n", scenario.imbalances.Select(ImbalanceText)));
        }

        return string.Join("\n\n", paragraphs);
    }

    /// <summary>Returns the surplus or shortage of an unbalanced link, for the tooltip of the banner.</summary>
    private static string ImbalanceText(RangeImbalance imbalance) {
        IObjectWithQuality<Goods> goods = imbalance.link.goods;
        string amount = DataUtils.FormatAmount(MathF.Abs(imbalance.amount), goods.target.flowUnitOfMeasure);

        return imbalance.amount > 0 ? LSs.RangeAnalysisSurplus.L(goods.target.locName, amount) : LSs.RangeAnalysisShortage.L(goods.target.locName, amount);
    }

    /// <summary>Returns the help of an unbalanced scenario: how the imbalance is described, and for a slowdown what the equal split means.</summary>
    private static string UnbalancedHelp(ChestScenario scenario) => scenario.stall || double.IsNaN(scenario.share) ? LSs.RangeAnalysisConversionHint
        : LSs.RangeAnalysisEqualSplitHint + "\n\n" + LSs.RangeAnalysisConversionHint;

    /// <summary>
    /// Builds the small button that switches the range analysis mode, in the left corner of the column headers. Its color shows the status of
    /// the analysis, and its tooltip describes it.
    /// </summary>
    private void BuildRangeAnalysisButton(ImGui gui) {
        if (model == null) {
            return;
        }

        bool enabled = model.rangeAnalysisEnabled;
        (string status, string? hint, SchemeColor color) = enabled ? DescribeRangeAnalysis(model)
            : (LSs.RangeAnalysisOff, null, SchemeColor.BackgroundTextFaint);
        string tooltip = LSs.RangeAnalysis + ": " + status + (hint == null ? "" : "\n" + hint) + "\n\n" + LSs.RangeAnalysisHint + "\n\n"
            + (enabled ? LSs.RangeAnalysisClickToSwitchOff : LSs.RangeAnalysisClickToSwitchOn);

        // The same size and position as the menu buttons of the other column headers (TextDataColumn.BuildHeader).
        Rect cell = gui.statePosition;
        Rect rect = new Rect(cell.X + ((cell.Width - 2f) / 2), cell.Y - 0.1f, 2f, 2f);

        if (gui.isBuilding) {
            gui.DrawIcon(rect, Icon.Chest, color);
        }

        ButtonEvent evt = gui.BuildButton(rect, SchemeColor.None, SchemeColor.Grey);

        if (evt == ButtonEvent.MouseOver) {
            gui.ShowTooltip(rect, tooltip, 25f);
        }
        else if (evt == ButtonEvent.Click) {
            model.rangeAnalysisEnabled = !enabled;
        }
    }

    /// <summary>Returns the status of the analysis of <paramref name="table"/>, its hint, and the color of the icon of the mode button.</summary>
    private static (string text, string? hint, SchemeColor iconColor) DescribeRangeAnalysis(ProductionTable table) {
        RangeAnalysisResult? result = table.rangeAnalysis?.result;

        return result?.status switch {
            null or RangeAnalysisStatus.Waiting => (LSs.RangeAnalysisWaiting, null, SchemeColor.BackgroundText),
            RangeAnalysisStatus.Analysing => (LSs.RangeAnalysisSingleChests, LSs.RangeAnalysisSingleChestsHint, SchemeColor.BackgroundText),
            RangeAnalysisStatus.StallFound => (LSs.RangeAnalysisStallFound, null, SchemeColor.Error),
            RangeAnalysisStatus.SlowdownFound => (LSs.RangeAnalysisSlowdownFound, null, SchemeColor.WarningIcon),
            RangeAnalysisStatus.BalanceProven when !table.VariableChests().Any() => (LSs.RangeAnalysisNoChests, LSs.RangeAnalysisNoChestsHint, SchemeColor.GreenIcon),
            RangeAnalysisStatus.BalanceProven => (LSs.RangeAnalysisProven, LSs.RangeAnalysisProvenHint, SchemeColor.GreenIcon),
            RangeAnalysisStatus.BalanceNotProven when result.noStallProven => (LSs.RangeAnalysisNoStallNotProven, LSs.RangeAnalysisNoStallNotProvenHint, SchemeColor.BackgroundText),
            RangeAnalysisStatus.BalanceNotProven => (LSs.RangeAnalysisNotProven, LSs.RangeAnalysisNotProvenHint, SchemeColor.BackgroundText),
            _ => (LSs.RangeAnalysisFailed.L(result.error ?? ""), null, SchemeColor.Error),
        };
    }

    /// <summary>The padding of the buttons of the banner: smaller than usual, so that the banner stays one line of text high.</summary>
    private static readonly Padding BannerButtonPadding = new(0.5f, 0.1f);

    private readonly record struct BannerButton(string label, Action action, string? tooltip = null);

    /// <summary>One row of the banner: a text with its tooltip, and the buttons.</summary>
    private readonly record struct BannerRow(string text, string? details, BannerButton[] buttons);

    /// <summary>
    /// Builds the banner of the range analysis: rows with a text on the left (wrapped if needed, with its details in a tooltip) and the
    /// buttons side by side on the right, and a help icon at the right end of the first row. The buttons are low, so a row is about one line of
    /// text high.
    /// </summary>
    /// <param name="help">The tooltip of the help icon, or <see langword="null"/> for no icon.</param>
    private static void BuildRangeAnalysisBanner(ImGui gui, BannerColor color, bool light, bool updating, string? help, params BannerRow[] rows) {
        (SchemeColor background, SchemeColor text) = BannerSchemeColors(color, light);

        using (gui.EnterGroup(new Padding(0.5f, 0.2f), RectAllocator.LeftAlign, text)) {
            for (int i = 0; i < rows.Length; i++) {
                (string rowText, string? details, BannerButton[] buttons) = rows[i];

                using (gui.EnterRow(allocator: RectAllocator.RightRow)) {
                    if (i == 0 && help != null) {
                        gui.BuildIcon(Icon.Help, 1.25f, text);
                        _ = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.None).WithTooltip(gui, help);
                    }

                    foreach ((string label, Action action, string? tooltip) in buttons.Reverse()) {
                        ButtonEvent evt = gui.BuildButton(label, padding: BannerButtonPadding);

                        if (tooltip != null) {
                            _ = evt.WithTooltip(gui, tooltip);
                        }

                        if (evt) {
                            action();
                        }
                    }

                    gui.allocator = RectAllocator.RemainingRow;

                    if (updating && i == 0) {
                        rowText += " " + LSs.RangeAnalysisUpdating;
                    }

                    // Next to buttons the text starts at the height of their text.
                    gui.BuildText(rowText, TextBlockDisplayStyle.WrappedText, topOffset: buttons.Length > 0 ? BannerButtonPadding.top : 0f);

                    if (details != null) {
                        _ = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.None).WithTooltip(gui, details);
                    }
                }
            }
        }

        if (gui.isBuilding) {
            gui.DrawRectangle(gui.lastRect, background);
        }
    }

    protected override void BuildPageTooltip(ImGui gui, ProductionTable contents) {
        foreach (var link in contents.allLinks) {
            if (link.amount != 0f) {
                using (gui.EnterRow()) {
                    gui.BuildFactorioObjectIcon(link.goods);
                    using (gui.EnterGroup(default, RectAllocator.LeftAlign, spacing: 0)) {
                        gui.BuildText(link.goods.target.locName);
                        gui.BuildText(DataUtils.FormatAmount(link.amount, link.goods.target.flowUnitOfMeasure));
                    }
                }
            }
        }

        foreach (var row in contents.recipes) {
            if (row.recipe != null && row.fixedBuildings != 0 && row.entity != null) {
                using (gui.EnterRow()) {
                    gui.BuildFactorioObjectIcon(row.recipe);
                    using (gui.EnterGroup(default, RectAllocator.LeftAlign, spacing: 0)) {
                        gui.BuildText(row.recipe.target.locName);
                        gui.BuildText(row.entity.target.locName + ": " + DataUtils.FormatAmount(row.fixedBuildings, UnitOfMeasure.None));
                    }
                }
            }

            if (row.subgroup != null) {
                BuildPageTooltip(gui, row.subgroup);
            }
        }
    }

    private static readonly Dictionary<WarningFlags, LocalizableString0> WarningsMeaning = new()
    {
        {WarningFlags.AssumesNauvisSolarRatio, LSs.WarningDescriptionAssumesNauvisSolar},
        {WarningFlags.ReactorsNeighborsFromPrefs, LSs.WarningDescriptionAssumesReactorFormation},
        {WarningFlags.FuelUsageInputLimited, LSs.WarningDescriptionHasMaxFuelConsumption},
        {WarningFlags.AsteroidCollectionNotModelled, LSs.WarningDescriptionAsteroidCollectors},
        {WarningFlags.AssumesFulgoraAndModel, LSs.WarningDescriptionAssumesFulgoranLightning},
        {WarningFlags.UselessQuality, LSs.WarningDescriptionUselessQuality},
        {WarningFlags.ExcessProductivity, LSs.WarningDescriptionExcessProductivityBonus},
        {WarningFlags.RecipeNotAllowed, LSs.WarningDescriptionRecipeNotAllowed},
        {WarningFlags.EntityNotAllowed, LSs.WarningDescriptionEntityNotAllowed},
        {WarningFlags.FuelSetNotAccepted, LSs.WarningDescriptionFuelSetNotAccepted},

        {WarningFlags.EntityNotSpecified, LSs.WarningDescriptionEntityNotSpecified},
        {WarningFlags.FuelNotSpecified, LSs.WarningDescriptionFuelNotSpecified},
        {WarningFlags.FuelTemperatureExceedsMaximum, LSs.WarningDescriptionFluidTooHot},
        {WarningFlags.FuelDoesNotProvideEnergy, LSs.WarningDescriptionFuelDoesNotProvideEnergy},
        {WarningFlags.FuelWithTemperatureNotLinked, LSs.WarningDescriptionFluidWithTemperature},

        {WarningFlags.DeadlockCandidate, LSs.WarningDescriptionDeadlockCandidate},
        {WarningFlags.OverproductionRequired, LSs.WarningDescriptionOverproductionRequired},
        {WarningFlags.ExceedsBuiltCount, LSs.WarningDescriptionNeedsMoreBuildings},
    };

    private static readonly (Icon icon, SchemeColor color)[] tagIcons = [
        (Icon.Empty, SchemeColor.BackgroundTextFaint),
        (Icon.Check, SchemeColor.Green),
        (Icon.Warning, SchemeColor.WarningIcon),
        (Icon.Error, SchemeColor.Error),
        (Icon.Edit, SchemeColor.Primary),
        (Icon.Help, SchemeColor.BackgroundText),
        (Icon.Time, SchemeColor.BackgroundText),
        (Icon.DarkMode, SchemeColor.BackgroundText),
        (Icon.Settings, SchemeColor.BackgroundText),
    ];

    protected override void BuildContent(ImGui gui) {
        if (model == null) {
            return;
        }

        if (gui.action == ImGuiAction.MouseDown && gui.mousePresent) {
            clickedRow = flatHierarchyBuilder.FindRowAt(gui.mousePosition.Y);
        }

        BuildSummary(gui, model);
        gui.AllocateSpacing();
        flatHierarchyBuilder.Build(gui);
        gui.SetMinWidth(flatHierarchyBuilder.width);
    }

    private static void AddDesiredProductAtLevel(ProductionTable table) => SelectMultiObjectPanel.SelectWithQuality(
        Database.goods.all.Except(table.linkMap.Where(p => p.Value.amount != 0).Select(p => p.Key.target)).Where(g => g.isLinkable),
        new(LSs.ProductionTableAddDesiredProduct, Multiple: true, SelectedQuality: Quality.Normal),
        product => {
            if (table.linkMap.TryGetValue(product, out var existing) && existing is ProductionLink link) {
                if (link.amount != 0) {
                    return;
                }

                link.RecordUndo().amount = 1f;
            }
            else {
                table.RecordUndo().links.Add(new ProductionLink(table, product.target.With(product.quality)) { amount = 1f });
                table.RebuildLinkMap();
            }
        });

    private void BuildSummary(ImGui gui, ProductionTable table) {
        bool isRoot = table == model;
        if (!isRoot && !table.containsDesiredProducts) {
            return;
        }

        Padding pad = new Padding(1f, 0.2f);
        int elementsPerRow = MathUtils.Floor((flatHierarchyBuilder.width - pad.left - pad.right) / (ElementWidth + ElementSpacing));
        gui.spacing = 1f;
        using (gui.EnterGroup(pad)) {
            gui.BuildText(LSs.ProductionTableDesiredProducts);
            using ImGuiUtils.InlineGridBuilder grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing, elementsPerRow);
            foreach (var link in table.links.ToList()) {
                if (link.amount != 0f) {
                    grid.Next();
                    DrawDesiredProduct(gui, link);
                }
            }

            grid.Next();
            if (gui.BuildButton(Icon.Plus, SchemeColor.Primary, SchemeColor.PrimaryAlt, size: 2.5f)) {
                AddDesiredProductAtLevel(table);
            }
        }

        if (gui.isBuilding) {
            gui.DrawRectangle(gui.lastRect, SchemeColor.Background, RectangleBorder.Thin);
        }

        if (table.flow.Length > 0 && table.flow[0].amount < 0) {
            using (gui.EnterGroup(pad)) {
                gui.BuildText(isRoot ? LSs.ProductionTableSummaryIngredients : LSs.ProductionTableImportIngredients);
                ImGuiUtils.InlineGridBuilder grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing, elementsPerRow);
                BuildTableIngredients(gui, table, table, ref grid);
                grid.Dispose();
            }

            if (gui.isBuilding) {
                gui.DrawRectangle(gui.lastRect, SchemeColor.Background, RectangleBorder.Thin);
            }
        }

        if (table.flow.Length > 0 && table.flow[^1].amount > 0) {
            ImGui.Context? context = null;
            ImGuiUtils.InlineGridBuilder grid = default;
            void initializeGrid(ImGui gui) {
                context = gui.EnterGroup(pad);
                gui.BuildText(isRoot ? LSs.ProductionTableExtraProducts : LSs.ProductionTableExportProducts);
                grid = gui.EnterInlineGrid(ElementWidth, ElementSpacing, elementsPerRow);
            }

            BuildTableProducts(gui, table, table, ref grid, true, initializeGrid);

            if (context != null) {
                grid.Dispose();
                context.Value.Dispose();

                if (gui.isBuilding) {
                    gui.DrawRectangle(gui.lastRect, SchemeColor.Background, RectangleBorder.Thin);
                }
            }
        }
    }
}
