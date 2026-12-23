// Copyright (c) Bartlow Enterprises Ltd.
// Folders of your own bench, station and reference files that some Verify sections read. Each one comes from an
// environment variable; when it is not set the folder does not exist and those sections print SKIP. Nothing here is
// written: Verify only reads these files and writes into --out.
namespace Studio500.Ladder.Verify;

public static class VerifyPaths
{
    static string Root(string env, string name)
    {
        var v = Environment.GetEnvironmentVariable(env);
        return !string.IsNullOrWhiteSpace(v)
            ? v.Trim().TrimEnd('/', '\\')
            : Path.Combine(Path.GetTempPath(), "studio500-verify-not-set", name);
    }

    /// <summary>STUDIO500_STATION_DIR: your station program exports (slc-*/, source-*/, eas-* folders).</summary>
    public static string Stations => Root("STUDIO500_STATION_DIR", "stations");

    /// <summary>STUDIO500_BENCH_DIR: bench program files, uploads and captures.</summary>
    public static string Bench => Root("STUDIO500_BENCH_DIR", "bench");

    /// <summary>STUDIO500_LAB_DIR: lab session folders (RSLogix captures, bench backups).</summary>
    public static string Lab => Root("STUDIO500_LAB_DIR", "lab");

    /// <summary>STUDIO500_DEV_DIR: a development tree with rss-research/ and docs/ sample folders.</summary>
    public static string Dev => Root("STUDIO500_DEV_DIR", "dev");

    /// <summary>STUDIO500_REFERENCES_DIR: manuals and vendor sample projects.</summary>
    public static string References => Root("STUDIO500_REFERENCES_DIR", "references");

    /// <summary>STUDIO500_CAPTURES_DIR: packet captures and screen captures.</summary>
    public static string Captures => Root("STUDIO500_CAPTURES_DIR", "captures");

    /// <summary>STUDIO500_RSLOGIX_STRINGS_DIR: strings extracted from an installed RSLogix 500.</summary>
    public static string RsLogixStrings => Root("STUDIO500_RSLOGIX_STRINGS_DIR", "rslogix-strings");

    /// <summary>Locate the source/docs bundle root: bundle/ beside BaseDirectory, or walk up looking for src/Studio500.Desktop/OnlineMonitor.cs.</summary>
    public static string? FindRepoRoot()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "bundle");
        if (File.Exists(Path.Combine(bundled, "src", "Studio500.Desktop", "OnlineMonitor.cs")))
            return bundled;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "src", "Studio500.Desktop", "OnlineMonitor.cs")))
                return d.FullName;
        }
        return null;
    }

    /// <summary>Locate the src/ folder containing Studio500.Desktop/OnlineMonitor.cs.</summary>
    public static string FindSrcRoot()
    {
        var repo = FindRepoRoot();
        if (repo is not null) return Path.Combine(repo, "src");
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Studio500.Desktop", "OnlineMonitor.cs")))
                return d.FullName;
        }
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
    }

    /// <summary>STUDIO500_STATION_A_PREFIX: file name start of the station program used for the single-station checks.</summary>
    public static string StationAPrefix =>
        Environment.GetEnvironmentVariable("STUDIO500_STATION_A_PREFIX") is { Length: > 0 } v ? v : "SAMPLE-101";
}
