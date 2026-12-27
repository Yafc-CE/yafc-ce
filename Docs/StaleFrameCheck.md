# Stale frame check

A debugging tool for YAFC developers. It finds frames that are out of date: something changed what a build of a window would draw,
but nothing requested a rebuild, so the window still shows the old frame until the next rebuild, for example after a mouse move.

## How to use

The tool exists only in Debug builds. Run YAFC with the environment variable `YAFC_STALE_FRAME_CHECK=1`, for example:

```sh
YAFC_STALE_FRAME_CHECK=1 dotnet run --project Yafc
```

Or with VS Code, launch.json:

```json
    "configurations": [
        {
            "name": "C#: Yafc Debug",
            "type": "dotnet",
            "request": "launch",
            "projectPath": "${workspaceFolder}/Yafc/Yafc.csproj",
            "env": {
                "YAFC_STALE_FRAME_CHECK": "1"
            }
        }
    ]
```

Each stale frame is logged as a warning, on the console and in `yafc.log`. The entry lists:
- the panels whose draw commands differ, by path from the root of the window, with up to 12 differing commands of each panel,
  as shown and as freshly built,
- the mouse position, the window under the mouse and the panel under the mouse,
- the last 15 SDL events, which usually show what led to the stale frame.

## How it works

Every 300 ms, for each window that is idle (no repaint pending or due within 100 ms, no mouse button held), the tool records the draw
commands of the window and all its panels, rebuilds the window, draws it, and compares the draw commands.

## Limitations

- It rebuilds the root of the window and the panels that it rebuilds with it. A child panel that keeps its old build, because it was not
  marked for a rebuild and its size did not change, is not checked.
- Fixing the stale frame is part of the check: the window shows the fresh frame afterwards. So the symptom disappears at once.
- It changes the timing of the main loop: the loop waits at most 300 ms for an event, and the check rebuilds idle windows.
- Texts are compared by their content and size, and other renderables (like `AlphaRect`) only by their type.
