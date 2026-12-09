// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// One-click Start Station (Logic 1.7.8 / Launcher 1.1.11, via).
// Given a machine folder <Projects>/<Customer>/<Machine>/ (or a file in it):
//   1. Logic/*.s5l (required) and Sim/*.s5s (optional) are resolved (StationFolders).
//   2. The Studio 500 Emulator runs on loopback 127.0.0.1:44838 (admin 17651) with that program: started when nothing
//      answers there, else the running one is reused (same program) or loaded through the admin /program/load. Never a
//      second emulator, never 0.0.0.0, never 44819 / 17632.
//   3. The .s5s is given to POST /sim/load (as a run cache copy under ~/.cache/studio500/run, never written into the
//      Projects folder), then POST /sim/run.
//   4. POST /mode {"mode":"RemoteRun"} puts the processor in RUN (Remote Run, so Logic can still change modes).
// The caller then connects Logic online to 127.0.0.1:44838 (Launcher: --online; Logic: its Go Online path).
// The emulator is a loopback model, not a real PLC; nothing here is real-1400 verified.
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Studio500.Core.Plc;

namespace Studio500.Core.Studio;

public sealed record StationPlan(string MachineDir, string Title, string LogicPath, string? SimPath, string? IoConfig,
    string? Catalog, string Host, int EnipPort, int AdminPort)
{
    public string Endpoint => Host + ":" + EnipPort;
}

public sealed record StationResult(bool Ok, bool Reused, int? StartedPid, string Message, IReadOnlyList<string> Steps)
{
    public static StationResult Fail(string msg, bool reused, int? pid, List<string> steps) => new(false, reused, pid, msg, steps);
}

/// <summary>Side effects of Start Station, so the orchestration can be checked without processes or sockets.</summary>
public interface IStationBackend
{
    bool AdminAnswers(int adminPort);
    bool EnipPortBusy(int enipPort);
    int? StartEmulator(IReadOnlyList<string> args);
    (int Code, string Body) Get(int adminPort, string path);
    (int Code, string Body) Post(int adminPort, string path, string jsonBody);
    void Sleep(int ms);
}

public static class StartStation
{
    public const string Host = "127.0.0.1";
    public const int EnipPort = 44838;
    public const int AdminPort = 17651;
    public const string RunMode = "RemoteRun";
    /// <summary>Logic argument that opens the project and goes online to host:port without the Go Online form.</summary>
    public const string OnlineFlag = "--online";

    /// <summary>Resolve a machine folder (or a file inside one) to a plan. Throws InvalidOperationException with a short,
    /// user-facing reason when there is no machine folder or no Logic/*.s5l.</summary>
    public static StationPlan Plan(string folderOrFile)
    {
        var machine = StationFolders.MachineDirFor(folderOrFile)
            ?? throw new InvalidOperationException("Start Station needs a machine folder (<Customer>/<Machine>/ with a Logic/ folder). " + folderOrFile + " is not in one.");
        var row = StationFolders.ForMachineDir(machine)
            ?? throw new InvalidOperationException("Machine folder not found: " + machine);
        if (row.Logic is null)
            throw new InvalidOperationException("Start Station needs a Logic project: no .s5l in " + Path.Combine(machine, ProjectLayout.Logic) + ".");
        var io = SimStationFiles.IoConfigPath(row.Logic);
        string? catalog = null;
        try { if (LogicProjectArchive.LooksLike1766(row.Logic)) catalog = "1766-L32BWA"; } catch { /* catalog from the program */ }
        return new StationPlan(row.MachineDir, row.Title, row.Logic, row.Sim, io, catalog, Host, EnipPort, AdminPort);
    }

    /// <summary>Emulator command line for a plan: loopback bind, 44838 / 17651, the run cache .SLC.</summary>
    public static IReadOnlyList<string> EmulatorArgs(StationPlan p, string workingSlc)
    {
        var a = new List<string> { "--slc", workingSlc };
        if (p.Catalog is not null) { a.Add("--catalog"); a.Add(p.Catalog); }
        a.Add("--port"); a.Add(p.EnipPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        a.Add("--admin-port"); a.Add(p.AdminPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
        a.Add("--bind"); a.Add(Host);
        if (p.IoConfig is not null) { a.Add("--io-config"); a.Add(p.IoConfig); }
        return a;
    }

    /// <summary>Logic arguments for the Launcher's Start Station: open the .s5l and go online to the station.</summary>
    public static string[] LogicArgs(StationPlan p) => ["--ladder", p.LogicPath, OnlineFlag, p.Endpoint];

    /// <summary>Parse "host:port" for --online. Loopback only (Start Station); 44819 refused. Null when not usable.</summary>
    public static (string Host, int Port)? ParseOnlineTarget(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var split = PlcConnectionStore.SplitHostPort(text);
        if (split.Error is not null || split.Port is not int port) return null;
        if (!EmulatorProgramLoad.IsLoopbackHost(split.Host)) return null;
        if (port is < 1 or > 65535 || port == EmulatorProgramLoad.ForbiddenEnipPort || port == EmulatorProgramLoad.ForbiddenAdminPort) return null;
        return (split.Host, port);
    }

    public static StationResult Run(StationPlan plan, IStationBackend be, Func<string, string>? extractSlc = null,
        Func<string, string>? simForEmulator = null, int waitMs = 20000)
    {
        var steps = new List<string>();
        if (!EmulatorProgramLoad.IsLoopbackHost(plan.Host) || plan.EnipPort == EmulatorProgramLoad.ForbiddenEnipPort || plan.AdminPort == EmulatorProgramLoad.ForbiddenAdminPort)
            return StationResult.Fail("Start Station runs on loopback only, never 44819 / 17632.", false, null, steps);
        string slc;
        try { slc = (extractSlc ?? (p => LogicProjectArchive.ExtractWorkingSlc(p)))(plan.LogicPath); }
        catch (Exception ex) { return StationResult.Fail("Could not read " + Path.GetFileName(plan.LogicPath) + ": " + ex.Message, false, null, steps); }
        steps.Add("program " + Path.GetFileName(plan.LogicPath) + " -> run cache " + slc);

        bool reused = false; int? pid = null;
        if (be.AdminAnswers(plan.AdminPort))
        {
            reused = true;
            string? loadedSha = null;
            try { var (c, b) = be.Get(plan.AdminPort, "/program"); if (c == 200) loadedSha = EmulatorProgramLoad.ParseProgramJson(b).Sha256; } catch { }
            string want = SafeSha(slc);
            if (loadedSha is not null && string.Equals(loadedSha, want, StringComparison.OrdinalIgnoreCase))
                steps.Add("reused the emulator already on " + plan.Endpoint + " (same program)");
            else
            {
                var body = new Dictionary<string, string> { ["path"] = slc };
                if (plan.IoConfig is not null) body["ioConfig"] = plan.IoConfig;
                if (plan.Catalog is not null) body["catalog"] = plan.Catalog;
                var (c, b) = SafePost(be, plan.AdminPort, "/program/load", JsonSerializer.Serialize(body));
                if (c != 200 || !IsOk(b))
                    return StationResult.Fail("An emulator is already running on " + plan.Endpoint + " with another program and did not take this one ("
                        + Short(b) + "). Close that emulator and Start Station again. Nothing else was started.", true, null, steps);
                steps.Add("reused the emulator on " + plan.Endpoint + " and loaded the program (/program/load)");
            }
        }
        else
        {
            if (be.EnipPortBusy(plan.EnipPort))
                return StationResult.Fail("Port " + plan.EnipPort + " on 127.0.0.1 is in use, but no emulator admin API answers on " + plan.AdminPort + ". Nothing was started.", false, null, steps);
            pid = be.StartEmulator(EmulatorArgs(plan, slc));
            if (pid is null) return StationResult.Fail("The Studio 500 Emulator could not be started.", false, null, steps);
            steps.Add("started the emulator (pid " + pid + ") on " + plan.Endpoint + ", admin " + plan.AdminPort);
            bool up = false;
            for (int waited = 0; waited <= waitMs; waited += 250)
            {
                if (be.AdminAnswers(plan.AdminPort)) { up = true; break; }
                be.Sleep(250);
            }
            if (!up) return StationResult.Fail("The emulator (pid " + pid + ") did not answer on admin port " + plan.AdminPort + " in " + waitMs / 1000 + " s.", false, pid, steps);
        }

        if (plan.SimPath is not null)
        {
            string simArg;
            try { simArg = (simForEmulator ?? (s => SimStationFiles.EmulatorSimPath(s)))(plan.SimPath); }
            catch (Exception ex) { return StationResult.Fail("Could not read " + Path.GetFileName(plan.SimPath) + ": " + ex.Message, reused, pid, steps); }
            var (lc, lb) = SafePost(be, plan.AdminPort, "/sim/load", JsonSerializer.Serialize(new { path = simArg }));
            if (lc != 200 || !IsOk(lb)) return StationResult.Fail("Machine Sim " + Path.GetFileName(plan.SimPath) + " did not load: " + Short(lb), reused, pid, steps);
            steps.Add("POST /sim/load " + Path.GetFileName(plan.SimPath) + " (run cache " + simArg + ")");
            var (rc, rb) = SafePost(be, plan.AdminPort, "/sim/run", "{}");
            if (rc != 200 || !IsOk(rb)) return StationResult.Fail("Machine Sim did not start: " + Short(rb), reused, pid, steps);
            steps.Add("POST /sim/run");
        }
        else steps.Add("no Sim/*.s5s in this machine folder (Machine Sim not loaded)");

        var (mc, mb) = SafePost(be, plan.AdminPort, "/mode", JsonSerializer.Serialize(new { mode = RunMode }));
        if (mc != 200 || !IsOk(mb)) return StationResult.Fail("The emulator did not go to RUN: " + Short(mb), reused, pid, steps);
        steps.Add("POST /mode RemoteRun");
        if (be is HttpStationBackend) TryStartOrAttachServer(plan, steps);
        var msg = "Station " + plan.Title + " running on " + plan.Endpoint + " (emulator " + (reused ? "reused" : "pid " + pid) + ", RUN"
            + (plan.SimPath is null ? "" : ", Machine Sim " + Path.GetFileName(plan.SimPath) + " running") + ").";
        return new StationResult(true, reused, pid, msg, steps);
    }

    /// <summary>
    /// Start or attach Studio500.Server with a real project JSON for this machine (setup.json, a project JSON
    /// next to the .s5l, or a shipped emulator-test.json / bench-mint.json). Applies this station's loopback
    /// endpoint (127.0.0.1:44838). Does not fail Start Station when the Server is missing; an already running
    /// Server is attached (never a second process).
    /// </summary>
    static void TryStartOrAttachServer(StationPlan plan, List<string> steps)
    {
        try
        {
            var already = ServerTraySupport.FindRunning();
            if (already is { Pid: > 0 } live)
            {
                ServerTraySupport.EnsureStatusWindow();
                steps.Add("Studio 500 Server already running (pid " + live.Pid + "); attached");
                return;
            }
            var map = StationProjectMap.FindForMachine(plan.MachineDir, plan.LogicPath);
            if (map is null)
            {
                steps.Add("Studio 500 Server was not started (no project JSON or shipped tag map found)");
                return;
            }
            int serverPid = ServerTraySupport.StartHeadlessServer(configPath: map, plcIp: plan.Host, plcPort: plan.EnipPort);
            ServerTraySupport.EnsureStatusWindow();
            steps.Add("Studio 500 Server started or attached (pid " + serverPid + ", " + plan.Endpoint + ", " + Path.GetFileName(map) + ")");
        }
        catch (Exception ex)
        {
            steps.Add("Studio 500 Server was not started: " + Short(ex.Message));
        }
    }

    static string SafeSha(string path) { try { return EmulatorProgramLoad.FileSha256(path); } catch { return ""; } }

    static (int, string) SafePost(IStationBackend be, int admin, string path, string body)
    {
        try { return be.Post(admin, path, body); }
        catch (Exception ex) { return (0, ex.Message); }
    }

    static bool IsOk(string body)
    {
        try { using var d = JsonDocument.Parse(body); return d.RootElement.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True; }
        catch { return false; }
    }

    static string Short(string s) => s.Length > 200 ? s[..200] : s;
}

/// <summary>Real backend: HTTP to 127.0.0.1 only, a TCP probe for the ENIP port, and a caller-supplied process starter.</summary>
public sealed class HttpStationBackend : IStationBackend
{
    readonly Func<IReadOnlyList<string>, int?> _start;
    public HttpStationBackend(Func<IReadOnlyList<string>, int?> startEmulator) => _start = startEmulator;

    static HttpClient Http(int ms) => new() { Timeout = TimeSpan.FromMilliseconds(ms) };

    public bool AdminAnswers(int adminPort)
    {
        try { using var h = Http(1500); return h.GetAsync("http://127.0.0.1:" + adminPort + "/health").GetAwaiter().GetResult().IsSuccessStatusCode; }
        catch { return false; }
    }

    public bool EnipPortBusy(int enipPort)
    {
        try
        {
            using var c = new TcpClient();
            return c.ConnectAsync("127.0.0.1", enipPort).Wait(500) && c.Connected;
        }
        catch { return false; }
    }

    public int? StartEmulator(IReadOnlyList<string> args) => _start(args);

    public (int Code, string Body) Get(int adminPort, string path)
    {
        using var h = Http(5000);
        var r = h.GetAsync("http://127.0.0.1:" + adminPort + path).GetAwaiter().GetResult();
        return ((int)r.StatusCode, r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
    }

    public (int Code, string Body) Post(int adminPort, string path, string jsonBody)
    {
        using var h = Http(60000);
        var r = h.PostAsync("http://127.0.0.1:" + adminPort + path, new StringContent(jsonBody, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        return ((int)r.StatusCode, r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
    }

    public void Sleep(int ms) => Thread.Sleep(ms);
}

/// <summary>Find and start the emulator outside the Launcher (Logic's Start Station and the s5 CLI).</summary>
public static class StationProcess
{
    /// <summary>Emulator path: STUDIO500_EMULATOR, then EmulatorLocate search paths from the app folder and the repo above it.</summary>
    public static string? FindEmulator(string? baseDir = null)
    {
        baseDir ??= AppContext.BaseDirectory;
        string? repo = null;
        var dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "src", "Studio500.sln"))) { repo = dir.FullName; break; }
        string? tools = repo is null ? null : Directory.GetParent(repo) is { } b ? Path.Combine(b.FullName, "Tools") : null;
        var env = Environment.GetEnvironmentVariable(EmulatorLocate.EnvPathName);
        return EmulatorLocate.Find(string.IsNullOrWhiteSpace(env) ? null : env, EmulatorLocate.SearchPaths(launcherDir: baseDir, repoRoot: repo, toolsRoot: tools));
    }

    /// <summary>Start a .dll with dotnet (or an executable), detached with setsid on Linux when available. Returns the pid.</summary>
    public static int? Start(string path, IReadOnlyList<string> args, string? logFile = null)
    {
        var argv = new List<string>();
        string file;
        path = SuiteLayout.PreferAppHost(path);
        if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) { file = Dotnet(); argv.Add(path); }
        else file = path;
        argv.AddRange(args);
        var psi = new System.Diagnostics.ProcessStartInfo { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory };
        var setsid = OperatingSystem.IsWindows() ? null : OnPath("setsid");
        // A log file on Linux: the child's output goes straight to the file (sh exec), so it keeps running after the
        // starting process exits (no pipe back to it).
        bool shLog = logFile is not null && !OperatingSystem.IsWindows() && File.Exists("/bin/sh");
        if (setsid is not null) { psi.FileName = setsid; if (shLog) { psi.ArgumentList.Add("/bin/sh"); } else psi.ArgumentList.Add(file); }
        else psi.FileName = shLog ? "/bin/sh" : file;
        if (shLog)
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("exec \"$0\" \"$@\" >> \"$STUDIO500_STATION_LOG\" 2>&1 < /dev/null");
            psi.ArgumentList.Add(file);
            psi.Environment["STUDIO500_STATION_LOG"] = logFile!;
        }
        foreach (var a in argv) psi.ArgumentList.Add(a);
        var p = System.Diagnostics.Process.Start(psi);
        return p?.Id;
    }

    static string Dotnet()
    {
        var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(root))
        {
            foreach (var n in new[] { "dotnet.exe", "dotnet" }) { var p = Path.Combine(root, n); if (File.Exists(p)) return p; }
        }
        return OnPath("dotnet") ?? OnPath("dotnet.exe") ?? "dotnet";
    }

    static string? OnPath(string name)
    {
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(d)) continue;
            var p = Path.Combine(d, name);
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
