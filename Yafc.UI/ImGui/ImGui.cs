using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using SDL2;

namespace Yafc.UI;

public enum ImGuiAction {
    Consumed,
    Build,
    MouseMove,
    MouseDown,
    MouseUp,
    MouseScroll,
    MouseDrag
}

public interface IPanel {
    void MouseDown(int button);
    void MouseUp(int button);
    void MouseMove(int mouseDownButton);
    void MouseScroll(int delta);
    void MarkEverythingForRebuild();
    Vector2 CalculateState(float width);
    void Present(DrawingSurface surface, Rect position, Rect screenClip, ImGui parent);
    IPanel HitTest(Vector2 position);
    IPanel? Parent { get; }
    void MouseExit();
    bool mouseCapture { get; }
    bool valid { get; }
}

public static class PanelExtensions {
    /// <summary>Returns true if <paramref name="panel"/> is <paramref name="ancestor"/> or one of its descendants.</summary>
    public static bool IsInside(this IPanel panel, IPanel ancestor) {
        for (IPanel? current = panel; current != null; current = current.Parent) {
            if (current == ancestor) {
                return true;
            }
        }

        return false;
    }
}

public interface IRenderable {
    void Render(DrawingSurface surface, SDL.SDL_Rect position, SDL.SDL_Color color);
}

public enum RectAllocator {
    Stretch,
    LeftAlign,
    RightAlign,
    Center,
    LeftRow,
    RightRow,
    RemainingRow,
    FixedRect,
    HalfRow
}

public delegate void GuiBuilder(ImGui gui);

public sealed partial class ImGui : IDisposable, IPanel {
    public ImGui(GuiBuilder? guiBuilder, Padding padding, RectAllocator defaultAllocator = RectAllocator.Stretch, bool clip = false) {
        this.guiBuilder = guiBuilder;

        if (guiBuilder == null) {
            action = ImGuiAction.Build;
        }

        this.defaultAllocator = defaultAllocator;
        this.clip = clip;
        initialPadding = padding;
    }

    public readonly GuiBuilder? guiBuilder;
    private DrawingSurface? surface { get; set; }
    public Window? window { get => surface?.window; }
    public ImGui? parent { get; private set; }
    IPanel? IPanel.Parent => parent;
    private bool rebuildRequested = true;
    private float buildWidth;
    private float buildPixelsPerUnit;
    public bool mouseCapture { get; set; } = true;
    [MemberNotNullWhen(true, nameof(window))]
    public bool valid { get => field && window != null && window.visible; private set; } = true;
    public Vector2 contentSize { get; private set; }
    public ImGuiAction action { get; private set; }

    public bool isBuilding {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => action == ImGuiAction.Build;
    }
    public int actionParameter { get; private set; }
    private long nextRebuildTimer = long.MaxValue;
    public float pixelsPerUnit { get => surface?.pixelsPerUnit ?? Window.UnitsToDips(1); }

    private readonly float scale = 1f;
    private readonly bool clip;
    private Vector2 _offset;
    private Rect screenRect;
    private Rect localClip;

    public Vector2 offset {
        get => _offset;
        set {
            if (_offset != value) {
                screenRect -= (_offset - value);
                _offset = value;

                if (!mousePresent) {
                    Repaint();
                }
            }

            // Also without a change, because the contents may have changed under the mouse.
            if (mousePresent) {
                MouseMove(InputSystem.Instance.mouseDownButton);
            }
        }
    }

    public bool IsRebuildRequired() => rebuildRequested || Ui.time >= nextRebuildTimer;

    public void Rebuild() {
        rebuildRequested = true;
        Repaint();
    }

    /// <summary>
    /// Calls <see cref="Rebuild"/> for this panel and for the panels drawn inside it.
    /// </summary>
    public void MarkEverythingForRebuild() {
        CheckMainThread();
        Rebuild();

        foreach (var sub in panels) {
            sub.data.MarkEverythingForRebuild();
        }
    }

    public void SetNextRebuild(long nextRebuildTime) {
        if (nextRebuildTime < nextRebuildTimer) {
            CheckMainThread();
            nextRebuildTimer = nextRebuildTime;
            window?.SetNextRepaint(nextRebuildTime);
        }
    }

    public void Repaint() => window?.Repaint();

    public Vector2 CalculateState(float width) {
        if (IsRebuildRequired() || buildWidth != width || buildPixelsPerUnit != pixelsPerUnit) {
            BuildGui(width);
        }

        return contentSize;
    }

    public Vector2 CalculateState(DrawingSurface surface, float width) {
        this.surface = surface;
        return CalculateState(width);
    }

    public void Present(DrawingSurface surface, Rect position, Rect screenClip, ImGui? parent) {
        if (parent != null) {
            this.parent = parent;
        }

        this.surface = surface;
        if (IsRebuildRequired() || buildWidth != position.Width || pixelsPerUnit != buildPixelsPerUnit) {
            BuildGui(position.Width);
        }

        InternalPresent(surface, position, screenClip);
    }

    private static readonly List<(SDL.SDL_Rect, RectangleBorder)> borders = [];
    internal void InternalPresent(DrawingSurface surface, Rect position, Rect screenClip) {
        this.surface = surface;
        window?.SetNextRepaint(nextRebuildTimer);

        nint renderer = surface.renderer;
        SDL.SDL_Rect prevClip = default;
        screenRect = (position * scale) + offset;
        var screenOffset = screenRect.Position;

        if (clip) {
            prevClip = surface.SetClip(ToSdlRect(screenClip));
        }

        localClip = new Rect(screenClip.Position - screenOffset, screenClip.Size / scale);
        (SchemeColor, bool) currentColor = ((SchemeColor)(-1), false);
        borders.Clear();

        for (int i = rects.Count - 1; i >= 0; i--) {
            var (rect, (border, transparent), color) = rects[i];

            if (!rect.IntersectsWith(localClip)) {
                continue;
            }

            var sdlRect = ToSdlRect(rect, screenOffset);

            if (border != RectangleBorder.None) {
                borders.Add((sdlRect, border));
            }

            if (color == SchemeColor.None) {
                continue;
            }

            if ((color, transparent) != currentColor) {
                currentColor = (color, transparent);
                var sdlColor = currentColor.ToSdlColor();
                _ = SDL.SDL_SetRenderDrawColor(renderer, sdlColor.r, sdlColor.g, sdlColor.b, sdlColor.a);
            }

            _ = SDL.SDL_RenderFillRect(renderer, ref sdlRect);
        }

        foreach (var (pos, icon, color) in icons) {
            if (!pos.IntersectsWith(localClip)) {
                continue;
            }

            var sdlPos = ToSdlRect(pos, screenOffset);
            surface.DrawIcon(sdlPos, icon, color);
        }

        foreach (var (pos, renderable, color) in renderables) {
            if (!pos.IntersectsWith(localClip)) {
                continue;
            }

            renderable.Render(surface, ToSdlRect(pos, screenOffset), color.ToSdlColor());
        }

        foreach (var (rect, type) in borders) {
            surface.DrawBorder(rect, type);
        }

        foreach (var (rect, batch, _) in panels) {
            Rect intersection = Rect.Intersect(rect, localClip);

            if (intersection == default) {
                continue;
            }

            batch.Present(surface, rect + screenOffset, intersection + screenOffset, this);
        }

        if (clip) {
            _ = surface.SetClip(prevClip);
        }
    }

    public IPanel HitTest(Vector2 position) {
        position = (position / scale) - offset;

        for (int i = panels.Count - 1; i >= 0; i--) {
            var (rect, panel, _) = panels[i];

            if (panel.mouseCapture && rect.Contains(position)) {
                return panel.HitTest(position - rect.Position);
            }
        }

        return this;
    }

    public int UnitsToPixels(float units) => (int)MathF.Round(units * pixelsPerUnit);

    public float PixelsToUnits(int pixels) => pixels / pixelsPerUnit;

    public SDL.SDL_Rect ToSdlRect(Rect rect, Vector2 offset = default) => new SDL.SDL_Rect {
        x = UnitsToPixels(rect.X + offset.X),
        y = UnitsToPixels(rect.Y + offset.Y),
        w = UnitsToPixels(rect.Width),
        h = UnitsToPixels(rect.Height)
    };

    private static void CheckMainThread() {
        if (!Ui.IsMainThread()) {
            throw new NotSupportedException("This should be called from the main thread");
        }
    }

    public Vector2 ToWindowPosition(Vector2 localPosition) {
        if (window == null) {
            return localPosition;
        }

        return screenRect.Position + (localPosition * (window.pixelsPerUnit / pixelsPerUnit));
    }

    public Rect TranslateRect(Rect localPosition, ImGui target) {
        var topLeft = target.FromWindowPosition(ToWindowPosition(localPosition.TopLeft));
        return new Rect(topLeft, localPosition.Size * (target.pixelsPerUnit / pixelsPerUnit));
    }

    public Vector2 FromWindowPosition(Vector2 windowPosition) {
        if (window == null) {
            return windowPosition;
        }

        return (windowPosition - screenRect.Position) * (pixelsPerUnit / window.pixelsPerUnit);
    }

    private void ReleaseUnmanagedResources() {
        valid = false;
        textCache.Dispose();
    }

    public void Dispose() {
        ReleaseUnmanagedResources();
        GC.SuppressFinalize(this);
    }

    ~ImGui() {
        ReleaseUnmanagedResources();
    }

    private static void ExportDrawCommandsTo<T>(List<DrawCommand<T>> sourceList, List<DrawCommand<T>> targetList, Rect rect) {
        targetList.Clear();
        var delta = rect.Position;

        for (int i = sourceList.Count - 1; i >= 0; i--) {
            var elem = sourceList[i];

            if (rect.Contains(elem.rect)) {
                targetList.Add(new DrawCommand<T>(elem.rect - delta, elem.data, elem.color));
            }
            else {
                break;
            }
        }
        targetList.Reverse();
        sourceList.RemoveRange(sourceList.Count - targetList.Count, targetList.Count);
    }
    public void ExportDrawCommandsTo(Rect rect, ImGui target) {
        ExportDrawCommandsTo(rects, target.rects, rect);
        ExportDrawCommandsTo(icons, target.icons, rect);
        ExportDrawCommandsTo(renderables, target.renderables, rect);
        ExportDrawCommandsTo(panels, target.panels, rect);
        target.contentSize = rect.Size;
    }

    public void PropagateMessage<T>(T message) {
        foreach (object handler in messageHandlers) {
            if (handler is Func<T, bool> func && func(message)) {
                return;
            }
        }
        parent?.PropagateMessage(message);
    }

    public void AddMessageHandler<T>(Func<T, bool> handler) => messageHandlers.Add(handler);

    private readonly List<object> messageHandlers = [];
}
