using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SDL2;
using Yafc.Core;
using Yafc.I18n;

namespace Yafc.UI;

// ButtonEvent implicitly converts to true if it is a click event, so for simple buttons that only handle clicks you can just use if()
public readonly struct ButtonEvent {
    private readonly int value;
    public static readonly ButtonEvent None = default;
    public static readonly ButtonEvent Click = new ButtonEvent(1);
    public static readonly ButtonEvent MouseOver = new ButtonEvent(2);
    public static readonly ButtonEvent MouseDown = new ButtonEvent(3);

    private ButtonEvent(int value) => this.value = value;

    public static bool operator ==(ButtonEvent a, ButtonEvent b) => a.value == b.value;

    public static bool operator !=(ButtonEvent a, ButtonEvent b) => a.value != b.value;

    public bool Equals(ButtonEvent other) => value == other.value;

    public override bool Equals(object? obj) => obj is ButtonEvent other && Equals(other);

    public override int GetHashCode() => value;

    public static implicit operator bool(ButtonEvent b) => b == Click;
}

public static class ImGuiUtils {
    public static readonly Padding DefaultButtonPadding = new Padding(1f, 0.5f);
    public static readonly Padding DefaultButtonPaddingText = new Padding(0f, 0.5f);
    public static readonly Padding DefaultScreenPadding = new Padding(5f, 2f);
    public static readonly Padding DefaultIconPadding = new Padding(0.3f);

    /// <summary>Returns true when the clipboard holds content</summary>
    public static bool HasClipboardText() => SDL.SDL_HasClipboardText() == SDL.SDL_bool.SDL_TRUE;

    public static ButtonEvent BuildButton(this ImGui gui, Rect rect, SchemeColor normal, SchemeColor over, SchemeColor down = SchemeColor.None,
        uint button = SDL.SDL_BUTTON_LEFT, bool drawTransparent = false) {
        if (button == 0) {
            button = (uint)InputSystem.Instance.mouseDownButton;
        }
        if (!gui.enableDrawing) {
            return ButtonEvent.None;
        }

        switch (gui.action) {
            case ImGuiAction.MouseMove:
                bool wasOver = gui.IsMouseOver(rect);
                return gui.ConsumeMouseOver(rect, RenderingUtils.cursorHand) && !wasOver ? ButtonEvent.MouseOver : ButtonEvent.None;
            case ImGuiAction.MouseDown:
                return gui.actionParameter == button && gui.ConsumeMouseDown(rect, button) ? ButtonEvent.MouseDown : ButtonEvent.None;
            case ImGuiAction.MouseUp:
                return gui.actionParameter == button && gui.ConsumeMouseUp(rect) ? ButtonEvent.Click : ButtonEvent.None;
            case ImGuiAction.Build:
                var color = gui.IsMouseOver(rect) ? (down != SchemeColor.None && gui.IsMouseDown(rect, button)) ? down : over : normal;
                gui.DrawRectangle(rect, color, drawTransparent: drawTransparent);
                return ButtonEvent.None;
            default:
                return ButtonEvent.None;
        }
    }

    public static string ScanToString(SDL.SDL_Scancode scancode) => SDL.SDL_GetKeyName(SDL.SDL_GetKeyFromScancode(scancode));

    public static bool BuildLink(this ImGui gui, string text) {
        // Not gui.lastRect: it can be larger than the text, such as the whole row.
        Rect rect = gui.AllocateTextRect(out TextCache? cache, text, TextBlockDisplayStyle.Default(SchemeColor.Link));
        if (!gui.enableDrawing) {
            return ButtonEvent.None;
        }

        switch (gui.action) {
            case ImGuiAction.MouseMove:
                _ = gui.ConsumeMouseOver(rect, RenderingUtils.cursorHand);
                break;
            case ImGuiAction.MouseDown:
                if (gui.actionParameter == SDL.SDL_BUTTON_LEFT) {
                    _ = gui.ConsumeMouseDown(rect);
                }

                break;
            case ImGuiAction.MouseUp:
                if (gui.ConsumeMouseUp(rect)) {
                    return true;
                }

                break;
            case ImGuiAction.Build:
                gui.DrawRenderable(rect, cache, SchemeColor.Link);
                if (gui.IsMouseOver(rect)) {
                    gui.DrawRectangle(new Rect(rect.X, rect.Bottom - 0.2f, rect.Width, 0.1f), SchemeColor.Link);
                }

                break;
        }

        return false;
    }

    public static bool OnClick(this ImGui gui, Rect rect) {
        if (gui.action == ImGuiAction.MouseUp) {
            return gui.ConsumeMouseUp(rect);
        }

        if (gui.action == ImGuiAction.MouseDown && gui.actionParameter == SDL.SDL_BUTTON_LEFT) {
            _ = gui.ConsumeMouseDown(rect);
        }

        return false;
    }

    public static ButtonEvent BuildButton(this ImGui gui, string text, SchemeColor color = SchemeColor.Primary, Padding? padding = null, bool active = true) {
        if (!active) {
            color = SchemeColor.Grey;
        }

        using (gui.EnterGroup(padding ?? DefaultButtonPadding, active ? color + 2 : color + 3)) {
            gui.BuildText(text, TextBlockDisplayStyle.Centered);
        }

        return active ? gui.BuildButton(gui.lastRect, color, color + 1) : ButtonEvent.None;
    }

    public static ButtonEvent BuildContextMenuButton(this ImGui gui, string text, string? rightText = null, Icon icon = default, bool disabled = false) {
        gui.allocator = RectAllocator.Stretch;

        using (gui.EnterGroup(DefaultButtonPadding, RectAllocator.LeftRow, SchemeColor.BackgroundText)) {
            var textColor = disabled ? gui.textColor + 1 : gui.textColor;

            if (icon != default) {
                gui.BuildIcon(icon, color: icon >= Icon.FirstCustom ? disabled ? SchemeColor.SourceFaint : SchemeColor.Source : textColor);
            }

            gui.BuildText(text, TextBlockDisplayStyle.WrappedText with { Color = textColor });

            if (rightText != null) {
                gui.allocator = RectAllocator.RightRow;
                gui.BuildText(rightText, new TextBlockDisplayStyle(Alignment: RectAlignment.MiddleRight));
            }
        }

        return gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.Grey);
    }

    // null-forgiving: OnlyOnFaulted guarantees that Exception is non-null.
    public static void CaptureException(this Task task) =>
        _ = task.ContinueWith(t => Ui.DispatchInMainThread(_ => throw t.Exception!, null), TaskContinuationOptions.OnlyOnFaulted);

    public static bool BuildMouseOverIcon(this ImGui gui, Icon icon, SchemeColor color = SchemeColor.BackgroundText) {
        if (gui.isBuilding && gui.IsMouseOver(gui.lastRect)) {
            gui.DrawIcon(gui.lastRect, icon, color);
        }

        return gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.BackgroundAlt);
    }

    public static ButtonEvent BuildRedButton(this ImGui gui, string text) {
        Rect textRect;
        TextCache? cache;

        using (gui.EnterGroup(DefaultButtonPadding)) {
            textRect = gui.AllocateTextRect(out cache, text, TextBlockDisplayStyle.Centered);
        }

        var evt = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.Error);

        if (gui.isBuilding) {
            gui.DrawRenderable(textRect, cache, gui.IsMouseOver(gui.lastRect) ? SchemeColor.ErrorText : SchemeColor.Error);
        }

        return evt;
    }

    public static ButtonEvent BuildRedButton(this ImGui gui, Icon icon, float size = 1.5f, bool invertedColors = false) {
        Rect iconRect;

        using (gui.EnterGroup(new Padding(0.3f))) {
            iconRect = gui.AllocateRect(size, size, RectAlignment.Middle);
        }

        var evt = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.Error);

        if (gui.isBuilding) {
            SchemeColor color = invertedColors ? SchemeColor.ErrorText : SchemeColor.Error;

            if (gui.IsMouseOver(gui.lastRect)) {
                color = invertedColors ? SchemeColor.Error : SchemeColor.ErrorText;
            }

            gui.DrawIcon(iconRect, icon, color);
        }

        return evt;
    }

    /// <summary>
    /// Draw a button that displays an icon and inverts its colors when hovered.
    /// </summary>
    /// <param name="icon">The <see cref="Icon"/> to draw.</param>
    /// <param name="iconColor">The color to use when drawing the icon.</param>
    /// <param name="backColor">The color to use when drawing the background.</param>
    /// <param name="size">The size of the icon. The button will be slightly larger.</param>
    /// <remarks><paramref name="iconColor"/> and <paramref name="backColor"/> swap meanings when the mouse is hovering over this button.</remarks>
    /// <returns>A <see cref="ButtonEvent"/> describing the user's interaction with the button.</returns>
    public static ButtonEvent BuildIconButton(this ImGui gui, Icon icon, SchemeColor iconColor, SchemeColor backColor, float size = 1.5f) {
        Rect iconRect;

        using (gui.EnterGroup(new Padding(0.3f))) {
            iconRect = gui.AllocateRect(size, size, RectAlignment.Middle);
        }

        var evt = gui.BuildButton(gui.lastRect, backColor, iconColor);

        if (gui.isBuilding) {
            SchemeColor color = iconColor;

            if (gui.IsMouseOver(gui.lastRect)) {
                color = backColor;
            }

            gui.DrawIcon(iconRect, icon, color);
        }

        return evt;
    }

    public static ButtonEvent BuildButton(this ImGui gui, Icon icon, SchemeColor normal = SchemeColor.None,
        SchemeColor over = SchemeColor.Grey, SchemeColor down = SchemeColor.None, float size = 1.5f) {

        using (gui.EnterGroup(new Padding(0.3f))) {
            gui.BuildIcon(icon, size);
        }

        return gui.BuildButton(gui.lastRect, normal, over, down);
    }

    public static ButtonEvent BuildButton(this ImGui gui, Icon icon, string text, SchemeColor normal = SchemeColor.None,
        SchemeColor over = SchemeColor.Grey, SchemeColor down = SchemeColor.None, float size = 1.5f) {

        using (gui.EnterGroup(new Padding(0.3f), RectAllocator.LeftRow)) {
            gui.BuildIcon(icon, size);
            gui.BuildText(text);
        }

        return gui.BuildButton(gui.lastRect, normal, over, down);
    }

    public static bool WithTooltip(this ButtonEvent evt, ImGui gui, string tooltip, Rect? rect = null) {
        if (evt == ButtonEvent.MouseOver) {
            gui.ShowTooltip(rect ?? gui.lastRect, tooltip);
        }

        return evt;
    }

    public static bool BuildCheckBox(this ImGui gui, string text, bool value, out bool newValue, SchemeColor color = SchemeColor.None,
        RectAllocator allocator = RectAllocator.LeftRow, string? tooltip = null, bool enabled = true) {
        if (color == SchemeColor.None) {
            color = enabled ? SchemeColor.None : SchemeColor.PrimaryTextFaint;
        }

        using (gui.EnterRow(allocator: allocator)) {
            gui.BuildIcon(value ? Icon.CheckBoxCheck : Icon.CheckBoxEmpty, 1.5f, color);
            gui.BuildText(text, TextBlockDisplayStyle.Default(color));
        }

        if (tooltip != null) {
            bool wasOver = gui.IsMouseOver(gui.lastContentRect);
            if (gui.ConsumeMouseOver(gui.lastContentRect, RenderingUtils.cursorArrow) && !wasOver) {
                gui.ShowTooltip(gui.lastContentRect, tooltip);
            }
        }

        if (enabled && gui.enableDrawing && gui.OnClick(gui.lastRect)) {
            newValue = !value;
            return true;
        }

        newValue = value;

        return false;
    }

    public static ButtonEvent BuildRadioButton(this ImGui gui, string option, bool selected, SchemeColor textColor = SchemeColor.None, bool enabled = true) {
        if (textColor == SchemeColor.None) {
            textColor = enabled ? SchemeColor.PrimaryText : SchemeColor.PrimaryTextFaint;
        }

        using (gui.EnterRow()) {
            gui.BuildIcon(selected ? Icon.RadioCheck : Icon.RadioEmpty, 1.5f, textColor);
            gui.BuildText(option, TextBlockDisplayStyle.WrappedText with { Color = textColor });
        }

        if (!enabled) {
            return ButtonEvent.None;
        }

        ButtonEvent click = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.None);

        if (click == ButtonEvent.Click && selected) {
            return ButtonEvent.None;
        }

        return click;
    }

    public static bool BuildRadioGroup(this ImGui gui, IReadOnlyList<LocalizableString0> options, int selected, out int newSelected,
                                       SchemeColor textColor = SchemeColor.None, bool enabled = true)
        => gui.BuildRadioGroup([.. options.Select(o => (o, (LocalizableString0?)null))], selected, out newSelected, textColor, enabled);

    public static bool BuildRadioGroup(this ImGui gui, IReadOnlyList<(LocalizableString0 option, LocalizableString0? tooltip)> options, int selected,
                                       out int newSelected, SchemeColor textColor = SchemeColor.None, bool enabled = true) {
        newSelected = selected;

        for (int i = 0; i < options.Count; i++) {
            ButtonEvent evt = BuildRadioButton(gui, options[i].option, selected == i, textColor, enabled);

            if (options[i].tooltip != null) {
                _ = evt.WithTooltip(gui, options[i].tooltip!);
            }
            if (evt) {
                newSelected = i;
            }
        }

        return newSelected != selected;
    }

    public static bool BuildErrorRow(this ImGui gui, string text) {
        bool closed = false;

        using (gui.EnterRow(allocator: RectAllocator.RightRow, textColor: SchemeColor.ErrorText)) {
            if (gui.BuildButton(Icon.Close, size: 1f, over: SchemeColor.ErrorAlt)) {
                closed = true;
            }

            gui.RemainingRow().BuildText(text, TextBlockDisplayStyle.Centered);
        }

        if (gui.isBuilding) {
            gui.DrawRectangle(gui.lastRect, SchemeColor.Error);
        }

        return closed;
    }

    public static bool BuildIntegerInput(this ImGui gui, int value, out int newValue, SetKeyboardFocus setKeyboardFocus = SetKeyboardFocus.No) {
        if (gui.BuildTextInput(value.ToString(), out string newText, null, delayed: true, setKeyboardFocus: setKeyboardFocus) && int.TryParse(newText, out newValue)) {
            return true;
        }

        newValue = value;

        return false;
    }

    public static void ShowDropDown(this ImGui gui, Rect rect, GuiBuilder builder, Padding padding, float width = 20f) => gui.window?.ShowDropDown(gui, rect, builder, padding, width);

    public static void ShowDropDown(this ImGui gui, GuiBuilder builder, float width = 20f) => gui.window?.ShowDropDown(gui, gui.lastRect, builder, new Padding(1f), width);

    public static void ShowTooltip(this ImGui gui, Rect rect, GuiBuilder builder, float width = 20f) => gui.window?.ShowTooltip(gui, rect, builder, width);

    public static void ShowTooltip(this ImGui gui, Rect rect, string text, float width = 20f) => gui.window?.ShowTooltip(gui, rect, x => x.BuildText(text, TextBlockDisplayStyle.WrappedText), width);

    public static void ShowTooltip(this ImGui gui, GuiBuilder builder, float width = 20f) => gui.window?.ShowTooltip(gui, gui.lastRect, builder, width);

    public struct InlineGridBuilder : IDisposable {
        private ImGui.Context savedContext;
        private readonly RectAllocator savedAllocator;
        private readonly ImGui gui;
        public readonly int elementsPerRow;
        private readonly float elementWidth;
        private readonly float spacing;
        private int currentRowIndex;

        internal InlineGridBuilder(ImGui gui, float elementWidth, float spacing, int elementsPerRow) {
            savedContext = default;
            savedAllocator = gui.allocator;
            this.gui = gui;
            this.spacing = spacing;
            gui.allocator = RectAllocator.LeftAlign;
            this.elementWidth = MathF.Min(elementWidth, gui.width);
            this.elementsPerRow = elementsPerRow == 0 ? MathUtils.Floor((gui.width + spacing) / (elementWidth + spacing)) : elementsPerRow;
            currentRowIndex = -1;
            if (elementWidth <= 0) {
                this.elementsPerRow = 1;
            }
        }

        public void Next() {
            if (currentRowIndex == elementsPerRow - 1) {
                savedContext.Dispose();
                savedContext = default;
                currentRowIndex = -1;
            }

            currentRowIndex++;

            if (currentRowIndex == 0) {
                savedContext = gui.EnterRow(0f);
                gui.spacing = 0f;
            }

            savedContext.SetManualRect(new Rect((elementWidth + spacing) * currentRowIndex, 0f, elementWidth, 0f), RectAllocator.Stretch);
        }

        public readonly void Dispose() {
            savedContext.Dispose();
            gui.allocator = savedAllocator;
        }
    }

    public static InlineGridBuilder EnterInlineGrid(this ImGui gui, float elementWidth, float spacing = 0f, int maxElemCount = 0) => new InlineGridBuilder(
        gui, elementWidth, spacing, maxElemCount);

    public static InlineGridBuilder EnterHorizontalSplit(this ImGui gui, int elementCount, float spacing = 0f) => new InlineGridBuilder(
        gui, ((gui.width + spacing) / elementCount) - spacing, spacing, elementCount);

    public static bool InitiateDrag<T>(this ImGui gui, Rect moveHandle, Rect contents, T index, SchemeColor backgroundColor = SchemeColor.PureBackground) {
        if (gui.action == ImGuiAction.MouseDown) {
            _ = gui.ConsumeMouseDown(moveHandle);
        }

        if (gui.ShouldEnterDrag(moveHandle) || (gui.action == ImGuiAction.Build && gui.IsDragging(index))) {
            gui.SetDraggingArea(contents, index, backgroundColor);
            return true;
        }

        return false;
    }

    public static bool BuildSlider(this ImGui gui, float value, out float newValue, float width = 10f) {
        var sliderRect = gui.AllocateRect(width, 2f, RectAlignment.Full);
        float handleStart = (sliderRect.Width - 1f) * value;
        Rect handleRect = new Rect(sliderRect.X + handleStart, sliderRect.Y, 1f, sliderRect.Height);
        bool update = false;
        newValue = value;

        if (!gui.enableDrawing) {
            return false;
        }

        switch (gui.action) {
            case ImGuiAction.Build:
                gui.DrawRectangle(handleRect, gui.IsMouseOverOrDown(sliderRect) ? SchemeColor.Background : SchemeColor.PureBackground, RectangleBorder.Thin);
                sliderRect.Y += (sliderRect.Height - 0.3f) / 2f;
                sliderRect.Height = 0.3f;
                gui.DrawRectangle(sliderRect, SchemeColor.Grey);
                break;
            case ImGuiAction.MouseMove:
                if (gui.IsMouseDown(sliderRect)) {
                    update = true;
                }
                else {
                    _ = gui.ConsumeMouseOver(sliderRect, RenderingUtils.cursorHand);
                }

                break;
            case ImGuiAction.MouseDown:
                if (gui.IsMouseOver(sliderRect)) {
                    _ = gui.ConsumeMouseDown(sliderRect);
                    update = true;
                }
                break;
        }

        if (!update) {
            return false;
        }

        float positionX = (gui.mousePosition.X - sliderRect.X - 0.5f) / (sliderRect.Width - 1f);
        newValue = MathUtils.Clamp(positionX, 0f, 1f);
        gui.Rebuild();

        return true;
    }

    public static bool BuildSearchBox(this ImGui gui, string? searchText, out string newText, string? placeholder = null, SetKeyboardFocus setKeyboardFocus = SetKeyboardFocus.No) {
        newText = searchText ?? string.Empty;

        placeholder ??= LSs.SearchHint;
        if (gui.BuildTextInput(newText, out string result, placeholder, Icon.Search, setKeyboardFocus: setKeyboardFocus)) {
            newText = result;
            return true;
        }

        return false;
    }

    public struct CloseDropdownEvent { }

    public static bool CloseDropdown(this ImGui gui) {
        gui.PropagateMessage<CloseDropdownEvent>(default);
        return true;
    }

    /// <summary>
    /// Draws a row with a (?) help icon at its right side, and a tooltip when the user hovers over the icon.
    /// </summary>
    /// <param name="tooltip">The tooltip that should be displayed when the user hovers over the (?) icon.</param>
    /// <param name="rightJustify">If <see langword="true"/>, the default, the help icon will be as far right as possible.
    /// If false, it will be still be drawn at the right end of the row, but as far left as possible.</param>
    public static IDisposable EnterRowWithHelpIcon(this ImGui gui, string tooltip, bool rightJustify = true) => new RowWithHelpIcon(gui, tooltip, rightJustify);

    /// <summary>
    /// The class that sets up and stores the state needed to build a row with a help icon.
    /// </summary>
    private sealed class RowWithHelpIcon : IDisposable {
        private readonly ImGui gui;
        private readonly string tooltip;
        private readonly ImGui.Context row;
        private readonly float helpCenterX;
        private readonly ImGui.Context group;

        public RowWithHelpIcon(ImGui gui, string tooltip, bool rightJustify) {
            this.gui = gui;
            this.tooltip = tooltip;
            row = gui.EnterRow(); // using (gui.EnterRow()) {

            if (rightJustify) {
                gui.allocator = RectAllocator.RightRow;
                helpCenterX = gui.AllocateRect(1, 1).Center.X;
                group = gui.EnterGroup(new Padding(), RectAllocator.RemainingRow); // using (gui.EnterGroup(...)) { // Required to produce the expected spacing/padding behavior.
                gui.allocator = RectAllocator.LeftRow;
            }
        }

        public void Dispose() {
            Rect rect;

            if (helpCenterX != 0) { // if (rightJustify)
                group.Dispose(); // end using block for EnterGroup
                rect = Rect.Square(helpCenterX, gui.lastRect.Center.Y, 1.25f);
            }
            else {
                rect = gui.AllocateRect(1.25f, 1.25f); // Despite requesting 1.25 x 1.25, rect will be 1.25 x RowHeight, which might be greater than 1.25.
                rect = Rect.Square(rect.Center, 1.25f); // Get a vertically-centered rect that's actually 1.25 x 1.25.
            }

            gui.DrawIcon(rect, Icon.Help, SchemeColor.BackgroundText);
            _ = gui.BuildButton(rect, SchemeColor.None, SchemeColor.Grey).WithTooltip(gui, tooltip, rect);
            row.Dispose(); // end using block for EnterRow
        }
    }
}
