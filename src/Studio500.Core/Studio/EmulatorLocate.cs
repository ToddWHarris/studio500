// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Locate the Studio 500 Emulator binary. STUDIO500_EMULATOR always wins when it
// points at an existing file. After that, a copy beside the launcher, then the
// publish-linux build under the Tools folder (STUDIO500_TOOLS, toolsRoot in
// plc-access.json, or <user profile>/Bartlow/Tools), and only then a src tree binary. The src Studio500Emulator.Ui.dll can be a day older than
// publish-linux, so it must not win when both exist.
//
// Rename 2026-12-21: the emulator was Ml1100Emulator (Ml1100Emulator.Ui.dll in
// Tools/Ml1100Emulator) and is now Studio500Emulator. Every new-name location is
// searched first; the old-name locations follow as a transition fallback so an
// install that has not been redeployed yet is still found. Remove the Legacy*
// names and the legacy paths once every install uses the new name.
namespace Studio500.Core.Studio;

public static class EmulatorLocate
{
    public const string EnvPathName = "STUDIO500_EMULATOR";
    public const string FileDll = "Studio500Emulator.Ui.dll";
    public const string FileExe = "Studio500Emulator.Ui.exe";
    public const string FileApp = "Studio500Emulator.Ui";
    /// <summary>Tools subfolder that holds the emulator install (Studio500Emulator/...).</summary>
    public const string ToolsFolder = "Studio500Emulator";
    /// <summary>Old binary name from before the 2026-12-21 rename (transition fallback only).</summary>
    public const string LegacyFileDll = "Ml1100Emulator.Ui.dll";
    /// <summary>Old binary name from before the 2026-12-21 rename (transition fallback only).</summary>
    public const string LegacyFileExe = "Ml1100Emulator.Ui.exe";
    /// <summary>Old binary name from before the 2026-12-21 rename (transition fallback only).</summary>
    public const string LegacyFileApp = "Ml1100Emulator.Ui";
    /// <summary>Old Tools subfolder from before the 2026-12-21 rename (transition fallback only).</summary>
    public const string LegacyToolsFolder = "Ml1100Emulator";
    /// <summary>Environment variable naming the folder that holds the emulator install (Studio500Emulator/...).</summary>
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
    static readonly string[] LegacyBesideNames = [LegacyFileDll, LegacyFileExe, LegacyFileApp];

    /// <summary>
    /// Search paths after the STUDIO500_EMULATOR override, in order. Every
    /// Studio500Emulator location comes first (publish-linux before the matching
    /// src tree location); the old Ml1100Emulator locations follow as a transition fallback.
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
        AddPublishThenSrc(list, toolsRoot, ToolsFolder, "Studio500Emulator.Ui", FileDll);
        AddPublishThenSrc(list, DefaultToolsRoot(), ToolsFolder, "Studio500Emulator.Ui", FileDll);
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            // GitHub repo layout: studio-500/emulator next to studio-500/src.
            Add(repoRoot, "emulator", "publish-linux", FileDll);
            Add(repoRoot, "emulator", "src", "Studio500Emulator.Ui", "bin", "Release", "net10.0", FileDll);
        }
        // Transition fallback: installs still using the old Ml1100Emulator names.
        foreach (var p in SuiteLayout.Candidates(launcherDir, SuiteLayout.EmulatorFolder, LegacyFileApp))
            Add(p);
        if (!string.IsNullOrWhiteSpace(launcherDir))
        {
            foreach (var name in LegacyBesideNames)
                Add(launcherDir, name);
        }
        AddPublishThenSrc(list, toolsRoot, LegacyToolsFolder, "Ml1100Emulator.Ui", LegacyFileDll);
        AddPublishThenSrc(list, DefaultToolsRoot(), LegacyToolsFolder, "Ml1100Emulator.Ui", LegacyFileDll);
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            Add(repoRoot, "emulator", "publish-linux", LegacyFileDll);
            Add(repoRoot, "emulator", "src", "Ml1100Emulator.Ui", "bin", "Release", "net10.0", LegacyFileDll);
        }
        return Dedup(list);
    }

    static void AddPublishThenSrc(List<string> list, string? toolsRoot, string toolsFolder, string uiFolder, string fileDll)
    {
        if (string.IsNullOrWhiteSpace(toolsRoot)) return;
        try
        {
            list.Add(Path.GetFullPath(Path.Combine(toolsRoot, toolsFolder, "publish-linux", fileDll)));
            list.Add(Path.GetFullPath(Path.Combine(toolsRoot, toolsFolder, "src", uiFolder, "bin", "Release", "net10.0", fileDll)));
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
            if (src < 0 && p.Contains("/src/Studio500Emulator.Ui/", StringComparison.OrdinalIgnoreCase)
                && p.EndsWith(FileDll, StringComparison.OrdinalIgnoreCase))
                src = i;
        }
        return pub >= 0 && (src < 0 || pub < src);
    }
}
