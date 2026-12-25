using System.Numerics;
using Yafc.Core;

namespace Yafc.UI;

public abstract class AttachedPanel {
    protected readonly ImGui contents;
    protected Rect sourceRect;
    protected ImGui? source;
    private ImGui? owner;
    protected float width;
    protected virtual SchemeColor background => SchemeColor.PureBackground;

    protected AttachedPanel(Padding padding, float width) {
        contents = new ImGui(BuildContents, padding) { boxColor = background, boxShadow = RectangleBorder.Thin };
        this.width = width;
    }

    public bool active => source != null;

    /// <summary>
    /// Whether a build of <paramref name="gui"/>, which shows this panel, would still show it.
    /// </summary>
    internal bool WouldBuild(ImGui gui) => source != null && ShouldBuild(source, sourceRect, gui, source.TranslateRect(sourceRect, gui));

    public virtual void SetFocus(ImGui source, Rect rect) {
        this.source = source;
        sourceRect = rect;
        contents.Rebuild();
        owner?.Rebuild();
    }

    public void Close() {
        source = null;
        owner?.Rebuild();
    }

    public void Rebuild() {
        contents.Rebuild();
        owner?.Rebuild();
    }

    public void Build(ImGui gui) {
        owner = gui;

        if (source != null && gui.isBuilding) {
            var rect = source.TranslateRect(sourceRect, gui);

            if (ShouldBuild(source, sourceRect, gui, rect)) {
                Vector2 contentSize = CalculateContentSize(gui);
                var position = CalculatePosition(gui, rect, contentSize);
                Rect parentRect = new Rect(position, contentSize);
                gui.DrawPanel(parentRect, contents);
            }
            else {
                source = null;
            }
        }
    }

    /// <summary>Builds the contents, if needed, and returns their size in the <paramref name="gui"/> that shows the panel.</summary>
    protected virtual Vector2 CalculateContentSize(ImGui gui) => contents.CalculateState(width);
    protected abstract Vector2 CalculatePosition(ImGui gui, Rect targetRect, Vector2 contentSize);
    protected abstract bool ShouldBuild(ImGui source, Rect sourceRect, ImGui parent, Rect parentRect);
    protected abstract void BuildContents(ImGui gui);
}

public abstract class DropDownPanel(Padding padding, float width) : AttachedPanel(padding, width), IMouseFocus {
    private bool focused;

    protected override bool ShouldBuild(ImGui source, Rect sourceRect, ImGui parent, Rect parentRect) => focused;

    public override void SetFocus(ImGui source, Rect rect) {
        InputSystem.Instance.SetMouseFocus(this);
        base.SetFocus(source, rect);
    }

    public bool FilterPanel(IPanel? panel) => panel?.IsInside(contents) == true;

    public void FocusChanged(bool focused) {
        if (!focused && this.focused && source != null) {
            // A text box applies its edit when it is built after it lost the keyboard focus. Release the focus of a text box in this dropdown
            // (a click outside the dropdown usually did that already), and build the contents once more before they are hidden;
            // otherwise the edit would wait until the dropdown opens again.
            if (InputSystem.Instance.currentKeyboardFocus is ImGuiTextInputHelper helper && FilterPanel(helper.owner)) {
                InputSystem.Instance.SetKeyboardFocus(null);
            }

            // Including the panels inside the contents, because the text box can be in a scroll area.
            contents.RebuildRecursively();
            _ = contents.CalculateState(width);
        }

        this.focused = focused;
        contents.parent?.Rebuild();
    }
}

public class SimpleDropDown : DropDownPanel {
    private GuiBuilder? builder;
    /// <summary>Not <see langword="null"/> while the contents are taller than the window; they are then built in this area.</summary>
    private ScrollArea? scrollArea;
    private float scrollHeight;
    private Padding padding = new(1f);

    public SimpleDropDown() : base(new Padding(1f), 20f) => contents.AddMessageHandler<ImGuiUtils.CloseDropdownEvent>(HandleDropdownClosed);

    private bool HandleDropdownClosed(ImGuiUtils.CloseDropdownEvent _) {
        Close();
        return true;
    }

    public delegate void Builder(ImGui gui, ref bool closed);

    public void SetPadding(Padding padding) => this.padding = padding;

    public void SetFocus(ImGui source, Rect rect, GuiBuilder builder, float width = 20f) {
        this.width = width;
        this.builder = builder;
        SetScrollArea(null);
        base.SetFocus(source, rect);
    }

    private void SetScrollArea(ScrollArea? area) {
        scrollArea = area;
        // The scroll area has the padding inside, so that its scrollbar is at the edge of the dropdown.
        contents.initialPadding = area is null ? padding : default;
    }

    /// <summary>
    /// Builds the contents in a scroll area as high as the <paramref name="gui"/> if they are higher, and otherwise without the scroll area, so
    /// that it does not take the width of its scrollbar.
    /// </summary>
    protected override Vector2 CalculateContentSize(ImGui gui) {
        Vector2 size = contents.CalculateState(width);
        float maxHeight = gui.contentSize.Y;
        // With the scroll area, a smaller size means that the contents fit.
        bool scroll = scrollArea is null ? size.Y > maxHeight : size.Y >= maxHeight;

        if (scroll != (scrollArea is not null) || (scroll && maxHeight != scrollHeight)) {
            if (scrollArea is null) {
                SetScrollArea(new ScrollArea(0f, BuildScrolledContents, padding, collapsible: true));
            }
            else if (!scroll) {
                SetScrollArea(null);
            }

            scrollHeight = maxHeight;
            contents.RebuildRecursively();
            size = contents.CalculateState(width);
        }

        return size;
    }

    private void BuildScrolledContents(ImGui gui) {
        gui.textColor = SchemeColor.BackgroundText;
        builder?.Invoke(gui);
    }

    protected override Vector2 CalculatePosition(ImGui gui, Rect targetRect, Vector2 contentSize) {
        var size = gui.contentSize;
        float targetY = targetRect.Bottom + contentSize.Y > size.Y && targetRect.Y >= contentSize.Y ? targetRect.Y - contentSize.Y : targetRect.Bottom;
        float x = MathUtils.Clamp(targetRect.X, 0, size.X - contentSize.X);
        float y = MathUtils.Clamp(targetY, 0, size.Y - contentSize.Y);

        return new Vector2(x, y);
    }

    protected override void BuildContents(ImGui gui) {
        gui.boxColor = SchemeColor.PureBackground;
        gui.textColor = SchemeColor.BackgroundText;

        if (scrollArea != null) {
            scrollArea.Build(gui, scrollHeight);
        }
        else if (builder != null) {
            builder.Invoke(gui);
        }
        else {
            Close();
        }
    }
}

public abstract class Tooltip : AttachedPanel {
    protected Tooltip(Padding padding, float width) : base(padding, width) => contents.mouseCapture = false;
    protected override bool ShouldBuild(ImGui source, Rect sourceRect, ImGui parent, Rect parentRect) {
        var window = source.window;

        if (InputSystem.Instance.mouseOverWindow != window || !parentRect.Contains(parent.mousePosition)) {
            return false;
        }

        // The target may be covered by another panel, such as a dropdown, or its panel may no longer be drawn, such as a closed dropdown.
        return InputSystem.Instance.HitTest()?.IsInside(source) == true;
    }

    protected override Vector2 CalculatePosition(ImGui gui, Rect targetRect, Vector2 contentSize) {
        float x, y;

        if (targetRect.Bottom < 4) {
            y = MathUtils.Clamp(targetRect.Bottom, 0f, gui.contentSize.Y - contentSize.Y);
            x = MathUtils.Clamp(targetRect.X, 0f, gui.contentSize.X - contentSize.X);
        }
        else {
            x = targetRect.Right + contentSize.X <= gui.contentSize.X ? targetRect.Right :
                targetRect.X >= contentSize.X ? targetRect.X - contentSize.X : (gui.contentSize.X - contentSize.X) / 2;
            y = MathUtils.Clamp(targetRect.Y, 0f, gui.contentSize.Y - contentSize.Y);
        }

        return new Vector2(x, y);
    }
}

public class SimpleTooltip : Tooltip {
    private GuiBuilder? builder;
    public void Show(GuiBuilder builder, ImGui gui, Rect rect, float width = 30f) {
        this.width = width;
        this.builder = builder;
        base.SetFocus(gui, rect);
    }

    public SimpleTooltip() : base(new Padding(0.5f), 30f) { }

    protected override void BuildContents(ImGui gui) {
        gui.boxColor = SchemeColor.PureBackground;
        gui.textColor = SchemeColor.BackgroundText;
        builder?.Invoke(gui);
    }
}
