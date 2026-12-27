using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using SDL2;

namespace Yafc.UI;

public interface IKeyboardFocus {
    bool KeyDown(SDL.SDL_Keysym key);
    bool TextInput(string input);
    bool KeyUp(SDL.SDL_Keysym key);
    void FocusChanged(bool focused);
}

public interface IMouseFocus {
    bool FilterPanel(IPanel? panel);
    void FocusChanged(bool focused);
}

public sealed class InputSystem {
    public static readonly InputSystem Instance = new InputSystem();

    private InputSystem() { }

    public Window? mouseOverWindow { get; private set; }
    private IPanel? hoveringPanel;
    private IPanel? mouseDownPanel;
    private IMouseFocus? activeMouseFocus;
    private IKeyboardFocus? activeKeyboardFocus;
    private IKeyboardFocus? defaultKeyboardFocus;
    private SDL.SDL_Keymod keyMod;
    public int mouseDownButton { get; private set; } = -1;

    public IKeyboardFocus? currentKeyboardFocus => activeKeyboardFocus ?? defaultKeyboardFocus;
    private readonly List<(SendOrPostCallback, object)> mouseUpCallbacks = [];

    public Vector2 mouseDownPosition { get; private set; }
    public Vector2 mousePosition { get; private set; }
    public Vector2 mouseDelta { get; private set; }

    public void DispatchOnGestureFinish(SendOrPostCallback callback, object state) {
        if (mouseDownButton == -1) {
            Ui.DispatchInMainThread(callback, state);
        }
        else {
            mouseUpCallbacks.Add((callback, state));
        }
    }

    public void SetKeyboardFocus(IKeyboardFocus? focus) {
        if (focus == activeKeyboardFocus) {
            return;
        }

        currentKeyboardFocus?.FocusChanged(false);
        activeKeyboardFocus = focus;
        currentKeyboardFocus?.FocusChanged(true);
    }

    public void SetMouseFocus(IMouseFocus? mouseFocus) {
        if (mouseFocus == activeMouseFocus) {
            return;
        }

        activeMouseFocus?.FocusChanged(false);
        activeMouseFocus = mouseFocus;
        activeMouseFocus?.FocusChanged(true);
    }

    public IKeyboardFocus? SetDefaultKeyboardFocus(IKeyboardFocus? focus) {
        IKeyboardFocus? previousFocus = defaultKeyboardFocus;
        defaultKeyboardFocus = focus;

        return previousFocus;
    }

    /// <summary>
    /// Stops sending keys to <paramref name="focus"/>, if it is the default keyboard focus.
    /// </summary>
    internal void ClearDefaultKeyboardFocus(IKeyboardFocus? focus) {
        if (defaultKeyboardFocus == focus) {
            defaultKeyboardFocus = null;
        }
    }

    public bool control => (keyMod & SDL.SDL_Keymod.KMOD_CTRL) != 0;
    public bool shift => (keyMod & SDL.SDL_Keymod.KMOD_SHIFT) != 0;
    /// <summary>
    /// Gets whether the current <see cref="IKeyboardFocus.KeyDown"/> call is sent because the user is holding the key.
    /// </summary>
    public bool isKeyRepeat { get; private set; }

    private void SetKeyMod(SDL.SDL_Keymod mod) {
        bool changed = control != ((mod & SDL.SDL_Keymod.KMOD_CTRL) != 0) || shift != ((mod & SDL.SDL_Keymod.KMOD_SHIFT) != 0);
        keyMod = mod;

        if (changed) {
            mouseOverWindow?.ModifierKeysChanged();
        }
    }

    internal void KeyDown(SDL.SDL_Keysym key, bool isRepeat) {
        SetKeyMod(key.mod);
        isKeyRepeat = isRepeat;

        if (activeKeyboardFocus == null || !activeKeyboardFocus.KeyDown(key)) {
            _ = (defaultKeyboardFocus?.KeyDown(key));
        }
    }

    internal void KeyUp(SDL.SDL_Keysym key) {
        SetKeyMod(key.mod);

        if (activeKeyboardFocus == null || !activeKeyboardFocus.KeyUp(key)) {
            _ = (defaultKeyboardFocus?.KeyUp(key));
        }
    }

    internal void TextInput(string input) {
        if (activeKeyboardFocus == null || !activeKeyboardFocus.TextInput(input)) {
            _ = (defaultKeyboardFocus?.TextInput(input));
        }
    }

    internal void MouseScroll(int delta) => HitTest()?.MouseScroll(delta);

    internal void MouseMove(int rawX, int rawY) {
        if (mouseOverWindow == null || mouseOverWindow.closed) {
            return;
        }

        Vector2 newMousePos = new Vector2(Window.DipsToUnits(rawX), Window.DipsToUnits(rawY));
        mouseDelta = newMousePos - mousePosition;
        mousePosition = newMousePos;
        // The panel under the mouse may have changed since the end of the last batch of events.
        Update();

        if (mouseDownButton != -1 && mouseDownPanel != null) {
            mouseDownPanel.MouseMove(mouseDownButton);
        }
        else if (hoveringPanel != null) {
            hoveringPanel?.MouseMove(-1);
        }

        mouseOverWindow.HideTooltipIfMouseLeft();
    }

    internal void MouseExitWindow(Window window) {
        if (mouseOverWindow == window) {
            mouseOverWindow = null;
            window.HideTooltipIfMouseLeft();
        }
    }

    internal void MouseEnterWindow(Window window) => mouseOverWindow = window;

    public IPanel? HitTest() => mouseOverWindow == null || mouseOverWindow.closed ? null : mouseOverWindow.HitTest(mousePosition);

    internal void Update() {
        var currentHovering = HitTest();

        if (currentHovering != hoveringPanel) {
            hoveringPanel?.MouseExit();
            hoveringPanel = currentHovering;
        }
    }

    internal void MouseDown(int button) {
        if (mouseDownButton != -1) {
            return;
        }

        if (button == SDL.SDL_BUTTON_LEFT) {
            if (activeKeyboardFocus != null) {
                SetKeyboardFocus(null);
            }

            if (activeMouseFocus != null && !activeMouseFocus.FilterPanel(hoveringPanel)) {
                SetMouseFocus(null);
            }
        }

        // Mouse button 4 (X1) is commonly used for backwards navigation.
        // If this button is used, we do an early out to avoid treating it as a "normal" mouse click.
        if (button == SDL.SDL_BUTTON_X1) {
            (defaultKeyboardFocus as INavigationTarget)?.navigationHelper.NavigateBack();
            return;
        }

        // Mouse button 5 (X2) is commonly used for forwards navigation.
        // If this button is used, we do an early out to avoid treating it as a "normal" mouse click.
        if (button == SDL.SDL_BUTTON_X2) {
            (defaultKeyboardFocus as INavigationTarget)?.navigationHelper.NavigateForward();
            return;
        }

        mouseDownPosition = mousePosition;
        mouseDownPanel = hoveringPanel;
        mouseDownButton = button;
        mouseDownPanel?.MouseDown(button);
    }

    internal void MouseUp(int button) {
        if (button != mouseDownButton) {
            return;
        }

        if (mouseDownPanel != null && mouseDownPanel.valid) {
            mouseDownPanel.MouseUp(button);
            mouseDownPanel = null;
        }

        mouseDownPosition = default;
        mouseDownButton = -1;

        foreach (var mouseUp in mouseUpCallbacks) {
            Ui.DispatchInMainThread(mouseUp.Item1, mouseUp.Item2);
        }

        mouseUpCallbacks.Clear();
    }
}
