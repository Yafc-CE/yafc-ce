using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

public static class SelectMultiObjectPanel {
    /// <summary>
    /// Opens a <see cref="SelectObjectPanel{TResult, TDisplay}"/> to allow the user to select one or more <see cref="FactorioObject"/>s.
    /// </summary>
    /// <param name="list">The items to be displayed in this panel.</param>
    /// <param name="options">The <see cref="ObjectSelectOptions{T}"/> controlling the appearance and function of this panel.</param>
    /// <param name="selectItem">An action to be called for each selected item when the panel is closed.</param>
    /// <param name="selectionDone">An action to be called after <paramref name="selectItem"/> was called for all selected items.</param>
    /// <param name="selection">If not <see langword="null"/>, the selected items, which the panel starts with and changes; see
    /// <see cref="SelectWithQuality"/>.</param>
    public static void Select<T>(IEnumerable<T> list, ObjectSelectOptions<T> options, Action<T> selectItem, Action? selectionDone = null,
        IList<T>? selection = null) where T : FactorioObject {

        ThrowIfSingle(options);

        Panel<T>.Select(list, options, selectItem, selectionDone, selection);
    }

    /// <summary>
    /// Opens a <see cref="SelectObjectPanel{TResult, TDisplay}"/> to allow the user to select one or more <see cref="FactorioObject"/>s, along
    /// with selecting the quality for those objects.
    /// </summary>
    /// <param name="list">The items to be displayed in this panel.</param>
    /// <param name="options">The <see cref="ObjectSelectOptions{T}"/> controlling the appearance and function of this panel.</param>
    /// <param name="selectItem">An action to be called for each selected item when the panel is closed.</param>
    /// <param name="selectionDone">An action to be called after <paramref name="selectItem"/> was called for all selected items.</param>
    /// <param name="extraControlsBuilder">If not <see langword="null"/>, draws extra controls between the header and the search box. The
    /// list gets shorter by their height, and is built again with the panel if they change the <paramref name="selection"/>.</param>
    /// <param name="selection">If not <see langword="null"/>, the selected items, which the panel starts with and changes, and which
    /// <paramref name="extraControlsBuilder"/> can read and change. The items keep the order of their selection. The first click does
    /// not close the panel.</param>
    public static void SelectWithQuality<T>(IEnumerable<T> list, QualitySelectOptions<T> options, Action<IObjectWithQuality<T>> selectItem,
        Action? selectionDone = null, GuiBuilder? extraControlsBuilder = null, IList<T>? selection = null) where T : FactorioObject {

        ThrowIfSingle(options);

        Panel<T>.SelectWithQuality(list, options, selectItem, selectionDone, extraControlsBuilder, selection);
    }

    private static void ThrowIfSingle<T>(ObjectSelectOptions<T> options) where T : FactorioObject {
        if (!options.Multiple) {
            throw new ArgumentException($"Cannot open a {nameof(SelectMultiObjectPanel)} with {nameof(options)}.{nameof(ObjectSelectOptions<>.Multiple)} set to false.", nameof(options));
        }
    }

    private static readonly Predicate<FactorioObject> defaultCheckmark = _ => false;

    /// <summary>
    /// The actual panel that is displayed by <see cref="SelectMultiObjectPanel"/>'s static methods
    /// </summary>
    private class Panel<T>(Predicate<T>? checkMark, Predicate<T>? yellowMark, GuiBuilder? extraControlsBuilder, IList<T>? selection)
        : SelectObjectPanel<IEnumerable<T>, T> where T : FactorioObject {

        private readonly ICollection<T> results = selection is not null ? selection : new HashSet<T>();
        private readonly Predicate<T> checkMark = checkMark ?? defaultCheckmark;
        private readonly Predicate<T> yellowMark = yellowMark ?? defaultCheckmark;
        private bool allowAutoClose = selection is null;
        // The results at the last check for changes by the extra controls, which can also change them between two builds of the panel.
        private T[] shownResults = [];

        // null-forgiving: selectItem will not be called with null, because allowNone is false.
        public static void Select(IEnumerable<T> list, ObjectSelectOptions<T> options, Action<T> selectItem, Action? selectionDone, IList<T>? selection)
            => new Panel<T>(options.Checkmark, options.YellowMark, null, selection).Select(list, false, options, selectItem!, MapResult(selectionDone));

        // null-forgiving: selectItem will not be called with null, because allowNone is false.
        public static void SelectWithQuality(IEnumerable<T> list, QualitySelectOptions<T> options, Action<IObjectWithQuality<T>> selectItem,
            Action? selectionDone, GuiBuilder? extraControlsBuilder, IList<T>? selection)
            => new Panel<T>(options.Checkmark, options.YellowMark, extraControlsBuilder, selection)
                .SelectWithQuality(list, false, options, selectItem!, MapResult(selectionDone), null);

        /// <summary>
        /// Returns the action that calls its second parameter for each selected item, and then <paramref name="selectionDone"/>.
        /// </summary>
        private static Action<IEnumerable<T>?, Action<T?>> MapResult(Action? selectionDone) => (objs, mappedAction) => {
            foreach (T obj in objs!) { // null-forgiving: objs is not null, because allowNone is false.
                mappedAction(obj);
            }

            selectionDone?.Invoke();
        };

        protected override void BuildExtraControls(ImGui gui) {
            if (extraControlsBuilder is null) {
                return;
            }

            extraControlsBuilder(gui);

            if (!shownResults.SequenceEqual(results)) {
                shownResults = [.. results];
                RebuildList();
            }
        }

        protected override void NonNullElementDrawer(ImGui gui, T element) {
            SchemeColor bgColor = results.Contains(element) ? SchemeColor.Primary : SchemeColor.None;
            Click click = gui.BuildFactorioObjectButton(element, ButtonDisplayStyle.SelectObjectPanel(bgColor), new() { ShowTypeInHeader = showTypeInHeader });

            if (checkMark(element)) {
                gui.DrawIcon(Rect.SideRect(gui.lastRect.TopLeft + new Vector2(1, 0), gui.lastRect.BottomRight - new Vector2(0, 1)), Icon.Check, SchemeColor.GreenIcon);
            }
            else if (yellowMark(element)) {
                gui.DrawIcon(Rect.SideRect(gui.lastRect.TopLeft + new Vector2(1, 0), gui.lastRect.BottomRight - new Vector2(0, 1)), Icon.Check, SchemeColor.TagColorYellowIcon);
            }

            if (click == Click.Left) {
                if (!results.Remove(element)) {
                    results.Add(element);
                }
                if (!InputSystem.Instance.control && allowAutoClose) {
                    CloseWithResult(results);
                }
                allowAutoClose = false;

                if (extraControlsBuilder is not null) {
                    // The controls above the list can show the selection.
                    Rebuild();
                }
            }
        }

        public override void Build(ImGui gui) {
            base.Build(gui);
            using (gui.EnterGroup(default, RectAllocator.Center)) {
                gui.BuildText(LSs.SelectMultipleObjectsHint, TextBlockDisplayStyle.HintText);
                if (gui.BuildButton(LSs.Ok, active: options == null || options.SelectedQuality != null)) {
                    CloseWithResult(results);
                }
            }
        }

        protected override void ReturnPressed() {
            if (options == null || options.SelectedQuality != null) {
                CloseWithResult(results);
            }
        }
    }
}
