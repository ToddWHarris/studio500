// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 Project Picker rules (View 0.3.12.4, the team layout and menu aligned with the suite's
// ProjectPickerWindow in the Studio 500 suite). No UI: listing, filter, names, crumbs, and Copy / Rename / Delete
// through the existing ProjectManager backends (the legacy install folder's projects/, legacy pairs, Logic/, Sim/,
// OneDrive and original/ stay refused). The Avalonia window is ProjectPickerWindow in Studio500.View.Editor.
using System.Diagnostics;
using System.Globalization;

namespace Studio500.View.Comms;

/// <summary>What the caller wants: the module name for the title, the project extensions it opens, and optional extras.</summary>
public sealed class ProjectPickerOptions
{
    /// <summary>"Logic", "Machine Sim", "View" or null (title "Open Project").</summary>
    public string? Module { get; init; }
    /// <summary>Project file extensions listed and opened (".s5v", ".s5r", ".hmi.json", ...).</summary>
    public IReadOnlyList<string> Extensions { get; init; } = Array.Empty<string>();
    /// <summary>Top folder (Projects button, first breadcrumb). Default: ~/Bartlow/Projects when it exists.</summary>
    public string? Root { get; init; }
    /// <summary>Folder shown first (default the root).</summary>
    public string? StartFolder { get; init; }
    /// <summary>Files open in the calling module now: Rename and Delete refuse them.</summary>
    public IReadOnlyList<string> OpenFiles { get; init; } = Array.Empty<string>();
    /// <summary>Extra native picker patterns for Browse system... (for example "*.hmi.json"); the extensions are always in.</summary>
    public IReadOnlyList<string> BrowsePatterns { get; init; } = Array.Empty<string>();
    /// <summary>Recent list updated on Rename and Delete (File > Recent).</summary>
    public RecentProjects? Recent { get; init; }
    public string Title => string.IsNullOrWhiteSpace(Module) ? "Open Project" : "Open " + Module + " Project";
}

/// <summary>One row of the list.</summary>
public sealed record PickerEntry(string Path, string Name, bool IsFolder, string Type, long? Size, DateTime Modified);

/// <summary>The picker rules with no UI (offline tests drive these directly).</summary>
public static class ProjectPicker
{
    public const string FolderType = "Folder";
    public const string FilterWatermark = "Filter...";
    public const string DeleteTitle = "Delete Project";
    public const string DeleteQuestion = "Delete this file? It is removed from the disk and cannot be undone.";

    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The Projects folder (~/Bartlow/Projects when it exists), else the shipped projects folder, else $HOME.</summary>
    public static string DefaultRoot(string? appDir = null) => ProjectWriter.BrowseRoot(appDir);

    /// <summary>True when the file name ends with one of the extensions (case-insensitive; ".hmi.json" style allowed).</summary>
    public static bool Matches(string path, IReadOnlyList<string> exts) =>
        exts.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path).Length > e.Length);

    /// <summary>Type column: "Folder", the longest matching caller extension (lower case), else the file extension.</summary>
    public static string TypeOf(string path, bool isFolder, IReadOnlyList<string> exts)
    {
        if (isFolder) return FolderType;
        var e = exts.Where(x => path.EndsWith(x, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Length).FirstOrDefault();
        return (e ?? Path.GetExtension(path)).ToLowerInvariant();
    }

    public static string FormatSize(long? bytes) => bytes switch
    {
        null => "",
        < 1024 => bytes + " B",
        < 1024 * 1024 => (bytes.Value / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB",
        _ => (bytes.Value / (1024.0 * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
    };

    public static string FormatModified(DateTime local) => local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Folders (not hidden) first, then the project files, each by name (case-insensitive); filter = name contains.</summary>
    public static List<PickerEntry> List(string folder, IReadOnlyList<string> exts, string? filter = null)
    {
        var list = new List<PickerEntry>();
        bool Keep(string name) => !name.StartsWith('.') && (string.IsNullOrWhiteSpace(filter) || name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase));
        try
        {
            foreach (var d in Directory.EnumerateDirectories(folder).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var n = Path.GetFileName(d);
                if (!Keep(n)) continue;
                DateTime m; try { m = Directory.GetLastWriteTime(d); } catch { m = default; }
                list.Add(new PickerEntry(d, n, true, FolderType, null, m));
            }
            foreach (var f in Directory.EnumerateFiles(folder).Where(f => Matches(f, exts)).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var n = Path.GetFileName(f);
                if (!Keep(n)) continue;
                long? size = null; DateTime m = default;
                try { var fi = new FileInfo(f); size = fi.Length; m = fi.LastWriteTime; } catch { }
                list.Add(new PickerEntry(f, n, false, TypeOf(f, false, exts), size, m));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        return list;
    }

    /// <summary>Breadcrumb (label, folder): the root (as ~/...) and each folder below it; outside the root, from "/".</summary>
    public static List<(string Label, string Path)> Crumbs(string root, string current)
    {
        var crumbs = new List<(string, string)>();
        root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        current = Path.GetFullPath(current).TrimEnd(Path.DirectorySeparatorChar);
        if (current.Length == 0) current = Path.DirectorySeparatorChar.ToString();
        string start; string at;
        if (string.Equals(current, root, StringComparison.Ordinal) || current.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            start = root; crumbs.Add((Tilde(root), root)); at = root;
        }
        else
        {
            start = Path.GetPathRoot(current) ?? "/"; crumbs.Add((start, start)); at = start;
        }
        var rest = current.Length > start.Length ? current[start.Length..].Trim(Path.DirectorySeparatorChar) : "";
        foreach (var seg in rest.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            at = Path.Combine(at, seg);
            crumbs.Add((seg, at));
        }
        return crumbs;
    }

    /// <summary>"~/Bartlow/Projects" for a path under $HOME.</summary>
    public static string Tilde(string path)
    {
        var h = Home.TrimEnd(Path.DirectorySeparatorChar);
        if (h.Length > 0 && (path == h || path.StartsWith(h + Path.DirectorySeparatorChar, StringComparison.Ordinal))) return "~" + path[h.Length..];
        return path;
    }

    /// <summary>The file name the new name becomes: same folder, the source extension kept ("B" or "B.s5v" -> "B.s5v").</summary>
    public static string TargetName(string source, string newName, IReadOnlyList<string> exts)
    {
        var ext = TypeOf(source, false, exts);
        var n = newName.Trim();
        if (n.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) n = n[..^ext.Length];
        var srcExt = Path.GetFileName(source).Length >= ext.Length ? Path.GetFileName(source)[^ext.Length..] : ext;
        return n + srcExt;
    }

    /// <summary>Base name shown in the Copy / Rename box (no extension).</summary>
    public static string BaseName(string source, IReadOnlyList<string> exts)
    {
        var name = Path.GetFileName(source);
        var ext = TypeOf(source, false, exts);
        return name.Length > ext.Length ? name[..^ext.Length] : name;
    }

    /// <summary>Copy name suggestion: "NAME-Copy", "NAME-Copy2", ... (safe View project names; first one that does not exist).</summary>
    public static string SuggestCopyName(string source, IReadOnlyList<string> exts)
    {
        var b = BaseName(source, exts);
        var dir = Path.GetDirectoryName(source)!;
        for (int i = 1; ; i++)
        {
            var n = b + "-Copy" + (i == 1 ? "" : i.ToString(CultureInfo.InvariantCulture));
            if (ClashInFolder(dir, TargetName(source, n, exts)) is null) return n;
        }
    }

    static bool Seg(string path, string name) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Why Copy, Rename or Delete must not touch this path (null = allowed). Folders, compiled runtimes,
    /// OneDrive, original/, Logic/, Sim/, and (for Rename/Delete) the legacy install folder's projects/, an open file, and legacy
    /// .hmi.json pairs are refused. Copy from a shipped project is allowed (writes a new .s5v elsewhere is the
    /// caller's dest; here dest is the same folder, so a shipped folder is still refused for Copy).</summary>
    public static string? ProtectedReason(string path, IReadOnlyList<string>? openFiles = null, bool forCopy = false, string? appDir = null)
    {
        string full;
        try { full = Path.GetFullPath(path); } catch { return "Not a valid path."; }
        if (Directory.Exists(full) && !File.Exists(full)) return "Folders are not changed from the Project Picker.";
        if (ViewFile.IsS5r(full)) return Path.GetFileName(full) + " is a compiled runtime (.s5r). The Designer does not copy, rename or delete a .s5r; restore it to a .s5v first.";
        if (Seg(full, "original") || Seg(full, "originals"))
            return "This file is in an original/ folder. Original files are kept as they are: copy it somewhere else by hand if you need a working copy.";
        if (Seg(full, "References"))
            return "This file is in a References folder, which is never changed.";
        if (ProjectWriter.Refuse(full) is string why) return why;
        if (Seg(full, "Logic")) return "Logic/ is never changed from Studio 500 View.";
        if (Seg(full, "Sim")) return "Sim/ is never changed from Studio 500 View.";
        if (ProjectManager.IsShipped(full, appDir))
            return Tilde(ProjectManager.ShippedRoot(appDir)) + " holds the shipped projects and is never " + (forCopy ? "copied into" : "renamed or deleted") + ". Copy it to " + Tilde(ProjectWriter.DefaultRoot()) + " first.";
        if (!forCopy && openFiles is not null && openFiles.Any(o => !string.IsNullOrWhiteSpace(o) && string.Equals(Path.GetFullPath(o), full, StringComparison.OrdinalIgnoreCase)))
            return Path.GetFileName(full) + " is open now. Close it first.";
        return null;
    }

    /// <summary>Check a new name: not empty, a safe View project name, no folder parts, target must not exist.</summary>
    public static string? CheckNewName(string source, string newName, IReadOnlyList<string> exts, out string target)
    {
        target = "";
        var n = (newName ?? "").Trim();
        if (n.Length == 0) return "Type a name.";
        if (n.IndexOfAny(['/', '\\']) >= 0 || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || n is "." or "..")
            return "The name cannot contain / or \\ or other characters a file name cannot have.";
        var file = TargetName(source, n, exts);
        var ext = TypeOf(source, false, exts);
        if (file.Length <= ext.Length) return "Type a name.";
        var baseName = file[..^ext.Length];
        if (!ProjectWriter.IsSafeName(baseName))
            return "Enter a project name using letters, digits, '_', '-' and '.', up to 64 characters, starting with a letter or digit.";
        target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!, file);
        // case-insensitive, so c.s5v is refused next to C.S5V (Linux would allow both and confuse Open). Same as the suite's picker.
        if (ClashInFolder(Path.GetDirectoryName(target)!, file) is string clash)
            return clash + " already exists in this folder. Nothing was overwritten.";
        return null;
    }

    /// <summary>The existing file or folder name in dir that matches name without regard to case, or null.</summary>
    public static string? ClashInFolder(string dir, string name)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName)
                .FirstOrDefault(n => n is not null && string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Copy to a new name in the same folder through ProjectManager (writes a .s5v; never overwrites). Error text, or null.</summary>
    public static string? Copy(string source, string newName, IReadOnlyList<string> exts, out string target, string? appDir = null)
    {
        target = "";
        if (ProtectedReason(source, forCopy: true, appDir: appDir) is { } why) return why;
        var err = CheckNewName(source, newName, exts, out target);
        if (err is not null) return err;
        var destName = BaseName(target, exts);
        try
        {
            target = ProjectManager.Copy(source, Path.GetDirectoryName(Path.GetFullPath(source))!, destName, appDir: appDir);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return ex.Message;
        }
    }

    /// <summary>Rename in the same folder through ProjectManager; the recent list follows. Error text, or null.</summary>
    public static string? Rename(string source, string newName, IReadOnlyList<string> exts, IReadOnlyList<string>? openFiles, out string target, RecentProjects? recent = null, string? appDir = null)
    {
        target = "";
        if (ProtectedReason(source, openFiles, appDir: appDir) is { } why) return why;
        var err = CheckNewName(source, newName, exts, out target);
        if (err is not null) return err;
        try
        {
            target = ProjectManager.Rename(source, BaseName(target, exts), appDir: appDir);
            recent?.Rename(source, target);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or InvalidDataException)
        {
            return ex.Message;
        }
    }

    /// <summary>Delete one project through ProjectManager.PlanDelete (after the confirmation). Error text, or null.</summary>
    public static string? Delete(string path, IReadOnlyList<string>? openFiles, RecentProjects? recent = null, string? appDir = null)
    {
        if (ProtectedReason(path, openFiles, appDir: appDir) is { } why) return why;
        try
        {
            var plan = ProjectManager.PlanDelete(path, appDir);
            if (!ProjectManager.CanDelete(plan)) return plan.Refusal ?? "Only a Studio 500 View project (.s5v) can be deleted here.";
            ProjectManager.Delete(plan, appDir);
            recent?.Remove(path);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
        {
            return ex.Message;
        }
    }

    /// <summary>The paths Delete would remove (for the confirmation list), or the refusal.</summary>
    public static (IReadOnlyList<string> Paths, string? Refusal) DeletePlan(string path, IReadOnlyList<string>? openFiles = null, string? appDir = null)
    {
        if (ProtectedReason(path, openFiles, appDir: appDir) is { } why) return (Array.Empty<string>(), why);
        try
        {
            var plan = ProjectManager.PlanDelete(path, appDir);
            if (!ProjectManager.CanDelete(plan)) return (plan.Paths, plan.Refusal ?? "Only a Studio 500 View project (.s5v) can be deleted here.");
            return (plan.Paths, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
        {
            return (Array.Empty<string>(), ex.Message);
        }
    }

    /// <summary>Show in Folder: xdg-open on the parent folder (Linux), explorer.exe /select (Windows), open -R (macOS).</summary>
    public static (string File, string Args) ShowInFolderCommand(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows()) return ("explorer.exe", "/select,\"" + full + "\"");
        if (OperatingSystem.IsMacOS()) return ("open", "-R \"" + full + "\"");
        return ("xdg-open", "\"" + (Path.GetDirectoryName(full) ?? full) + "\"");
    }

    /// <summary>Show in Folder runner (default: start the process). Tests replace it.</summary>
    public static Action<string, string> ShowInFolderRunner { get; set; } = (f, a) =>
    {
        try { Process.Start(new ProcessStartInfo(f, a) { UseShellExecute = false })?.Dispose(); } catch { }
    };
}
