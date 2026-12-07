using System;
using System.Collections.Generic;
using System.Linq;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

public partial class ProductionTableView {
    /// <summary>
    /// Builds the top of the fuel menu of the <paramref name="recipe"/>, which selects its fuels: the favorite star and the list of fuels.
    /// </summary>
    private static void BuildFuelMenu(ImGui gui, RecipeRow recipe) {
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

            BuildFavorites(gui, recipe.fuel!.target, LSs.ProductionTableAddFuelToFavorites);
            BuildFuelList(gui, recipe, energy.fuels, fuelDisplayFunc);
        }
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
            Checkmark: g => recipe.fuels.Any(f => f.target == g), ExtraText: fuelDisplayFunc);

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
    /// Opens the panel of Mass set fuel, which gives the selected fuels to the rows of this sheet (see
    /// <see cref="ProductionTable.SetFuelsOfAllRows"/>).
    /// </summary>
    private void MassSetFuel() {
        QualitySelectOptions<Goods> options = new(LSs.ProductionTableMassSetFuel, DataUtils.FavoriteFuel, Multiple: true, SelectedQuality: Quality.Normal);
        List<IObjectWithQuality<Goods>> selected = [];

        SelectMultiObjectPanel.SelectWithQuality(Database.goods.all.Where(x => x.fuelValue > 0), options, selected.Add, () => {
            foreach (IObjectWithQuality<Goods> fuel in selected) {
                DataUtils.FavoriteFuel.AddToFavorite(fuel.target, 10);
            }

            model.SetFuelsOfAllRows(selected);
        });
    }
}
