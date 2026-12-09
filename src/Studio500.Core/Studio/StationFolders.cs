// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Launcher 1.1.11: machine-grouped project list.
// One row per <Projects>/<Customer>/<Machine>/ with the files found in Logic/ (.s5l), Sim/ (.s5s), View/ (.s5v) and
// Runtime/ (.s5r). Read-only: lists directories and files, never creates, writes, moves or deletes anything.
using Studio500.IO;

namespace Studio500.Core.Studio;

public sealed record StationRow(string Customer, string Machine, string MachineDir,
    string? Logic, string? Sim, string? View, string? Runtime)
{
    /// <summary>"Customer / Machine" (no paths).</summary>
    public string Title => Customer + " / " + Machine;
    /// <summary>Start Station needs a Logic project (.s5l).</summary>
    public bool CanStart => Logic is not null;
    /// <summary>Launcher 1.1.14: a station is ready when it has at least one project file (Logic, Sim, View or Runtime).</summary>
    public bool HasFiles => Logic is not null || Sim is not null || View is not null || Runtime is not null;
    public const string NoFilesText = "No files yet";
    /// <summary>Pills in display order, only for files that exist: Logic, Sim, View, Runtime.</summary>
    public IReadOnlyList<(string Pill, string Path)> Pills
    {
        get
        {
            var l = new List<(string, string)>();
            if (Logic is not null) l.Add(("Logic", Logic));
            if (Sim is not null) l.Add(("Sim", Sim));
            if (View is not null) l.Add(("View", View));
            if (Runtime is not null) l.Add(("Runtime", Runtime));
            return l;
        }
    }
}

/// <summary>Launcher 1.1.14: stations grouped under their customer folder (e.g. a customer name), collapsible.</summary>
public sealed record StationGroup(string Customer, IReadOnlyList<StationRow> Rows)
{
    /// <summary>Group key in the Launcher config ("folder:<customer>" or "custom:N").</summary>
    public string Key { get; init; } = StationGroupStore.FolderKey(Customer);
    public int ReadyCount => Rows.Count(r => r.HasFiles);
    /// <summary>"<Customer> (7 stations, 1 ready)".</summary>
    public string Header => Customer + " (" + Rows.Count + (Rows.Count == 1 ? " station, " : " stations, ") + ReadyCount + " ready)";
    /// <summary>Rows shown while collapsed: the ready stations (with project files), or the top station when none has files.</summary>
    public IReadOnlyList<StationRow> CollapsedRows => Rows.Count == 0 ? Rows : ReadyCount > 0 ? Rows.Where(r => r.HasFiles).ToList() : Rows.Take(1).ToList();
    public IReadOnlyList<StationRow> Visible(bool expanded) => expanded ? Rows : CollapsedRows;
    /// <summary>Stations hidden while collapsed.</summary>
    public int HiddenWhenCollapsed => Rows.Count - CollapsedRows.Count;
}

public static class StationFolders
{
    /// <summary>Launcher 1.1.14: rows grouped by customer (order kept from <see cref="Scan"/>).</summary>
    public static IReadOnlyList<StationGroup> Group(IEnumerable<StationRow> rows) =>
        rows.GroupBy(r => r.Customer, StringComparer.OrdinalIgnoreCase).Select(g => new StationGroup(g.First().Customer, g.ToList())).ToList();

    /// <summary>Every &lt;Customer&gt;/&lt;Machine&gt; folder under the Projects root that holds at least one native file
    /// (or a Logic/ Sim/ View/ Runtime/ folder). Sorted by customer then machine (ordinal, case-insensitive). Empty when the
    /// root is missing or unreadable.</summary>
    public static IReadOnlyList<StationRow> Scan(string? projectsRoot)
    {
        var rows = new List<StationRow>();
        if (string.IsNullOrWhiteSpace(projectsRoot) || !Directory.Exists(projectsRoot)) return rows;
        foreach (var customer in Dirs(projectsRoot))
        {
            var cName = Path.GetFileName(customer);
            if (cName.StartsWith('.')) continue;
            foreach (var machine in Dirs(customer))
            {
                var mName = Path.GetFileName(machine);
                if (mName.StartsWith('.') || ProjectLayout.Subfolders.Any(s => s.Equals(mName, StringComparison.OrdinalIgnoreCase))) continue;
                var row = ForMachineDir(machine);
                if (row is null) continue;
                if (row.Pills.Count == 0 && !HasLayoutFolder(machine)) continue;
                rows.Add(row);
            }
        }
        return rows.OrderBy(r => r.Customer, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Machine, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The row for one machine folder (or null if it does not exist).</summary>
    public static StationRow? ForMachineDir(string? machineDir)
    {
        if (string.IsNullOrWhiteSpace(machineDir) || !Directory.Exists(machineDir)) return null;
        var full = Path.GetFullPath(machineDir).TrimEnd(Path.DirectorySeparatorChar);
        var customer = Path.GetFileName(Path.GetDirectoryName(full) ?? "") ?? "";
        var logic = First(full, ProjectLayout.Logic, S5Kind.Logic, null);
        var stationId = SimStationFiles.StationId(logic);
        return new StationRow(customer, Path.GetFileName(full), full,
            logic,
            First(full, ProjectLayout.Sim, S5Kind.Sim, stationId),
            First(full, ProjectLayout.View, S5Kind.View, stationId),
            First(full, ProjectLayout.Runtime, S5Kind.Runtime, stationId));
    }

    /// <summary>The machine folder for Start Station: a machine folder itself, or the machine folder of a file in its
    /// Logic/ (or another layout) folder. Null when the path is in neither shape.</summary>
    public static string? MachineDirFor(string? folderOrFile)
    {
        if (string.IsNullOrWhiteSpace(folderOrFile)) return null;
        string full;
        try { full = Path.GetFullPath(folderOrFile); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        if (Directory.Exists(full))
        {
            var name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar));
            if (ProjectLayout.Subfolders.Any(s => s.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar));
            return full.TrimEnd(Path.DirectorySeparatorChar);
        }
        return ProjectLayout.MachineDirForSource(full);
    }

    static bool HasLayoutFolder(string machine) =>
        new[] { ProjectLayout.Logic, ProjectLayout.Sim, ProjectLayout.View, ProjectLayout.Runtime }
            .Any(s => Dirs(machine).Any(d => Path.GetFileName(d).Equals(s, StringComparison.OrdinalIgnoreCase)));

    /// <summary>First file of the kind in &lt;machine&gt;/&lt;folder&gt; (top level only, so backups/ is skipped). A file whose
    /// stem matches the station id wins; else ordinal order.</summary>
    static string? First(string machine, string folder, S5Kind kind, string? stationId)
    {
        var sub = Dirs(machine).FirstOrDefault(d => Path.GetFileName(d).Equals(folder, StringComparison.OrdinalIgnoreCase));
        if (sub is null) return null;
        var ext = S5Bin.ExtensionOf(kind);
        List<string> files;
        try { files = Directory.EnumerateFiles(sub).Where(f => f.EndsWith(ext, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        if (files.Count == 0) return null;
        if (stationId is not null)
        {
            var m = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(stationId, StringComparison.OrdinalIgnoreCase));
            if (m is not null) return m;
        }
        return files[0];
    }

    static IEnumerable<string> Dirs(string d)
    {
        try { return Directory.EnumerateDirectories(d).OrderBy(x => x, StringComparer.Ordinal).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}
