// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Launcher 1.1.14: Launcher station groups. Default groups come from the Projects/<Customer> folder name;
// the user can add groups, rename any group and move stations between groups. All of this lives in the Launcher's own
// config file (~/.config/studio500/launcher-groups.json). Nothing here creates, moves, renames or deletes project files.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio500.Core.Studio;

public sealed class StationGroupConfig
{
    /// <summary>Custom groups (key "custom:N" -> name), in creation order.</summary>
    public List<CustomStationGroup> Groups { get; set; } = new();
    /// <summary>Display names for folder groups (key "folder:<customer>" -> "<Customer> Rear Line").</summary>
    public Dictionary<string, string> Renames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Station (machine folder path) -> group key.</summary>
    public Dictionary<string, string> Assign { get; set; } = new(StringComparer.Ordinal);
}

public sealed class CustomStationGroup
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
}

public static class StationGroupStore
{
    public const string FolderPrefix = "folder:", CustomPrefix = "custom:";
    public const string DeleteNote = "Deleting a group only removes the Launcher group entry (its name and station assignments in the Launcher config). It does NOT delete, move or change any project files on disk. Its stations return to their folder-based default group.";

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Optional override for tests. Null uses the user file.</summary>
    public static string? PathOverride { get; set; }
    public static string FilePath => PathOverride
        ?? Studio500.Core.SuiteDataFolder.PathFor("launcher-groups.json");

    public static StationGroupConfig Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var c = JsonSerializer.Deserialize<StationGroupConfig>(File.ReadAllText(FilePath), Json) ?? new();
            c.Renames = new Dictionary<string, string>(c.Renames ?? new(), StringComparer.OrdinalIgnoreCase);
            c.Assign = new Dictionary<string, string>(c.Assign ?? new(), StringComparer.Ordinal);
            c.Groups ??= new();
            return c;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public static void Save(StationGroupConfig c)
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(c, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public static string FolderKey(string customer) => FolderPrefix + customer;
    public static bool IsCustom(string key) => key.StartsWith(CustomPrefix, StringComparison.Ordinal);

    /// <summary>The group a station is in: its saved assignment when that group still exists, else its folder group.</summary>
    public static string KeyOf(StationGroupConfig c, StationRow r) =>
        c.Assign.TryGetValue(r.MachineDir, out var k) && (!IsCustom(k) || c.Groups.Any(g => g.Key == k)) ? k : FolderKey(r.Customer);

    public static string NameOf(StationGroupConfig c, string key) =>
        IsCustom(key) ? c.Groups.FirstOrDefault(g => g.Key == key)?.Name ?? key
        : c.Renames.TryGetValue(key, out var n) && !string.IsNullOrWhiteSpace(n) ? n : key[FolderPrefix.Length..];

    /// <summary>Folder groups (in scan order) then custom groups (creation order); empty custom groups are kept so a
    /// new group shows up right away.</summary>
    public static IReadOnlyList<StationGroup> Group(StationGroupConfig c, IReadOnlyList<StationRow> rows)
    {
        var keys = new List<string>();
        foreach (var r in rows) { var k = FolderKey(r.Customer); if (!keys.Contains(k)) keys.Add(k); }
        foreach (var r in rows) { var k = KeyOf(c, r); if (!keys.Contains(k)) keys.Add(k); }
        foreach (var g in c.Groups) if (!keys.Contains(g.Key)) keys.Add(g.Key);
        return keys.Select(k => new StationGroup(NameOf(c, k), rows.Where(r => KeyOf(c, r) == k).ToList()) { Key = k })
            .Where(g => g.Rows.Count > 0 || IsCustom(g.Key)).ToList();
    }

    /// <summary>Group names must be non-empty and unique (case-insensitive) among the shown groups.</summary>
    public static string? NameProblem(StationGroupConfig c, IReadOnlyList<StationRow> rows, string? name, string? exceptKey)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return "Enter a group name.";
        if (Group(c, rows).Any(g => g.Key != exceptKey && string.Equals(g.Customer, name, StringComparison.OrdinalIgnoreCase))) return "A group named \"" + name + "\" already exists.";
        return null;
    }

    public static string Create(StationGroupConfig c, string name)
    {
        int n = 1; while (c.Groups.Any(g => g.Key == CustomPrefix + n)) n++;
        var key = CustomPrefix + n;
        c.Groups.Add(new CustomStationGroup { Key = key, Name = name.Trim() });
        return key;
    }

    public static void Rename(StationGroupConfig c, string key, string name)
    {
        name = name.Trim();
        if (IsCustom(key)) { var g = c.Groups.FirstOrDefault(x => x.Key == key); if (g is not null) g.Name = name; }
        else if (name == key[FolderPrefix.Length..]) c.Renames.Remove(key);
        else c.Renames[key] = name;
    }

    /// <summary>Move a station into a group (its folder group clears the assignment).</summary>
    public static void Move(StationGroupConfig c, StationRow r, string key)
    {
        if (key == FolderKey(r.Customer)) c.Assign.Remove(r.MachineDir); else c.Assign[r.MachineDir] = key;
    }

    /// <summary>Edit Group: checked stations join the group; unchecked members go back to their folder group.</summary>
    public static void SetMembers(StationGroupConfig c, IReadOnlyList<StationRow> rows, string key, IEnumerable<string> machineDirs)
    {
        var set = new HashSet<string>(machineDirs, StringComparer.Ordinal);
        foreach (var r in rows)
        {
            if (set.Contains(r.MachineDir)) Move(c, r, key);
            else if (KeyOf(c, r) == key) c.Assign.Remove(r.MachineDir);
        }
    }

    /// <summary>Delete Group: config only. A custom group goes away; a folder group loses its rename and assignments.
    /// Stations return to their folder group. Project files are never touched.</summary>
    public static void Delete(StationGroupConfig c, string key)
    {
        c.Groups.RemoveAll(g => g.Key == key);
        c.Renames.Remove(key);
        foreach (var dir in c.Assign.Where(kv => kv.Value == key).Select(kv => kv.Key).ToList()) c.Assign.Remove(dir);
    }
}
