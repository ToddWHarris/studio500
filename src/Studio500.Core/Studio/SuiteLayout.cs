// Copyright (c) Bartlow Enterprises Ltd.
// Release layout: the Launcher at the top of the unzipped folder and one subfolder per app beside it:
//   Studio500.Launcher(.exe)   Logic/Studio500.Desktop(.exe)   Emulator/Studio500Emulator.Ui(.exe)
//   Server/Studio500.Server(.exe) + Studio500.Server.Tray(.exe)   View/Studio500.View(.exe)
// Each app is a self-contained publish, so it is started by its own executable (apphost), not by "dotnet x.dll".
// Apps in a subfolder find each other through the parent folder. A source build (bin/Release/net10.0) still works:
// the old beside-the-Launcher and repository paths are searched after these.
using System.Text.RegularExpressions;

namespace Studio500.Core.Studio;

public static class SuiteLayout
{
    public const string LogicFolder = "Logic";
    public const string EmulatorFolder = "Emulator";
    public const string ServerFolder = "Server";
    public const string ViewFolder = "View";

    /// <summary>Executable file names for an app, this platform's form first, then the .dll (source builds).</summary>
    public static string[] FileNames(string appName) =>
        OperatingSystem.IsWindows()
            ? [appName + ".exe", appName + ".dll", appName]
            : [appName, appName + ".exe", appName + ".dll"];

    /// <summary>The app's release subfolders as seen from <paramref name="baseDir"/>: baseDir/sub (the Launcher at the
    /// top) and ../sub (another app in its own subfolder).</summary>
    public static IEnumerable<string> Folders(string? baseDir, string sub)
    {
        if (string.IsNullOrWhiteSpace(baseDir)) yield break;
        var trimmed = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        yield return Path.Combine(trimmed, sub);
        var parent = Path.GetDirectoryName(trimmed);
        if (!string.IsNullOrEmpty(parent)) yield return Path.Combine(parent, sub);
    }

    /// <summary>Candidate files for <paramref name="appName"/> in its release subfolder, seen from baseDir.</summary>
    public static List<string> Candidates(string? baseDir, string sub, string appName)
    {
        var list = new List<string>();
        foreach (var dir in Folders(baseDir, sub))
            foreach (var name in FileNames(appName))
                list.Add(Path.Combine(dir, name));
        return list;
    }

    /// <summary>The Launcher seen from an app in its own subfolder (the parent folder), or beside it.</summary>
    public static List<string> LauncherCandidates(string? baseDir)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(baseDir)) return list;
        var trimmed = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var dir in new[] { trimmed, Path.GetDirectoryName(trimmed) })
            if (!string.IsNullOrEmpty(dir))
                foreach (var name in FileNames("Studio500.Launcher"))
                    list.Add(Path.Combine(dir, name));
        return list;
    }

    /// <summary>For a .dll of a self-contained publish (its runtimeconfig lists includedFrameworks) return the apphost
    /// beside it when present, so the app starts without an installed .NET. Otherwise the path unchanged.</summary>
    public static string PreferAppHost(string path)
    {
        if (!path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return path;
        try
        {
            var stem = path[..^4];
            var rc = stem + ".runtimeconfig.json";
            if (!File.Exists(rc) || !File.ReadAllText(rc).Contains("\"includedFrameworks\"", StringComparison.Ordinal)) return path;
            foreach (var host in OperatingSystem.IsWindows() ? new[] { stem + ".exe" } : new[] { stem })
                if (File.Exists(host)) return host;
        }
        catch { /* keep the .dll */ }
        return path;
    }

    /// <summary>True when a process command line runs <paramref name="appName"/> as name.dll, name.exe or the apphost.</summary>
    public static bool CommandRuns(string? cmd, string appName)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return false;
        if (cmd.Contains(appName + ".dll", StringComparison.OrdinalIgnoreCase) || cmd.Contains(appName + ".exe", StringComparison.OrdinalIgnoreCase))
            return true;
        return Regex.IsMatch(cmd, @"(^|[\s/\\""])" + Regex.Escape(appName) + @"(\s|""|$)", RegexOptions.IgnoreCase);
    }
}
