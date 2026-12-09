// Copyright (c) Bartlow Enterprises Ltd.
// Per-user file locations for Studio 500 (studio500-paths.json). No hardcoded machine paths: every optional file
// the suite reads (reference manuals, sample programs for screenshots, the emulator clear-memory template) is
// looked up here, with defaults under the per-user data folder.
//
// Config file:  STUDIO500_PATHS when set, else next to the suite settings.json and plc-access.json
//               (Windows %APPDATA%\Studio500\studio500-paths.json,
//                Linux $XDG_CONFIG_HOME/studio500/studio500-paths.json or ~/.config/studio500/studio500-paths.json).
// Data folder:  STUDIO500_DATA when set, else "dataDir" in the config file, else
//               (Windows %LOCALAPPDATA%\Studio500, Linux $XDG_DATA_HOME/studio500 or ~/.local/share/studio500).
// Each key can also be set with an environment variable (see Keys). A missing or unreadable config file means
// the defaults. Values may use ~ and %VAR% / $VAR. Relative values are relative to the data folder.
// This file never holds PLC addresses; PLC access stays in plc-access.json.
using System.Text.Json;

namespace Studio500.Settings;

/// <summary>One configurable location.</summary>
public sealed record StudioPathKey(string Key, string EnvName, string DefaultRelative, bool IsDirectory, string Purpose);

public static class StudioPaths
{
    public const string FileName = "studio500-paths.json";
    public const string EnvFile = "STUDIO500_PATHS";
    public const string EnvDataDir = "STUDIO500_DATA";

    public const string ReferencesDir = "referencesDir";
    public const string DocsDir = "docsDir";
    public const string SampleSlcFile = "sampleSlcFile";
    public const string SlotsSlcFile = "slotsSlcFile";
    public const string UploadImageDir = "uploadImageDir";
    public const string EmulatorTemplateDir = "emulatorTemplateDir";
    public const string HmiExecutable = "hmiExecutable";

    /// <summary>Every key, its environment variable, and its default (relative to the data folder; "" = no default).</summary>
    public static readonly IReadOnlyList<StudioPathKey> Keys = new[]
    {
        new StudioPathKey(ReferencesDir, "STUDIO500_REFERENCES", "References", true,
            "Reference library: your own MicroLogix and RSLogix manuals (PDF or text) for Help > References."),
        new StudioPathKey(DocsDir, "STUDIO500_DOCS", "", true,
            "Folder with the Studio 500 docs (expansion-module-catalog.json and .md). Default: the docs folder of the repo or install."),
        new StudioPathKey(SampleSlcFile, "STUDIO500_SAMPLE_SLC", Path.Combine("Samples", "sample.SLC"), false,
            "Optional sample program (.SLC export) used by the screenshot and Machine Sim capture tools."),
        new StudioPathKey(SlotsSlcFile, "STUDIO500_SLOTS_SLC", Path.Combine("Samples", "SLOTS.SLC"), false,
            "Optional .SLC export with expansion I/O slots, used by the I/O Configuration capture tool."),
        new StudioPathKey(UploadImageDir, "STUDIO500_UPLOAD_IMAGE_DIR", Path.Combine("Samples", "upload-image"), true,
            "Optional folder with an uploaded processor image, used by the Channel Configuration capture tool."),
        new StudioPathKey(EmulatorTemplateDir, "STUDIO500_EMULATOR_TEMPLATE", Path.Combine("Emulator", "ml1100-rss-template"), true,
            "Optional ML1100 cleared-memory template folder used by the emulator's Clear Processor Memory."),
        new StudioPathKey(HmiExecutable, "STUDIO500_HMI", "", false,
            "Optional full path to the View (HMI) app executable. Default: the View folder beside the Launcher."),
    };

    static readonly object Gate = new();
    static (string Path, DateTime Mtime, Dictionary<string, string> Values)? _cache;

    /// <summary>Test hook: read this config file instead of the default location.</summary>
    public static string? PathOverride { get; set; }

    /// <summary>The per-user config folder (same folder as settings.json and plc-access.json).</summary>
    public static string ConfigDir()
    {
        if (OperatingSystem.IsWindows())
        {
            var app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(app))
                app = Path.Combine(Home(), "AppData", "Roaming");
            return Path.GetFullPath(Path.Combine(app, "Studio500"));
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg) ? xdg : Path.Combine(Home(), ".config");
        return Path.GetFullPath(Path.Combine(root, "studio500"));
    }

    /// <summary>Path of studio500-paths.json (it may not exist).</summary>
    public static string ConfigFile()
    {
        if (!string.IsNullOrWhiteSpace(PathOverride)) return Path.GetFullPath(PathOverride);
        var env = Environment.GetEnvironmentVariable(EnvFile);
        if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(Expand(env));
        return Path.Combine(ConfigDir(), FileName);
    }

    /// <summary>Per-user data folder (it may not exist yet; setup creates it).</summary>
    public static string DataDir()
    {
        var env = Environment.GetEnvironmentVariable(EnvDataDir);
        if (!string.IsNullOrWhiteSpace(env)) return Path.GetFullPath(Expand(env));
        if (Values().TryGetValue("dataDir", out var v) && !string.IsNullOrWhiteSpace(v))
            return Path.GetFullPath(Expand(v));
        return DefaultDataDir();
    }

    public static string DefaultDataDir()
    {
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
                local = Path.Combine(Home(), "AppData", "Local");
            return Path.GetFullPath(Path.Combine(local, "Studio500"));
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg) ? xdg : Path.Combine(Home(), ".local", "share");
        return Path.GetFullPath(Path.Combine(root, "studio500"));
    }

    public static StudioPathKey Describe(string key) =>
        Keys.FirstOrDefault(k => k.Key == key) ?? throw new ArgumentException("unknown Studio 500 path key: " + key);

    /// <summary>
    /// The configured path for a key: its environment variable, else the config file, else the default under the data
    /// folder. Null when the key has no value and no default. The path may not exist; use <see cref="Existing"/>.
    /// </summary>
    public static string? Get(string key)
    {
        var d = Describe(key);
        string? raw = Environment.GetEnvironmentVariable(d.EnvName);
        if (string.IsNullOrWhiteSpace(raw) && Values().TryGetValue(key, out var v)) raw = v;
        if (string.IsNullOrWhiteSpace(raw)) raw = d.DefaultRelative;
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            var expanded = Expand(raw!);
            return Path.GetFullPath(Path.IsPathRooted(expanded) ? expanded : Path.Combine(DataDir(), expanded));
        }
        catch { return null; }
    }

    /// <summary>The configured path when the file or folder exists, else null.</summary>
    public static string? Existing(string key)
    {
        var p = Get(key);
        if (p is null) return null;
        var d = Describe(key);
        return (d.IsDirectory ? Directory.Exists(p) : File.Exists(p)) ? p : null;
    }

    /// <summary>Plain message for a feature whose file is not there.</summary>
    public static string NotFoundMessage(string key)
    {
        var d = Describe(key);
        var p = Get(key);
        var what = d.IsDirectory ? "Folder" : "File";
        return p is null
            ? $"Not configured: set \"{key}\" in {ConfigFile()} (or the {d.EnvName} environment variable). {d.Purpose}"
            : $"{what} not found: {p}. Put it there, or set \"{key}\" in {ConfigFile()} (or the {d.EnvName} environment variable). {d.Purpose}";
    }

    /// <summary>Default config file text (setup writes this when the file is missing). Values are relative to dataDir.</summary>
    public static string DefaultJson()
    {
        var o = new Dictionary<string, string> { ["dataDir"] = "" };
        foreach (var k in Keys) o[k.Key] = k.DefaultRelative;
        return JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine;
    }

    static Dictionary<string, string> Values()
    {
        lock (Gate)
        {
            string path;
            try { path = ConfigFile(); } catch { return new(); }
            if (!File.Exists(path)) return new();
            DateTime mt;
            try { mt = File.GetLastWriteTimeUtc(path); } catch { return new(); }
            if (_cache is { } c && c.Path == path && c.Mtime == mt) return c.Values;
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    foreach (var p in doc.RootElement.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String) result[p.Name] = p.Value.GetString() ?? "";
            }
            catch { result.Clear(); } // unreadable: defaults
            _cache = (path, mt, result);
            return result;
        }
    }

    static string Home()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
            home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetEnvironmentVariable("USERPROFILE") ?? ".";
        return home;
    }

    static string Expand(string path)
    {
        var s = Environment.ExpandEnvironmentVariables(path.Trim());
        if (s == "~") return Home();
        if (s.StartsWith("~/", StringComparison.Ordinal) || s.StartsWith("~\\", StringComparison.Ordinal))
            return Path.Combine(Home(), s[2..]);
        if (s.Contains('$'))
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\$\{?([A-Za-z_][A-Za-z0-9_]*)\}?",
                m => Environment.GetEnvironmentVariable(m.Groups[1].Value) ?? m.Value);
        return s;
    }
}
