// Copyright (c) Bartlow Enterprises. All rights reserved.
// `links` in project.json (design docs/native-logic-project-design-20261125.md section 13, "still open" since
// Logic 1.7.0): a Logic project can name the Machine Sim file and the IO-config file that go with it, so the
// Launcher and Machine Sim do not have to guess by file name. Stored as paths RELATIVE to the .s5l's folder with
// forward slashes (for example "../Sim/a station.s5s"), so a machine folder can be copied or backed up whole.
// Logic 1.14.0 (5 Dec 2026). Only the data and its checks are built here; which app reads the link first
// (Launcher Emulator tile, Machine Sim Open) is for the integrator and is not wired yet.
using System.Text.Json.Nodes;

namespace Studio500.Ladder;

public static class LogicProjectLinks
{
    public const string Key = "links";
    public const string Sim = "sim", IoConfig = "ioConfig";
    public static readonly string[] Kinds = [Sim, IoConfig];

    public static string? Get(LogicProject project, string kind) =>
        project.Manifest[Key] is JsonObject o && o[kind] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    /// <summary>Why <paramref name="target"/> cannot be linked as <paramref name="kind"/>, or null.</summary>
    public static string? Problem(string kind, string target)
    {
        if (!Kinds.Contains(kind)) return "unknown link kind " + kind + " (sim or ioConfig)";
        var n = Path.GetFileName(target);
        if (kind == Sim && !(n.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".sim.json", StringComparison.OrdinalIgnoreCase)))
            return "a Machine Sim link must name a .s5s (or an older .sim.json) file";
        if (kind == IoConfig && !n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return "an IO-config link must name a .json file";
        if (n.EndsWith(".rss", StringComparison.OrdinalIgnoreCase)) return "Studio 500 never links an .RSS file";
        return null;
    }

    /// <summary>Set (or with null, remove) a link. <paramref name="target"/> may be absolute; it is stored relative
    /// to the folder of <paramref name="s5lPath"/>. Written on the next Save.</summary>
    public static void Set(LogicProject project, string s5lPath, string kind, string? target)
    {
        var links = project.Manifest[Key] as JsonObject;
        if (target is null)
        {
            links?.Remove(kind);
            if (links is { Count: 0 }) project.Manifest.Remove(Key);
            return;
        }
        if (Problem(kind, target) is string why) throw new ArgumentException(why);
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(s5lPath))!;
        var rel = Path.IsPathRooted(target) ? Path.GetRelativePath(baseDir, target) : target;
        rel = rel.Replace('\\', '/');
        if (links is null) { links = new JsonObject(); project.Manifest[Key] = links; }
        links[kind] = rel;
    }

    /// <summary>Absolute path of a link (null when not set). The file may not exist; see <see cref="Exists"/>.</summary>
    public static string? Resolve(LogicProject project, string s5lPath, string kind)
    {
        var rel = Get(project, kind);
        if (rel is null) return null;
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(s5lPath))!;
        return Path.GetFullPath(Path.Combine(baseDir, rel.Replace('/', Path.DirectorySeparatorChar)));
    }

    public static bool Exists(LogicProject project, string s5lPath, string kind) =>
        Resolve(project, s5lPath, kind) is { } p && File.Exists(p);

    /// <summary>A link to propose (never set automatically): the only .s5s in the machine's Sim/ folder, else null.
    /// When there are several sims Logic does not pick one.</summary>
    public static string? SuggestSim(string s5lPath)
    {
        var sim = Studio500.Core.Studio.ProjectLayout.SiblingFolder(s5lPath, Studio500.Core.Studio.ProjectLayout.Sim);
        if (sim is null || !Directory.Exists(sim)) return null;
        var list = Directory.GetFiles(sim).Where(f => f.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase)).ToList();
        return list.Count == 1 ? list[0] : null;
    }
}
