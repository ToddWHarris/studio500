// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Locate the Studio 500 Emulator binary. STUDIO500_EMULATOR always wins when it
// points at an existing file. After that, a copy beside the launcher, then the
// publish-linux build under the Tools folder (STUDIO500_TOOLS, toolsRoot in
// plc-access.json, or <user profile>/Bartlow/Tools), and only then a src tree binary. The src Ml1100Emulator.Ui.dll can be a day older than
// publish-linux, so it must not win when both exist.
namespace Studio500.Core.Studio;

public static class EmulatorLocate
{
    public const string EnvPathName = "STUDIO500_EMULATOR";
    public const string FileDll = "Ml1100Emulator.Ui.dll";
    public const string FileExe = "Ml1100Emulator.Ui.exe";
    public const string FileApp = "Ml1100Emulator.Ui";
    /// <summary>Environment variable naming the folder that holds the emulator install (Ml1100Emulator/...).</summary>
    public const string EnvToolsRootName = "STUDIO500_TOOLS";

    /// <summary>Tools folder: STUDIO500_TOOLS, then toolsRoot in plc-access.json, then &lt;user profile&gt;/Bartlow/Tools.</summary>
    public static string? DefaultToolsRoot()
    {
        var env = Environment.GetEnvironmentVariable(EnvToolsRootName);
        if (!string.IsNullOrWhiteSpace(env)) return env;
        if (Studio500.Core.Plc.PlcAccessSettings.ToolsRoot is { } cfg) return cfg;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(home) ? null : Path.Combine(home, "Bartlow", "Tools");
    }

    static readonly string[] BesideNames = [FileDll, FileExe, FileApp];

    /// <summary>
    /// Search paths after the STUDIO500_EMULATOR override, in order. Every
    /// publish-linux location is listed before the matching src tree location.
    /// </summary>
    public static List<string> SearchPaths(string? launcherDir = null, string? repoRoot = null, string? toolsRoot = null)
    {
        var list = new List<string>();
        void Add(params string[] parts)
        {
            if (parts.Length == 0 || parts.Any(string.IsNullOrWhiteSpace)) return;
            try { list.Add(Path.GetFullPath(Path.Combine(parts))); }
            catch { /* skip bad path */ }
        }
        // Release layout: <Launcher folder>/Emulator, or ../Emulator from another app's subfolder.
        foreach (var p in SuiteLayout.Candidates(launcherDir, SuiteLayout.EmulatorFolder, FileApp))
            Add(p);
        if (!string.IsNullOrWhiteSpace(launcherDir))
        {
            foreach (var name in BesideNames)
                Add(launcherDir, name);
        }
        AddPublishThenSrc(list, toolsRoot);
        AddPublishThenSrc(list, DefaultToolsRoot());
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            // GitHub repo layout: studio-500/emulator next to studio-500/src.
            Add(repoRoot, "emulator", "publish-linux", FileDll);
            Add(repoRoot, "emulator", "src", "Ml1100Emulator.Ui", "bin", "Release", "net10.0", FileDll);
        }
        return Dedup(list);
    }

    static void AddPublishThenSrc(List<string> list, string? toolsRoot)
    {
        if (string.IsNullOrWhiteSpace(toolsRoot)) return;
        try
        {
            list.Add(Path.GetFullPath(Path.Combine(toolsRoot, "Ml1100Emulator", "publish-linux", FileDll)));
            list.Add(Path.GetFullPath(Path.Combine(toolsRoot, "Ml1100Emulator", "src", "Ml1100Emulator.Ui", "bin", "Release", "net10.0", FileDll)));
        }
        catch { /* skip */ }
    }

    static List<string> Dedup(List<string> list)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var outList = new List<string>();
        foreach (var p in list)
        {
            if (seen.Add(p)) outList.Add(p);
        }
        return outList;
    }

    /// <summary>First existing path: env override, then <see cref="SearchPaths"/>.</summary>
    public static string? Find(string? envPath, IEnumerable<string> searchPaths)
    {
        foreach (var p in new[] { envPath }.Concat(searchPaths))
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            try
            {
                var full = Path.GetFullPath(p);
                if (File.Exists(full)) return full;
            }
            catch { /* skip bad path */ }
        }
        return null;
    }

    public static bool PublishLinuxComesBeforeSrc(IReadOnlyList<string> paths)
    {
        int pub = -1, src = -1;
        for (int i = 0; i < paths.Count; i++)
        {
            var p = paths[i].Replace('\\', '/');
            if (pub < 0 && p.Contains("/publish-linux/", StringComparison.OrdinalIgnoreCase)
                && p.EndsWith(FileDll, StringComparison.OrdinalIgnoreCase))
                pub = i;
            if (src < 0 && p.Contains("/src/Ml1100Emulator.Ui/", StringComparison.OrdinalIgnoreCase)
                && p.EndsWith(FileDll, StringComparison.OrdinalIgnoreCase))
                src = i;
        }
        return pub >= 0 && (src < 0 || pub < src);
    }
}
