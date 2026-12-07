using System;
using System.Collections.Generic;
using System.Linq;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

public partial class ProductionTableView {
    /// <summary>
    /// The top of the fuel menu of a row, which selects its fuels: the star, the fuel sets and the list of fuels. Created once for the open menu,
    /// so it keeps the measurements of the last build.
    /// </summary>
    private sealed class FuelMenu(ImGui targetGui, Rect rect, Padding padding, RecipeRow recipe) {
        private FuelSetsSection? setsSection;
        private FuelSetsSection? builtSetsSection;
        private float menuTop;

        public void Build(ImGui gui) {
            menuTop = gui.statePosition.Y;
            builtSetsSection = null;

            if (recipe.entity is null) {
                return;
            }

            EntityEnergy? energy = recipe.entity.target.energy;

            if (energy == null || energy.fuels.Length == 0) {
                gui.BuildText(LSs.ProductionTableAlertNoKnownFuels);
            }
            else if (energy.fuels.Length > 1 || energy.fuels[0] != recipe.fuel?.target) {
                Func<Goods, string> fuelDisplayFunc = energy.type == EntityEnergyType.FluidHeat
                     ? g => DataUtils.FormatAmount(g.fluid?.heatValue ?? 0, UnitOfMeasure.Megajoule)
                     : g => DataUtils.FormatAmount(g.fuelValue, UnitOfMeasure.Megajoule);

                BuildFuelSetStar(gui, recipe);
                Goods[] accepted = energy.fuels;

                if (Project.current.preferences.fuelSets.Any(s => s.fuels.Any(accepted.Contains))) {
                    gui.BuildText(LSs.ProductionTableFuelSets);
                    setsSection ??= new FuelSetsSection(recipe, accepted, () => targetGui.ShowDropDown(rect, g => {
                        g.BuildText(LSs.ProductionTableFuelSets);
                        BuildFuelSets(g, recipe, accepted, null);
                    }, padding, 25f));
                    float windowHeight = targetGui.window?.rootGui.contentSize.Y ?? float.PositiveInfinity;
                    setsSection.Build(gui, windowHeight - padding.top - padding.bottom);
                    builtSetsSection = setsSection;
                }

                if (gui.BuildButton(LSs.ProductionTableManageFuelSets) && gui.CloseDropdown()) {
                    FuelSetsScreen.Show(recipe.fuelSet);
                }

                if (recipe.fuelSet is FuelSet set) {
                    gui.BuildText(LSs.ProductionTableFuelListLeavesSet.L(set.number), TextBlockDisplayStyle.WrappedText);
                }

                BuildFuelList(gui, recipe, accepted, fuelDisplayFunc);
            }
        }

        /// <summary>
        /// Measures the menu at the end of its build (see <see cref="FuelSetsSection.MeasureMenu"/>).
        /// </summary>
        public void MeasureMenu(ImGui gui) => builtSetsSection?.MeasureMenu(gui, menuTop);
    }

    /// <summary>
    /// Builds the "+N" button of the <paramref name="others"/>, the fuels that the <paramref name="recipe"/> does not burn now. Its tooltip lists
    /// them, and a click opens the fuel menu of the <paramref name="firstBurned"/> fuel.
    /// </summary>
    private void BuildOtherFuelsButton(ImGui gui, RecipeRow recipe, RecipeRowIngredient firstBurned, RecipeRowIngredient[] others, float height) {
        Rect rect = gui.AllocateRect(3f, height);
        gui.DrawText(rect, "+" + others.Length, RectAlignment.Middle);
        ButtonEvent evt = gui.BuildButton(rect, SchemeColor.None, SchemeColor.Grey);

        if (evt == ButtonEvent.MouseOver) {
            gui.ShowTooltip(rect, g => {
                g.BuildText(LSs.ProductionTableOtherFuels, TextBlockDisplayStyle.WrappedText);

                foreach (RecipeRowIngredient other in others) {
                    g.BuildFactorioObjectIconWithName(other.Goods);
                }
            });
        }
        else if (evt == ButtonEvent.Click && firstBurned.Goods is IObjectWithQuality<Goods> fuel) {
            OpenProductDropdown(gui, rect, fuel, firstBurned.Amount, firstBurned.Link, ProductDropdownType.Fuel, recipe, recipe.linkRoot,
                firstBurned.Variants);
        }
    }

    /// <summary>
    /// Builds the list of the fuels that the building of the <paramref name="recipe"/> accepts. A click selects only that fuel. A Ctrl+click adds
    /// the fuel to the fuels of the row or removes it, and keeps the list open.
    /// </summary>
    private static void BuildFuelList(ImGui gui, RecipeRow recipe, Goods[] accepted, Func<Goods, string> fuelDisplayFunc) {
        ObjectSelectOptions<Goods> options = new(LSs.ProductionTableSelectFuel, DataUtils.FavoriteFuel, Multiple: true,
            Checkmark: g => recipe.fuelSet is null && recipe.fuels.Any(f => f.target == g), ExtraText: fuelDisplayFunc);

        using (gui.EnterGroup(default, RectAllocator.Stretch)) {
            if (gui.BuildInlineObjectList(accepted, out Goods? selected, options)) {
                if (InputSystem.Instance.control) {
                    recipe.RecordUndo().ToggleFuel(selected.With(Quality.Normal));
                }
                else {
                    recipe.RecordUndo().SetFuels([selected.With(Quality.Normal)]);
                    _ = gui.CloseDropdown();
                }
            }

            if (accepted.Length > options.MaxCount && gui.BuildButton(LSs.SeeFullListButton) && gui.CloseDropdown()) {
                List<IObjectWithQuality<Goods>> selectedFuels = [];

                SelectMultiObjectPanel.Select(accepted, options, fuel => selectedFuels.Add(fuel.With(Quality.Normal)), () => {
                    if (selectedFuels.Count > 0) {
                        recipe.RecordUndo().SetFuels(selectedFuels);
                    }
                });
            }

            gui.BuildText(LSs.SelectMultipleObjectsHint, TextBlockDisplayStyle.HintText);
        }
    }

    /// <summary>
    /// Builds the star that saves the fuels of the <paramref name="recipe"/> as a new fuel set that the row burns, or deletes the set that the row
    /// burns. For a row with one favorite fuel and no set, the star removes the fuel from the favorites.
    /// </summary>
    private static void BuildFuelSetStar(ImGui gui, RecipeRow recipe) {
        ProjectPreferences preferences = Project.current.preferences;
        Goods[] fuels = [.. recipe.fuels.Select(f => f.target)];
        FuelSet? set = recipe.fuelSet;
        bool isFavoriteFuel = set is null && fuels.Length == 1 && preferences.favorites.Contains(fuels[0]);

        using (gui.EnterRow(0.5f, RectAllocator.LeftRow)) {
            gui.BuildIcon(set is not null || isFavoriteFuel ? Icon.StarFull : Icon.StarEmpty);
            gui.RemainingRow().BuildText(set is not null ? LSs.ProductionTableFuelSet.L(set.number) : isFavoriteFuel ? LSs.Favorite
                : fuels.Length > 1 ? LSs.ProductionTableSaveFuelSet : LSs.ProductionTableAddFuelToFavorites);
        }

        if (gui.OnClick(gui.lastRect)) {
            if (set is not null) {
                preferences.RemoveFuelSet(set);
            }
            else if (isFavoriteFuel) {
                preferences.ToggleFavorite(fuels[0]);
            }
            else {
                recipe.RecordUndo().fuelSetId = preferences.AddFuelSet(fuels).id;
            }
        }
    }

    /// <summary>
    /// Builds the fuel sets of which the building of the <paramref name="recipe"/> accepts any fuel, newest first after the set that the row
    /// burns, which has a checkmark. A click makes the row burn the set.
    /// </summary>
    /// <param name="setBottoms">If not <see langword="null"/>, gets the bottom of each set when the sets are built.</param>
    private static void BuildFuelSets(ImGui gui, RecipeRow recipe, Goods[] accepted, List<float>? setBottoms) {
        if (gui.isBuilding) {
            setBottoms?.Clear();
        }

        Dictionary<Guid, int> rowCounts = FuelSetsScreen.CountRows();

        // The set of the row first, so that it is shown even if not all sets fit.
        foreach (FuelSet set in Project.current.preferences.fuelSets.OrderBy(s => s.id != recipe.fuelSetId)) {
            if (!set.fuels.Any(accepted.Contains)) {
                continue;
            }

            if (FuelSetsScreen.BuildSetButton(gui, set, rowCounts.GetValueOrDefault(set.id), accepted, SchemeColor.None, recipe.fuelSetId == set.id)
                && gui.CloseDropdown()) {

                recipe.RecordUndo().SetFuelSet(set);
            }

            if (gui.isBuilding) {
                setBottoms?.Add(gui.lastRect.Bottom);
            }
        }
    }

    /// <summary>
    /// The fuel sets in the fuel menu of a row: as many as fit into the window with the rest of the menu, and a "See full list" button if some do
    /// not fit; the set of the row is always shown. All sets are built in their own panel, which measures them, and the panel shows only those
    /// that fit.
    /// </summary>
    private sealed class FuelSetsSection {
        private readonly ImGui setsPanel;
        private readonly List<float> setBottoms = [];
        private readonly Action showAllSets;
        private readonly RecipeRow recipe;
        private readonly Goods[] accepted;
        // Measured in the last build.
        private float otherHeight, buttonHeight, sectionHeight;
        private bool measurementChanged;
        private float shownHeight;
        private bool allShown = true;

        /// <param name="showAllSets">Called by the "See full list" button.</param>
        public FuelSetsSection(RecipeRow recipe, Goods[] accepted, Action showAllSets) {
            setsPanel = new ImGui(gui => BuildFuelSets(gui, recipe, accepted, setBottoms), default, clip: true);
            this.showAllSets = showAllSets;
            this.recipe = recipe;
            this.accepted = accepted;
        }

        /// <param name="maxHeight">The height of the window, without the padding of the menu.</param>
        public void Build(ImGui gui, float maxHeight) {
            float top = gui.statePosition.Y;

            if (gui.isBuilding) {
                // The checkmark depends on the fuels of the row, which the rest of the menu can change.
                setsPanel.MarkEverythingForRebuild();
                _ = setsPanel.CalculateState(gui.statePosition.Width);
                ChooseShownSets(maxHeight - otherHeight, gui.spacing);
            }

            if (shownHeight > 0) {
                gui.DrawPanel(gui.AllocateRect(0f, shownHeight), setsPanel);
            }

            if (!allShown) {
                if (gui.BuildButton(LSs.SeeFullListButton)) {
                    showAllSets();
                }

                if (gui.isBuilding) {
                    measurementChanged |= gui.lastRect.Height != buttonHeight;
                    buttonHeight = gui.lastRect.Height;
                }
            }

            if (gui.isBuilding) {
                sectionHeight = gui.statePosition.Y - top;
            }
        }

        private void ChooseShownSets(float available, float spacing) {
            allShown = setBottoms.Count == 0 || spacing + setBottoms[^1] <= available;
            int shown = setBottoms.Count;

            if (!allShown) {
                // The sets, the button and the spacing before each of them.
                float forSets = available - (2 * spacing) - buttonHeight;

                // The set of the row, built first, is shown even if it does not fit; then the menu scrolls.
                int minShown = recipe.fuelSet?.fuels.Any(accepted.Contains) == true ? 1 : 0;

                for (shown = 0; shown < setBottoms.Count && (shown < minShown || setBottoms[shown] <= forSets); shown++) { }
            }

            shownHeight = shown > 0 ? setBottoms[shown - 1] : 0f;
        }

        /// <summary>
        /// Measures the rest of the menu at the end of its build. If the measurements changed, asks for another build at once, so that the shown
        /// sets fit.
        /// </summary>
        /// <param name="menuTop">The top of the contents of the menu.</param>
        public void MeasureMenu(ImGui gui, float menuTop) {
            if (!gui.isBuilding) {
                return;
            }

            float other = gui.statePosition.Y - menuTop - sectionHeight;

            if (other != otherHeight || measurementChanged) {
                otherHeight = other;
                measurementChanged = false;
                gui.MarkEverythingForRebuild();
            }
        }
    }

    /// <summary>
    /// Opens the panel of Mass set fuel, which gives the selected fuel set or the selected fuels to the rows of this sheet (see
    /// <see cref="ProductionTable.SetFuelSetOfAllRows"/> and <see cref="ProductionTable.SetFuelsOfAllRows"/>). Selecting a set clears the
    /// selected fuels, and selecting a fuel clears the selected set.
    /// </summary>
    private void MassSetFuel() {
        List<FuelSet> sets = Project.current.preferences.fuelSets;
        Dictionary<Guid, int> rowCounts = FuelSetsScreen.CountRows();
        QualitySelectOptions<Goods> options = new(LSs.ProductionTableMassSetFuel, DataUtils.FavoriteFuel, Multiple: true, SelectedQuality: Quality.Normal);
        FuelSet? selectedSet = null;
        List<Goods> selection = [];
        List<IObjectWithQuality<Goods>> selected = [];

        SelectMultiObjectPanel.SelectWithQuality(FuelSetsScreen.AllFuels, options, selected.Add, () => {
            if (selectedSet is not null) {
                model.SetFuelSetOfAllRows(selectedSet);
            }
            else if (selected.Count > 0) {
                foreach (IObjectWithQuality<Goods> fuel in selected) {
                    DataUtils.FavoriteFuel.AddToFavorite(fuel.target, 10);
                }

                model.SetFuelsOfAllRows(selected);
            }
        }, gui => {
            if (selection.Count > 0) {
                selectedSet = null;
            }

            if (sets.Count > 0) {
                gui.BuildText(LSs.ProductionTableFuelSets, Font.subheader);

                foreach (FuelSet set in sets) {
                    SchemeColor background = set == selectedSet ? SchemeColor.Primary : SchemeColor.None;

                    if (FuelSetsScreen.BuildSetButton(gui, set, rowCounts.GetValueOrDefault(set.id), null, background, null)) {
                        selectedSet = set == selectedSet ? null : set;
                        selection.Clear();
                    }
                }
            }

            gui.BuildText(LSs.ProductionTableMassSetFuelHint, TextBlockDisplayStyle.WrappedText);
            gui.AllocateSpacing();
        }, selection);
    }
}
