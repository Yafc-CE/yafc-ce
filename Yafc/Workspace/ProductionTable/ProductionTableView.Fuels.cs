using System;
using System.Collections.Generic;
using System.Linq;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

public partial class ProductionTableView {
    /// <summary>
    /// The fuel menu shows at most this number of fuel sets, and a "See full list" button if there are more.
    /// </summary>
    private const int MaxShownFuelSets = 3;

    /// <summary>
    /// The panel of Mass set fuel shows this number of fuel sets with one line of icons, and scrolls a longer list.
    /// </summary>
    private const int MassSetListSize = 4;
    private const float MassSetListSpacing = 0.5f;
    private static readonly float MaxMassSetListHeight = (MassSetListSize * IconDisplayStyle.Default.Size) + ((MassSetListSize - 1) * MassSetListSpacing);

    /// <summary>
    /// Builds the top of the fuel menu of the <paramref name="recipe"/>, which selects its fuels: the favorite button, the fuel sets and the
    /// list of fuels.
    /// </summary>
    /// <param name="targetGui">The gui that shows the menu, and the list of all sets in its place.</param>
    /// <param name="rect">The place in <paramref name="targetGui"/> that the menu belongs to.</param>
    private static void BuildFuelMenu(ImGui gui, ImGui targetGui, Rect rect, RecipeRow recipe) {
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

            BuildFavoriteFuelsButton(gui, recipe);
            Goods[] acceptedFuels = energy.fuels;
            FuelSet[] sets = GetFuelSets(recipe, acceptedFuels);

            if (sets.Length > 0) {
                gui.BuildText(LSs.ProductionTableFuelSets);
                BuildFuelSets(gui, recipe, acceptedFuels, sets.Take(MaxShownFuelSets));

                if (sets.Length > MaxShownFuelSets && gui.BuildButton(LSs.SeeFullListButton)) {
                    targetGui.ShowDropDown(rect, g => {
                        g.BuildText(LSs.ProductionTableFuelSets);
                        BuildFuelSets(g, recipe, acceptedFuels, GetFuelSets(recipe, acceptedFuels));
                    }, new Padding(1f), GoodsDropdownWidth);
                }
            }

            if (gui.BuildButton(LSs.FuelSetsManage) && gui.CloseDropdown()) {
                FuelSetsScreen.Show(recipe.fuelSet);
            }

            if (recipe.fuelSet is FuelSet set) {
                gui.BuildText(LSs.ProductionTableFuelListLeavesSet.L(set.number), TextBlockDisplayStyle.WrappedText);
            }

            BuildFuelList(gui, recipe, acceptedFuels, fuelDisplayFunc);
        }
    }

    /// <summary>
    /// Builds the button that shows the <paramref name="otherFuels"/>, the fuels that the <paramref name="recipe"/> does not burn now, in the row
    /// ("+N", with a tooltip that lists them), or hides them again ("-N").
    /// </summary>
    /// <param name="shown">Whether the row shows the <paramref name="otherFuels"/> now.</param>
    private void BuildOtherFuelsButton(ImGui gui, RecipeRow recipe, RecipeRowIngredient[] otherFuels, bool shown, float height) {
        Rect rect = gui.AllocateRect(ElementWidth, height);
        gui.DrawText(rect, (shown ? "-" : "+") + otherFuels.Length, RectAlignment.Middle);
        ButtonEvent evt = gui.BuildButton(rect, SchemeColor.None, SchemeColor.Grey);

        if (evt == ButtonEvent.MouseOver && shown) {
            gui.ShowTooltip(rect, LSs.ProductionTableHideOtherFuels);
        }
        else if (evt == ButtonEvent.MouseOver) {
            gui.ShowTooltip(rect, g => {
                g.BuildText(LSs.ProductionTableOtherFuels, TextBlockDisplayStyle.WrappedText);

                foreach (RecipeRowIngredient otherFuel in otherFuels) {
                    g.BuildFactorioObjectIconWithName(otherFuel.Goods);
                }
            });
        }
        else if (evt == ButtonEvent.Click) {
            _ = shown ? _rowsShowingAllFuels.Remove(recipe) : _rowsShowingAllFuels.Add(recipe);
            // The button moves, but its tooltip would stay until the mouse leaves the old place.
            gui.window?.HideTooltip();
            Rebuild();
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> if the amount of the <paramref name="goods"/> can be fixed in the <paramref name="recipe"/>. In a row with
    /// several fuels, the amounts of the fuels and spent fuels depend on the solution, so they cannot be fixed.
    /// </summary>
    private static bool CanFixAmount(RecipeRow recipe, IObjectWithQuality<Goods> goods, ProductDropdownType type) => type switch {
        ProductDropdownType.Fuel => !recipe.hasSeveralFuels,
        ProductDropdownType.Product => recipe.CanFixProduct(goods),
        _ => true,
    };

    /// <summary>
    /// Builds the list of the fuels that the building of the <paramref name="recipe"/> accepts. A click selects only that fuel. A Ctrl+click adds
    /// the fuel to the fuels of the row or removes it (see <see cref="RecipeRow.ToggleFuel"/>), and keeps the list open.
    /// </summary>
    private static void BuildFuelList(ImGui gui, RecipeRow recipe, Goods[] acceptedFuels, Func<Goods, string> fuelDisplayFunc) {
        ObjectSelectOptions<Goods> options = new(LSs.ProductionTableSelectFuel, DataUtils.FavoriteFuel, Multiple: true,
            Checkmark: g => recipe.fuelSet is null && recipe.fuels.Any(f => f.target == g), ExtraText: fuelDisplayFunc);

        using (gui.EnterGroup(default, RectAllocator.Stretch)) {
            if (gui.BuildInlineObjectList(acceptedFuels, out Goods? selected, options)) {
                if (InputSystem.Instance.control) {
                    recipe.RecordUndo().ToggleFuel(selected.With(Quality.Normal));
                }
                else {
                    recipe.RecordUndo().SetFuels([selected.With(Quality.Normal)]);
                    _ = gui.CloseDropdown();
                }
            }

            if (acceptedFuels.Length > options.MaxCount && gui.BuildButton(LSs.SeeFullListButton) && gui.CloseDropdown()) {
                List<IObjectWithQuality<Goods>> selectedFuels = [];
                // Start with several fuels selected, to change them. With one fuel, start without a selection, so that a click replaces it and
                // closes the panel.
                IObjectWithQuality<Goods>[] initialFuels = recipe.hasSeveralFuels ? [.. recipe.fuels] : [];
                List<Goods>? selection = initialFuels.Length > 0 ? [.. initialFuels.Select(f => f.target).Distinct()] : null;

                SelectMultiObjectPanel.Select(acceptedFuels, options, addFuel, () => {
                    // OK without a change keeps the fuel set of the row.
                    if (selectedFuels.Count > 0 && !selectedFuels.SequenceEqual(initialFuels)) {
                        recipe.RecordUndo().SetFuels(selectedFuels);
                    }
                }, selection);

                // The panel does not show the qualities, so the fuels that stay selected keep theirs.
                void addFuel(Goods fuel)
                    => selectedFuels.AddRange(initialFuels.Where(f => f.target == fuel).DefaultIfEmpty(fuel.With(Quality.Normal)));
            }

            gui.BuildText(LSs.SelectMultipleObjectsHint, TextBlockDisplayStyle.HintText);
        }
    }

    /// <summary>
    /// Builds the favorite button. It takes a row that burns a fuel set off the set; the set stays, also for the other rows. Without a set, it
    /// saves several fuels of the <paramref name="recipe"/> as a new fuel set that the row burns, and adds a single fuel to the favorites or
    /// removes it.
    /// </summary>
    private static void BuildFavoriteFuelsButton(ImGui gui, RecipeRow recipe) {
        FuelSet? set = recipe.fuelSet;

        if (set is null && !recipe.hasSeveralFuels) {
            BuildFavorites(gui, recipe.fuel?.target, LSs.ProductionTableAddFuelToFavorites);
            return;
        }

        using (gui.EnterRow(0.5f, RectAllocator.LeftRow)) {
            gui.BuildIcon(set is not null ? Icon.StarFull : Icon.StarEmpty);
            gui.RemainingRow().BuildText(set is not null ? LSs.ProductionTableFuelSet.L(set.number) : LSs.ProductionTableSaveFuelSet);
        }

        if (gui.OnClick(gui.lastRect)) {
            _ = recipe.RecordUndo();

            if (set is not null) {
                recipe.fuelSetId = Guid.Empty;
            }
            else {
                // A set has no quality, so the row gets the fuels in normal quality at once, like the other rows of the set.
                recipe.SetFuelSet(Project.current.preferences.AddFuelSet(recipe.fuels.Select(f => f.target)));
            }
        }
    }

    /// <summary>
    /// Returns the set of the <paramref name="recipe"/>, even if its building accepts no fuel of it, and then the other fuel sets of which the
    /// building accepts any fuel.
    /// </summary>
    private static FuelSet[] GetFuelSets(RecipeRow recipe, Goods[] acceptedFuels)
        => [.. Project.current.preferences.fuelSets.Where(s => s.id == recipe.fuelSetId || s.fuels.Any(acceptedFuels.Contains))
            .OrderBy(s => s.id != recipe.fuelSetId)];

    /// <summary>
    /// Builds the <paramref name="sets"/>, with a checkmark at the set that the <paramref name="recipe"/> burns. A click makes the row burn the
    /// set.
    /// </summary>
    private static void BuildFuelSets(ImGui gui, RecipeRow recipe, Goods[] acceptedFuels, IEnumerable<FuelSet> sets) {
        Dictionary<Guid, int> rowCounts = FuelSetsScreen.CountRowsByFuelSet();

        foreach (FuelSet set in sets) {
            if (FuelSetsScreen.BuildSetButton(gui, set, rowCounts.GetValueOrDefault(set.id), acceptedFuels, SchemeColor.None, recipe.fuelSetId == set.id)
                && gui.CloseDropdown()) {

                recipe.RecordUndo().SetFuelSet(set);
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
        Dictionary<Guid, int> rowCounts = FuelSetsScreen.CountRowsByFuelSet();
        QualitySelectOptions<Goods> options = new(LSs.ProductionTableMassSetFuel, DataUtils.FavoriteFuel, Multiple: true, SelectedQuality: Quality.Normal);
        FuelSet? selectedSet = null;
        List<Goods> selection = [];
        List<IObjectWithQuality<Goods>> selectedFuels = [];
        ImGui? panelGui = null;
        ScrollArea setsArea = new(MaxMassSetListHeight, buildSetButtons, collapsible: true);

        SelectMultiObjectPanel.SelectWithQuality(FuelSetsScreen.AllFuels, options, selectedFuels.Add, applySelection, buildFuelSets, selection);

        void applySelection() {
            if (selectedSet is not null) {
                model.SetFuelSetOfAllRows(selectedSet);
            }
            else if (selectedFuels.Count > 0) {
                foreach (IObjectWithQuality<Goods> fuel in selectedFuels) {
                    DataUtils.FavoriteFuel.RecordUse(fuel.target, MassSetUseWeight);
                }

                model.SetFuelsOfAllRows(selectedFuels);
            }
        }

        void buildFuelSets(ImGui gui) {
            if (selection.Count > 0) {
                selectedSet = null;
            }

            if (sets.Count > 0) {
                gui.BuildText(LSs.ProductionTableFuelSets, Font.subheader);
                panelGui = gui;

                if (gui.isBuilding) {
                    // The selected set can change with the selected fuels.
                    setsArea.RebuildContents();
                }

                setsArea.Build(gui);
            }

            gui.BuildText(sets.Count > 0 ? LSs.ProductionTableMassSetFuelOrSetHint : LSs.ProductionTableMassSetFuelHint, TextBlockDisplayStyle.WrappedText);
            gui.AllocateSpacing();
        }

        void buildSetButtons(ImGui gui) {
            gui.spacing = MassSetListSpacing;

            foreach (FuelSet set in sets) {
                SchemeColor background = set == selectedSet ? SchemeColor.Primary : SchemeColor.None;

                if (FuelSetsScreen.BuildSetButton(gui, set, rowCounts.GetValueOrDefault(set.id), null, background, null)) {
                    selectedSet = set == selectedSet ? null : set;
                    selection.Clear();
                    // The click builds only the scroll area again, but the list of fuels shows the selection too.
                    panelGui?.Rebuild();
                }
            }
        }
    }
}
