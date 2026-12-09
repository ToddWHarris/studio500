// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 Logic native project file. Since Logic 1.7.6 a .s5l is an S5BIN v1
// file (kind 1, spec studio500-container-and-layout-spec.md): Brotli + AES-256-GCM around an S5PAY
// payload. The entries are the same text parts the Logic 1.7.x zip held (the zip form is still read, for import only):
//   project.json               manifest (format studio500.logicproject, formatVersion 1)
//   program/NAME.SLC           working program, exactly what File > Export > RSLogix 500 (.SLC) writes
//   program/NAME.EAS, program/NAME_RUNGS.txt, program/NAME.controller.json, program/NAME.fileprops.json (when present)
//   source/<file>              verbatim copies of the imported files (never rewritten)
// This file has no ladder model: it only reads entries so the Launcher, the emulator start and the HMI port rule
// can use a .s5l without loading it. Never .RSS.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Studio500.IO;

namespace Studio500.Core.Studio;

public static class LogicProjectArchive
{
    public const string Extension = ".s5l";
    public const string FormatName = "studio500.logicproject";
    public const int CurrentFormatVersion = 1;
    public const string ManifestEntry = "project.json";
    public const string ProgramFolder = "program/";
    public const string SourceFolder = "source/";
    public const string BackupFolderName = "backups";
    /// <summary>Legacy export folder name beside a project outside the machine layout (spec 6 uses &lt;Machine&gt;/Exports/).</summary>
    public const string ExportFolderName = "export";
    public const string FilterName = "Studio 500 Logic project (.s5l)";
    public static readonly string[] FilterPatterns = ["*.s5l", "*.S5L"];

    public static bool IsProjectPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>the owner the extension is written lowercase on disk (.s5l); dialogs and Recent accept either case.
    /// A path ending in .S5L (any case) gets a lowercase .s5l; anything else is returned unchanged.</summary>
    public static string LowercaseExtension(string path) =>
        IsProjectPath(path) && !path.EndsWith(Extension, StringComparison.Ordinal) ? path[..^Extension.Length] + Extension : path;

    public static string Sha256(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>Every entry of a .s5l, from an S5BIN v1 file (kind 1) or, for import, a Logic 1.7.x zip. A file that is
    /// neither, a damaged S5BIN file, or an S5BIN file of another kind is refused with InvalidDataException.</summary>
    public static IReadOnlyDictionary<string, byte[]> ReadEntries(string s5lPath)
    {
        var sniff = S5Bin.Sniff(s5lPath);
        if (sniff == S5Sniff.S5BinV1)
        {
            var p = S5Bin.Read(s5lPath, S5Kind.Logic);
            return p.Files.ToDictionary(f => f.Name, f => f.Content, StringComparer.Ordinal);
        }
        if (sniff == S5Sniff.LegacyZipS5l) return ReadLegacyZip(s5lPath);
        throw new InvalidDataException("Not a Studio 500 Logic project (.s5l): " + s5lPath);
    }

    /// <summary>The Logic 1.7.x zip .s5l (import / one-time migration only; never written any more).</summary>
    public static Dictionary<string, byte[]> ReadLegacyZip(string s5lPath)
    {
        var d = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var z = ZipFile.OpenRead(s5lPath);
        foreach (var e in z.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            d[e.FullName] = ms.ToArray();
        }
        return d;
    }

    /// <summary>True when the file is a Logic 1.7.x zip .s5l (opens, and the next Save writes S5BIN v1).</summary>
    public static bool IsLegacyZip(string s5lPath) => S5Bin.Sniff(s5lPath) == S5Sniff.LegacyZipS5l;

    public const string LegacyOpenedStatus = "Opened a legacy file. Save will write the Studio 500 binary format.";

    public static byte[]? ReadEntry(string s5lPath, string entry) =>
        ReadEntries(s5lPath).TryGetValue(entry, out var b) ? b : null;

    /// <summary>Validate a Logic payload (spec 5.1): project.json with format studio500.logicproject and the working SLC.</summary>
    public static JsonObject ManifestOf(IReadOnlyDictionary<string, byte[]> entries, string what)
    {
        if (!entries.TryGetValue(ManifestEntry, out var b)) throw new InvalidDataException("Not a Studio 500 Logic project (no project.json): " + what);
        var o = JsonNode.Parse(Encoding.UTF8.GetString(b)) as JsonObject ?? throw new InvalidDataException("project.json is not an object: " + what);
        if (!string.Equals((string?)o["format"], FormatName, StringComparison.Ordinal))
            throw new InvalidDataException("Not a Studio 500 Logic project file: " + what);
        var slc = WorkingSlcEntry(o);
        if (!entries.ContainsKey(slc)) throw new InvalidDataException("missing " + slc + " in " + what);
        return o;
    }

    /// <summary>Write a Logic payload as S5BIN v1 kind 1 (atomic, lowercase .s5l, refuses original/ and OneDrive).</summary>
    public static string WriteS5Bin(string s5lPath, IEnumerable<(string Name, byte[] Content)> entries)
    {
        var list = entries.ToList();
        ManifestOf(list.ToDictionary(e => e.Name, e => e.Content, StringComparer.Ordinal), s5lPath);
        return S5Bin.Write(s5lPath, S5Kind.Logic, list);
    }

    public static JsonObject ReadManifest(string s5lPath) => ManifestOf(ReadEntries(s5lPath), s5lPath);

    /// <summary>Entry name of the working .SLC (project.json program.slc).</summary>
    public static string WorkingSlcEntry(JsonObject manifest) =>
        (string?)manifest["program"]?["slc"] ?? throw new InvalidDataException("project.json has no program.slc");

    /// <summary>The working .SLC bytes of a project.</summary>
    public static byte[] WorkingSlcBytes(string s5lPath)
    {
        var e = ReadEntries(s5lPath);
        return e[WorkingSlcEntry(ManifestOf(e, s5lPath))];
    }

    /// <summary>Run cache for tools that need a plain .SLC path (the emulator's --slc). Outside the Projects folder:
    /// $XDG_CACHE_HOME/studio500/run or ~/.cache/studio500/run (Windows: %LOCALAPPDATA%\Studio500\run).</summary>
    public static string RunCacheRoot()
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Studio500", "run");
        var xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg) ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        return Path.Combine(root, "studio500", "run");
    }

    /// <summary>Write the working .SLC of a project to the run cache and return its path (same file name as in the
    /// project, so station ids still map). The project file is not changed.</summary>
    public static string ExtractWorkingSlc(string s5lPath, string? cacheRoot = null)
    {
        var full = Path.GetFullPath(s5lPath);
        var all = ReadEntries(full);
        var entry = WorkingSlcEntry(ManifestOf(all, full));
        var bytes = all[entry];
        var key = Sha256(Encoding.UTF8.GetBytes(full))[..10];
        var dir = Path.Combine(cacheRoot ?? RunCacheRoot(), key);
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, Path.GetFileName(entry));
        File.WriteAllBytes(dest, bytes);
        return dest;
    }

    /// <summary>True when the working program's header names a 1766 (MicroLogix 1400) processor.</summary>
    public static bool LooksLike1766(string s5lPath)
    {
        try
        {
            var text = Encoding.Latin1.GetString(WorkingSlcBytes(s5lPath));
            using var r = new StringReader(text);
            for (int i = 0; i < 80; i++)
            {
                var line = r.ReadLine();
                if (line is null) break;
                if (line.Contains("1766", StringComparison.Ordinal)) return true;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        return false;
    }
}
