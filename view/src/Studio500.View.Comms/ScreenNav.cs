// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.5: Runtime Back / Forward screen history, and per-screen Operator Help (help.json stays compatible).
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>Visited base-screen history for the Runtime header Back and Forward buttons.</summary>
public sealed class ScreenHistory
{
    readonly List<string> _back = [];
    readonly List<string> _fwd = [];
    public string? Current { get; private set; }
    public bool CanBack => _back.Count > 0;
    public bool CanForward => _fwd.Count > 0;
    public string? PeekBack => _back.Count > 0 ? _back[^1] : null;
    public string? PeekForward => _fwd.Count > 0 ? _fwd[^1] : null;

    /// <summary>Record a visit to a base screen. The same screen twice in a row is ignored. Call after a successful navigate.</summary>
    public void Visit(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        if (id.Equals(Current, StringComparison.OrdinalIgnoreCase)) return;
        if (Current is not null) _back.Add(Current);
        Current = id;
        _fwd.Clear();
    }

    public string? Back()
    {
        if (!CanBack) return null;
        var id = _back[^1]; _back.RemoveAt(_back.Count - 1);
        if (Current is not null) _fwd.Add(Current);
        Current = id;
        return id;
    }

    public string? Forward()
    {
        if (!CanForward) return null;
        var id = _fwd[^1]; _fwd.RemoveAt(_fwd.Count - 1);
        if (Current is not null) _back.Add(Current);
        Current = id;
        return id;
    }

    /// <summary>Previous for a screen that is not on the nav bar: the last visited screen, else HomeScreen.</summary>
    public string PreviousOrHome(string home) => PeekBack ?? home;
}

/// <summary>Per-screen Operator Help. help.json is still read and written so existing projects stay compatible.</summary>
public static class ScreenHelp
{
    public static bool HasText(ScreenDef s, IDictionary<string, List<string>>? help = null)
    {
        if (!string.IsNullOrWhiteSpace(s.HelpText)) return true;
        return help is not null && help.TryGetValue(s.Id, out var lines) && lines.Any(l => !string.IsNullOrWhiteSpace(l));
    }

    /// <summary>Default: on for a base screen that has help text, off for popups and screens with no help.</summary>
    public static bool IsEnabled(ScreenDef s, IDictionary<string, List<string>>? help = null) =>
        s.EnableHelp ?? (s.Kind != "popup" && HasText(s, help));

    public static List<string> Lines(ScreenDef s, IDictionary<string, List<string>>? help = null)
    {
        if (!string.IsNullOrWhiteSpace(s.HelpText))
            return s.HelpText.Replace("\r\n", "\n").Split('\n').ToList();
        if (help is not null && help.TryGetValue(s.Id, out var lines)) return lines;
        return [];
    }

    public static void PullFromHelpJson(IEnumerable<ScreenDef> screens, Dictionary<string, List<string>> help)
    {
        foreach (var s in screens)
        {
            if (!string.IsNullOrWhiteSpace(s.HelpText)) continue;
            if (help.TryGetValue(s.Id, out var lines) && lines.Any(l => !string.IsNullOrWhiteSpace(l)))
                s.HelpText = string.Join("\n", lines);
        }
    }

    public static void PushToHelpJson(IEnumerable<ScreenDef> screens, Dictionary<string, List<string>> help)
    {
        foreach (var s in screens)
        {
            var lines = Lines(s, null);
            if (lines.Count > 0 && lines.Any(l => !string.IsNullOrWhiteSpace(l))) help[s.Id] = lines;
        }
    }
}
