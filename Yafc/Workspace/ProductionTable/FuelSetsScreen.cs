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
    /// <summary>
    /// A longer list of sets scrolls.
    /// </summary>
    private const float MaxListHeight = 30f;

    private readonly FuelSet? currentSet;
    private readonly ScrollArea setsArea;
    private bool scrollToNewSet;

    private FuelSetsScreen(FuelSet? currentSet) {
        this.currentSet = currentSet;
        setsArea = new ScrollArea(MaxListHeight, BuildSets, collapsible: true);
    }

    /// <param name="currentSet">The set of the recipe whose fuel menu opens the screen, which gets a checkmark, or <see langword="null"/>.</param>
    public static void Show(FuelSet? currentSet) => MainScreen.Instance.ShowPseudoScreen(new FuelSetsScreen(currentSet));

    public override void Build(ImGui gui) {
        BuildHeader(gui, LSs.FuelSets);
        gui.BuildText(LSs.FuelSetsHint, TextBlockDisplayStyle.WrappedText);

        if (gui.isBuilding) {
            // The sets can change in the panels that this screen opens, and by undo.
            setsArea.RebuildContents();
        }

        setsArea.Build(gui);

        if (gui.isBuilding && scrollToNewSet) {
            // The new set is the last one. The scroll area limits the position to its contents, which it has just measured.
            setsArea.scrollY = float.MaxValue;
            scrollToNewSet = false;
        }

        if (gui.BuildButton(LSs.FuelSetsNew)) {
            SelectFuels([], fuels => {
                _ = Project.current.preferences.AddFuelSet(fuels);
                scrollToNewSet = true;
                Rebuild();
            });
        }
    }

    private void BuildSets(ImGui gui) {
        ProjectPreferences preferences = Project.current.preferences;
        Dictionary<Guid, int> rowCounts = CountRowsByFuelSet();

        if (preferences.fuelSets.Count == 0) {
            gui.BuildText(LSs.FuelSetsNone, TextBlockDisplayStyle.HintText);
        }

        // A copy, because the button of a set can remove it, and a drag can move it.
        foreach (FuelSet set in preferences.fuelSets.ToArray()) {
            using (gui.EnterRow()) {
                gui.allocator = RectAllocator.RightRow;

                if (gui.BuildButton(Icon.Close, size: 1.5f).WithTooltip(gui, LSs.FuelSetsRemoveHint)) {
                    preferences.RemoveFuelSet(set);
                    Rebuild();
                }

                _ = gui.RemainingRow();

                using (gui.EnterGroup(default, RectAllocator.Stretch)) {
                    if (BuildSetButton(gui, set, rowCounts.GetValueOrDefault(set.id), null, SchemeColor.None, set == currentSet, reorder)) {
                        SelectFuels(set.fuels, fuels => {
                            preferences.SetFuelSetFuels(set, fuels);
                            Rebuild();
                        });
                    }
                }
            }

            void reorder(Goods? fuel, Rect rect) {
                DraggedItem item = new(set, fuel);

                // DoListReordering would take the drag even if the dragged item cannot move here.
                if (gui.GetDraggingObject<DraggedItem>() is DraggedItem dragged && !dragged.CanMoveTo(item)) {
                    return;
                }

                if (!gui.DoListReordering(rect, rect, item, out DraggedItem from, updateDraggingObject: false)) {
                    return;
                }

                if (fuel is null || from.Fuel is null) {
                    preferences.RecordUndo().fuelSets.MoveListElement(from.Set, set);
                }
                else {
                    List<Goods> fuels = [.. set.fuels];
                    fuels.MoveListElement(from.Fuel, fuel);
                    preferences.SetFuelSetFuels(set, fuels);
                }
            }
        }
    }

    /// <summary>
    /// What a drag moves: the <paramref name="Fuel"/> in the <paramref name="Set"/>, or the whole set if the fuel is <see langword="null"/>.
    /// </summary>
    private sealed record DraggedItem(FuelSet Set, Goods? Fuel) {
        /// <summary>
        /// Returns whether this item can take the place of the <paramref name="target"/>: a set moves among the sets, and a fuel among the fuels
        /// of its set.
        /// </summary>
        public bool CanMoveTo(DraggedItem target) => Fuel is null ? target.Fuel is null : target.Fuel is not null && target.Set == Set;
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
    /// All goods that a building of a recipe can burn, including hot fluids, which have no <see cref="Goods.fuelValue"/>.
    /// </summary>
    internal static IEnumerable<Goods> AllFuels => Database.goods.all.Where(g => g.fuelFor.OfType<EntityCrafter>().Any());

    /// <summary>
    /// Returns, for the <see cref="FuelSet.id"/> of each fuel set, the number of recipe rows of the project that burn the set. A set that no row
    /// burns has no entry.
    /// </summary>
    internal static Dictionary<Guid, int> CountRowsByFuelSet()
        => Project.current.GetAllRecipes().GroupBy(r => r.fuelSetId).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>
    /// Builds a button with the number of the fuel <paramref name="set"/>, the <paramref name="rowCount"/> of the recipes that burn it and the
    /// icons of its fuels, and a checkmark if <paramref name="isChecked"/>. The icons wrap to more lines. If <paramref name="isChecked"/> is
    /// <see langword="null"/>, the button has no room for a checkmark. Its tooltip shows the recipes that burn the set.
    /// </summary>
    /// <param name="acceptedFuels">If not <see langword="null"/>, the fuels that are not in it are faded.</param>
    /// <param name="handleDrag">If not <see langword="null"/>, called with each fuel and the place of its icon, and then with
    /// <see langword="null"/> and the place of the button, before the button handles the mouse, because the button consumes the mouse move that
    /// starts a drag.</param>
    internal static ButtonEvent BuildSetButton(ImGui gui, FuelSet set, int rowCount, Goods[]? acceptedFuels, SchemeColor background,
        bool? isChecked, Action<Goods?, Rect>? handleDrag = null) {

        bool iconClicked = false;

        using (gui.EnterRow()) {
            gui.BuildText(LSs.ProductionTableFuelSetNumberAndRows.L(set.number, rowCount));

            if (isChecked is not null) {
                // Leave room for the checkmark, so that it does not cover the icons.
                gui.allocator = RectAllocator.RightRow;
                _ = gui.AllocateRect(ImmediateWidgets.CheckmarkSize, 0);
            }

            _ = gui.RemainingRow();

            using (gui.EnterGroup(default, RectAllocator.Stretch)) {
                using ImGuiUtils.InlineGridBuilder grid = gui.EnterInlineGrid(IconDisplayStyle.Default.Size, 0.5f);

                // A copy, because a drag can move a fuel.
                foreach (Goods fuel in set.fuels.ToArray()) {
                    grid.Next();

                    if (acceptedFuels is null || acceptedFuels.Contains(fuel)) {
                        gui.BuildFactorioObjectIcon(fuel);
                    }
                    else {
                        gui.BuildIcon(fuel.GetIcon(), IconDisplayStyle.Default.Size, SchemeColor.SourceFaint);
                    }

                    if (handleDrag is not null) {
                        Rect iconRect = gui.lastRect;
                        handleDrag(fuel, iconRect);
                        // The icon takes the mouse from the button to start a drag, so a click on it has to count as a click on the button.
                        iconClicked |= gui.OnClick(iconRect);
                    }
                }
            }
        }

        if (isChecked == true) {
            gui.DrawCheckmark(SchemeColor.GreenIcon);
        }

        Rect rect = gui.lastRect;
        handleDrag?.Invoke(null, rect);
        ButtonEvent evt = gui.BuildButton(rect, background, ImmediateWidgets.MouseOverColor(background));

        if (evt == ButtonEvent.MouseOver && rowCount > 0) {
            gui.ShowTooltip(rect, g => BuildSetRecipes(g, set));
        }

        return iconClicked ? ButtonEvent.Click : evt;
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
