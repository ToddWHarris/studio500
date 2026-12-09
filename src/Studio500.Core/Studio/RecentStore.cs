// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Shared recent-project list with pinning, used by the launcher, Logic, and Setup.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio500.Core.Studio;

public static class RecentKind
{
    public const string Logic = "logic";
    public const string Setup = "setup";
    public const string Project = "project";
    public const string Sim = "sim";
    public const string View = "view";
}

public sealed class RecentItem
{
    public string Path { get; set; } = "";
    public string Kind { get; set; } = RecentKind.Logic;
    public bool Pinned { get; set; }
    public DateTimeOffset OpenedUtc { get; set; }
}

public sealed class RecentFile
{
    public int Version { get; set; } = 1;
    public List<RecentItem> Items { get; set; } = [];
}

public static class RecentStore
{
    public const int UnpinnedLimit = 20;

    /// <summary>Launch view Recent Projects size (about 20, newest first, across apps).</summary>
    public const int LaunchViewCount = 20;

    /// <summary>Studio 500 native project extensions: .s5l Logic, .s5s Machine Sim, .s5v View
    /// (only if adopts it). Recent lists show these only; never .SLC, .sim.json, .hmi.json or any outside file.</summary>
    public static readonly string[] NativeExtensions = [".s5l", ".s5s", ".s5v", ".s5r"];

    public static bool IsNativeProject(string? path) =>
        !string.IsNullOrWhiteSpace(path) && NativeExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>App kind for a native file: logic (.s5l), sim (.s5s), view (.s5v); null for anything else.</summary>
    public static string? NativeKind(string? path) =>
        path is null ? null
        : path.EndsWith(".s5l", StringComparison.OrdinalIgnoreCase) ? RecentKind.Logic
        : path.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase) ? RecentKind.Sim
        : path.EndsWith(".s5v", StringComparison.OrdinalIgnoreCase) ? RecentKind.View
        : path.EndsWith(".s5r", StringComparison.OrdinalIgnoreCase) ? RecentKind.View
        : null;

    /// <summary>Launch view list: native project files only, newest first, at most <paramref name="max"/>.
    /// Other entries stay in the file (hidden, not deleted).</summary>
    public static List<RecentItem> NativeRecent(int max = LaunchViewCount, IEnumerable<RecentItem>? items = null) =>
        (items ?? Load()).Where(i => IsNativeProject(i.Path))
            .OrderByDescending(i => i.OpenedUtc).Take(max).ToList();

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Optional override for tests and screenshots. Null uses the user file.</summary>
    public static string? PathOverride { get; set; }

    public static string FilePath =>
        PathOverride
        ?? Studio500.Core.SuiteDataFolder.PathFor("recent-projects.json");

    /// <summary>Last-opened text in the local time zone, no invented offset.</summary>
    public static string FormatOpened(DateTimeOffset utc)
    {
        var local = utc.ToLocalTime();
        var d = local.DateTime;
        var months = new[] { "January","February","March","April","May","June","July","August","September","October","November","December" };
        int hour = d.Hour % 12;
        if (hour == 0) hour = 12;
        var ampm = d.Hour >= 12 ? "PM" : "AM";
        return d.Day + " " + months[d.Month - 1] + " " + d.Year + "  " + hour + ":" + d.Minute.ToString("00") + " " + ampm;
    }

    public static List<RecentItem> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return [];
            var file = JsonSerializer.Deserialize<RecentFile>(File.ReadAllText(FilePath), JsonOptions);
            return file?.Items ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static List<RecentItem> Ordered(IEnumerable<RecentItem>? items = null)
    {
        var list = (items ?? Load()).ToList();
        return list
            .OrderByDescending(i => i.Pinned)
            .ThenByDescending(i => i.OpenedUtc)
            .ToList();
    }

    public static void Record(string path, string kind)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full;
        try { full = Path.GetFullPath(path); }
        catch { return; }
        var items = Load();
        var existing = items.FirstOrDefault(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new RecentItem { Path = full, Kind = kind };
            items.Add(existing);
        }
        existing.Kind = kind;
        existing.OpenedUtc = DateTimeOffset.UtcNow;
        Save(Prune(items));
    }

    public static void SetPinned(string path, bool pinned)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full;
        try { full = Path.GetFullPath(path); }
        catch { return; }
        var items = Load();
        var existing = items.FirstOrDefault(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new RecentItem { Path = full, OpenedUtc = DateTimeOffset.UtcNow };
            items.Add(existing);
        }
        existing.Pinned = pinned;
        Save(Prune(items));
    }

    // ---------------- Logic 1.7.9: File > Recent Files on every module that opens files ----------------
    public const string NoRecentText = "(No recent files)";
    public const string ClearRecentText = "Clear Recent";
    public const int ModuleRecentCount = 5;

    /// <summary>True when the entry belongs to that module's File &gt; Recent Files: Logic .s5l, Machine Sim .s5s,
    /// Setup config .json recorded by Setup.</summary>
    public static bool IsModuleItem(RecentItem i, string module) => module switch
    {
        RecentKind.Logic => i.Path.EndsWith(".s5l", StringComparison.OrdinalIgnoreCase),
        RecentKind.Sim => i.Path.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase),
        RecentKind.Setup => string.Equals(i.Kind, RecentKind.Setup, StringComparison.OrdinalIgnoreCase),
        _ => string.Equals(i.Kind, module, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>One module's recent files, newest first (persisted in the shared recent list).</summary>
    public static List<RecentItem> ModuleRecent(string module, int max = ModuleRecentCount, IEnumerable<RecentItem>? items = null) =>
        (items ?? Load()).Where(i => IsModuleItem(i, module)).OrderByDescending(i => i.OpenedUtc).Take(max).ToList();

    /// <summary>File &gt; Recent Files &gt; Clear Recent: drop that module's unpinned entries (Launcher pins stay).
    /// Returns how many were removed.</summary>
    public static int ClearModule(string module)
    {
        var items = Load();
        int n = items.RemoveAll(i => !i.Pinned && IsModuleItem(i, module));
        if (n > 0) Save(items);
        return n;
    }

    /// <summary>Project Picker Rename (Logic 1.7.10): the entry for <paramref name="oldPath"/> follows the file to
    /// <paramref name="newPath"/> (kind, pin and opened time kept). False when the old path was not in the list.</summary>
    public static bool Rename(string oldPath, string newPath)
    {
        string oldFull, newFull;
        try { oldFull = Path.GetFullPath(oldPath); newFull = Path.GetFullPath(newPath); }
        catch { return false; }
        var items = Load();
        var it = items.FirstOrDefault(i => string.Equals(i.Path, oldFull, StringComparison.OrdinalIgnoreCase));
        if (it is null) return false;
        items.RemoveAll(i => !ReferenceEquals(i, it) && string.Equals(i.Path, newFull, StringComparison.OrdinalIgnoreCase));
        it.Path = newFull;
        Save(items);
        return true;
    }

    /// <summary>Launcher 1.1.14 OPEN &gt; Recent Files &gt; Clear Recent: drop the unpinned native project entries
    /// (.s5l, .s5s, .s5v, .s5r). Returns how many were removed.</summary>
    public static int ClearNative()
    {
        var items = Load();
        int n = items.RemoveAll(i => !i.Pinned && IsNativeProject(i.Path));
        if (n > 0) Save(items);
        return n;
    }

    public static void Remove(string path)
    {
        var items = Load();
        items.RemoveAll(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
        Save(items);
    }

    static List<RecentItem> Prune(List<RecentItem> items)
    {
        // Native project files and other entries are kept separately (20 each), so older .SLC / .sim.json entries
        // never push native projects out of the launch view list.
        var pinned = items.Where(i => i.Pinned).ToList();
        var native = items.Where(i => !i.Pinned && IsNativeProject(i.Path)).OrderByDescending(i => i.OpenedUtc).Take(UnpinnedLimit);
        var other = items.Where(i => !i.Pinned && !IsNativeProject(i.Path)).OrderByDescending(i => i.OpenedUtc).Take(UnpinnedLimit);
        return pinned.Concat(native).Concat(other).ToList();
    }

    static void Save(List<RecentItem> items)
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (dir is not null) Directory.CreateDirectory(dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new RecentFile { Items = items }, JsonOptions));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            /* recent list is optional */
        }
    }
}
