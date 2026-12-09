// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Clean unified project folder layout (spec studio500-container-and-layout-spec.md section 6):
//   <Projects>/<Customer>/<Machine>/{original,Logic,Sim,View,Runtime,Exports}/
// original/ is read-only (never written, renamed or deleted). Logic/ holds <Name>.s5l, Sim/ <StationId>.s5s and
// variants, View/ <Name>.s5v, Runtime/ <Name>.s5r, Exports/ explicit exports. Each native folder keeps a backups/
// subfolder (NAME.ext.YYYYMMDD-HHMMSS.bak). The old catch-all work/ folder is retired (still read for legacy files).
// This class only computes paths, lists files and creates the empty skeleton; it never moves or deletes anything.
using Studio500.IO;

namespace Studio500.Core.Studio;

public static class ProjectLayout
{
    public const string Original = "original", Logic = "Logic", Sim = "Sim", View = "View", Runtime = "Runtime", Exports = "Exports";
    public const string Backups = "backups";
    /// <summary>Retired catch-all folder (spec 2.3 / 6). Read for legacy files, never created.</summary>
    public const string LegacyWork = "work";
    /// <summary>Customer used when New Project or Save As has no machine folder to go to (the Projects sandbox).</summary>
    public const string DefaultCustomer = "Testing";
    public static readonly string[] Subfolders = [Original, Logic, Sim, View, Runtime, Exports];
    static readonly string[] Native = [Logic, Sim, View, Runtime, Exports];

    public static string FolderFor(S5Kind kind) => kind switch
    {
        S5Kind.Logic => Logic, S5Kind.Sim => Sim, S5Kind.View => View, S5Kind.Runtime => Runtime,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>A customer or machine folder name: not empty, no path separators, not . or .., no invalid file name chars.</summary>
    public static string? NameProblem(string? name, string what)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "Enter a " + what + " name.";
        if (n is "." or ".." || n.Contains('/') || n.Contains('\\') || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return "The " + what + " name is not a valid folder name.";
        if (n.Length > 120) return "The " + what + " name is too long.";
        if (n.Equals(Original, StringComparison.OrdinalIgnoreCase) || n.Equals("originals", StringComparison.OrdinalIgnoreCase))
            return "\"" + n + "\" is reserved for read-only customer source.";
        return null;
    }

    public static string MachineDir(string projectsRoot, string customer, string machine)
    {
        if (NameProblem(customer, "customer") is string c) throw new ArgumentException(c);
        if (NameProblem(machine, "machine") is string m) throw new ArgumentException(m);
        return Path.Combine(Path.GetFullPath(projectsRoot), customer.Trim(), machine.Trim());
    }

    /// <summary>Create the empty skeleton (missing folders only). Nothing existing is touched; original/ is only created
    /// empty when absent so the shape matches spec 6.</summary>
    public static string EnsureSkeleton(string machineDir)
    {
        if (S5Bin.RefuseWrite(Path.Combine(machineDir, "x")) is string why) throw new InvalidOperationException(why);
        foreach (var s in Subfolders) Directory.CreateDirectory(Path.Combine(machineDir, s));
        return machineDir;
    }

    /// <summary>The machine folder of a file inside Logic/, Sim/, View/, Runtime/ or Exports/ (any case), or null.</summary>
    public static string? MachineDirOf(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (string.IsNullOrEmpty(dir)) return null;
        var name = Path.GetFileName(dir);
        if (name.Equals(Backups, StringComparison.OrdinalIgnoreCase)) { dir = Path.GetDirectoryName(dir); name = dir is null ? "" : Path.GetFileName(dir); }
        if (dir is null) return null;
        return Native.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) ? Path.GetDirectoryName(dir) : null;
    }

    /// <summary>The machine folder for a program opened from original/, the retired work/, Logic/ (or another native
    /// folder) of &lt;Projects&gt;/&lt;Customer&gt;/&lt;Machine&gt;/; null when the file is not in that shape.</summary>
    public static string? MachineDirForSource(string? sourcePath, string? projectsRoot = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return null;
        string full;
        try { full = Path.GetFullPath(sourcePath); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        if (MachineDirOf(full) is { } m) return m;
        var dir = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(dir)) return null;
        var name = Path.GetFileName(dir);
        if (!(name.Equals(Original, StringComparison.OrdinalIgnoreCase) || name.Equals("originals", StringComparison.OrdinalIgnoreCase)
              || name.Equals(LegacyWork, StringComparison.OrdinalIgnoreCase))) return null;
        var machine = Path.GetDirectoryName(dir);
        if (machine is null) return null;
        if (projectsRoot is not null)
        {
            var root = Path.GetFullPath(projectsRoot).TrimEnd(Path.DirectorySeparatorChar);
            var customer = Path.GetDirectoryName(machine);
            if (customer is null || !string.Equals(Path.GetDirectoryName(customer)?.TrimEnd(Path.DirectorySeparatorChar), root, StringComparison.Ordinal)) return null;
        }
        return machine;
    }

    /// <summary>Folder &lt;Machine&gt;/&lt;sub&gt; for a file in the layout, else null.</summary>
    public static string? SiblingFolder(string? filePath, string sub) =>
        MachineDirOf(filePath) is { } m ? Path.Combine(m, sub) : null;

    /// <summary>Discovery (spec 6): *.s5l in Logic/, *.s5s in Sim/, *.s5v in View/, *.s5r in Runtime/ for every
    /// &lt;Projects&gt;/&lt;Customer&gt;/&lt;Machine&gt;/. Extension match is case-insensitive. Read-only listing.</summary>
    public static IReadOnlyList<string> Discover(string projectsRoot, S5Kind kind)
    {
        var res = new List<string>();
        if (!Directory.Exists(projectsRoot)) return res;
        var ext = S5Bin.ExtensionOf(kind);
        var folder = FolderFor(kind);
        try
        {
            foreach (var customer in Directory.EnumerateDirectories(projectsRoot).OrderBy(d => d, StringComparer.Ordinal))
                foreach (var machine in SafeDirs(customer))
                {
                    var sub = SafeDirs(machine).FirstOrDefault(d => Path.GetFileName(d).Equals(folder, StringComparison.OrdinalIgnoreCase));
                    if (sub is null) continue;
                    try
                    {
                        res.AddRange(Directory.EnumerateFiles(sub).Where(f => f.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                            .OrderBy(f => f, StringComparer.Ordinal));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return res;
    }

    static IEnumerable<string> SafeDirs(string d)
    {
        try { return Directory.EnumerateDirectories(d).OrderBy(x => x, StringComparer.Ordinal).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Spec 6 backup name: &lt;dir&gt;/backups/NAME.ext.YYYYMMDD-HHMMSS.bak (local time), -2, -3 when taken.</summary>
    public static string BackupPathFor(string path, DateTime now)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.Combine(Path.GetDirectoryName(full)!, Backups);
        var stem = Path.GetFileName(full) + "." + now.ToString("yyyyMMdd-HHmmss");
        var b = Path.Combine(dir, stem + ".bak");
        for (int i = 2; File.Exists(b); i++) b = Path.Combine(dir, stem + "-" + i + ".bak");
        return b;
    }

    /// <summary>Copy an existing file to its backups/ before an overwrite. Returns the backup path or null (no file).</summary>
    public static string? BackupBeforeOverwrite(string path, DateTime? now = null)
    {
        if (!File.Exists(path)) return null;
        var b = BackupPathFor(path, now ?? DateTime.Now);
        Directory.CreateDirectory(Path.GetDirectoryName(b)!);
        File.Copy(path, b, overwrite: false);
        return b;
    }
}
