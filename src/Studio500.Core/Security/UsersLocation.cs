// Copyright (c) Bartlow Enterprises. All rights reserved.
// One shared users.json for Studio 500 Logic, Setup and Server.
// Linux: ~/.config/studio500/users.json (or $XDG_CONFIG_HOME/studio500/users.json).
// Windows: %APPDATA%\Studio500\users.json.
// Override with STUDIO500_USERS_FILE (or the variable used before the rename) or --users-file.
// An existing per-app users.json is copied here once. The file is never created under bin.

using Studio500.Core.Logging;

namespace Studio500.Core.Security;

public static class UsersLocation
{
    public const string EnvName = "STUDIO500_USERS_FILE";
    public const string LegacyEnvName = Studio500.Core.LegacyNames.EnvPrefix + "USERS_FILE";

    /// <summary>The platform default path. Does not create the file or the folder.</summary>
    public static string DefaultPath()
    {
        if (OperatingSystem.IsWindows())
        {
            var app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(app))
                app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming");
            return Path.GetFullPath(Path.Combine(app, "Studio500", "users.json"));
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.GetFullPath(Path.Combine(root, "studio500", "users.json"));
    }

    /// <summary>
    /// Override path if set (argument, then STUDIO500_USERS_FILE, then the variable used before the rename);
    /// otherwise the shared default. Migrates a legacy per-app file once when the target does not yet exist.
    /// </summary>
    public static string Resolve(string? usersFileOverride = null, string? configPath = null)
    {
        string dest;
        if (!string.IsNullOrWhiteSpace(usersFileOverride))
            dest = Path.GetFullPath(Expand(usersFileOverride));
        else
        {
            var env = Environment.GetEnvironmentVariable(EnvName);
            if (string.IsNullOrWhiteSpace(env))
                env = Environment.GetEnvironmentVariable(LegacyEnvName);
            dest = !string.IsNullOrWhiteSpace(env) ? Path.GetFullPath(Expand(env)) : DefaultPath();
        }
        if (IsUnderBin(dest))
            dest = DefaultPath();
        if (!File.Exists(dest))
            TryMigrate(dest, configPath);
        return dest;
    }

    static string Expand(string path)
    {
        if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..]);
        return path;
    }

    public static bool IsUnderBin(string path)
    {
        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (int i = 0; i < parts.Length; i++)
        {
            if (!parts[i].Equals("bin", StringComparison.OrdinalIgnoreCase)) continue;
            if (i + 1 < parts.Length && parts[i + 1].Equals("Release", StringComparison.OrdinalIgnoreCase)) return true;
            if (i + 1 < parts.Length && parts[i + 1].Equals("Debug", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Legacy locations that older builds used. Used only as a migrate-from list, never as the live store.</summary>
    public static IEnumerable<string> LegacyCandidates(string? configPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configPath))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(configPath));
            if (!string.IsNullOrWhiteSpace(dir))
                yield return Path.GetFullPath(Path.Combine(dir, "users.json"));
        }
        string cwd = Directory.GetCurrentDirectory();
        yield return Path.GetFullPath(Path.Combine(cwd, "config", "users.json"));
        yield return Path.GetFullPath(Path.Combine(cwd, "users.json"));
        var bin = AppContext.BaseDirectory;
        yield return Path.GetFullPath(Path.Combine(bin, "config", "users.json"));
        yield return Path.GetFullPath(Path.Combine(bin, "users.json"));
        // Desktop/Setup dll is .../src/Studio500.Desktop/bin/Release/net10.0/
        yield return Path.GetFullPath(Path.Combine(bin, "..", "..", "..", "..", "config", "users.json"));
    }

    static void TryMigrate(string dest, string? configPath)
    {
        try
        {
            foreach (var src in LegacyCandidates(configPath))
            {
                if (!File.Exists(src)) continue;
                if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                    continue;
                var dir = Path.GetDirectoryName(dest);
                if (string.IsNullOrWhiteSpace(dir)) continue;
                Directory.CreateDirectory(dir);
                File.Copy(src, dest, overwrite: false);
                if (File.Exists(dest))
                    UserAccountLog.Record(dest, "migrated-users-file", "", "from=" + src);
                return;
            }
        }
        catch
        {
            // Leave dest missing; the login dialog can create the first user.
        }
    }
}
