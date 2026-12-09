// Copyright (c) Bartlow Enterprises. All rights reserved.
// Sim files live next to a station program, like an .RSS and its backups.
// Native name is <station>.s5s; <station>.sim.json is still read and is what the emulator loads.
// Default name was <station>.sim.json (for example STATION-01.sim.json). A program can have several (normal running, fault testing).
// Used by Machine Sim, Operator Station, and the Launcher. No /sim API is added here.
// Logic 1.7.6 (spec studio500-container-and-layout-spec.md): a .s5s is S5BIN v1 kind 2 (sim.json
// inside); plaintext .s5s and .sim.json are read for import. In the machine layout the sims live in <Machine>/Sim/.
using System.Text.RegularExpressions;
using Studio500.IO;

namespace Studio500.Core.Studio;

public static class SimStationFiles
{
    /// <summary>Emulator / legacy sim file (.sim.json). Still read; the emulator's /sim/load is given this form.</summary>
    public const string Extension = ".sim.json";
    /// <summary>Native Machine Sim file: .s5s, written lowercase. Same JSON content (studio500.sim v1).</summary>
    public const string NativeExtension = ".s5s";

    public static bool IsNativeSim(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.EndsWith(NativeExtension, StringComparison.OrdinalIgnoreCase);
    public static bool IsLegacySim(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    public static bool IsSimPath(string? path) => IsNativeSim(path) || IsLegacySim(path);

    /// <summary>.s5s in lowercase for any path that ends in .s5s (any case); other paths unchanged.</summary>
    public static string LowercaseNative(string path) =>
        IsNativeSim(path) && !path.EndsWith(NativeExtension, StringComparison.Ordinal) ? path[..^NativeExtension.Length] + NativeExtension : path;

    /// <summary>The native path for a sim: NAME.sim.json becomes NAME.s5s in the same folder.</summary>
    public static string NativePathFor(string simPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(simPath))!, Stem(simPath) + NativeExtension);

    /// <summary>The path to give the emulator's /sim/load. A .sim.json is returned as is. A .s5s is copied byte for byte to
    /// the run cache as STEM.sim.json (outside the Projects folder) because /sim/load is not changed for .s5s.</summary>
    public static string EmulatorSimPath(string simPath, string? cacheRoot = null)
    {
        if (!IsNativeSim(simPath)) return simPath;
        var full = Path.GetFullPath(simPath);
        var key = LogicProjectArchive.Sha256(System.Text.Encoding.UTF8.GetBytes(full))[..10];
        var dir = Path.Combine(cacheRoot ?? LogicProjectArchive.RunCacheRoot(), key);
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, Stem(full) + Extension);
        File.WriteAllBytes(dest, SimJsonBytes(full));
        return dest;
    }

    /// <summary>studio500.sim JSON of a sim file: sim.json from an S5BIN v1 .s5s (kind 2, authenticated), else the file
    /// bytes (.sim.json or a legacy plaintext .s5s). A damaged or wrong-kind .s5s throws InvalidDataException.</summary>
    public static byte[] SimJsonBytes(string simPath)
    {
        if (IsNativeSim(simPath) && S5Bin.HasMagic(simPath))
            return S5Bin.Read(simPath, S5Kind.Sim).Get("sim.json") ?? throw new InvalidDataException(Path.GetFileName(simPath) + ": no sim.json entry");
        return File.ReadAllBytes(simPath);
    }

    /// <summary>Path equality for de-duplication: ignores case on Windows (Sim and sim are the same folder there), exact on Linux.</summary>
    internal static StringComparer PathComparer => PathComparerFor(WindowsPathRulesForTest ?? OperatingSystem.IsWindows());

    /// <summary>The de-dupe comparer for a platform: ignore case for Windows rules, exact for Linux rules (D07, testable on the box).</summary>
    public static StringComparer PathComparerFor(bool windowsRules) => windowsRules ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Verify only: force Windows (true) or Linux (false) path rules for SimFolders / ListSims. Null = the real OS.</summary>
    public static bool? WindowsPathRulesForTest { get; set; }

    /// <summary>Folders searched for sims of a program: the program folder, then &lt;Machine&gt;/Sim/ when the program is in
    /// the machine layout (Logic/) or in original/ or the retired work/.</summary>
    public static IReadOnlyList<string> SimFolders(string? programOrFolder)
    {
        var list = new List<string>();
        string? dir = programOrFolder is not null && Directory.Exists(programOrFolder) ? Path.GetFullPath(programOrFolder) : DirectoryOf(programOrFolder);
        if (dir is null) return list;
        string? machine = programOrFolder is not null && !Directory.Exists(programOrFolder) ? ProjectLayout.MachineDirForSource(programOrFolder) : null;
        if (machine is not null) list.Add(Path.Combine(machine, ProjectLayout.Sim));
        if (!list.Contains(dir, PathComparer)) list.Add(dir);
        return list;
    }

    public const string BackupFolderName = "sim-backups";

    /// <summary>Where Save writes a sim opened as .sim.json (or new): &lt;Machine&gt;/Sim/STEM.s5s when the sim or the program
    /// is in a machine folder (spec 6), else STEM.s5s beside the sim. Never into original/.</summary>
    public static string NativeSaveTarget(string simPath, string? programPath)
    {
        var full = Path.GetFullPath(simPath);
        var machine = ProjectLayout.MachineDirForSource(full)
            ?? (programPath is null ? null : ProjectLayout.MachineDirForSource(programPath));
        var dir = machine is not null ? Path.Combine(machine, ProjectLayout.Sim) : Path.GetDirectoryName(full)!;
        return Path.Combine(dir, Stem(full) + NativeExtension);
    }

    /// <summary>Start folder for Save As of a sim: &lt;Machine&gt;/Sim/ when known, else null.</summary>
    public static string? SimFolderFor(string? simOrProgramPath) =>
        simOrProgramPath is null ? null : ProjectLayout.MachineDirForSource(simOrProgramPath) is { } m ? Path.Combine(m, ProjectLayout.Sim) : null;

    /// <summary>Station id from a program file name: "STATION-01 LINE 2_261110.SLC" is STATION-01. An optional
    /// stationIdPattern in plc-access.json is tried first (group 1, or the whole match).</summary>
    public static string? StationId(string? programPath)
    {
        if (string.IsNullOrWhiteSpace(programPath)) return null;
        var name = Path.GetFileName(programPath);
        if (name.EndsWith(".SLC", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".RSS", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(LogicProjectArchive.Extension, StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileNameWithoutExtension(name);
        if (Studio500.Core.Plc.PlcAccessSettings.StationIdPattern is { } pattern)
        {
            try
            {
                var m = pattern.Match(name);
                if (m.Success)
                {
                    var g = m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
                    if (g.Length > 0) return g.ToUpperInvariant();
                }
            }
            catch (RegexMatchTimeoutException) { /* fall through to the generic rule */ }
        }
        var stem = name;
        // generic rule: the part before the first space or underscore (a hyphen stays inside the id)
        int sp = stem.IndexOfAny([' ', '_']);
        return sp > 0 ? stem[..sp] : (stem.Length > 0 ? stem : null);
    }

    /// <summary>Directory that holds the program and its sibling .sim.json files.</summary>
    public static string? DirectoryOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        return string.IsNullOrEmpty(dir) ? null : dir;
    }

    /// <summary>The default sim path, whether or not the file exists: <station>.sim.json beside the program.</summary>
    public static string? DefaultSimPath(string? programPath)
    {
        var id = StationId(programPath);
        var dir = DirectoryOf(programPath);
        if (id is null || dir is null) return null;
        // Machine layout (spec 6): <Machine>/Sim/<StationId>.s5s.
        if (programPath is not null && !IsSimPath(programPath) && ProjectLayout.MachineDirForSource(programPath) is { } m && Path.GetFileName(dir).Equals(ProjectLayout.Logic, StringComparison.OrdinalIgnoreCase))
            return Path.Combine(m, ProjectLayout.Sim, id + NativeExtension);
        return Path.Combine(dir, id + Extension);
    }

    /// <summary>Default sim if it exists: &lt;station&gt;.s5s first (native, any case), then &lt;station&gt;.sim.json; otherwise null.</summary>
    public static string? ExistingDefaultSim(string? programPath)
    {
        var id = StationId(programPath);
        if (id is null) return null;
        foreach (var dir in SimFolders(programPath))
        {
            if (!Directory.Exists(dir)) continue;
            var files = Directory.GetFiles(dir);
            var native = files.Where(f => IsNativeSim(f) && string.Equals(Stem(f), id, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
            if (native is not null) return native;
            var legacy = files.Where(f => IsLegacySim(f) && string.Equals(Stem(f), id, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
            if (legacy is not null) return legacy;
        }
        return null;
    }

    /// <summary>Every *.sim.json in the program folder, excluding the sim-backups subfolder. Sorted, default first.</summary>
    public static IReadOnlyList<string> ListSims(string? programOrFolder)
    {
        var files = new List<string>();
        foreach (var dir in SimFolders(programOrFolder))
        {
            if (!Directory.Exists(dir)) continue;
            files.AddRange(Directory.GetFiles(dir).Where(IsSimPath).OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        }
        files = files.Distinct(PathComparer).ToList();
        var def = ExistingDefaultSim(programOrFolder);
        if (def is not null)
        {
            int i = files.FindIndex(p => string.Equals(p, Path.GetFullPath(def), StringComparison.OrdinalIgnoreCase));
            if (i > 0)
            {
                var hit = files[i];
                files.RemoveAt(i);
                files.Insert(0, hit);
            }
        }
        return files;
    }

    public static string Stem(string simPath)
    {
        var name = Path.GetFileName(simPath);
        if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            return name[..^Extension.Length];
        if (name.EndsWith(NativeExtension, StringComparison.OrdinalIgnoreCase))
            return name[..^NativeExtension.Length];
        return Path.GetFileNameWithoutExtension(name);
    }

    /// <summary>Companion io-config next to the program, if present (<station>-io-config.json or *io-config.json).</summary>
    public static string? IoConfigPath(string? programPath)
    {
        var id = StationId(programPath);
        if (DirectoryOf(programPath) is null) return null;
        // Program folder first (legacy), then <Machine>/Sim/ (spec 6 keeps <station>-io-config.json there).
        var dirs = SimFolders(programPath).Reverse().ToList();
        foreach (var dir in dirs)
        {
            if (id is null) break;
            var named = Path.Combine(dir, id + "-io-config.json");
            if (File.Exists(named)) return named;
        }
        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            var hits = Directory.GetFiles(dir, "*io-config.json").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            if (hits.Length > 0) return hits[0];
        }
        return null;
    }

    /// <summary>Copy an existing sim aside before overwrite. A .s5s goes to &lt;dir&gt;/backups/NAME.s5s.YYYYMMDD-HHMMSS.bak
    /// (spec 6); a .sim.json export keeps the older sim-backups/ name. Returns the backup path, or null if there was no file yet.</summary>
    public static string? BackupOnSave(string path)
    {
        if (!File.Exists(path)) return null;
        if (IsNativeSim(path)) return ProjectLayout.BackupBeforeOverwrite(path);
        var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, BackupFolderName);
        Directory.CreateDirectory(dir);
        string dest = Path.Combine(dir, Stem(path) + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + Extension);
        if (File.Exists(dest))
            dest = Path.Combine(dir, Stem(path) + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + Extension);
        File.Copy(path, dest, overwrite: false);
        return dest;
    }
}
