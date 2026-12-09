// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Locate Studio 500 View (the HMI) and build its launch arguments.
// The HMI is a separate process. This file does not start it and does not
// talk to a PLC. Argument format is in one place so it can change with View.
using System.Diagnostics;
using System.Text;

namespace Studio500.Core.Studio;

public static class HmiLaunch
{
    public const string EnvPathName = "STUDIO500_HMI";
    /// <summary>View's folder in the release layout, beside the Launcher (View/Studio500.View).</summary>
    public const string ReleaseFolderName = "View";
    /// <summary>Install folder under ~/Bartlow used by View builds before the rename (still searched).</summary>
    public const string FolderName = Studio500.Core.LegacyNames.ViewInstallFolder;
    public const string ProjectsFolder = "projects";
    public const string EndpointArg = "--endpoint";
    public const string WindowArg = "--window";
    /// <summary>View (26 Nov 2026, 9:32 AM ET): --design --window opens the View Designer (editor), which never connects
    /// until Test Run (F5). --window alone opens the operator Run screen. Used for the offline launch.</summary>
    public const string DesignArg = "--design";
    public const string ProjectArg = "--project";
    public const string ResolveArg = "--resolve";
    public const int DefaultEnipPort = 44818;
    public const int Station1400EnipPort = 44838;
    public const int ForbiddenEnipPort = 44819;
    public const string EndpointHost = "127.0.0.1";
    public const int ForbiddenAdminPort = 17632;

    /// <summary>
    /// No loopback emulator is running. Since Launcher 1.1.6 this is a note, not a refusal: View opens offline
    /// with --design --window (and --project) and no --endpoint. Port 44818 is never assumed.
    /// </summary>
    public const string NoRunningEmulatorMessage =
        "No Studio 500 Emulator is running on loopback (127.0.0.1), so View opens offline in the Designer (--design --window, no --endpoint). The View tile does not assume port 44818.";

    /// <summary>Launcher 1.1.6: helper note under Default endpoint in New View Project. This field takes 127.0.0.1 only
    /// (TryParseEndpoint), so the note names the local emulator ports and does not offer a PLC address.</summary>
    public const string NewViewEndpointHelp =
        "Emulator address as IP:port. Use 127.0.0.1:44838 for the local station emulator (MicroLogix 1400 model, for example station A) or 127.0.0.1:44818 for the 1100 bench emulator. Only 127.0.0.1 is accepted here. When an emulator is running, the View tile connects to it instead.";

    /// <summary>Shown when more than one loopback emulator is up and the last one started by the Emulator tile is not among them.</summary>
    public const string AmbiguousEmulatorMessage =
        "More than one Studio 500 Emulator is running on loopback, and which one to use is not clear. Use the Emulator tile to start the one you want, or leave a single emulator running. Ports 44819 and 17632 are not used.";

    /// <summary>
    /// Executable base names, primary first. For each name the search tries the
    /// native apphost (or single-file), then .exe, then .dll (dotnet X.dll).
    /// Studio500.View first; the names View used before its rename follow, so an existing install is still found.
    /// </summary>
    public static readonly string[] ExecutableNames =
    [
        "Studio500.View",
        .. Studio500.Core.LegacyNames.ViewExecutableNames,
        "Studio500.Hmi",
    ];

    /// <summary>The View install folder under ~/Bartlow used before the rename, or under an explicit user-profile root (tests).</summary>
    public static string LegacyViewRoot(string? userProfile = null)
    {
        var home = UserProfile(userProfile);
        return Path.Combine(home, "Bartlow", FolderName);
    }

    public static string UserProfile(string? userProfile = null)
    {
        if (!string.IsNullOrWhiteSpace(userProfile)) return userProfile;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
            home = Environment.GetEnvironmentVariable("HOME") ?? "";
        return home;
    }

    /// <summary>File names searched in each folder, in order (apphost, .exe, .dll per base name).</summary>
    public static IReadOnlyList<string> CandidateFileNames()
    {
        var list = new List<string>(ExecutableNames.Length * 3);
        foreach (var name in ExecutableNames)
        {
            list.Add(name);
            list.Add(name + ".exe");
            list.Add(name + ".dll");
        }
        return list;
    }

    /// <summary>
    /// Folders searched after the STUDIO500_HMI override: View/ beside the launcher (release layout) first, then the
    /// older ~/Bartlow install folder with publish-linux/ and bin/ under it, then beside the launcher, then repo output.
    /// </summary>
    public static IReadOnlyList<string> SearchDirectories(string? userProfile = null, string? launcherDir = null, string? repoRoot = null)
    {
        var list = new List<string>();
        foreach (var d in SuiteLayout.Folders(launcherDir, ReleaseFolderName)) AddDir(list, d);
        var legacy = LegacyViewRoot(userProfile);
        AddDir(list, legacy);
        AddDir(list, Path.Combine(legacy, "publish-linux"));
        AddDir(list, Path.Combine(legacy, "bin"));
        if (!string.IsNullOrWhiteSpace(launcherDir)) AddDir(list, launcherDir);
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            foreach (var rel in new[]
            {
                "src/Studio500.Hmi.App/bin/Release/net10.0",
                "src/Studio500.Hmi.App/bin/Debug/net10.0",
                "src/Studio500.Hmi/bin/Release/net10.0",
                "src/Studio500.Hmi/bin/Debug/net10.0",
            })
                AddDir(list, Path.Combine(repoRoot, rel));
        }
        return list;
    }

    static void AddDir(List<string> list, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var full = Path.GetFullPath(path);
            if (!list.Exists(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase)))
                list.Add(full);
        }
        catch { /* skip bad path */ }
    }

    /// <summary>
    /// Resolve the HMI executable. envPath (or STUDIO500_HMI when envPath is null) wins
    /// when that file exists. Then View/ beside the launcher, the older install folder, beside the launcher, and repo output.
    /// </summary>
    public static string? FindHmi(string? envPath = null, string? userProfile = null, string? launcherDir = null, string? repoRoot = null, bool readEnv = true)
    {
        var env = envPath;
        if (env is null && readEnv)
        {
            var v = Environment.GetEnvironmentVariable(EnvPathName);
            env = string.IsNullOrWhiteSpace(v) ? null : v;
            // studio500-paths.json "hmiExecutable" when the environment variable is not set.
            if (env is null)
            {
                try { env = Studio500.Settings.StudioPaths.Get(Studio500.Settings.StudioPaths.HmiExecutable); }
                catch { env = null; }
            }
        }
        if (!string.IsNullOrWhiteSpace(env))
        {
            try
            {
                var full = Path.GetFullPath(env);
                if (File.Exists(full)) return full;
            }
            catch { /* skip bad override */ }
        }

        var names = CandidateFileNames();
        foreach (var dir in SearchDirectories(userProfile, launcherDir, repoRoot))
        {
            foreach (var name in names)
            {
                try
                {
                    var p = Path.GetFullPath(Path.Combine(dir, name));
                    if (File.Exists(p)) return p;
                }
                catch { /* skip */ }
            }
        }
        return null;
    }

    /// <summary>Tooltip text when the HMI is not installed, listing where it looked and the names.</summary>
    public static string NotInstalledTooltip(string? userProfile = null, string? launcherDir = null, string? repoRoot = null)
    {
        var legacy = LegacyViewRoot(userProfile);
        var sb = new StringBuilder();
        sb.Append(Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppHmi));
        sb.Append(": Not installed. Looked in: $");
        sb.Append(EnvPathName);
        if (!string.IsNullOrWhiteSpace(launcherDir))
        {
            sb.Append("; ");
            sb.Append(Path.Combine(launcherDir, ReleaseFolderName));
        }
        sb.Append("; ");
        sb.Append(legacy);
        sb.Append(" (and publish-linux/, bin/)");
        if (!string.IsNullOrWhiteSpace(launcherDir))
        {
            sb.Append("; beside the launcher (");
            sb.Append(launcherDir);
            sb.Append(')');
        }
        else sb.Append("; beside the launcher");
        sb.Append("; repo output.");
        sb.Append(" Names: ");
        sb.Append(string.Join(", ", ExecutableNames));
        sb.Append(" (apphost, .exe, .dll).");
        return sb.ToString();
    }

    public static bool LooksLike1766(string slcPath)
    {
        if (string.IsNullOrWhiteSpace(slcPath) || !File.Exists(slcPath)) return false;
        if (LogicProjectArchive.IsProjectPath(slcPath)) return LogicProjectArchive.LooksLike1766(slcPath);
        try
        {
            using var r = new StreamReader(slcPath);
            for (int i = 0; i < 80 && !r.EndOfStream; i++)
            {
                var line = r.ReadLine() ?? "";
                if (line.Contains("1766", StringComparison.Ordinal)) return true;
            }
        }
        catch { return false; }
        return false;
    }

    /// <summary>44818 by default, 44838 for a 1766 program. Never 44819.</summary>
    public static int EnipPortForProgram(string? programPath)
    {
        if (!string.IsNullOrWhiteSpace(programPath) && LooksLike1766(programPath))
            return Station1400EnipPort;
        return DefaultEnipPort;
    }

    /// <summary>The host:port value passed after --endpoint. Always 127.0.0.1, never 0.0.0.0, never port 44819.</summary>
    public static string EndpointValue(int port)
    {
        if (port == ForbiddenEnipPort || port == ForbiddenAdminPort)
            throw new ArgumentOutOfRangeException(nameof(port), "Ports 44819 and 17632 are not used.");
        if (port <= 0 || port > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "Invalid port.");
        return EndpointHost + ":" + port.ToString();
    }

    /// <summary>
    /// Station ids used to look up the legacy View projects folder/&lt;station&gt;.hmi.json.
    /// Same mapping as sim.json auto-load (SimStationFiles.StationId), plus BENCH_R0
    /// when the program name starts with BENCH_R0 (View's bench project name).
    /// </summary>
    public static IReadOnlyList<string> ProjectStationIds(string? programPath)
    {
        var ids = new List<string>();
        void Add(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            if (!ids.Exists(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase)))
                ids.Add(id);
        }
        Add(SimStationFiles.StationId(programPath));
        if (string.IsNullOrWhiteSpace(programPath)) return ids;
        var name = Path.GetFileName(programPath);
        if (name.EndsWith(".SLC", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".RSS", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(LogicProjectArchive.Extension, StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileNameWithoutExtension(name);
        if (name.StartsWith("BENCH_R0", StringComparison.OrdinalIgnoreCase))
            Add("BENCH_R0");
        Add(name);
        return ids;
    }

    /// <summary>
    /// The View project for a Logic program (Launcher 1.1.7, unified project folder layout, and).
    /// 1. Beside the program: &lt;dir&gt;/&lt;station&gt;.hmi.json for each ProjectStationIds id (for example
    ///    work/a station.hmi.json next to the .s5l), then any &lt;dir&gt;/*.hmi.json (ordinal name order).
    /// 2. Fallback (backward compatible): the legacy View projects folder/&lt;station&gt;.hmi.json.
    /// Read-only: only File.Exists and a directory listing; nothing is created, copied or changed.
    /// </summary>
    public static string? ExistingHmiProject(string? programPath, string? viewRoot = null)
    {
        if (string.IsNullOrWhiteSpace(programPath)) return null;
        if (BesideProgramHmiProject(programPath) is { } beside) return beside;
        var root = Path.Combine(viewRoot ?? LegacyViewRoot(), ProjectsFolder);
        foreach (var id in ProjectStationIds(programPath))
        {
            try
            {
                var p = Path.GetFullPath(Path.Combine(root, id + ".hmi.json"));
                if (File.Exists(p)) return p;
            }
            catch { /* skip */ }
        }
        return null;
    }

    /// <summary>A View project manifest in the program's own folder, or null (step 1 of ExistingHmiProject).</summary>
    public static string? BesideProgramHmiProject(string? programPath)
    {
        if (string.IsNullOrWhiteSpace(programPath)) return null;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(programPath));
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            foreach (var id in ProjectStationIds(programPath))
            {
                var p = Path.Combine(dir, id + ".hmi.json");
                if (File.Exists(p)) return p;
            }
            return Directory.EnumerateFiles(dir, "*.hmi.json", SearchOption.TopDirectoryOnly)
                .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>~/Bartlow/Projects: default location for new View projects and the View picker (Launcher 1.1.7).</summary>
    public static string BartlowProjectsRoot(string? userProfile = null) => Path.Combine(UserProfile(userProfile), "Bartlow", "Projects");

    /// <summary>Legacy View project folder the legacy View projects folder (still searched, never written).</summary>
    public static string LegacyViewProjectsFolder(string? userProfile = null) => Path.Combine(LegacyViewRoot(userProfile), ProjectsFolder);

    /// <summary>
    /// Folder the View project picker opens in (Launcher 1.1.7): the open or most recent Logic project's folder when it
    /// still exists, else ~/Bartlow/Projects when it exists, else the legacy the legacy View projects folder when it exists, else null.
    /// </summary>
    public static string? ViewPickerStartFolder(string? currentLogicProgram, string? userProfile = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(currentLogicProgram) && Path.GetDirectoryName(Path.GetFullPath(currentLogicProgram)) is { Length: > 0 } d && Directory.Exists(d))
                return d;
        }
        catch { }
        var projects = BartlowProjectsRoot(userProfile);
        if (Directory.Exists(projects)) return projects;
        var legacy = LegacyViewProjectsFolder(userProfile);
        return Directory.Exists(legacy) ? legacy : null;
    }

    /// <summary>Default endpoint offered by New View Project (Launcher 1.1.7): the local station emulator 127.0.0.1:44838.</summary>
    public static string NewViewDefaultEndpoint => EndpointHost + ":" + Station1400EnipPort;

    /// <summary>
    /// Launch arguments: --endpoint 127.0.0.1:&lt;port&gt; --window, and --project only when
    /// the legacy View projects folder/&lt;station&gt;.hmi.json exists for the open program.
    /// When <paramref name="runningEnipPort"/> is set (a live loopback emulator), that port
    /// is used instead of the port inferred from the open Logic program.
    /// </summary>
    public static List<string> BuildArguments(string? programPath, string? viewRoot = null, int? runningEnipPort = null)
    {
        int port = runningEnipPort ?? EnipPortForProgram(programPath);
        var args = new List<string> { EndpointArg, EndpointValue(port), WindowArg };
        var project = ExistingHmiProject(programPath, viewRoot);
        if (project is not null)
        {
            args.Add(ProjectArg);
            args.Add(project);
        }
        return args;
    }

    /// <summary>How the View tile starts View (Launcher 1.1.6).</summary>
    public enum ViewLaunchMode
    {
        /// <summary>One live loopback emulator was resolved: --endpoint 127.0.0.1:&lt;port&gt; --window [--project].</summary>
        Live,
        /// <summary>No loopback emulator is running: --design --window [--project], no --endpoint.</summary>
        Offline,
        /// <summary>Several non-standard loopback emulators and none picked: refuse with AmbiguousEmulatorMessage.</summary>
        Ambiguous,
    }

    /// <summary>Live when a port was picked, Offline when no emulator is listening, else Ambiguous.</summary>
    public static ViewLaunchMode DecideViewLaunch(int listeningEmulatorCount, int? pickedEnipPort) =>
        pickedEnipPort is not null ? ViewLaunchMode.Live
        : listeningEmulatorCount == 0 ? ViewLaunchMode.Offline
        : ViewLaunchMode.Ambiguous;

    /// <summary>Offline View launch for the open Logic program: --design --window, then --project when a matching View project exists. No --endpoint.</summary>
    public static List<string> BuildOfflineArguments(string? programPath, string? viewRoot = null)
    {
        var args = new List<string> { DesignArg, WindowArg };
        var project = ExistingHmiProject(programPath, viewRoot);
        if (project is not null)
        {
            args.Add(ProjectArg);
            args.Add(project);
        }
        return args;
    }

    /// <summary>Offline View launch for a chosen View project: --design --window --project &lt;path&gt;. No --endpoint, defaultEndpoint is not read.</summary>
    public static List<string> BuildOfflineArgumentsForProject(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            throw new ArgumentException("A View project path is required.");
        var full = Path.GetFullPath(projectPath);
        if (!File.Exists(full))
            throw new FileNotFoundException("View project not found", full);
        // Launcher 1.1.10: a compiled runtime (.s5r) runs in the panel, never with --design (View 0.3.12 refuses
        // --design with a .s5r). Everything else (.s5v, legacy .hmi.json) opens in the Designer.
        if (IsViewRuntime(full)) return new List<string> { WindowArg, ProjectArg, full };
        return new List<string> { DesignArg, WindowArg, ProjectArg, full };
    }

    // ---------------- Launcher 1.1.10: View argument contract ----------------
    // View 0.3.12 (Studio500.Hmi Program.cs): "--design [--project FILE.s5v|FILE.hmi.json|DIR] [--endpoint host:port]" for the
    // Designer, "[--project] FILE.s5r [--endpoint key|host:port] [--fullscreen|--window]" for the panel. Without --design a
    // .s5v is refused ("is a View project (the editable source) ... Open the .s5v with --design"); with --design a .s5r is
    // refused. Arguments may come in any order.

    /// <summary>True for a compiled View runtime (.s5r).</summary>
    public static bool IsViewRuntime(string? path) => path is not null && path.EndsWith(ViewRuntimeExtension, StringComparison.OrdinalIgnoreCase);
    /// <summary>True for a View project source (.s5v).</summary>
    public static bool IsViewSource(string? path) => path is not null && path.EndsWith(ViewNativeExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>View button at the top of the Launcher: the Designer start screen, no project.
    /// --design --window, plus --endpoint 127.0.0.1:&lt;port&gt; when one loopback emulator is running.</summary>
    public static List<string> BuildDesignerArguments(int? runningEnipPort = null)
    {
        var args = new List<string> { DesignArg, WindowArg };
        if (runningEnipPort is int port) { args.Add(EndpointArg); args.Add(EndpointValue(port)); }
        return args;
    }

    /// <summary>One place for every Launcher path that opens a View file (Recent Projects, Open, View project chooser,
    /// New Project): .s5v always gets --design, .s5r never does. Live adds --endpoint 127.0.0.1:&lt;port&gt;.</summary>
    public static List<string> ViewArgumentsForFile(string projectPath, int? runningEnipPort) =>
        runningEnipPort is int port ? BuildArgumentsForProject(projectPath, port) : BuildOfflineArgumentsForProject(projectPath);

    /// <summary>Most recently opened Logic program that still exists (.s5l project, .SLC or .RSS). Ignores pin order.</summary>
    public static string? CurrentLogicProgram(IEnumerable<RecentItem>? items = null)
    {
        var list = (items ?? RecentStore.Load())
            .OrderByDescending(i => i.OpenedUtc)
            .ToList();
        foreach (var item in list)
        {
            if (string.IsNullOrWhiteSpace(item.Path)) continue;
            bool logic = string.Equals(item.Kind, RecentKind.Logic, StringComparison.OrdinalIgnoreCase)
                || item.Path.EndsWith(".SLC", StringComparison.OrdinalIgnoreCase)
                || LogicProjectArchive.IsProjectPath(item.Path)
                || item.Path.EndsWith(".RSS", StringComparison.OrdinalIgnoreCase);
            if (!logic) continue;
            try
            {
                var full = Path.GetFullPath(item.Path);
                if (File.Exists(full)) return full;
            }
            catch { /* skip */ }
        }
        return null;
    }

    /// <summary>Run the HMI with --resolve and return the version= value, or null.</summary>
    public static string? TryReadVersion(string hmiPath, int timeoutMs = 2000)
    {
        if (string.IsNullOrWhiteSpace(hmiPath) || !File.Exists(hmiPath)) return null;
        try
        {
            var (file, args) = CommandFor(hmiPath, [ResolveArg]);
            var psi = new ProcessStartInfo
            {
                FileName = file,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(hmiPath) ?? Environment.CurrentDirectory
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return null;
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return null;
            }
            if (p.ExitCode != 0) return null;
            var output = p.StandardOutput.ReadToEnd();
            foreach (var line in output.Split('\n'))
            {
                var t = line.Trim();
                if (t.StartsWith("version=", StringComparison.OrdinalIgnoreCase) && t.Length > "version=".Length)
                    return t["version=".Length..].Trim();
            }
        }
        catch { return null; }
        return null;
    }

    public static (string File, List<string> Args) CommandFor(string path, IEnumerable<string> args)
    {
        path = SuiteLayout.PreferAppHost(path);
        var list = new List<string>();
        if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            list.Add(path);
            list.AddRange(args);
            return (DotnetPath(), list);
        }
        list.AddRange(args);
        return (path, list);
    }

    static string DotnetPath()
    {
        var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(root))
        {
            var unix = Path.Combine(root, "dotnet");
            var win = Path.Combine(root, "dotnet.exe");
            if (File.Exists(win)) return win;
            if (File.Exists(unix)) return unix;
        }
        return "dotnet";
    }

    public const string ViewProjectFormat = Studio500.Core.LegacyNames.ViewProjectFormatPrefix + "1";

    /// <summary>
    /// Launch arguments for a chosen View project: --endpoint 127.0.0.1:&lt;port&gt; --window --project &lt;path&gt;.
    /// When <paramref name="runningEnipPort"/> is set, that live loopback emulator port is used.
    /// Otherwise the port comes from defaultEndpoint in the .hmi.json when it is a valid 127.0.0.1 address
    /// (never 0.0.0.0, never port 44819 or 17632). Otherwise 44818. StartHmiProject does not use this
    /// fallback: with no emulator running it calls BuildOfflineArgumentsForProject (no --endpoint).
    /// </summary>
    public static List<string> BuildArgumentsForProject(string projectPath, int? runningEnipPort = null)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            throw new ArgumentException("A View project path is required.");
        var full = Path.GetFullPath(projectPath);
        if (!File.Exists(full))
            throw new FileNotFoundException("View project not found", full);
        int port = DefaultEnipPort;
        var ep = runningEnipPort is null ? ReadDefaultEndpoint(full) : null;
        if (ep is not null && TryParseEndpoint(ep, out var parsed))
            port = parsed;
        if (runningEnipPort is int live)
            port = live;
        // Launcher 1.1.10: a .s5v is the editable source and opens only in the Designer (--design), online too.
        if (IsViewSource(full)) return new List<string> { DesignArg, WindowArg, EndpointArg, EndpointValue(port), ProjectArg, full };
        var args = new List<string> { EndpointArg, EndpointValue(port), WindowArg, ProjectArg, full };
        return args;
    }

    /// <summary>
    /// Pick the EtherNet/IP port of a live loopback emulator. lastStartedByLauncher wins when it is
    /// still listening. Otherwise a 1766 station emulator on 44838, then the default 44818, then a
    /// single other loopback port. Returns null when none are up, or when several non-standard
    /// ports are up and lastStartedByLauncher is not among them. Never returns 44819 or 17632.
    /// </summary>
    public static int? PickLiveEmulatorEnipPort(IEnumerable<int> listeningEnipPorts, int? lastStartedByLauncher = null)
    {
        var ports = new List<int>();
        foreach (var p in listeningEnipPorts)
        {
            if (p <= 0 || p > 65535) continue;
            if (p == ForbiddenEnipPort || p == ForbiddenAdminPort) continue;
            if (!ports.Contains(p)) ports.Add(p);
        }
        if (ports.Count == 0) return null;
        if (lastStartedByLauncher is int last && ports.Contains(last)) return last;
        if (ports.Contains(Station1400EnipPort)) return Station1400EnipPort;
        if (ports.Contains(DefaultEnipPort)) return DefaultEnipPort;
        if (ports.Count == 1) return ports[0];
        return null;
    }

    public static string? ReadDefaultEndpoint(string projectPath)
    {
        try
        {
            // A native .s5v (S5BIN v1 kind 3) carries the endpoint in its manifest.json entry.
            var text = Studio500.IO.S5Bin.HasMagic(projectPath)
                ? System.Text.Encoding.UTF8.GetString(Studio500.IO.S5Bin.Read(projectPath, Studio500.IO.S5Kind.View).Get("manifest.json") ?? Array.Empty<byte>())
                : File.ReadAllText(projectPath);
            using var doc = System.Text.Json.JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("defaultEndpoint", out var el))
                return el.GetString();
        }
        catch { }
        return null;
    }

    public static bool TryParseEndpoint(string value, out int port)
    {
        port = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var t = value.Trim();
        if (t.Contains("0.0.0.0", StringComparison.Ordinal)) return false;
        var parts = t.Split(':');
        if (parts.Length != 2) return false;
        if (!string.Equals(parts[0], EndpointHost, StringComparison.Ordinal)) return false;
        if (!int.TryParse(parts[1], out var p) || p <= 0 || p > 65535) return false;
        if (p == ForbiddenEnipPort || p == ForbiddenAdminPort) return false;
        port = p;
        return true;
    }

    /// <summary>Note written into a new View project's manifest (View's skeleton).</summary>
    public const string NewViewProjectNote = "Created in Studio 500 Launcher.";

    /// <summary>
    /// Placeholder real-PLC endpoint in a new View project's station.json (View's skeleton). It is written
    /// blocked: allowRealPlc false and readOnly true, and the label says it is always refused. Studio 500 never contacts
    /// it when the address is on the Exclude List (blockIps in plc-access.json), which PlcContactGuard refuses in
    /// every Logic and Launcher path. The hosts come from hmiBlockedRealPlcHosts in plc-access.json; shipped default
    /// is empty, and then no placeholder endpoint is written.
    /// </summary>
    public static string[] BlockedRealPlcHosts => Studio500.Core.Plc.PlcAccessSettings.HmiBlockedRealPlcHosts;
    /// <summary>Endpoint display name, written as endpoints.&lt;key&gt;.name (Launcher 1.1.8, View's schema note; 1.1.7 wrote "label").</summary>
    public static string BlockedRealPlcLabel(string host) => "Real MicroLogix 1400 (BLOCKED: " + host + " is always refused)";

    /// <summary>endpoints of a new View project: the two loopback emulator endpoints, plus one blocked placeholder
    /// "plc", "plc2", ... for each hmiBlockedRealPlcHosts entry in plc-access.json (none by default).</summary>
    static System.Text.Json.Nodes.JsonObject NewViewEndpoints(Func<string, string, int, bool, System.Text.Json.Nodes.JsonObject> ep, int port)
    {
        var eps = new System.Text.Json.Nodes.JsonObject
        {
            ["emulator"] = ep("Studio 500 emulator (loopback)", EndpointHost, port, false),
            ["sim"] = ep("Studio 500 emulator with Machine Sim loaded (loopback)", EndpointHost, port, false),
        };
        int i = 0;
        foreach (var host in BlockedRealPlcHosts)
        {
            i++;
            eps[i == 1 ? "plc" : "plc" + i] = ep(BlockedRealPlcLabel(host), host, 44818, true);
        }
        return eps;
    }

    /// <summary>Entries of a new View project's S5BIN payload (spec 5.3), Launcher 1.1.9.</summary>
    public static IReadOnlyList<string> NewViewProjectLayout(string name) => new[]
    {
        "manifest.json", "station.json", "tags.json", "alarms.json", "users.json", "screens/10-overview.json",
    };

    public const string ViewNativeExtension = ".s5v";
    public const string ViewRuntimeExtension = ".s5r";

    /// <summary>
    /// Create a new View project (Launcher 1.1.9, spec studio500-container-and-layout-spec.md 5.3 and
    /// 6): &lt;machine&gt;/View/&lt;name&gt;.s5v, one S5BIN v1 file (kind 3) holding View's exact View skeleton: manifest.json
    /// (format View project format 1, folder "."), station.json, tags.json [], alarms.json [], users.json [] and
    /// screens/10-overview.json. No NAME.hmi.json + NAME/ sidecar pair is written any more. The machine skeleton
    /// (original, Logic, Sim, View, Runtime, Exports) is created when missing. Does not invent tags, alarms or users.
    /// The emulator host is always 127.0.0.1; 0.0.0.0, 44819 and 17632 are refused. Never overwrites an existing .s5v.
    /// </summary>
    public static string CreateViewProject(string name, string machineDir, string? station, string endpoint)
    {
        name = (name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Enter a project name.");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/') || name.Contains('\\') || name is "." or "..")
            throw new ArgumentException("The project name is not a valid file name.");
        if (string.IsNullOrWhiteSpace(machineDir))
            throw new ArgumentException("Enter a customer and machine.");
        var machine = Path.GetFullPath(machineDir.Trim());
        if (!TryParseEndpoint((endpoint ?? "").Trim(), out var port))
            throw new ArgumentException("The default endpoint must be 127.0.0.1:<port>. Port 44819 and 0.0.0.0 are not used.");
        var dest = Path.Combine(machine, ProjectLayout.View, name + ViewNativeExtension);
        if (Studio500.IO.S5Bin.RefuseWrite(dest) is string refused) throw new InvalidOperationException(refused);
        if (File.Exists(dest))
            throw new InvalidOperationException("A View project already exists at " + dest);
        var entries = NewViewProjectEntries(name, station, port);
        ProjectLayout.EnsureSkeleton(machine);
        return Studio500.IO.S5Bin.Write(dest, Studio500.IO.S5Kind.View, entries);
    }

    /// <summary>The S5PAY entries of a new View project (View's skeleton). manifest.json folder is "." (spec 5.3).</summary>
    public static List<(string Name, byte[] Content)> NewViewProjectEntries(string name, string? station, int port)
    {
        var id = string.IsNullOrWhiteSpace(station) ? name : station.Trim();
        var opts = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
        byte[] J(System.Text.Json.Nodes.JsonNode n) => System.Text.Encoding.UTF8.GetBytes(n.ToJsonString(opts) + "\n");

        var manifest = new System.Text.Json.Nodes.JsonObject
        {
            ["format"] = ViewProjectFormat,
            ["station"] = id,
            ["title"] = name,
            ["folder"] = ".",
            ["defaultEndpoint"] = EndpointHost + ":" + port,
            ["note"] = NewViewProjectNote,
            ["projectVersion"] = 1,
        };
        System.Text.Json.Nodes.JsonObject Ep(string label, string host, int p, bool readOnly) => new()
        {
            ["name"] = label, ["host"] = host, ["port"] = p, ["timeoutMs"] = 1500, ["allowRealPlc"] = false, ["readOnly"] = readOnly,
        };
        var stationJson = new System.Text.Json.Nodes.JsonObject
        {
            ["station"] = id,
            ["title"] = name,
            ["programFile"] = "",
            ["processorType"] = "MicroLogix 1400",
            ["endpoints"] = NewViewEndpoints(Ep, port),
            ["activeEndpoint"] = "emulator",
            ["pollMs"] = 250,
            ["autoLogoutMinutes"] = 10,
            ["homeScreen"] = "overview",
            ["navBar"] = new System.Text.Json.Nodes.JsonArray("overview"),
            ["roles"] = new System.Text.Json.Nodes.JsonArray(
                new System.Text.Json.Nodes.JsonObject { ["level"] = 0, ["name"] = "View" },
                new System.Text.Json.Nodes.JsonObject { ["level"] = 1, ["name"] = "Operator" },
                new System.Text.Json.Nodes.JsonObject { ["level"] = 2, ["name"] = "Maintenance" },
                new System.Text.Json.Nodes.JsonObject { ["level"] = 3, ["name"] = "Engineer" }),
            ["neverWrite"] = new System.Text.Json.Nodes.JsonArray("B3:0/5"),
            ["writableFiles"] = new System.Text.Json.Nodes.JsonArray("B", "N"),
        };
        var overview = new System.Text.Json.Nodes.JsonObject { ["id"] = "overview", ["title"] = "OVERVIEW", ["objects"] = new System.Text.Json.Nodes.JsonArray() };
        var empty = System.Text.Encoding.UTF8.GetBytes("[]\n");
        return new List<(string, byte[])>
        {
            ("manifest.json", J(manifest)), ("station.json", J(stationJson)), ("tags.json", empty), ("alarms.json", empty),
            ("users.json", empty), ("screens/10-overview.json", J(overview)),
        };
    }

    /// <summary>First Studio 500 View build that opens S5BIN v1 .s5v projects (View's side of the spec). Older View builds
    /// (0.3.11.x on Mint, 26 Nov 2026) open only .hmi.json projects.</summary>
    public static readonly Version FirstViewWithS5v = new(0, 3, 12);

    /// <summary>True when the installed View's --resolve version (for example "0.3.11.3+da60627") is at least 0.3.12.</summary>
    public static bool ViewOpensS5v(string? viewVersion)
    {
        if (string.IsNullOrWhiteSpace(viewVersion)) return false;
        var v = viewVersion.Trim();
        int cut = v.IndexOfAny(['+', '-', ' ']);
        if (cut > 0) v = v[..cut];
        return Version.TryParse(v, out var ver) && ver >= FirstViewWithS5v;
    }

    /// <summary>Message when the installed View cannot open a .s5v yet (nothing is started).</summary>
    public static string ViewNeedsS5vMessage(string path, string? viewVersion) =>
        "The View project " + path + " is a Studio 500 binary file (.s5v, S5BIN v1). Studio 500 View " + (viewVersion ?? "on this computer")
        + " opens .hmi.json projects only, so it was not started. The .s5v opens once the View build with S5BIN v1 support (0.3.12 or later) is installed.";

    /// <summary>Message for a compiled runtime (.s5r): read-only, for the panel; Designer does not edit it (spec 5.4).</summary>
    public const string RuntimeNotEditableMessage = "A .s5r is a compiled View runtime for the panel. It is read-only and is not opened for editing; open the View project (.s5v) in View/.";
    /// <summary>Launcher 1.1.10: a .s5r opens in the View runtime panel (no --design).</summary>
    public const string RuntimeOpensInPanel = "A .s5r is a compiled View runtime. The Launcher runs it in the View panel (Runtime, not the Designer).";
}
