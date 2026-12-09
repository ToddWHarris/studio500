// Copyright (c) Bartlow Enterprises. All rights reserved.
// Save / Save As never write into an "original" folder or a read-only folder (decision 2026-11-24 4:41 PM, station
// station A workflow: open station A, then Save As a renamed backup of the original into the work copy). Logic 1.7.6: the machine
// layout (spec 6) retires work/; projects are saved into <Machine>/Logic/.
namespace Studio500.Ladder;

public static class WorkCopy
{
    public static string DefaultRoot() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Bartlow", "Projects");

    public static bool IsOriginalFolder(string fullPath)
        => Path.GetDirectoryName(Path.GetFullPath(fullPath))!.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            .Any(seg => seg.Equals("original", StringComparison.OrdinalIgnoreCase) || seg.Equals("originals", StringComparison.OrdinalIgnoreCase));

    public static bool FolderWritable(string dir)
    {
        if (!Directory.Exists(dir)) return true;   // created on save if its parent allows
        try
        {
            var probe = Path.Combine(dir, ".studio500-write-probe-" + Guid.NewGuid().ToString("N")[..8]);
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return false; }
    }

    /// <summary>Null when the path may be written; else the refusal (nothing is written).</summary>
    public static string? Refuse(string path)
    {
        var full = Path.GetFullPath(path);
        if (IsOriginalFolder(full)) return $"Refused: {Path.GetDirectoryName(full)} is an original/ folder. Save As into the machine's Logic/ folder under {DefaultRoot()}.";
        var dir = Path.GetDirectoryName(full)!;
        if (!FolderWritable(dir)) return $"Refused: {dir} is read-only. Save As into the machine's Logic/ folder under {DefaultRoot()}.";
        return null;
    }

    /// <summary>Where Save As should start for a project opened from <paramref name="source"/>: the source folder when it is
    /// writable and not an original/ folder, else the work copy folder.</summary>
    public static string StartFolder(string? source)
    {
        if (source is null) return DefaultRoot();
        var full = Path.GetFullPath(source);
        // A read-only source file is treated as an original (the station SLCs are r--r--r--).
        bool roFile = File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReadOnly) != 0;
        if (!roFile && Refuse(Path.Combine(Path.GetDirectoryName(full)!, "probe.SLC")) is null)
            return Path.GetDirectoryName(full)!;
        return DefaultRoot();
    }

    /// <summary>Renamed backup name for Save As of an original: NAME_BAK_yyyyMMdd.SLC.</summary>
    public static string BackupName(string source, DateTime now) => Path.GetFileNameWithoutExtension(source) + "_BAK_" + now.ToString("yyyyMMdd") + ".SLC";
}
