// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Locate and start Studio 500 Logic, Admin Settings, Server, and Emulator as separate
// processes so the launcher can stay open. Works on Linux and Windows.
// Single-instance: if a tool is already running, reuse it and never kill it.
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using Studio500.Core.Studio;

namespace Studio500.Launcher;

public readonly record struct LaunchResult(bool AlreadyRunning, string Message, int? Pid, bool Failed = false, string? Notice = null)
{
    public static LaunchResult Started(int? pid = null) => new(false, "", pid);
    /// <summary>Started, with something the user should be told (shown in a message box).</summary>
    public static LaunchResult StartedWithNotice(string notice, int? pid = null) => new(false, "", pid, false, notice);
    public static LaunchResult Already(string message, int? pid = null) => new(true, message, pid);
    public static LaunchResult FailedStart(string message) => new(false, message, null, true);
}

static class SuiteLaunch
{
    public const int ServerBenchPort = 4840;
    public const int ServerEmulatorPort = 4841;
    public const int EmulatorEnipPort = 44818;
    public const int EmulatorAdminPort = 17631;
    /// <summary>Ports for a 1766 station run from a box copy. Never 44819 / 17632.</summary>
    public const int Station1400EnipPort = 44838;
    public const int Station1400AdminPort = 17651;

    /// <summary>ENIP port of the emulator last started by the Emulator tile (StartEmulator or StartEmulatorForProgram). Null until one is started in this process.</summary>
    public static int? LastStartedEmulatorEnipPort { get; private set; }

    public static LaunchResult StartLogic(string? path = null)
    {
        if (FindProcessPid("Studio500.Desktop.dll", excludeFlags: LogicExcluded) is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.Logic, pid);
            return LaunchResult.Already("Studio 500 Logic already running (pid " + pid + ")", pid);
        }
        var app = Require(FindDesktop(), "Studio 500 Logic");
        // Launcher 1.1.9: the pid lets the Launcher hand focus to the new Logic window (LaunchFocus).
        int? started = string.IsNullOrWhiteSpace(path) ? StartChild(ChildPorts.Logic, app) : StartChild(ChildPorts.Logic, app, "--ladder", path);
        return LaunchResult.Started(started);
    }

    public static LaunchResult StartLogicUpload()
    {
        if (FindProcessPid("Studio500.Desktop.dll", excludeFlags: LogicExcluded) is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.Logic, pid);
            return LaunchResult.Already("Studio 500 Logic already running (pid " + pid + ")", pid);
        }
        var app = Require(FindDesktop(), "Studio 500 Logic");
        StartChild(ChildPorts.Logic, app, "--upload");
        return LaunchResult.Started();
    }

    /// <summary>
    /// Print desktop=, server=, emulator= and hmi= as resolved from the Release output layout with
    /// STUDIO500_LOGIC, STUDIO500_SERVER, STUDIO500_EMULATOR and STUDIO500_HMI unset.
    /// Returns 0 only when the existing three (desktop, server, emulator) exist. A missing HMI does not fail the exit code.
    /// </summary>
    public static int PrintResolve()
    {
        var saved = new Dictionary<string, string?>();
        foreach (var name in new[] { "STUDIO500_LOGIC", "STUDIO500_SERVER", "STUDIO500_EMULATOR", "STUDIO500_HMI" })
        {
            saved[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
        }
        try
        {
            var desktop = FindDesktop();
            var server = FindServer();
            var emulator = FindEmulator();
            var hmi = FindHmi();
            Console.WriteLine("desktop=" + (desktop ?? ""));
            Console.WriteLine("server=" + (server ?? ""));
            Console.WriteLine("emulator=" + (emulator ?? ""));
            Console.WriteLine("hmi=" + (hmi ?? ""));
            bool ok = desktop is not null && server is not null && emulator is not null;
            return ok ? 0 : 1;
        }
        finally
        {
            foreach (var kv in saved)
                Environment.SetEnvironmentVariable(kv.Key, kv.Value);
        }
    }

    /// <summary>Desktop flags that mean the process is not Logic (Admin Settings, the old --setup, the I/O sim panel).</summary>
    static readonly string[] LogicExcluded = { "--admin", "--setup", "--io-sim" };

    /// <summary>Admin Settings (users, Topics, server settings). Setup is retired; this opens the same config file. A .json path is opened when given.</summary>
    public static LaunchResult StartAdmin(string? path = null)
    {
        if (FindProcessPid("Studio500.Desktop.dll", requireFlags: new[] { "--admin", "--setup" }) is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.Admin, pid);
            return LaunchResult.Already("Studio 500 Admin Settings already running (pid " + pid + ")", pid);
        }
        var app = Require(FindDesktop(), "Studio 500 Admin Settings");
        if (string.IsNullOrWhiteSpace(path)) StartChild(ChildPorts.Admin, app, "--admin");
        else StartChild(ChildPorts.Admin, app, "--admin", path);
        return LaunchResult.Started();
    }

    /// <summary>The Emulator's I/O sim panel (loopback OPC UA panel). Lives under the Emulator tile since Dec 2026.</summary>
    public static LaunchResult StartIoSim(string? path = null)
    {
        if (FindProcessPid("Studio500.Desktop.dll", requireFlags: new[] { "--io-sim" }) is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.IoSim, pid);
            return LaunchResult.Already("Studio 500 I/O Sim Panel already running (pid " + pid + ")", pid);
        }
        var app = Require(FindDesktop(), "Studio 500 I/O Sim Panel");
        if (string.IsNullOrWhiteSpace(path)) StartChild(ChildPorts.IoSim, app, "--io-sim");
        else StartChild(ChildPorts.IoSim, app, "--io-sim", path);
        return LaunchResult.Started();
    }

    public static LaunchResult StartServer()
    {
        var existing = FindExistingServer();
        if (existing is not null)
            return LaunchResult.Already(existing.Value.Message, existing.Value.Pid);
        var app = Require(FindServer(), "Studio 500 Server");
        var pid = StartApp(app, true, "studio500-server", ServerTraySupport.NoTrayFlag);
        ServerTraySupport.EnsureStatusWindow();
        return LaunchResult.Started(pid);
    }

    /// <summary>Launcher 1.1.15: the Server tile opens the RSLinx-style status window. Does not start the headless Server
    /// and does not start a second status window if one is already open (it is raised instead).</summary>
    public static LaunchResult OpenServerStatus()
    {
        int? existing = FindProcessPid("Studio500.Server.Tray.dll")
            ?? FindProcessPid("Studio500.Server.Tray.exe")
            ?? FindProcessPid("Studio500.Server.Tray")
            ?? ServerTraySupport.ExistingUiPid();
        if (existing is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.Server, pid);
            ServerTraySupport.RequestRaise();
            RaiseStartedApp(pid, 2000);
            return LaunchResult.Started(pid);
        }
        var tray = ServerTraySupport.FindTrayDll() ?? Require(null, "Studio 500 Server status");
        var started = StartChild(ChildPorts.Server, tray);
        if (started is int p)
        {
            RaiseStartedApp(p, 3000);
            return LaunchResult.Started(p);
        }
        return LaunchResult.FailedStart("Could not open the Studio 500 Server status window.");
    }

    public static LaunchResult StartEmulator()
    {
        var existing = FindExistingEmulator();
        if (existing is not null)
        {
            ChildPorts.AlreadyRunning(ChildPorts.Emulator, existing.Value.Pid);
            return LaunchResult.Already(existing.Value.Message, existing.Value.Pid);
        }
        var app = Require(FindEmulator(), "Studio 500 Emulator");
        StartChild(ChildPorts.Emulator, app);
        LastStartedEmulatorEnipPort = EmulatorEnipPort;
        return LaunchResult.Started();
    }

    /// <summary>
    /// If the most recently opened Logic program is a 1766 station program, start that
    /// instance on 44838 / 17651 (StartEmulatorForProgram). Otherwise start the default
    /// 44818 / 17631 emulator, which stays BENCH_R0.
    /// </summary>
    public static LaunchResult StartEmulatorForCurrentProgram()
    {
        var program = HmiLaunch.CurrentLogicProgram();
        if (program is not null && HmiLaunch.LooksLike1766(program))
            return StartEmulatorForProgram(program);
        return StartEmulator();
    }

    public static string? FindHmi() =>
        HmiLaunch.FindHmi(launcherDir: AppContext.BaseDirectory, repoRoot: RepoRoot());

    public static LaunchResult StartHmi(string? programPath = null)
    {
        if (FindHmiProcessPid() is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.View, pid);
            return LaunchResult.Already("Studio 500 HMI already running (pid " + pid + ")", pid);
        }
        var app = FindHmi() ?? throw new FileNotFoundException(
            "Studio 500 HMI (View) was not found. It ships in the View folder beside the Launcher (or build view/ in a source clone), set STUDIO500_HMI, or set \"hmiExecutable\" in studio500-paths.json.");
        var mode = ResolveViewLaunch(out var port, out var why);
        if (mode == HmiLaunch.ViewLaunchMode.Ambiguous)
            return LaunchResult.FailedStart(why ?? HmiLaunch.AmbiguousEmulatorMessage);
        var program = programPath ?? HmiLaunch.CurrentLogicProgram();
        var args = mode == HmiLaunch.ViewLaunchMode.Live
            ? HmiLaunch.BuildArguments(program, runningEnipPort: port)
            : HmiLaunch.BuildOfflineArguments(program);
        var err = StartAndWatch(app, ViewChildArgs(app, args.ToArray()), TimeSpan.FromMilliseconds(2500), out var startedPid);
        ChildPorts.Started(ChildPorts.View, startedPid);
        if (err is not null)
            return LaunchResult.FailedStart(err);
        return LaunchResult.Started(startedPid);
    }

    /// <summary>Launcher 1.1.10: the View button at the top of the Launcher opens the View Designer start screen
    /// directly, like Logic without a file: --design --window, no --project, plus --endpoint 127.0.0.1:&lt;port&gt; when one
    /// loopback emulator is running. Several non-standard emulators and none picked: refused (AmbiguousEmulatorMessage).</summary>
    public static LaunchResult StartViewDesigner()
    {
        if (FindHmiProcessPid() is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.View, pid);
            return LaunchResult.Already("Studio 500 View already running (pid " + pid + ")", pid);
        }
        var app = FindHmi() ?? throw new FileNotFoundException(
            "Studio 500 View was not found. It ships in the View folder beside the Launcher (or build view/ in a source clone), set STUDIO500_HMI, or set \"hmiExecutable\" in studio500-paths.json.");
        var mode = ResolveViewLaunch(out var port, out var why);
        if (mode == HmiLaunch.ViewLaunchMode.Ambiguous)
            return LaunchResult.FailedStart(why ?? HmiLaunch.AmbiguousEmulatorMessage);
        var args = HmiLaunch.BuildDesignerArguments(mode == HmiLaunch.ViewLaunchMode.Live ? port : null);
        var err = StartAndWatch(app, ViewChildArgs(app, args.ToArray()), TimeSpan.FromMilliseconds(2500), out var startedPid);
        ChildPorts.Started(ChildPorts.View, startedPid);
        if (err is not null)
            return LaunchResult.FailedStart(err);
        return LaunchResult.Started(startedPid);
    }

    /// <summary>Start the View app with an explicit --project path. Does not auto-pick a default project.</summary>
    public static LaunchResult StartHmiProject(string projectPath)
    {
        if (FindHmiProcessPid() is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.View, pid);
            return LaunchResult.Already("Studio 500 View already running (pid " + pid + ")", pid);
        }
        var app = FindHmi() ?? throw new FileNotFoundException(
            "Studio 500 View was not found. It ships in the View folder beside the Launcher (or build view/ in a source clone), set STUDIO500_HMI, or set \"hmiExecutable\" in studio500-paths.json.");
        var mode = ResolveViewLaunch(out var port, out var why);
        if (mode == HmiLaunch.ViewLaunchMode.Ambiguous)
            return LaunchResult.FailedStart(why ?? HmiLaunch.AmbiguousEmulatorMessage);
        var args = mode == HmiLaunch.ViewLaunchMode.Live
            ? HmiLaunch.BuildArgumentsForProject(projectPath, runningEnipPort: port)
            : HmiLaunch.BuildOfflineArgumentsForProject(projectPath);
        var err = StartAndWatch(app, ViewChildArgs(app, args.ToArray()), TimeSpan.FromMilliseconds(2500), out var startedPid);
        ChildPorts.Started(ChildPorts.View, startedPid);
        if (err is not null)
            return LaunchResult.FailedStart(err);
        return LaunchResult.Started(startedPid);
    }

    /// <summary>
    /// Launcher 1.1.6: Machine Sim arguments for a Logic program. The sim is the station's &lt;station&gt;.s5s beside it
    /// when one exists (else Machine Sim opens a new one), the I/O layout is &lt;station&gt;-io-config.json when present,
    /// and the catalog is 1766-L32BWA for a 1766 program (else Machine Sim reads it from the project).
    /// </summary>
    public static (string? Sim, string Slc, string? Io, string? Catalog) MachineSimArgsForProgram(string programPath)
    {
        var full = Path.GetFullPath(programPath);
        var sim = SimStationFiles.ExistingDefaultSim(full);
        var io = SimStationFiles.IoConfigPath(full);
        string? cat = HmiLaunch.LooksLike1766(full) ? "1766-L32BWA" : null;
        return (sim, full, io, cat);
    }

    /// <summary>Admin port for Machine Sim's Operator Station (rule: MachineSimPorts.Decide). The running emulator's actual
    /// admin port, 17651 for a 1766 program, 17631 when none is running; never left to Machine Sim's built-in default.</summary>
    public static MachineSimPortDecision MachineSimAdminPort(string? programPath)
    {
        List<LiveEmulator> live = [];
        try { live = ListLiveLoopbackEmulators(); } catch { }
        bool is1766 = programPath is not null && File.Exists(programPath) && !SimStationFiles.IsSimPath(programPath) && HmiLaunch.LooksLike1766(programPath);
        return MachineSimPorts.Decide(live, LastStartedEmulatorEnipPort, is1766);
    }

    /// <summary>Open Machine Sim on a .s5s (or an older .sim.json), with optional --ladder and --io-config / --catalog.</summary>
    public static LaunchResult StartMachineSim(string? simPath, string? slc = null, string? ioConfig = null, string? catalog = null)
    {
        var app = Require(FindDesktop(), "Studio 500 Logic");
        var args = new List<string> { "--machine-sim" };
        // Operator Station talks to the running emulator's actual admin port, or the one the Emulator tile will start on.
        // --admin-port is always passed, so Machine Sim never falls back to its own 17631 for an emulator that is not there.
        var portPlan = MachineSimAdminPort(slc ?? simPath);
        if (portPlan.Refuse) return LaunchResult.FailedStart(portPlan.Notice ?? HmiLaunch.AmbiguousEmulatorMessage);
        if (portPlan.AdminPort is int ap) { args.Add("--admin-port"); args.Add(ap.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        if (!string.IsNullOrWhiteSpace(simPath)) args.Add(simPath);
        if (!string.IsNullOrWhiteSpace(catalog)) { args.Add("--catalog"); args.Add(catalog); }
        if (!string.IsNullOrWhiteSpace(ioConfig)) { args.Add("--io-config"); args.Add(ioConfig); }
        if (!string.IsNullOrWhiteSpace(slc)) { args.Add("--ladder"); args.Add(slc); }
        StartChild(ChildPorts.MachineSim, app, args.ToArray());
        return portPlan.Notice is { Length: > 0 } n ? LaunchResult.StartedWithNotice(n) : LaunchResult.Started();
    }

    /// <summary>
    /// Start the emulator with a station program (--slc, and for a 1766 program --catalog 1766-L32BWA on ports
    /// 44838 / 17651). After the admin port answers, POST /sim/load for &lt;station&gt;.s5s (as a .sim.json copy in the run cache) or &lt;station&gt;.sim.json beside the program.
    /// Never attached to an already-running emulator (including one on 44819).
    /// </summary>
    public static LaunchResult StartEmulatorForProgram(string slcPath)
    {
        if (!File.Exists(slcPath)) throw new FileNotFoundException("program not found", slcPath);
        // A native project (.s5l): the emulator still takes --slc, so the project's working .SLC is written to the run
        // cache (outside the Projects folder). Sim and io-config files are found beside the .s5l.
        string programPath = slcPath;
        if (LogicProjectArchive.IsProjectPath(slcPath)) slcPath = LogicProjectArchive.ExtractWorkingSlc(slcPath);
        bool is1400 = LooksLike1766(slcPath);
        var existing = is1400 ? FindExistingStation1400Emulator() : FindExistingEmulator();
        if (existing is not null)
        {
            ChildPorts.AlreadyRunning(ChildPorts.Emulator, existing.Value.Pid);
            return LaunchResult.Already("An emulator is already running on the " + (is1400 ? "44838 / 17651" : "44818 / 17631") + " ports (pid " + existing.Value.Pid + "). A station start was not attached to it, and nothing was sent to its admin port.");
        }
        var app = Require(FindEmulator(), "Studio 500 Emulator");
        var args = new List<string> { "--slc", slcPath };
        if (is1400)
        {
            args.Add("--catalog"); args.Add("1766-L32BWA");
            args.Add("--port"); args.Add(Station1400EnipPort.ToString());
            args.Add("--admin-port"); args.Add(Station1400AdminPort.ToString());
        }
        var io = SimStationFiles.IoConfigPath(programPath);
        if (io is not null) { args.Add("--io-config"); args.Add(io); }
        StartChild(ChildPorts.Emulator, app, args.ToArray());
        LastStartedEmulatorEnipPort = is1400 ? Station1400EnipPort : EmulatorEnipPort;
        var sim = SimStationFiles.ExistingDefaultSim(programPath);
        if (sim is not null)
            TryPostSimLoad(is1400 ? Station1400AdminPort : EmulatorAdminPort, SimStationFiles.EmulatorSimPath(sim));
        return LaunchResult.Started();
    }

    static bool LooksLike1766(string slcPath) => HmiLaunch.LooksLike1766(slcPath);

    /// <summary>
    /// Launcher 1.1.11: one-click Start Station for a machine folder. StartStation.Run starts or reuses the
    /// loopback emulator on 127.0.0.1:44838 / 17651 with Logic/*.s5l in RUN and Sim/*.s5s loaded and running (run cache, never
    /// written into the Projects folder), then Logic opens the .s5l with --online 127.0.0.1:44838 (no Go Online form).
    /// Logic already running: the station still starts and the message says to use Start Station or Go Online there.
    /// </summary>
    public static LaunchResult StartStationFor(string machineDirOrFile, out StationResult? station)
    {
        station = null;
        StationPlan plan;
        try { plan = StartStation.Plan(machineDirOrFile); }
        catch (InvalidOperationException ex) { return LaunchResult.FailedStart(ex.Message); }
        var emu = FindEmulator();
        var backend = new HttpStationBackend(args => emu is null ? null : StartChild(ChildPorts.Emulator, emu, args.ToArray()));
        var r = StartStation.Run(plan, backend);
        station = r;
        if (!r.Ok) return LaunchResult.FailedStart(emu is null && !r.Reused ? "Studio 500 Emulator was not found. " + r.Message : r.Message);
        LastStartedEmulatorEnipPort = plan.EnipPort;
        if (FindProcessPid("Studio500.Desktop.dll", excludeFlags: LogicExcluded) is int pid)
        {
            ChildPorts.AlreadyRunning(ChildPorts.Logic, pid);
            return LaunchResult.Already(r.Message + "\nStudio 500 Logic is already running (pid " + pid + "): use Comms > Start Station there, or Go Online to " + plan.Endpoint + ".", pid);
        }
        var app = Require(FindDesktop(), "Studio 500 Logic");
        RecentStore.Record(plan.LogicPath, RecentKind.Logic);
        return LaunchResult.Started(StartChild(ChildPorts.Logic, app, StartStation.LogicArgs(plan)));
    }

    /// <summary>POST /sim/load {path} on 127.0.0.1 only, after /sim/status answers. Existing endpoint only.</summary>
    static void TryPostSimLoad(int adminPort, string simPath)
    {
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + adminPort + "/"), Timeout = TimeSpan.FromSeconds(2) };
        for (int i = 0; i < 20; i++)
        {
            try
            {
                var st = http.GetAsync("sim/status").GetAwaiter().GetResult();
                if (!st.IsSuccessStatusCode) { Thread.Sleep(250); continue; }
                var body = new StringContent(JsonSerializer.Serialize(new { path = simPath }), Encoding.UTF8, "application/json");
                http.PostAsync("sim/load", body).GetAwaiter().GetResult();
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                Thread.Sleep(250);
            }
        }
    }


    static string Require(string? path, string name) =>
        path ?? throw new FileNotFoundException(
            name + " was not found. Build that component, or set the path in the environment (STUDIO500_LOGIC, STUDIO500_SERVER, STUDIO500_EMULATOR).");

    public static string? FindDesktop() =>
        FirstExisting([
            Env("STUDIO500_LOGIC"),
            .. SuiteLayout.Candidates(AppContext.BaseDirectory, SuiteLayout.LogicFolder, "Studio500.Desktop"),
            Beside("Studio500.Desktop.dll"), Beside("Studio500.Desktop.exe"), Beside("Studio500.Desktop"),
            UnderRepo("src/Studio500.Desktop/bin/Release/net10.0/Studio500.Desktop.dll"),
            UnderRepo("src/Studio500.Desktop/bin/Debug/net10.0/Studio500.Desktop.dll")]);

    public static string? FindServer() =>
        FirstExisting([
            Env("STUDIO500_SERVER"),
            .. SuiteLayout.Candidates(AppContext.BaseDirectory, SuiteLayout.ServerFolder, "Studio500.Server"),
            Beside("Studio500.Server.dll"), Beside("Studio500.Server.exe"), Beside("Studio500.Server"),
            UnderRepo("src/Studio500.Server/bin/Release/net10.0/Studio500.Server.dll"),
            UnderRepo("src/Studio500.Server/bin/Debug/net10.0/Studio500.Server.dll")]);

    public static string? FindEmulator() =>
        EmulatorLocate.Find(
            Env(EmulatorLocate.EnvPathName),
            EmulatorLocate.SearchPaths(
                launcherDir: AppContext.BaseDirectory,
                repoRoot: RepoRoot(),
                toolsRoot: ToolsRoot()));

    static string? Env(string name)
    {
        var v = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    static string Beside(string file) => Path.Combine(AppContext.BaseDirectory, file);

    static string? UnderRepo(string rel)
    {
        var root = RepoRoot();
        return root is null ? null : Path.Combine(root, rel);
    }

    static string? RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Studio500.sln")) ||
                File.Exists(Path.Combine(dir.FullName, "Studio500.sln")))
            {
                // The solution lives in <repo>/src, so return the repo root above it.
                if (string.Equals(dir.Name, "src", StringComparison.OrdinalIgnoreCase) && dir.Parent is not null)
                    return dir.Parent.FullName;
                return dir.FullName;
            }
        }
        return null;
    }

    static string? ToolsRoot()
    {
        var root = RepoRoot();
        if (root is null) return null;
        var bartlow = Directory.GetParent(root)?.FullName;
        return bartlow is null ? null : Path.Combine(bartlow, "Tools");
    }

    static string? FirstExisting(params string?[] paths)
    {
        foreach (var p in paths)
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

    static int? StartApp(string path, params string[] args) => StartApp(path, false, null, args);

    /// <summary>Launcher 1.2.2: start an app that accepts --automation-port. With the Launcher port on, it gets its own
    /// port (ChildPorts); with it off the arguments are unchanged.</summary>
    static int? StartChild(string key, string path, params string[] args)
    {
        var pid = StartApp(path, ChildPorts.ArgsFor(key, args));
        ChildPorts.Started(key, pid);
        return pid;
    }

    /// <summary>View takes --automation-port since View 0.4.5. An older View (version read with --resolve) gets no
    /// port, so it never sees a flag it does not know. Only asked when the Launcher port is on.</summary>
    static string[] ViewChildArgs(string app, string[] args)
    {
        if (ChildPorts.PortFor(ChildPorts.View) is null) return args;
        var ver = HmiLaunch.TryReadVersion(app);
        if (!ChildPorts.ViewTakesPort(ver))
        {
            ChildPorts.NotSupported(ChildPorts.View, "Studio 500 View " + (ver ?? "(version unknown)") + " has no automation port (needs 0.4.5 or later), so none was passed.");
            return args;
        }
        return ChildPorts.ArgsFor(ChildPorts.View, args);
    }

    /// <summary>a child never inherits the Launcher's own STUDIO500_AUTOMATION_PORT (it would try the Launcher's port).</summary>
    static void NoInheritedPort(ProcessStartInfo psi) => psi.Environment.Remove(Studio500.Core.Automation.AutomationServer.EnvVar);

    static int? StartApp(string path, bool redirectLog, string? logName, params string[] args)
    {
        var (file, argumentList) = CommandFor(path, args);
        var psi = new ProcessStartInfo
        {
            FileName = file,
            UseShellExecute = false,
            CreateNoWindow = redirectLog,
            WorkingDirectory = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory
        };
        foreach (var a in argumentList)
            psi.ArgumentList.Add(a);
        NoInheritedPort(psi);

        if (redirectLog)
        {
            var logDir = Studio500.Core.SuiteDataFolder.PathFor("logs");
            Directory.CreateDirectory(logDir);
            var log = Path.Combine(logDir, (logName ?? "studio500-app") + ".log");
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + path);
            p.OutputDataReceived += (_, e) => { if (e.Data is not null) try { File.AppendAllText(log, e.Data + Environment.NewLine); } catch { } };
            p.ErrorDataReceived += (_, e) => { if (e.Data is not null) try { File.AppendAllText(log, e.Data + Environment.NewLine); } catch { } };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            return p.Id;
        }

        if (!OperatingSystem.IsWindows())
        {
            var setsid = FindOnPath("setsid");
            if (setsid is not null)
            {
                var wrapped = new ProcessStartInfo
                {
                    FileName = setsid,
                    UseShellExecute = false,
                    WorkingDirectory = psi.WorkingDirectory
                };
                wrapped.ArgumentList.Add(file);
                foreach (var a in argumentList) wrapped.ArgumentList.Add(a);
                NoInheritedPort(wrapped);
                // setsid execs in place (the child is not a group leader), so this pid owns the app window.
                return Process.Start(wrapped)?.Id;
            }
        }
        return Process.Start(psi)?.Id;
    }

    /// <summary>
    /// Launcher 1.1.9: give the started app's first window the focus once it maps (LaunchFocus). Linux: wmctrl -lp (Mint
    /// has wmctrl) or xdotool, matching the pid and its children; Windows: SetForegroundWindow. Waits up to
    /// <paramref name="timeoutMs"/>. Returns false if no window was found or it could not be raised. Never touches the
    /// Launcher window.
    /// </summary>
    public static bool RaiseStartedApp(int pid, int timeoutMs = LaunchFocus.RaiseTimeoutMs)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        do
        {
            try
            {
                if (OperatingSystem.IsWindows()) { if (NativeWindows.Activate(pid)) return true; }
                else if (RaiseLinux(pid)) return true;
            }
            catch { /* best effort */ }
            Thread.Sleep(LaunchFocus.PollMs);
        } while (DateTime.UtcNow < until);
        return false;
    }

    static bool RaiseLinux(int pid)
    {
        var pids = LaunchFocus.WithDescendants(pid, LaunchFocus.ProcTable());
        pids.Remove(Environment.ProcessId);
        if (FindOnPath("wmctrl") is string wm)
        {
            var ids = LaunchFocus.WmctrlWindows(RunCapture(wm, ["-lp"]) ?? "", pids);
            if (ids.Count > 0) return TryRunDialog(wm, ["-i", "-a", ids[0]]);
        }
        if (FindOnPath("xdotool") is string xd)
        {
            foreach (var p in pids)
            {
                var wid = (RunCapture(xd, ["search", "--onlyvisible", "--pid", p.ToString()]) ?? "")
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(wid)) return TryRunDialog(xd, ["windowactivate", wid]);
            }
        }
        return false;
    }

    static (string File, List<string> Args) CommandFor(string path, string[] args)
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
        return FindOnPath("dotnet") ?? FindOnPath("dotnet.exe") ?? "dotnet";
    }

    static string? FindOnPath(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var p = Path.Combine(dir, name);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static int? FindOtherLauncherPid()
    {
        var self = Environment.ProcessId;
        foreach (var (pid, cmd) in ListCommands())
        {
            if (pid == self) continue;
            if (CommandContains(cmd, "Studio500.Launcher.dll") || CommandContains(cmd, "Studio500.Launcher.exe"))
                return pid;
        }
        return null;
    }

    /// <summary>Bring an already-running launcher window forward. No splash. Returns false if it could not be raised.</summary>
    public static bool ActivateExistingLauncher(int pid)
    {
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                if (FindOnPath("xdotool") is string xd)
                {
                    var ids = RunCapture(xd, ["search", "--pid", pid.ToString()]);
                    var wid = (ids ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(wid) && TryRunDialog(xd, ["windowactivate", wid]))
                        return true;
                }
                if (FindOnPath("wmctrl") is string wm)
                {
                    var listing = RunCapture(wm, ["-lp"]) ?? "";
                    foreach (var line in listing.Split('\n'))
                    {
                        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 3 && parts[2] == pid.ToString())
                        {
                            if (TryRunDialog(wm, ["-i", "-a", parts[0]])) return true;
                            break;
                        }
                    }
                }
                return false;
            }
            return ActivateWindowsWindow(pid);
        }
        catch { return false; }
    }

    static string? RunCapture(string file, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = file,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            return output;
        }
        catch { return null; }
    }

    static bool ActivateWindowsWindow(int pid)
    {
        try
        {
            return NativeWindows.Activate(pid);
        }
        catch { return false; }
    }

    public static (int? Pid, string Message)? FindExistingServer()
    {
        int? pid = FindProcessPid("Studio500.Server.dll", excludeFlags: new[] { "--set-user" })
            ?? FindProcessPid("Studio500.Server.exe", excludeFlags: new[] { "--set-user" })
            ?? PidListeningOn("127.0.0.1", ServerBenchPort)
            ?? PidListeningOn("127.0.0.1", ServerEmulatorPort);
        string? endpoint = null;
        if (IsLocalPortListening(ServerBenchPort)) endpoint = "127.0.0.1:" + ServerBenchPort;
        else if (IsLocalPortListening(ServerEmulatorPort)) endpoint = "127.0.0.1:" + ServerEmulatorPort;
        if (pid is null && endpoint is null) return null;
        var msg = "Studio500 Server already running";
        if (pid is int p && endpoint is not null) msg += " (pid " + p + ", " + endpoint + ")";
        else if (pid is int p2) msg += " (pid " + p2 + ")";
        else msg += " (" + endpoint + ")";
        return (pid, msg);
    }

    /// <summary>
    /// Launcher 1.1.6: Live (one resolved loopback emulator, port set), Offline (none running, View opens in the Designer with
    /// --design --window and no --endpoint) or Ambiguous (several non-standard ones, refuse with AmbiguousEmulatorMessage).
    /// </summary>
    public static HmiLaunch.ViewLaunchMode ResolveViewLaunch(out int? port, out string? error)
    {
        var ports = ListLiveLoopbackEmulatorEnipPorts();
        port = HmiLaunch.PickLiveEmulatorEnipPort(ports, LastStartedEmulatorEnipPort);
        var mode = HmiLaunch.DecideViewLaunch(ports.Count, port);
        error = mode == HmiLaunch.ViewLaunchMode.Ambiguous ? HmiLaunch.AmbiguousEmulatorMessage : null;
        return mode;
    }

    /// <summary>ENIP port of a live loopback emulator to hand to the View tile. Null with a message when none is running, or when several are and the last Emulator-tile start is not among them.</summary>
    public static int? ResolveRunningEmulatorEnipPort(out string? error)
    {
        var ports = ListLiveLoopbackEmulatorEnipPorts();
        var picked = HmiLaunch.PickLiveEmulatorEnipPort(ports, LastStartedEmulatorEnipPort);
        if (picked is int p)
        {
            error = null;
            return p;
        }
        error = ports.Count == 0 ? HmiLaunch.NoRunningEmulatorMessage : HmiLaunch.AmbiguousEmulatorMessage;
        return null;
    }

    /// <summary>Loopback emulators with their real admin ports where known: from the command line (--admin-port N, else the
    /// emulator's own default 17631), and for the standard listeners the standard pair. Same sources as ListLiveLoopbackEmulatorEnipPorts.</summary>
    public static List<LiveEmulator> ListLiveLoopbackEmulators()
    {
        var live = new List<LiveEmulator>();
        foreach (var enip in ListLiveLoopbackEmulatorEnipPorts()) live.Add(new LiveEmulator(enip, null));
        var self = Environment.ProcessId;
        foreach (var (pid, cmd) in ListCommands())
        {
            if (pid == self || !LooksLikeEmulatorCommand(cmd)) continue;
            int enip = NamedPortArg(cmd, "--port") ?? EmulatorEnipPort;
            int admin = NamedPortArg(cmd, "--admin-port") ?? MachineSimPorts.DefaultAdminPort;
            int i = live.FindIndex(e => e.EnipPort == enip);
            if (i >= 0) live[i] = new LiveEmulator(enip, admin);
        }
        return live;
    }

    /// <summary>EtherNet/IP ports of loopback emulator processes, plus 44818 / 44838 when those loopback ports are listening. Never 44819 or 17632.</summary>
    public static List<int> ListLiveLoopbackEmulatorEnipPorts()
    {
        var ports = new List<int>();
        void Add(int p)
        {
            if (p <= 0 || p > 65535) return;
            if (p == HmiLaunch.ForbiddenEnipPort || p == HmiLaunch.ForbiddenAdminPort) return;
            if (!ports.Contains(p)) ports.Add(p);
        }
        if (IsLoopbackListening(EmulatorEnipPort)) Add(EmulatorEnipPort);
        if (IsLoopbackListening(Station1400EnipPort)) Add(Station1400EnipPort);
        if (IsLoopbackListening(EmulatorAdminPort) && !ports.Contains(EmulatorEnipPort)
            && PidLooksLikeEmulator(PidListeningOn("127.0.0.1", EmulatorAdminPort)))
            Add(EmulatorEnipPort);
        if (IsLoopbackListening(Station1400AdminPort) && !ports.Contains(Station1400EnipPort)
            && PidLooksLikeEmulator(PidListeningOn("127.0.0.1", Station1400AdminPort)))
            Add(Station1400EnipPort);

        var self = Environment.ProcessId;
        foreach (var (pid, cmd) in ListCommands())
        {
            if (pid == self) continue;
            if (!LooksLikeEmulatorCommand(cmd)) continue;
            var enip = NamedPortArg(cmd, "--port") ?? EmulatorEnipPort;
            Add(enip);
        }
        return ports;
    }

    static bool PidLooksLikeEmulator(int? pid)
    {
        if (pid is null) return false;
        foreach (var (p, cmd) in ListCommands())
        {
            if (p == pid) return LooksLikeEmulatorCommand(cmd);
        }
        return false;
    }

    // Ml1100Emulator* tokens: transition fallback for an emulator started from an install
    // that still uses the name from before the 2026-12-21 rename.
    static bool LooksLikeEmulatorCommand(string cmd) =>
        CommandContains(cmd, "Studio500Emulator.Ui.dll")
        || CommandContains(cmd, "Studio500Emulator.Ui.exe")
        || CommandContains(cmd, "Studio500Emulator.dll")
        || (CommandContains(cmd, "Studio500Emulator.Ui") && !CommandContains(cmd, "Studio500Emulator.Ui."))
        || CommandContains(cmd, "Ml1100Emulator.Ui.dll")
        || CommandContains(cmd, "Ml1100Emulator.Ui.exe")
        || CommandContains(cmd, "Ml1100Emulator.dll")
        || (CommandContains(cmd, "Ml1100Emulator.Ui") && !CommandContains(cmd, "Ml1100Emulator.Ui."));

    static int? NamedPortArg(string cmd, string flag)
    {
        var parts = cmd.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (string.Equals(parts[i], flag, StringComparison.OrdinalIgnoreCase)
                && i + 1 < parts.Length && int.TryParse(parts[i + 1], out var p))
                return p;
            if (parts[i].StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(parts[i][(flag.Length + 1)..], out var p2))
                return p2;
        }
        return null;
    }

    static bool IsLoopbackListening(int port)
    {
        try
        {
            foreach (var ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                if (ep.Port != port) continue;
                if (IPAddress.IsLoopback(ep.Address)) return true;
            }
        }
        catch { /* fall through */ }
        return PidListeningOn("127.0.0.1", port) is not null
            || PidListeningOn("::1", port) is not null;
    }

    static (int? Pid, string Message)? FindExistingEmulator() =>
        ExistingEmulatorOn(EmulatorEnipPort, EmulatorAdminPort, station1400: false);

    static (int? Pid, string Message)? FindExistingStation1400Emulator() =>
        ExistingEmulatorOn(Station1400EnipPort, Station1400AdminPort, station1400: true);

    /// <summary>
    /// The default 44818 emulator and a 1766 station emulator on 44838 can run at the same time.
    /// A process whose command line names the other port pair is not treated as a conflict.
    /// </summary>
    static (int? Pid, string Message)? ExistingEmulatorOn(int enip, int admin, bool station1400)
    {
        int? pid = PidListeningOn("127.0.0.1", enip)
            ?? PidListeningOn("127.0.0.1", admin)
            ?? FindEmulatorProcessPid(station1400);
        string? endpoint = null;
        if (IsLocalPortListening(enip)) endpoint = "127.0.0.1:" + enip;
        else if (IsLocalPortListening(admin)) endpoint = "127.0.0.1:" + admin;
        if (pid is null && endpoint is null) return null;
        var msg = station1400
            ? "Studio 500 Emulator already running on the 1766 station ports"
            : "Studio 500 Emulator already running";
        if (pid is int p && endpoint is not null) msg += " (pid " + p + ", " + endpoint + ")";
        else if (pid is int p2) msg += " (pid " + p2 + ")";
        else msg += " (" + endpoint + ")";
        return (pid, msg);
    }

    static int? FindEmulatorProcessPid(bool station1400)
    {
        var self = Environment.ProcessId;
        foreach (var token in new[] { "Studio500Emulator.Ui.dll", "Studio500Emulator.Ui.exe", "Studio500Emulator.dll", "Ml1100Emulator.Ui.dll", "Ml1100Emulator.Ui.exe", "Ml1100Emulator.dll" })
        {
            foreach (var (pid, cmd) in ListCommands())
            {
                if (pid == self) continue;
                if (!CommandContains(cmd, token)) continue;
                bool looks1400 = CommandContains(cmd, Station1400EnipPort.ToString())
                    || CommandContains(cmd, Station1400AdminPort.ToString());
                if (looks1400 != station1400) continue;
                return pid;
            }
        }
        return null;
    }

    static int? FindHmiProcessPid()
    {
        foreach (var name in HmiLaunch.ExecutableNames)
        {
            if (FindProcessPid(name + ".dll") is int a) return a;
            if (FindProcessPid(name + ".exe") is int b) return b;
            if (FindProcessPid(name) is int c) return c;
        }
        return null;
    }

    /// <summary>
    /// Start the app and watch it for a short time. If it exits nonzero, return stderr
    /// (or a short message). Null means it is still running or it exited 0.
    /// </summary>
    static string? StartAndWatch(string path, IReadOnlyList<string> args, TimeSpan wait, out int pid)
    {
        var (file, argumentList) = CommandFor(path, args.ToArray());
        var psi = new ProcessStartInfo
        {
            FileName = file,
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory
        };
        foreach (var a in argumentList)
            psi.ArgumentList.Add(a);
        NoInheritedPort(psi);
        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + path);
        pid = proc.Id;
        var err = new StringBuilder();
        var std = new StringBuilder();
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) err.AppendLine(e.Data); };
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) std.AppendLine(e.Data); };
        proc.BeginErrorReadLine();
        proc.BeginOutputReadLine();
        if (!proc.WaitForExit((int)Math.Max(1, wait.TotalMilliseconds)))
            return null;
        if (proc.ExitCode == 0) return null;
        var text = err.ToString().Trim();
        if (string.IsNullOrWhiteSpace(text)) text = std.ToString().Trim();
        if (string.IsNullOrWhiteSpace(text))
            text = "Studio 500 HMI exited with code " + proc.ExitCode + ".";
        return text;
    }

    static int? FindProcessPid(string token, string[]? requireFlags = null, string[]? excludeFlags = null)
    {
        var self = Environment.ProcessId;
        foreach (var (pid, cmd) in ListCommands())
        {
            if (pid == self) continue;
            if (!CommandContains(cmd, token)) continue;
            if (requireFlags is not null && !requireFlags.Any(f => SuiteModules.HasFlag(cmd, f))) continue;
            if (excludeFlags is not null && excludeFlags.Any(f => SuiteModules.HasFlag(cmd, f))) continue;
            return pid;
        }
        return null;
    }

    // A ".dll" token also matches the app's .exe and its apphost (self-contained release layout).
    static bool CommandContains(string cmd, string token) =>
        token.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? SuiteLayout.CommandRuns(cmd, token[..^4])
            : cmd.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>Launcher 1.1.12: Studio 500 modules actively RUNNING now (tile indicators), from the shared
    /// run-state files (~/.local/state/studio500/run-state), with the emulator /health and server listener fallbacks.
    /// A module that is merely open, offline, in PROG, or closed is not in the set. The Launcher itself is skipped.</summary>
    public static HashSet<SuiteModule> RunningModules()
    {
        var now = DateTime.UtcNow;
        var cache = new Dictionary<string, List<RunStateRecord>>();
        List<RunStateRecord> Files(string m) => cache.TryGetValue(m, out var l) ? l : cache[m] = RunStateFiles.Read(m, now);
        var probes = new LauncherTileState.Probes(
            m => Files(m).Any(f => f.Running),
            m => Files(m).Count > 0,
            PidHasListener,
            EmulatorHealthRun);
        return LauncherTileState.Running(ListCommands().ToList(), Environment.ProcessId, probes);
    }

    /// <summary>GET http://127.0.0.1:PORT/health (loopback only, 400 ms) and read "run".</summary>
    static bool EmulatorHealthRun(int adminPort)
    {
        if (adminPort is < 1 or > 65535 || adminPort == HmiLaunch.ForbiddenAdminPort) return false;
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMilliseconds(400) };
            var body = http.GetStringAsync("http://127.0.0.1:" + adminPort.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/health").GetAwaiter().GetResult();
            return LauncherTileState.HealthSaysRun(body);
        }
        catch { return false; }
    }

    /// <summary>True when the process owns a TCP socket in LISTEN state (/proc/net/tcp*, /proc/PID/fd). Linux only;
    /// elsewhere the process being alive is taken as listening (the server writes its run-state file anyway).</summary>
    static bool PidHasListener(int pid)
    {
        if (!Directory.Exists("/proc/net")) return true;
        var listen = new HashSet<ulong>();
        foreach (var table in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            if (!File.Exists(table)) continue;
            string[] lines;
            try { lines = File.ReadAllLines(table); } catch { continue; }
            foreach (var line in lines.Skip(1))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 10 || !string.Equals(parts[3], "0A", StringComparison.OrdinalIgnoreCase)) continue;
                if (ulong.TryParse(parts[9], out var inode) && inode != 0) listen.Add(inode);
            }
        }
        if (listen.Count == 0) return false;
        try
        {
            foreach (var fd in Directory.EnumerateFileSystemEntries("/proc/" + pid + "/fd"))
            {
                string? target;
                try { target = new FileInfo(fd).LinkTarget; } catch { continue; }
                if (target is not null && target.StartsWith("socket:[", StringComparison.Ordinal)
                    && ulong.TryParse(target.AsSpan(8, target.Length - 9), out var ino) && listen.Contains(ino)) return true;
            }
        }
        catch { }
        return false;
    }

    static IEnumerable<(int Pid, string Cmd)> ListCommands()
    {
        if (Directory.Exists("/proc"))
        {
            foreach (var dir in Directory.EnumerateDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(dir), out var pid)) continue;
                string cmd;
                try { cmd = File.ReadAllText(Path.Combine(dir, "cmdline")).Replace('\0', ' '); }
                catch { continue; }
                if (string.IsNullOrWhiteSpace(cmd)) continue;
                yield return (pid, cmd);
            }
            yield break;
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var item in WindowsCommandLines())
                yield return item;
        }
    }

    static IEnumerable<(int Pid, string Cmd)> WindowsCommandLines()
    {
        ProcessStartInfo psi;
        try
        {
            psi = new ProcessStartInfo
            {
                FileName = "powershell",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add("Get-CimInstance Win32_Process | ForEach-Object { '{0}|{1}' -f $_.ProcessId, $_.CommandLine }");
        }
        catch { yield break; }

        Process? proc;
        try { proc = Process.Start(psi); }
        catch { yield break; }
        if (proc is null) yield break;
        string output;
        try { output = proc.StandardOutput.ReadToEnd(); proc.WaitForExit(2000); }
        catch { yield break; }
        using (proc)
        {
            foreach (var line in output.Split('\n'))
            {
                var t = line.TrimEnd('\r');
                var bar = t.IndexOf('|');
                if (bar <= 0) continue;
                if (!int.TryParse(t[..bar], out var pid)) continue;
                var cmd = t[(bar + 1)..];
                if (!string.IsNullOrWhiteSpace(cmd))
                    yield return (pid, cmd);
            }
        }
    }

    static bool IsLocalPortListening(int port)
    {
        try
        {
            foreach (var ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                if (ep.Port != port) continue;
                if (IPAddress.IsLoopback(ep.Address) || ep.Address.Equals(IPAddress.Any) || ep.Address.Equals(IPAddress.IPv6Any))
                    return true;
            }
        }
        catch { /* fall through to /proc */ }
        return PidListeningOn("127.0.0.1", port) is not null
            || PidListeningOn("0.0.0.0", port) is not null;
    }

    static int? PidListeningOn(string ip, int port)
    {
        if (!Directory.Exists("/proc/net")) return null;
        foreach (var table in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            if (!File.Exists(table)) continue;
            string[] lines;
            try { lines = File.ReadAllLines(table); }
            catch { continue; }
            foreach (var line in lines.Skip(1))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 10) continue;
                // state 0A = LISTEN
                if (!string.Equals(parts[3], "0A", StringComparison.OrdinalIgnoreCase)) continue;
                if (!TryParseProcAddr(parts[1], out var addr, out var p) || p != port) continue;
                if (addr != ip && addr != "0.0.0.0" && addr != "::" && addr != "::1") continue;
                if (!ulong.TryParse(parts[9], out var inode) || inode == 0) continue;
                var pid = PidForInode(inode);
                if (pid is not null) return pid;
            }
        }
        return null;
    }

    static bool TryParseProcAddr(string hex, out string ip, out int port)
    {
        ip = "";
        port = 0;
        var colon = hex.IndexOf(':');
        if (colon <= 0) return false;
        try { port = Convert.ToInt32(hex[(colon + 1)..], 16); }
        catch { return false; }
        var host = hex[..colon];
        if (host.Length == 8)
        {
            var n = Convert.ToUInt32(host, 16);
            ip = string.Join('.', n & 0xff, (n >> 8) & 0xff, (n >> 16) & 0xff, (n >> 24) & 0xff);
            return true;
        }
        if (host.Length == 32)
        {
            // IPv4-mapped or IPv6, little-endian 32-bit words
            if (host.StartsWith("0000000000000000FFFF0000", StringComparison.OrdinalIgnoreCase))
            {
                var n = Convert.ToUInt32(host[24..], 16);
                ip = string.Join('.', n & 0xff, (n >> 8) & 0xff, (n >> 16) & 0xff, (n >> 24) & 0xff);
                return true;
            }
            if (host is "00000000000000000000000000000000") { ip = "::"; return true; }
            if (host is "00000000000000000000000001000000") { ip = "::1"; return true; }
            ip = "ipv6";
            return true;
        }
        return false;
    }

    static int? PidForInode(ulong inode)
    {
        var token = "socket:[" + inode + "]";
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out var pid)) continue;
            var fdDir = Path.Combine(dir, "fd");
            if (!Directory.Exists(fdDir)) continue;
            try
            {
                foreach (var fd in Directory.EnumerateFileSystemEntries(fdDir))
                {
                    string target;
                    try { target = new FileInfo(fd).LinkTarget ?? ""; }
                    catch { continue; }
                    if (target == token) return pid;
                }
            }
            catch { /* skip pids we cannot read */ }
        }
        return null;
    }

    /// <summary>
    /// Show a visible desktop message when no Avalonia window is available.
    /// Prefers zenity (installed on Mint), then notify-send, then xmessage, then a terminal.
    /// Also writes the text to stdout. Never throws.
    /// </summary>
    public static void ShowVisibleMessage(string title, string message)
    {
        try { Console.WriteLine(message); } catch { }
        try
        {
            var log = Environment.GetEnvironmentVariable("STUDIO500_LAUNCHER_LOG") ?? (OperatingSystem.IsWindows() ? Path.Combine(Path.GetTempPath(), "studio500-launcher.log") : "/tmp/studio500-launcher.log");
            File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss") + " " + message + Environment.NewLine);
        }
        catch { }

        var display = Environment.GetEnvironmentVariable("DISPLAY");
        var timeout = Environment.GetEnvironmentVariable("STUDIO500_DIALOG_TIMEOUT");
        if (!string.IsNullOrEmpty(display))
        {
            if (TryRunDialog("zenity", TitleTextArgs("zenity", title, message, timeout)))
            {
                TryRunDialog("notify-send", [title, message]);
                return;
            }
            if (TryRunDialog("notify-send", [title, message])) return;
            if (TryRunDialog("xmessage", ["-center", message])) return;
            var term = FindOnPath("x-terminal-emulator") ?? FindOnPath("gnome-terminal") ?? FindOnPath("xterm");
            if (term is not null)
            {
                TryRunDialog(term, ["-e", "bash", "-lc", "echo " + BashQuote(message) + "; read -r -p 'Press Enter to close...'"]);
                return;
            }
        }
    }

    static string[] TitleTextArgs(string tool, string title, string message, string? timeout)
    {
        if (tool == "zenity")
        {
            var args = new List<string> { "--info", "--title=" + title, "--text=" + message, "--width=420" };
            if (!string.IsNullOrWhiteSpace(timeout) && int.TryParse(timeout, out _))
                args.Add("--timeout=" + timeout);
            return args.ToArray();
        }
        return [title, message];
    }

    static string BashQuote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    static bool TryRunDialog(string name, string[] args)
    {
        var file = Path.IsPathRooted(name) ? (File.Exists(name) ? name : null) : FindOnPath(name);
        if (file is null) return false;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = file,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return false;
            var timeout = Environment.GetEnvironmentVariable("STUDIO500_DIALOG_TIMEOUT");
            if (!string.IsNullOrWhiteSpace(timeout) && int.TryParse(timeout, out var sec) && sec > 0)
                p.WaitForExit((sec + 2) * 1000);
            else
                p.WaitForExit(60000);
            if (!p.HasExited)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public const string SampleSlcName = "BENCH_R0_ML1100.SLC";

    public static string? FindSampleDirectory()
    {
        foreach (var dir in new[]
        {
            Path.Combine(AppContext.BaseDirectory, "samples", "BENCH_R0"),
            UnderRepo("samples/BENCH_R0"),
            Path.Combine(RepoRoot() ?? "", "samples", "BENCH_R0"),
        })
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                var slc = Path.Combine(dir, SampleSlcName);
                if (File.Exists(slc)) return Path.GetFullPath(dir);
            }
            catch { /* skip */ }
        }
        return null;
    }

    public static string? FindSampleSlc()
    {
        var dir = FindSampleDirectory();
        return dir is null ? null : Path.Combine(dir, SampleSlcName);
    }

    /// <summary>
    /// Copy the bundled BENCH_R0 sample into destFolder (created if needed).
    /// Does not overwrite files that are already there. Returns the .SLC path.
    /// </summary>
    public static string CopySampleTo(string destFolder)
    {
        var src = FindSampleDirectory()
            ?? throw new FileNotFoundException("The BENCH_R0 sample project was not found next to the launcher.");
        destFolder = Path.GetFullPath(destFolder);
        Directory.CreateDirectory(destFolder);
        foreach (var file in Directory.GetFiles(src))
        {
            var name = Path.GetFileName(file);
            if (string.Equals(name, "README.txt", StringComparison.OrdinalIgnoreCase)) continue;
            var dest = Path.Combine(destFolder, name);
            if (!File.Exists(dest)) File.Copy(file, dest);
        }
        var slc = Path.Combine(destFolder, SampleSlcName);
        if (!File.Exists(slc))
            throw new FileNotFoundException("The sample copy is missing " + SampleSlcName + ".");
        return slc;
    }

    public static string DefaultSampleWorkingFolder() =>
        Path.Combine(Studio500.Core.Studio.StudioProject.DefaultParentFolder(), "Samples", "BENCH_R0");

    public static string ReadReleaseNotes()
    {
        var asm = typeof(SuiteLaunch).Assembly;
        using (var stream = asm.GetManifestResourceStream("studio500-release-notes.md"))
        {
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
        }
        foreach (var path in new[]
        {
            Path.Combine(AppContext.BaseDirectory, "studio500-release-notes.md"),
            UnderRepo("docs/studio500-release-notes.md"),
            UnderRepo("src/docs/studio500-release-notes.md"),
        })
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                return File.ReadAllText(path);
        }
        return "Release notes were not found next to this launcher.";
    }
}
