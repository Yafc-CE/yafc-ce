using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Yafc.Model.Tests;

internal static class TestHelpers {
    /// <summary>
    /// Produces the <see cref="IObjectWithQuality{T}"/>s corresponding to each pair of 'input value' and 'defined quality'.
    /// </summary>
    /// <typeparam name="T">The type of the input objects. Must be <see cref="FactorioObject"/> or one of its subclasses.</typeparam>
    /// <param name="values">The sequence of values that should have qualities applied to them.</param>
    /// <returns>The cartesian product of <paramref name="values"/> and the members of <see cref="Database.qualities"/>.</returns>
    public static IEnumerable<IObjectWithQuality<T>> WithAllQualities<T>(this IEnumerable<T> values) where T : FactorioObject
        => values.SelectMany(c => Database.qualities.all.Select(q => c.With(q))).Distinct();

    /// <summary>Saves the project, loads it again, and returns the loaded project and the highest severity of the loading errors.</summary>
    /// <param name="editJson">Changes the saved JSON before it is loaded, or <see langword="null"/> to load it unchanged.</param>
    public static (Project loaded, ErrorSeverity severity) SaveAndLoad(this Project project, Func<string, string> editJson = null) {
        using MemoryStream stream = new();
        project.Save(stream);
        byte[] json = stream.ToArray();

        if (editJson != null) {
            json = Encoding.UTF8.GetBytes(editJson(Encoding.UTF8.GetString(json)));
        }

        ErrorCollector collector = new();
        Project loaded = Project.Read(json, collector);

        return (loaded, collector.severity);
    }
}

internal sealed class CountingModelThreadSwitcher : IModelThreadSwitcher {
    public enum SwitchEvent {
        Background,
        Foreground,
    }

    public int backgroundSwitches { get; private set; }
    public int foregroundSwitches { get; private set; }
    public List<SwitchEvent> events { get; } = [];

    public ModelThreadSwitch SwitchToBackground() {
        backgroundSwitches++;
        events.Add(SwitchEvent.Background);
        return default;
    }

    public ModelThreadSwitch SwitchToForeground() {
        foregroundSwitches++;
        events.Add(SwitchEvent.Foreground);
        return default;
    }
}
