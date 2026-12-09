// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Suite Projects folder setting. Default is ~/Bartlow/Projects. Stored in the
// suite local config (Linux: ~/.config/studio500/settings.json, or
// $XDG_CONFIG_HOME/studio500/settings.json; Windows: %APPDATA%\Studio500\settings.json).
// Never stored under OneDrive or Documents. Override with STUDIO500_PROJECTS_DIR.
// Logic, Machine Sim, the View chooser, and the Launcher read Current() at each Open.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio500.Core.Studio;

public static class ProjectsFolder
{
    public const string EnvName = "STUDIO500_PROJECTS_DIR";
    public const string SettingsFileName = "settings.json";

    public static string DefaultPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
            home = Environment.GetEnvironmentVariable("HOME")
                ?? Environment.GetEnvironmentVariable("USERPROFILE")
                ?? "";
        if (string.IsNullOrWhiteSpace(home))
            throw new InvalidOperationException("Cannot resolve the user profile for the default Projects folder.");
        return Path.GetFullPath(Path.Combine(home, "Bartlow", "Projects"));
    }

    /// <summary>Suite settings.json path (same folder as users.json). Does not create the file.</summary>
    public static string SettingsPath()
    {
        if (OperatingSystem.IsWindows())
        {
            var app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(app))
                app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming");
            return Path.GetFullPath(Path.Combine(app, "Studio500", SettingsFileName));
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.GetFullPath(Path.Combine(root, "studio500", SettingsFileName));
    }

    public static string Current()
    {
        var env = Environment.GetEnvironmentVariable(EnvName);
        if (!string.IsNullOrWhiteSpace(env))
            return Path.GetFullPath(Expand(env));
        var saved = ReadSettings().ProjectsFolder;
        if (!string.IsNullOrWhiteSpace(saved))
            return Path.GetFullPath(Expand(saved));
        return DefaultPath();
    }

    public static void Set(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("The Projects folder path is empty.");
        var full = Path.GetFullPath(Expand(path.Trim()));
        var s = ReadSettings();
        s.ProjectsFolder = full;
        var dest = SettingsPath();
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if (IsUnderBin(dest))
            throw new InvalidOperationException("Settings must not be stored under a bin folder: " + dest);
        File.WriteAllText(dest, JsonSerializer.Serialize(s, JsonOptions));
    }

    public static bool Exists() => Directory.Exists(Current());

    public static void EnsureCreated()
    {
        var p = Current();
        Directory.CreateDirectory(p);
    }

    public static IReadOnlyList<string> ListProjectFolders()
    {
        var root = Current();
        if (!Directory.Exists(root)) return Array.Empty<string>();
        try
        {
            return Directory.GetDirectories(root)
                .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch { return Array.Empty<string>(); }
    }

    static SettingsFile ReadSettings()
    {
        try
        {
            var path = SettingsPath();
            if (!File.Exists(path)) return new SettingsFile();
            return JsonSerializer.Deserialize<SettingsFile>(File.ReadAllText(path), JsonOptions) ?? new SettingsFile();
        }
        catch { return new SettingsFile(); }
    }

    static string Expand(string path)
    {
        if (path.StartsWith('~') && (path.Length == 1 || path[1] == '/' || path[1] == '\\'))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, path.TrimStart('~').TrimStart('/', '\\'));
        }
        return Environment.ExpandEnvironmentVariables(path);
    }

    static bool IsUnderBin(string path)
    {
        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Any(p => p.Equals("bin", StringComparison.OrdinalIgnoreCase) || p.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    sealed class SettingsFile
    {
        public string? ProjectsFolder { get; set; }
    }
}
