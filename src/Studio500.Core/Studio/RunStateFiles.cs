// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Shared Studio 500 run-state file contract (via, agreed with for View).
// Directory: ~/.local/state/studio500/run-state/ (Linux / macOS; mode 0700), %LOCALAPPDATA%\studio500\run-state (Windows).
// One file per process: <module>-<pid>.json, module = logic | sim | view | server | emulator.
//   { "module": "logic", "pid": 12345, "running": true, "mode": "run", "updated_utc": "2026-11-26T22:00:00Z" }
// Written atomically (temp file + move) on every state change and as a heartbeat every 2 s; deleted on clean exit.
// "running" is true ONLY when the module is actively running: Logic online in RUN, Machine Sim with the sim loop running,
// Server listening, Emulator in RUN, View Runtime / Test Run. The Launcher tile animates only for a live (pid alive),
// fresh (updated within 15 s) file with running = true; a dead pid or stale file is ignored and pruned.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio500.Core.Studio;

public sealed record RunStateRecord(
    [property: JsonPropertyName("module")] string Module,
    [property: JsonPropertyName("pid")] int Pid,
    [property: JsonPropertyName("running")] bool Running,
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("updated_utc")] string UpdatedUtc);

public static class RunStateFiles
{
    public const string Logic = "logic", Sim = "sim", View = "view", Server = "server", Emulator = "emulator";
    public static readonly string[] Modules = { Logic, Sim, View, Server, Emulator };
    /// <summary>A file older than this is stale (ignored and pruned).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(15);
    /// <summary>Writers refresh their file this often.</summary>
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(2);

    /// <summary>Overrides the directory (Verify uses a temp folder). Also read from STUDIO500_RUN_STATE_DIR.</summary>
    public static string? DirectoryOverride { get; set; }

    public static string Dir()
    {
        if (DirectoryOverride is { Length: > 0 } o) return o;
        if (Environment.GetEnvironmentVariable("STUDIO500_RUN_STATE_DIR") is { Length: > 0 } e) return e;
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "studio500", "run-state");
        var home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "state", "studio500", "run-state");
    }

    public static string FileName(string module, int pid) => module + "-" + pid.ToString(CultureInfo.InvariantCulture) + ".json";

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static string Serialize(RunStateRecord s) => JsonSerializer.Serialize(s, Json);

    public static RunStateRecord? Parse(string json)
    {
        try
        {
            var s = JsonSerializer.Deserialize<RunStateRecord>(json, Json);
            return s is null || string.IsNullOrWhiteSpace(s.Module) || s.Pid <= 0 ? null : s;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Atomic write of this process's file (temp file in the same folder, then move over).</summary>
    public static void Write(string module, bool running, string mode, int? pid = null, DateTime? nowUtc = null)
    {
        var dir = Dir();
        EnsureDir(dir);
        int p = pid ?? Environment.ProcessId;
        var st = new RunStateRecord(module, p, running, mode, (nowUtc ?? DateTime.UtcNow).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        var path = Path.Combine(dir, FileName(module, p));
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(tmp, Serialize(st));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Clean exit: delete this process's file.</summary>
    public static void Delete(string module, int? pid = null)
    {
        try { File.Delete(Path.Combine(Dir(), FileName(module, pid ?? Environment.ProcessId))); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static void EnsureDir(string dir)
    {
        if (Directory.Exists(dir)) return;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir);
        else Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public static bool PidAlive(int pid)
    {
        if (pid <= 0) return false;
        if (Directory.Exists("/proc")) return Directory.Exists("/proc/" + pid.ToString(CultureInfo.InvariantCulture));
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>True when the state counts: pid alive, not <paramref name="selfPid"/>, updated within MaxAge.</summary>
    public static bool IsLive(RunStateRecord s, DateTime nowUtc, Func<int, bool> alive, int selfPid)
    {
        if (s.Pid == selfPid || !alive(s.Pid)) return false;
        if (!DateTime.TryParse(s.UpdatedUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) return false;
        var age = nowUtc - t;
        return age <= MaxAge && age >= TimeSpan.FromSeconds(-30);
    }

    /// <summary>Live, fresh states for one module (dead or stale files are pruned when <paramref name="prune"/>).</summary>
    public static List<RunStateRecord> Read(string module, DateTime? nowUtc = null, Func<int, bool>? alive = null, int? selfPid = null, bool prune = true)
    {
        var list = new List<RunStateRecord>();
        var dir = Dir();
        if (!Directory.Exists(dir)) return list;
        var now = nowUtc ?? DateTime.UtcNow;
        alive ??= PidAlive;
        int self = selfPid ?? Environment.ProcessId;
        foreach (var f in Directory.EnumerateFiles(dir, module + "-*.json"))
        {
            RunStateRecord? s;
            try { s = Parse(File.ReadAllText(f)); } catch (IOException) { continue; }
            if (s is null || !string.Equals(s.Module, module, StringComparison.Ordinal)) continue;
            if (IsLive(s, now, alive, self)) list.Add(s);
            else if (prune && s.Pid != self) { try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        return list;
    }

    /// <summary>True when any live, fresh file of the module says running.</summary>
    public static bool AnyRunning(string module, DateTime? nowUtc = null, Func<int, bool>? alive = null, int? selfPid = null)
        => Read(module, nowUtc, alive, selfPid).Any(s => s.Running);

    /// <summary>True when any live, fresh file of the module exists (running or not).</summary>
    public static bool AnyFile(string module, DateTime? nowUtc = null, Func<int, bool>? alive = null, int? selfPid = null)
        => Read(module, nowUtc, alive, selfPid, prune: false).Count > 0;
}

/// <summary>Heartbeat writer for one module in this process: Set() on every state change, a 2 s timer refresh, Stop() on
/// exit (deletes the file). Write errors are ignored (the indicator must never break the app).</summary>
public sealed class RunStateWriter : IDisposable
{
    readonly string _module;
    readonly Timer _timer;
    bool _running; string _mode = "stopped"; bool _stopped;
    readonly object _gate = new();

    public RunStateWriter(string module, string initialMode = "stopped")
    {
        _module = module; _mode = initialMode;
        _timer = new Timer(_ => Flush(), null, TimeSpan.Zero, RunStateFiles.Heartbeat);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
    }

    public bool Running { get { lock (_gate) return _running; } }

    public void Set(bool running, string mode)
    {
        bool changed;
        lock (_gate) { changed = running != _running || mode != _mode; _running = running; _mode = mode; }
        if (changed) Flush();
    }

    void Flush()
    {
        lock (_gate)
        {
            if (_stopped) return;
            try { RunStateFiles.Write(_module, _running, _mode); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_stopped) return;
            _stopped = true;
            _timer.Dispose();
            RunStateFiles.Delete(_module);
        }
    }

    public void Dispose() => Stop();
}

/// <summary>
/// Launcher 1.1.12 tile rule: a tile animates ONLY when its module is actively running, never because a
/// process merely exists. Logic and Machine Sim: a live, fresh run-state file with running = true. Admin Settings: always dim.
/// Server: its file, else (older server, no file) a server process with a bound TCP listener. Emulator: its file, else
/// GET /health on the emulator's admin port reporting run = true. View: its file once View writes one, else a View
/// process started WITHOUT --design (Designer editing stays dim). The Launcher's own pid never counts.
/// </summary>
public static class LauncherTileState
{
    public sealed record Probes(
        Func<string, bool> FileRunning,
        Func<string, bool> FileExists,
        Func<int, bool> PidListening,
        Func<int, bool> EmulatorAdminRun);

    static bool Has(string cmd, string token) => cmd.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>The emulator admin port from a command line (--admin-port N), else the emulator default 17631.</summary>
    public static int AdminPortOf(string cmd)
    {
        var parts = cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i++)
            if (parts[i] == "--admin-port" && int.TryParse(parts[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)) return p;
        return 17631;
    }

    /// <summary>A View command line that is the runtime or a test run (not the Designer, not a --resolve / --version probe).</summary>
    public static bool IsViewRuntimeCommand(string cmd) => !Has(cmd, "--design") && !Has(cmd, "--resolve") && !Has(cmd, "--version") && !Has(cmd, "--help");

    public static HashSet<SuiteModule> Running(IEnumerable<(int Pid, string Cmd)> commands, int selfPid, Probes probes, IEnumerable<string>? viewNames = null)
    {
        var set = new HashSet<SuiteModule>();
        var procs = commands.Where(c => c.Pid != selfPid).Select(c => (c.Pid, c.Cmd, M: SuiteModules.Classify(c.Cmd, viewNames))).ToList();
        if (probes.FileRunning(RunStateFiles.Logic)) set.Add(SuiteModule.Logic);
        if (probes.FileRunning(RunStateFiles.Sim)) set.Add(SuiteModule.MachineSim);
        if (probes.FileRunning(RunStateFiles.Server)
            || (!probes.FileExists(RunStateFiles.Server) && procs.Any(p => p.M == SuiteModule.Server && probes.PidListening(p.Pid))))
            set.Add(SuiteModule.Server);
        if (probes.FileRunning(RunStateFiles.Emulator)
            || procs.Where(p => p.M == SuiteModule.Emulator).Select(p => AdminPortOf(p.Cmd)).Distinct()
                    .Any(port => port != HmiLaunch.ForbiddenAdminPort && probes.EmulatorAdminRun(port)))
            set.Add(SuiteModule.Emulator);
        if (probes.FileExists(RunStateFiles.View) ? probes.FileRunning(RunStateFiles.View)
            : procs.Any(p => p.M == SuiteModule.View && IsViewRuntimeCommand(p.Cmd)))
            set.Add(SuiteModule.View);
        // Admin Settings is a configuration tool, never "running".
        return set;
    }

    /// <summary>Parse GET /health from the emulator: true when "run" is true.</summary>
    public static bool HealthSaysRun(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.TryGetProperty("run", out var r) && r.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }
}
