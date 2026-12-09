// Copyright (c) Bartlow Enterprises Ltd.
// Names used by builds made before the Studio 500 rename (8 Dec 2026). They are read only as fallbacks, so an
// existing install keeps finding its settings, environment variables, backups and View install. New files and
// folders are always created under the Studio 500 names. This is the only source file the scrub guard
// (dev/scrub-guard) allows to hold these old names; delete an entry here once no install needs it.
namespace Studio500.Core;

public static class LegacyNames
{
    /// <summary>Old environment variable prefix. STUDIO500_X falls back to this prefix plus X.</summary>
    public const string EnvPrefix = "JACOPC_";
    public const string EnvNewPrefix = "STUDIO500_";

    /// <summary>Old per-user data folder name (AppData on Windows, ~/.config on Linux).</summary>
    public const string DataFolder = "jacopc";

    /// <summary>Old install folder under ~/Bartlow.</summary>
    public const string InstallFolder = "JacOpc";

    /// <summary>Old PLC image backup folder under ~/Bartlow.</summary>
    public const string BackupsFolder = "jacopc-backups";

    /// <summary>Old View (HMI) install folder under ~/Bartlow, still searched for a View build.</summary>
    public const string ViewInstallFolder = "JacHmi";

    /// <summary>View executable names used by View builds before its rename to Studio500.View.</summary>
    public static readonly string[] ViewExecutableNames = ["JacOpc.Hmi.App", "JacHmi", "JacOpc.Hmi"];

    /// <summary>The View project manifest format. View still writes and reads this string, so it is kept as is.</summary>
    public const string ViewProjectFormatPrefix = "jachmi-project/";

    /// <summary>Old value of the comms path "native" in config files.</summary>
    public const string CommsNative = "jac";

    /// <summary>Old references folder name under the user profile or Documents, and its environment variable.</summary>
    public const string ReferencesFolder = "JAC";
    public const string ReferencesEnv = "JAC_REFERENCES";

    /// <summary>Old name of the sample Server project file.</summary>
    public const string SampleServerConfig = "jac-test.json";

    /// <summary>STUDIO500_X, then the old prefix plus X. Null when neither is set.</summary>
    public static string? GetEnv(string name)
    {
        var v = Environment.GetEnvironmentVariable(name);
        if (!string.IsNullOrWhiteSpace(v)) return v;
        if (name.StartsWith(EnvNewPrefix, StringComparison.Ordinal))
        {
            var old = Environment.GetEnvironmentVariable(EnvPrefix + name[EnvNewPrefix.Length..]);
            if (!string.IsNullOrWhiteSpace(old)) return old;
        }
        return v;
    }
}

/// <summary>Files in the per-user Studio 500 data folder (&lt;AppData&gt;/studio500; ~/.config/studio500 on Linux). A file or
/// folder that exists only under the name used before the rename is used there, so existing settings are kept.</summary>
public static class SuiteDataFolder
{
    public const string FolderName = "studio500";

    static string AppData() => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);

    /// <summary>&lt;AppData&gt;/studio500/parts. When that does not exist and the same path under the old folder name
    /// does, the old path is returned.</summary>
    public static string PathFor(params string[] parts)
    {
        var app = AppData();
        var current = Path.Combine([app, FolderName, .. parts]);
        try
        {
            if (File.Exists(current) || Directory.Exists(current)) return current;
            var old = Path.Combine([app, LegacyNames.DataFolder, .. parts]);
            if (File.Exists(old) || Directory.Exists(old)) return old;
        }
        catch { /* fall through to the current name */ }
        return current;
    }
}
