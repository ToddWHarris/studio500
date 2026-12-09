// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
namespace Studio500.View.Comms;

/// <summary>View environment variables: STUDIO500_VIEW_NAME first, then the older prefix plus NAME (read as a fallback so an
/// existing setup keeps working).</summary>
public static class ViewEnv
{
    public const string Prefix = "STUDIO500_VIEW_";
    public const string LegacyPrefix = ViewLegacyNames.EnvPrefix;

    public static string? Get(string name)
    {
        var v = Environment.GetEnvironmentVariable(Prefix + name);
        if (!string.IsNullOrEmpty(v)) return v;
        v = Environment.GetEnvironmentVariable(LegacyPrefix + name);
        return string.IsNullOrEmpty(v) ? null : v;
    }
}

/// <summary>
/// View's per-user data folder (retentive HMI tags, HMI clock offset), next to the rest of Studio 500 data:
/// Windows %LOCALAPPDATA%\Studio500\View, Linux $XDG_DATA_HOME/studio500/view or ~/.local/share/studio500/view.
/// Always the local drive, never OneDrive or Documents. When that folder does not exist yet but the older View data
/// folder does (see ViewLegacyNames), the older one is used so saved values are not lost.
/// </summary>
public static class ViewDataDir
{
    public static string Preferred()
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Studio500", "View");
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var root = !string.IsNullOrWhiteSpace(xdg) ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(root, "studio500", "view");
    }

    public static string Legacy() => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ViewLegacyNames.DataFolder)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", ViewLegacyNames.DataFolder);

    public static string Current()
    {
        var p = Preferred();
        if (Directory.Exists(p)) return p;
        var old = Legacy();
        return Directory.Exists(old) ? old : p;
    }
}
