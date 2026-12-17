using System;
using System.Numerics;
using SDL2;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

public abstract class ProjectPageView : Scrollable {
    protected ProjectPageView() : base(true, true, false) {
        headerContent = new ImGui(BuildHeader, default, RectAllocator.LeftAlign);
        bodyContent = new ImGui(BuildContent, default, RectAllocator.LeftAlign, true);
    }

    public readonly ImGui headerContent;
    public readonly ImGui bodyContent;
    private float contentWidth, contentHeight;
    /// <summary>The header's measured height. Available to subclasses so they can size body-area widgets to the actual viewport.</summary>
    protected float headerHeight { get; private set; }
    /// <summary>The visible size most recently passed to <see cref="Build(ImGui, Vector2)"/>. Body viewport height equals <c>visibleSize.Y - headerHeight</c>.</summary>
    protected Vector2 visibleSize { get; private set; }
    protected abstract void BuildHeader(ImGui gui);
    protected abstract void BuildContent(ImGui gui);

    public virtual void Rebuild(bool visualOnly = false) {
        headerContent.Rebuild();
        bodyContent.Rebuild();
    }

    protected virtual void ModelContentsChanged(bool visualOnly) => Rebuild(visualOnly);

    public abstract void BuildPageTooltip(ImGui gui, ProjectPageContents contents);

    public abstract void SetModel(ProjectPage? page);

    public virtual float CalculateWidth() => headerContent.width;

    public virtual void SetSearchQuery(SearchQuery query) => Rebuild();

    public ProjectPageView CreateSecondaryView() => (ProjectPageView)Activator.CreateInstance(GetType())!;

    public void Build(ImGui gui, Vector2 visibleSize) {
        this.visibleSize = visibleSize;
        if (gui.isBuilding) {
            gui.spacing = 0f;
            var position = gui.AllocateRect(0f, 0f, 0f).Position;
            // The header is as wide as the body, because they share widgets, like the columns of a data grid, that must have the same layout
            // in both.
            float width = visibleSize.X - ScrollbarSize;
            Vector2 headerSize = headerContent.CalculateState(width);
            contentWidth = headerSize.X;
            headerHeight = headerSize.Y;
            Rect headerRect = gui.AllocateRect(visibleSize.X, headerHeight) with { Width = width };
            position.Y += headerHeight;
            Vector2 contentSize = bodyContent.CalculateState(width);

            if (contentSize.X > contentWidth) {
                contentWidth = contentSize.X;
            }

            contentHeight = contentSize.Y;
            gui.DrawPanel(headerRect, headerContent);
        }
        else {
            _ = gui.AllocateRect(contentWidth, headerHeight);
        }

        // use bottom padding to enable scrolling past the last row
        base.Build(gui, visibleSize.Y - headerHeight, true);
    }

    public override Vector2 MeasureContent(float _) => new Vector2(contentWidth, contentHeight);

    protected override void PositionContent(ImGui gui, Rect viewport) {
        headerContent.offset = new Vector2(-scrollX, 0);
        bodyContent.offset = -scroll;
        gui.DrawPanel(viewport, bodyContent);
    }

    /// <summary>
    /// Gets whether the mouse is over this view, and not over something that is drawn on top of it, like a dropdown.
    /// </summary>
    public bool isMouseOver => InputSystem.Instance.HitTest() is IPanel panel && (panel == headerContent || panel == bodyContent);

    /// <summary>
    /// Handles a key that is pressed together with Ctrl, and without Shift or Alt.
    /// </summary>
    public virtual void ControlKey(SDL.SDL_Scancode code) { }

    public MemoryDrawingSurface GenerateFullPageScreenshot() {
        var headerSize = headerContent.contentSize;
        var bodySize = bodyContent.contentSize;
        Vector2 fullSize = new Vector2(CalculateWidth(), headerSize.Y + bodySize.Y);
        MemoryDrawingSurface surface = new MemoryDrawingSurface(fullSize, 22);
        surface.Clear(SchemeColor.Background.ToSdlColor());
        headerContent.Present(surface, new Rect(default, headerSize), new Rect(default, headerSize), null);
        Rect bodyRect = new Rect(0f, headerSize.Y, bodySize.X, bodySize.Y);
        var prevOffset = bodyContent.offset;
        bodyContent.offset = Vector2.Zero;
        bodyContent.Present(surface, bodyRect, bodyRect, null);
        bodyContent.offset = prevOffset;

        return surface;
    }
}

public abstract class ProjectPageView<T> : ProjectPageView where T : ProjectPageContents {
    protected T model { get; private set; } = null!; // TODO, null-forgiving: This can clearly be null, but lots of things assume it can't.
    protected ProjectPage? projectPage;

    protected override void BuildHeader(ImGui gui) {
        if (projectPage?.modelError != null && gui.BuildErrorRow(projectPage.modelError)) {
            projectPage.modelError = null;
        }
    }

    public override void SetModel(ProjectPage? page) {
        if (projectPage != null) {
            projectPage.contentChanged -= ModelContentsChanged;
        }

        InputSystem.Instance.SetKeyboardFocus(this);
        projectPage = page;
        model = (T)page?.content!; // TODO, null-forgiving: This can clearly be null, but lots of things assume it can't.

        if (model != null && projectPage != null) {
            projectPage.contentChanged += ModelContentsChanged;
            ModelContentsChanged(false);
        }
    }

    public override void BuildPageTooltip(ImGui gui, ProjectPageContents contents) => BuildPageTooltip(gui, (T)contents);

    protected abstract void BuildPageTooltip(ImGui gui, T contents);
}
