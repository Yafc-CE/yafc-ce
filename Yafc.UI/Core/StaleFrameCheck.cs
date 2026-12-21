using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SDL2;
using Serilog;
using Yafc.Core;

namespace Yafc.UI;

/// <summary>
/// A debugging tool for YAFC developers, in Debug builds only: finds frames that are out of date, because something changed what a build
/// of the window would draw without requesting a rebuild. When a window is idle, it rebuilds the window and logs the draw commands that
/// differ from the shown frame. Enabled by the environment variable YAFC_STALE_FRAME_CHECK=1. See Docs/StaleFrameCheck.md.
/// </summary>
internal static class StaleFrameCheck {
    private static readonly ILogger logger = Logging.GetLogger(typeof(StaleFrameCheck));
    private static readonly bool enabled = Environment.GetEnvironmentVariable("YAFC_STALE_FRAME_CHECK") == "1";
    private const int CheckInterval = 300;
    private const int MaxEvents = 15;
    private const int MaxCommands = 12;

    private static long nextCheck;
    private static readonly List<string> events = [];
    private static string lastEvent = "";
    private static int lastEventRepeats;

    /// <summary>Limits the wait for events, so that the check runs also when no events come.</summary>
    [Conditional("DEBUG")]
    public static void LimitWait(ref long delay) {
        if (enabled) {
            delay = Math.Min(delay, CheckInterval);
        }
    }

    /// <summary>Remembers the recent events, to show in the log what led to an out-of-date frame.</summary>
    [Conditional("DEBUG")]
    public static void NoteEvent(SDL.SDL_Event evt) {
        if (!enabled) {
            return;
        }

        string name = evt.type == SDL.SDL_EventType.SDL_WINDOWEVENT ? evt.type + " " + evt.window.windowEvent : evt.type.ToString();
        string time = $"{DateTime.Now:HH:mm:ss.fff}";

        if (name == lastEvent) {
            lastEventRepeats++;
            events[^1] = $"{time} {name} x{lastEventRepeats}";
            return;
        }

        lastEvent = name;
        lastEventRepeats = 1;
        events.Add($"{time} {name}");

        if (events.Count > MaxEvents) {
            events.RemoveAt(0);
        }
    }

    [Conditional("DEBUG")]
    public static void Run(IEnumerable<Window> windows) {
        if (!enabled || Ui.time < nextCheck) {
            return;
        }

        nextCheck = Ui.time + CheckInterval;

        // Use a copy, because a rebuild can open or close windows.
        foreach (Window window in windows.ToArray()) {
            if (window.closed || !window.visible || window.repaintRequired || window.nextRepaintTime <= Ui.time + 100 || InputSystem.Instance.mouseDownButton != -1) {
                continue;
            }

            try {
                Check(window);
            }
            catch (Exception ex) {
                ExceptionScreen.ShowException(ex);
            }
        }
    }

    [Conditional("DEBUG")]
    private static void Check(Window window) {
        Dictionary<string, List<string>> shown = [];
        window.rootGui.CollectDrawCommands(shown, window.rootGui.DescribeBuilder());
        window.Rebuild();
        window.Render();
        Dictionary<string, List<string>> fresh = [];
        window.rootGui.CollectDrawCommands(fresh, window.rootGui.DescribeBuilder());

        List<string> lines = [];

        foreach (string panel in shown.Keys.Union(fresh.Keys)) {
            List<string> shownCommands = shown.GetValueOrDefault(panel) ?? [];
            List<string> freshCommands = fresh.GetValueOrDefault(panel) ?? [];

            if (shownCommands.SequenceEqual(freshCommands)) {
                continue;
            }

            lines.Add($"  panel {panel}: shown {shownCommands.Count} commands, fresh {freshCommands.Count}");
            lines.AddRange(shownCommands.Except(freshCommands).Take(MaxCommands).Select(command => "    shown " + command));
            lines.AddRange(freshCommands.Except(shownCommands).Take(MaxCommands).Select(command => "    fresh " + command));
        }

        if (lines.Count == 0) {
            return;
        }

        InputSystem input = InputSystem.Instance;
        lines.Add($"  mouse {input.mousePosition} over {input.mouseOverWindow?.GetType().Name ?? "no window"}, hovering "
            + ((input.HitTest() as ImGui)?.DescribeBuilder() ?? "nothing"));
        lines.AddRange(events.Select(evt => "  event " + evt));
        logger.Warning("Stale frame of {Window}:\n{Details}", window.GetType().Name, string.Join('\n', lines));
    }
}

public partial class ImGui {
    /// <summary>Collects the draw commands of this panel and its child panels, as text, by panel path.</summary>
    [Conditional("DEBUG")]
    internal void CollectDrawCommands(Dictionary<string, List<string>> panelCommands, string path) {
        List<string> commands = [
            .. rects.Select(command => $"rect {command.rect} {command.data} {command.color}"),
            .. icons.Select(command => $"icon {command.rect} {command.data} {command.color}"),
            .. renderables.Select(command => $"renderable {command.rect} {describeRenderable(command.data)} {command.color}"),
            .. panels.Select(command => $"panel {command.rect}"),
        ];
        panelCommands[path] = commands;

        for (int i = 0; i < panels.Count; i++) {
            if (panels[i].data is ImGui child) {
                child.CollectDrawCommands(panelCommands, $"{path}/{i}:{child.DescribeBuilder()}");
            }
        }

        // By content, not by object: a build can create new objects for the same drawing.
        static string describeRenderable(IRenderable renderable)
            => renderable is TextCache text ? $"text \"{text.text}\" {text.texRect.w}x{text.texRect.h}" : renderable.GetType().Name;
    }

    internal string DescribeBuilder() => guiBuilder == null ? "no builder" : guiBuilder.Method.DeclaringType?.Name + "." + guiBuilder.Method.Name;
}
