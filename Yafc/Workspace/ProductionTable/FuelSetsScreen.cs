using System;
using System.Collections.Generic;
using System.Linq;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

/// <summary>
/// The screen that creates, changes and removes the fuel sets of the project (see <see cref="ProjectPreferences.fuelSets"/>), and the widgets
/// of the sets that the fuel menus also use.
/// </summary>
public class FuelSetsScreen : PseudoScreen {
    private readonly FuelSet? checkedSet;
    private readonly ScrollArea setsArea;

    private FuelSetsScreen(FuelSet? checkedSet) : base(40f) {
        this.checkedSet = checkedSet;
        setsArea = new ScrollArea(30f, BuildSets, collapsible: true);
    }

    /// <param name="checkedSet">If not <see langword="null"/>, the set that gets a checkmark, such as the set of the recipe whose fuel menu
    /// opened the screen.</param>
    public static void Show(FuelSet? checkedSet) => MainScreen.Instance.ShowPseudoScreen(new FuelSetsScreen(checkedSet));

    public override void Build(ImGui gui) {
        BuildHeader(gui, LSs.FuelSets);
        gui.BuildText(LSs.FuelSetsHint, TextBlockDisplayStyle.WrappedText);

        if (gui.isBuilding) {
            // The sets can change in the panels that this screen opens, and by undo.
            setsArea.RebuildContents();
        }

        setsArea.Build(gui);

        if (gui.BuildButton(LSs.FuelSetsNew)) {
            SelectFuels([], fuels => {
                _ = Project.current.preferences.AddFuelSet(fuels);
                Rebuild();
            });
        }
    }

    private void BuildSets(ImGui gui) {
        ProjectPreferences preferences = Project.current.preferences;
        Dictionary<Guid, int> rowCounts = CountRows();

        if (preferences.fuelSets.Count == 0) {
            gui.BuildText(LSs.FuelSetsNone, TextBlockDisplayStyle.HintText);
        }

        // A copy, because the button of a set can remove it.
        foreach (FuelSet set in preferences.fuelSets.ToArray()) {
            using (gui.EnterRow()) {
                gui.allocator = RectAllocator.RightRow;

                if (gui.BuildButton(Icon.Close, size: 1.5f).WithTooltip(gui, LSs.FuelSetsRemoveHint)) {
                    preferences.RemoveFuelSet(set);
                    Rebuild();
                }

                _ = gui.RemainingRow();

                using (gui.EnterGroup(default, RectAllocator.Stretch)) {
                    if (BuildSetButton(gui, set, rowCounts.GetValueOrDefault(set.id), null, SchemeColor.None, set == checkedSet)) {
                        SelectFuels(set.fuels, fuels => {
                            preferences.SetFuelSetFuels(set, fuels);
                            Rebuild();
                        });
                    }
                }
            }
        }
    }

    /// <summary>
    /// Opens the panel that selects the fuels of a set, with the <paramref name="initial"/> fuels selected. OK calls <paramref name="done"/> with
    /// the selected fuels in the order of their selection, if any is selected.
    /// </summary>
    private static void SelectFuels(IEnumerable<Goods> initial, Action<List<Goods>> done) {
        List<Goods> selection = [.. initial];

        SelectMultiObjectPanel.Select(AllFuels, new(LSs.FuelSetsSelectFuels, DataUtils.FavoriteFuel, Multiple: true), _ => { }, () => {
            if (selection.Count > 0) {
                done(selection);
            }
        }, selection);
    }

    /// <summary>
    /// All goods that can be burned as fuel.
    /// </summary>
    internal static IEnumerable<Goods> AllFuels => Database.goods.all.Where(x => x.fuelValue > 0);

    /// <summary>
    /// Returns the number of recipe rows of the project that burn each fuel set, by <see cref="FuelSet.id"/>.
    /// </summary>
    internal static Dictionary<Guid, int> CountRows()
        => Project.current.GetAllRecipes().GroupBy(r => r.fuelSetId).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>
    /// Builds a button with the number of the fuel <paramref name="set"/>, the <paramref name="rowCount"/> of the recipes that burn it and the
    /// icons of its fuels, and a checkmark if <paramref name="isChecked"/>. The icons wrap to more lines. If <paramref name="isChecked"/> is
    /// <see langword="null"/>, the button has no room for a checkmark. Its tooltip shows the recipes that burn the set.
    /// </summary>
    /// <param name="accepted">If not <see langword="null"/>, the fuels that are not in it are faded.</param>
    internal static ButtonEvent BuildSetButton(ImGui gui, FuelSet set, int rowCount, Goods[]? accepted, SchemeColor background,
        bool? isChecked) {

        using (gui.EnterRow()) {
            gui.BuildText(LSs.ProductionTableFuelSetNumberAndRows.L(set.number, rowCount));

            if (isChecked is not null) {
                // Leave room for the checkmark, so that it does not cover the icons.
                gui.allocator = RectAllocator.RightRow;
                _ = gui.AllocateRect(1.5f, 0);
            }

            _ = gui.RemainingRow();

            using (gui.EnterGroup(default, RectAllocator.Stretch)) {
                using ImGuiUtils.InlineGridBuilder grid = gui.EnterInlineGrid(2f, 0.5f);

                foreach (Goods fuel in set.fuels) {
                    grid.Next();

                    if (accepted is null || accepted.Contains(fuel)) {
                        gui.BuildFactorioObjectIcon(fuel);
                    }
                    else {
                        gui.BuildIcon(fuel.GetIcon(), IconDisplayStyle.Default.Size, SchemeColor.SourceFaint);
                    }
                }
            }
        }

        if (isChecked == true) {
            gui.DrawCheckmark(SchemeColor.GreenIcon);
        }

        Rect rect = gui.lastRect;
        ButtonEvent evt = gui.BuildButton(rect, background, ImmediateWidgets.HoverColor(background));

        if (evt == ButtonEvent.MouseOver && rowCount > 0) {
            gui.ShowTooltip(rect, g => BuildSetRecipes(g, set));
        }

        return evt;
    }

    /// <summary>
    /// Builds the recipes that burn the fuel <paramref name="set"/>, by sheet.
    /// </summary>
    private static void BuildSetRecipes(ImGui gui, FuelSet set) {
        gui.BuildText(LSs.ProductionTableFuelSetRecipes, TextBlockDisplayStyle.WrappedText);

        foreach (ProjectPage page in Project.current.pages) {
            RecipeRow[] rows = page.content is ProductionTable table ? [.. table.GetAllRecipes().Where(r => r.fuelSetId == set.id)] : [];

            if (rows.Length == 0) {
                continue;
            }

            gui.BuildText(page.name, TextBlockDisplayStyle.Default(SchemeColor.PrimaryAlt));

            foreach (RecipeRow row in rows) {
                gui.BuildFactorioObjectIconWithName(row.recipe);
            }
        }
    }
}
