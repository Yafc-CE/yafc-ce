using System;
using System.Collections.Generic;
using System.Numerics;
using SDL2;
using Serilog;
using Yafc.Core;

namespace Yafc.UI;

public abstract class Window : IDisposable {
    private static readonly ILogger logger = Logging.GetLogger<Window>();

    public readonly ImGui rootGui;
    internal IntPtr window;
    /// <summary>Window icon, singleton so it is reused for all windows</summary>
    internal static IntPtr icon;
    internal Vector2 contentSize;
    internal uint id;
    internal bool repaintRequired = true;
    internal bool visible;
    internal bool closed;
    internal long nextRepaintTime = long.MaxValue;
    internal bool rendering;
    public float DisplayScale { get; private set; } = 1f;
    internal float pixelsPerUnit { get => UnitsToDips(DisplayScale); }
    public virtual SchemeColor backgroundColor => SchemeColor.Background;

    private Tooltip? tooltip;
    private SimpleTooltip? simpleTooltip;
    protected DropDownPanel? dropDown;
    private SimpleDropDown? simpleDropDown;
    private ImGui.DragOverlay? draggingOverlay;
    private bool disposedValue;

    public DrawingSurface? surface { get; protected set; }

    public int displayIndex => SDL.SDL_GetWindowDisplayIndex(window);
    public int repaintCount { get; private set; }

    public Vector2 size => contentSize;

    public virtual bool preventQuit => false;
    internal Window(Padding padding) => rootGui = new ImGui(Build, padding);

    /// <summary>
    /// Gets the object that receives the keys while this window has the focus, or <see langword="null"/> if this window does not use the keyboard.
    /// </summary>
    protected virtual IKeyboardFocus? keyboardFocus => this as IKeyboardFocus;

    public event OnFocusLost? onFocusLost;

    internal Window? parent { get; private protected set; }

    /// <summary>The open child windows. The one that had the focus most recently is last.</summary>
    private readonly List<Window> childWindows = [];

    internal void AddChildWindow(Window child) => childWindows.Add(child);

    internal void RemoveChildWindow(Window child) => childWindows.Remove(child);

    /// <summary>
    /// Gives the focus to the open child window of type <typeparamref name="T"/>, if there is one.
    /// </summary>
    /// <returns><see langword="true"/> if this window has a child window of that type.</returns>
    public bool FocusChildWindow<T>() where T : Window {
        Window? child = childWindows.Find(w => w is T);
        child?.Focus();
        return child != null;
    }

    internal void Create() {
        if (surface is null) {
            throw new InvalidOperationException($"surface must be set by a derived class before calling {nameof(Create)}.");
        }

        UpdateDisplayScale();
        SDL.SDL_SetWindowIcon(window, GetIcon());

        _ = SDL.SDL_SetRenderDrawBlendMode(surface.renderer, SDL.SDL_BlendMode.SDL_BLENDMODE_BLEND);
        id = SDL.SDL_GetWindowID(window);
        Ui.CloseWindowOfType(GetType(), parent);
        Ui.RegisterWindow(id, this);
        visible = true;
    }

    /// <summary>Load, if needed, the window icon and return its SDL_Surface pointer, or IntPtr.Zero if not loaded due to errors</summary>
    internal static IntPtr GetIcon() {
        if (icon == IntPtr.Zero) {
            icon = SDL_image.IMG_Load("image.ico");

            if (icon == IntPtr.Zero) {
                string error = SDL.SDL_GetError();
                logger.Warning("Failed to load application icon: {error}", error);
            }
        }

        return icon;
    }
    private void UpdateDisplayScale() {
        if (surface is null) {
            throw new InvalidOperationException($"surface must be set by a derived class before calling {nameof(UpdateDisplayScale)}.");
        }

        SDL.SDL_GetWindowSize(window, out int windowWidth, out int _);
        SDL.SDL_GetRendererOutputSize(surface.renderer, out int renderWidth, out int _);
        var value = (float)renderWidth / windowWidth;

        if (value != DisplayScale) {
            DisplayScale = value;
            rootGui.MarkEverythingForRebuild();
            Repaint();
        }
    }

    internal static float UnitsToDips(float units) => units * MathUtils.Round(96f / 6.8f);

    internal static float DipsToUnits(float dips) => dips / MathUtils.Round(96f / 6.8f);

    protected internal void SetWindowTitle(string value) => SDL.SDL_SetWindowTitle(window, value);

    protected internal virtual void WindowResize() { }

    protected internal virtual void SizeChanged() {
        UpdateDisplayScale();
    }

    protected virtual void OnRepaint() { }

    internal void Render() {
        if (surface is null) {
            throw new InvalidOperationException($"surface must be set by a derived class before calling {nameof(Render)}.");
        }

        if (!repaintRequired && nextRepaintTime > Ui.time) {
            return;
        }

        if (nextRepaintTime <= Ui.time) {
            nextRepaintTime = long.MaxValue;
        }

        OnRepaint();
        repaintRequired = false;
        rendering = true;

        try {
            if (rootGui.IsRebuildRequired()) {
                _ = rootGui.CalculateState(surface, size.X);
            }

            MainRender();
            surface.Present();
        }
        finally {
            rendering = false;
        }
    }

    protected virtual void MainRender() {
        if (surface is null) {
            throw new InvalidOperationException($"surface must be set by a derived class before calling {nameof(MainRender)}.");
        }

        var bgColor = backgroundColor.ToSdlColor();
        _ = SDL.SDL_SetRenderDrawColor(surface.renderer, bgColor.r, bgColor.g, bgColor.b, bgColor.a);
        Rect fullRect = new Rect(default, contentSize);
        repaintCount++;
        surface.Clear(new SDL.SDL_Rect {
            x = MathUtils.Round(fullRect.X * surface.pixelsPerUnit),
            y = MathUtils.Round(fullRect.Y * surface.pixelsPerUnit),
            w = MathUtils.Round(fullRect.Width * surface.pixelsPerUnit),
            h = MathUtils.Round(fullRect.Height * surface.pixelsPerUnit),
        });
        rootGui.InternalPresent(surface, fullRect, fullRect);
    }

    public IPanel HitTest(Vector2 position) => rootGui.HitTest(position);

    public void Rebuild() => rootGui.Rebuild();

    public void Repaint() {
        if (closed) {
            return;
        }

        if (!Ui.IsMainThread()) {
            throw new NotSupportedException("This should be called from the main thread");
        }

        repaintRequired = true;
    }

    protected internal virtual void Close() {
        visible = false;
        closed = true;
        // Take the focus away from a text box or scroll area, because it could be in this window.
        InputSystem.Instance.SetKeyboardFocus(null);
        InputSystem.Instance.ClearDefaultKeyboardFocus(keyboardFocus);
        // Use a copy, because closing a child window removes it from the list.
        foreach (Window child in childWindows.ToArray()) {
            child.Close();
        }
        surface?.Dispose();
        SDL.SDL_DestroyWindow(window);
        Dispose();
        window = IntPtr.Zero;
        Ui.UnregisterWindow(this);
    }

    private void Focus() {
        if (window != IntPtr.Zero) {
            SDL.SDL_RaiseWindow(window);
            SDL.SDL_RestoreWindow(window);
            _ = SDL.SDL_SetWindowInputFocus(window);
        }
    }

    public virtual void FocusLost() => onFocusLost?.Invoke();

    internal virtual void FocusGained() {
        _ = InputSystem.Instance.SetDefaultKeyboardFocus(keyboardFocus);

        if (childWindows.Count > 0) {
            childWindows[^1].Focus();
        }
    }

    public virtual void Minimized() { }

    public void SetNextRepaint(long nextRepaintTime) {
        if (this.nextRepaintTime > nextRepaintTime) {
            this.nextRepaintTime = nextRepaintTime;
        }
    }

    internal virtual void DarkModeChanged() { }

    public void ShowTooltip(Tooltip tooltip) {
        this.tooltip = tooltip;
        Rebuild();
    }

    public void HideTooltip() {
        tooltip = null;
        Rebuild();
    }

    /// <summary>
    /// Rebuilds the window if that would hide its tooltip. A mouse move rebuilds only the panel under the mouse, and the window builds the tooltip.
    /// </summary>
    internal void HideTooltipIfMouseLeft() {
        if (tooltip != null && !tooltip.WouldBuild(rootGui)) {
            Rebuild();
        }
    }

    /// <summary>
    /// Rebuilds the open tooltip when Ctrl or Shift is pressed or released, since some tooltips show more while these are held.
    /// </summary>
    internal void ModifierKeysChanged() => tooltip?.Rebuild();

    public void ShowTooltip(ImGui targetGui, Rect target, GuiBuilder builder, float width = 20f) {
        simpleTooltip ??= new SimpleTooltip();
        simpleTooltip.Show(builder, targetGui, target, width);
        ShowTooltip(simpleTooltip);
    }

    public void ShowDropDown(DropDownPanel dropDown) {
        this.dropDown = dropDown;
        Rebuild();
    }

    public void ShowDropDown(ImGui targetGui, Rect target, GuiBuilder builder, Padding padding, float width = 20f) {
        simpleDropDown ??= new SimpleDropDown();
        simpleDropDown.SetPadding(padding);
        simpleDropDown.SetFocus(targetGui, target, builder, width);
        ShowDropDown(simpleDropDown);
    }

    private void Build(ImGui gui) {
        if (closed) {
            return;
        }

        BuildContents(gui);
        if (dropDown != null) {
            dropDown.Build(gui);
            if (!dropDown.active) {
                dropDown = null;
            }
        }

        draggingOverlay?.Build(gui);

        if (tooltip != null) {
            tooltip.Build(gui);
            if (!tooltip.active) {
                tooltip = null;
            }
        }
    }

    protected abstract void BuildContents(ImGui gui);

    internal ImGui.DragOverlay GetDragOverlay() => draggingOverlay ??= new ImGui.DragOverlay();
    protected internal virtual void WindowMaximized() { }
    protected internal virtual void WindowRestored() { }

    protected virtual void Dispose(bool disposing) {
        if (!disposedValue) {
            if (disposing) {
                rootGui.Dispose();
            }

            disposedValue = true;
        }
    }

    public void Dispose() {
        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}

public delegate void OnFocusLost();
