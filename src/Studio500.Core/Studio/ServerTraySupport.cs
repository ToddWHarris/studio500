// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Shared paths and helpers for the Studio 500 Server status window (and the older tray companion).
// A Server started with --no-tray stays headless (tests and scripts). A Server started from the suite gets --suite-parent and stops when that Launcher process exits. Closing the status window hides it to the tray icon while the Server is running.
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio500.Core.Studio;

public static class ServerTraySupport
{
    public const string NoTrayFlag = "--no-tray";
    public const string StatusFileName = "studio500-server-status.json";
    public const string StopFileName = "studio500-server.stop";
    public const string UiPidFileName = "studio500-server-status.pid";
    public const string UiRaiseFileName = "studio500-server-status.raise";
    public const string UiExitFileName = "studio500-server-status.exit";
    public const string SuiteParentFlag = "--suite-parent";
    public const int ServerBenchPort = 4840;
    public const int ServerEmulatorPort = 4841;

    public static string RuntimeDir()
    {
        if (OperatingSystem.IsWindows())
        {
            var tmp = Environment.GetEnvironmentVariable("TEMP")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(tmp))
                tmp = Path.GetTempPath();
            return Path.GetFullPath(tmp);
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(xdg)) return Path.GetFullPath(xdg);
        return "/tmp";
    }

    public static string StatusPath() => Path.Combine(RuntimeDir(), StatusFileName);
    public static string StopPath() => Path.Combine(RuntimeDir(), StopFileName);
    public static string UiPidPath() => Path.Combine(RuntimeDir(), UiPidFileName);
    public static string UiRaisePath() => Path.Combine(RuntimeDir(), UiRaiseFileName);
    public static string UiExitPath() => Path.Combine(RuntimeDir(), UiExitFileName);

    /// <summary>Stdout/stderr capture used when the status window (or the Launcher) starts the headless Server.</summary>
    public static string RedirectLogPath()
    {
        var dir = Studio500.Core.SuiteDataFolder.PathFor("logs");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "studio500-server.log");
    }

    public static void WriteStatus(int pid, string listen, string? endpoint, int sessions, string status = "running", string? logPath = null, IReadOnlyList<string>? sessionNames = null)
    {
        var obj = new StatusFile
        {
            Pid = pid,
            Listen = listen,
            Endpoint = endpoint,
            Sessions = sessions,
            Status = status,
            LogPath = logPath,
            SessionNames = sessionNames is { Count: > 0 } ? sessionNames.ToArray() : null
        };
        var json = JsonSerializer.Serialize(obj, JsonOptions);
        var path = StatusPath();
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    public static StatusFile? ReadStatus()
    {
        try
        {
            var path = StatusPath();
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<StatusFile>(File.ReadAllText(path), JsonOptions);
        }
        catch { return null; }
    }

    public static void ClearStatus()
    {
        try { if (File.Exists(StatusPath())) File.Delete(StatusPath()); } catch { }
        try { if (File.Exists(StopPath())) File.Delete(StopPath()); } catch { }
    }

    public static void RequestStop()
    {
        File.WriteAllText(StopPath(), DateTime.UtcNow.ToString("o") + "\n");
    }

    public static bool StopRequested() => File.Exists(StopPath());

    public static int EstablishedOn(int port)
    {
        try
        {
            int n = 0;
            foreach (var c in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
            {
                if (c.State != TcpState.Established) continue;
                if (c.LocalEndPoint.Port == port) n++;
            }
            return n;
        }
        catch { return 0; }
    }

    public static string FormatTooltip(string listen, int sessions, string? status = null)
    {
        var st = string.IsNullOrWhiteSpace(status) ? "Running" : status;
        if (sessions > 0) st += ", " + sessions + (sessions == 1 ? " session" : " sessions");
        return "Studio 500 Server\n" + listen + "\n" + st;
    }

    public static string? FindTrayDll(string? baseDir = null)
    {
        var env = Environment.GetEnvironmentVariable("STUDIO500_SERVER_TRAY");
        var candidates = new List<string?>();
        if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env);
        var dir = baseDir ?? AppContext.BaseDirectory;
        candidates.AddRange(SuiteLayout.Candidates(dir, SuiteLayout.ServerFolder, "Studio500.Server.Tray"));
        candidates.Add(Path.Combine(dir, "Studio500.Server.Tray.dll"));
        var cursor = new DirectoryInfo(dir);
        for (int i = 0; i < 8 && cursor is not null; i++, cursor = cursor.Parent)
        {
            candidates.Add(Path.Combine(cursor.FullName, "Studio500.Server.Tray", "bin", "Release", "net10.0", "Studio500.Server.Tray.dll"));
            candidates.Add(Path.Combine(cursor.FullName, "src", "Studio500.Server.Tray", "bin", "Release", "net10.0", "Studio500.Server.Tray.dll"));
        }
        return FirstExisting(candidates);
    }

    public static string? FindServerDll(string? baseDir = null)
    {
        var env = Environment.GetEnvironmentVariable("STUDIO500_SERVER");
        var candidates = new List<string?>();
        if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env);
        var dir = baseDir ?? AppContext.BaseDirectory;
        candidates.AddRange(SuiteLayout.Candidates(dir, SuiteLayout.ServerFolder, "Studio500.Server"));
        candidates.Add(Path.Combine(dir, "Studio500.Server.dll"));
        candidates.Add(Path.Combine(dir, "Studio500.Server.exe"));
        candidates.Add(Path.Combine(dir, "Studio500.Server"));
        var cursor = new DirectoryInfo(dir);
        for (int i = 0; i < 8 && cursor is not null; i++, cursor = cursor.Parent)
        {
            candidates.Add(Path.Combine(cursor.FullName, "Studio500.Server", "bin", "Release", "net10.0", "Studio500.Server.dll"));
            candidates.Add(Path.Combine(cursor.FullName, "src", "Studio500.Server", "bin", "Release", "net10.0", "Studio500.Server.dll"));
        }
        return FirstExisting(candidates);
    }

    static string? FirstExisting(IEnumerable<string?> candidates)
    {
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            try
            {
                var full = Path.GetFullPath(c);
                if (File.Exists(full)) return full;
            }
            catch { }
        }
        return null;
    }

    /// <summary>Start the headless Server with --no-tray (the status window is already open). Does not start a second Server if one is already running. Returns the new pid, or the existing pid.
    /// Optional --config / --plc-ip / --plc-port / --connections / --target are passed through. When no --config is given, the Server resolves a real project JSON for the selected station (including stations with no TagMapFile).</summary>
    public static int StartHeadlessServer(string? configPath = null, string? connectionsPath = null, string? plcIp = null, int? plcPort = null, string? target = null)
    {
        var existing = FindRunning();
        if (existing is { Pid: > 0 } live) return live.Pid;
        var app = FindServerDll() ?? throw new InvalidOperationException("Studio 500 Server was not found. Build Studio500.Server or set STUDIO500_SERVER.");
        var argv = new List<string> { NoTrayFlag };
        if (FindSuiteParentPid() is int parent)
        { argv.Add(SuiteParentFlag); argv.Add(parent.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        if (!string.IsNullOrWhiteSpace(configPath)) { argv.Add("--config"); argv.Add(configPath); }
        var list = connectionsPath ?? Studio500.Core.Plc.PlcConnectionStore.ResolvePath();
        if (!string.IsNullOrWhiteSpace(list) && File.Exists(list)) { argv.Add("--connections"); argv.Add(list); }
        if (!string.IsNullOrWhiteSpace(target)) { argv.Add("--target"); argv.Add(target); }
        if (!string.IsNullOrWhiteSpace(plcIp)) { argv.Add("--plc-ip"); argv.Add(plcIp); }
        if (plcPort is int port and > 0) { argv.Add("--plc-port"); argv.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        var (file, args) = CommandFor(app, argv.ToArray());
        var log = RedirectLogPath();
        // Start a fresh session log so the status window tails this run, not a leftover bench log.
        try { File.WriteAllText(log, ""); } catch { }
        var psi = new ProcessStartInfo
        {
            FileName = file,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(app) ?? AppContext.BaseDirectory
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start Studio 500 Server.");
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) try { File.AppendAllText(log, e.Data + Environment.NewLine); } catch { } };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) try { File.AppendAllText(log, e.Data + Environment.NewLine); } catch { } };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p.Id;
    }

    /// <summary>Ask the running Server to stop cleanly (stop file). Waits up to <paramref name="waitMs"/>. Removes a leftover run-state file if the process is gone. Returns true when the process is no longer alive.</summary>
    public static async Task<bool> StopHeadlessServer(int? pid, int waitMs = 15000)
    {
        try { RequestStop(); } catch { }
        var until = DateTime.UtcNow.AddMilliseconds(Math.Max(250, waitMs));
        while (DateTime.UtcNow < until)
        {
            if (pid is not int p || p <= 0 || !IsAlive(p)) break;
            await Task.Delay(200).ConfigureAwait(false);
        }
        bool gone = pid is not int p2 || p2 <= 0 || !IsAlive(p2);
        if (!gone && pid is int killPid)
        {
            try
            {
                using var proc = Process.GetProcessById(killPid);
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: false);
                    proc.WaitForExit(3000);
                }
            }
            catch { }
            gone = !IsAlive(killPid);
        }
        if (pid is int done)
        {
            try { RunStateFiles.Delete(RunStateFiles.Server, done); } catch { }
        }
        ClearStatus();
        return gone;
    }

    public static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;
        return RunStateFiles.PidAlive(pid);
    }

    /// <summary>Attach to a live Server from the status file, a run-state file, or a process listening on the known ports. Never invents a session count: missing data is 0.</summary>
    public static RunningServer? FindRunning()
    {
        var st = ReadStatus();
        if (st is { Pid: > 0 } && IsAlive(st.Pid))
        {
            bool up = ListenerUp(st.Pid, st.Listen);
            return new RunningServer(st.Pid, st.Listen, st.Endpoint, Math.Max(0, st.Sessions), st.SessionNames, st.Status, st.LogPath, up);
        }
        foreach (var f in RunStateFiles.Read(RunStateFiles.Server, prune: false))
        {
            if (!IsAlive(f.Pid)) continue;
            string? listen = st?.Listen;
            string? endpoint = st?.Endpoint;
            int sessions = st is { Pid: var sp } && sp == f.Pid ? Math.Max(0, st.Sessions) : 0;
            string[]? names = st is { Pid: var sp2 } && sp2 == f.Pid ? st.SessionNames : null;
            return new RunningServer(f.Pid, listen, endpoint, sessions, names, f.Running ? "running" : f.Mode, st?.LogPath, f.Running);
        }
        if (FindServerProcessPid() is int p && IsAlive(p))
        {
            string? listen = IsPortListening(ServerBenchPort) ? "127.0.0.1:" + ServerBenchPort
                : IsPortListening(ServerEmulatorPort) ? "127.0.0.1:" + ServerEmulatorPort
                : null;
            int sessions = PortOf(listen) is int port ? EstablishedOn(port) : 0;
            return new RunningServer(p, listen, listen, sessions, null, "running", null, listen is not null);
        }
        return null;
    }

    /// <summary>Pid of a live Studio500.Server process (not --set-user). Null when none is running.</summary>
    public static int? FindServerProcessPid()
    {
        var self = Environment.ProcessId;
        foreach (var (pid, cmd) in ListCommands())
        {
            if (pid == self) continue;
            if (cmd.IndexOf("--set-user", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (!SuiteLayout.CommandRuns(cmd, "Studio500.Server"))
                continue;
            if (cmd.IndexOf("Studio500.Server.Tray", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            return pid;
        }
        return null;
    }

    static IEnumerable<(int Pid, string Cmd)> ListCommands()
    {
        if (Directory.Exists("/proc"))
        {
            foreach (var dir in Directory.EnumerateDirectories("/proc"))
            {
                var name = Path.GetFileName(dir);
                if (!int.TryParse(name, out int pid)) continue;
                string cmd;
                try { cmd = File.ReadAllText(Path.Combine(dir, "cmdline")).Replace('\0', ' '); }
                catch { continue; }
                if (!string.IsNullOrWhiteSpace(cmd)) yield return (pid, cmd);
            }
            yield break;
        }
        foreach (var p in Process.GetProcesses())
        {
            string cmd;
            try { cmd = (p.ProcessName ?? "") + " " + (p.MainModule?.FileName ?? ""); }
            catch { p.Dispose(); continue; }
            int id;
            try { id = p.Id; } catch { p.Dispose(); continue; }
            p.Dispose();
            if (!string.IsNullOrWhiteSpace(cmd)) yield return (id, cmd);
        }
    }

    static bool ListenerUp(int pid, string? listen)
    {
        var files = RunStateFiles.Read(RunStateFiles.Server, prune: false).Where(f => f.Pid == pid).ToList();
        if (files.Count > 0) return files.Any(f => f.Running);
        if (PortOf(listen) is int n && n > 0) return IsPortListening(n);
        return IsAlive(pid);
    }

    public static int? PortOf(string? listen)
    {
        if (string.IsNullOrWhiteSpace(listen)) return null;
        var s = listen.Trim();
        int colon = s.LastIndexOf(':');
        if (colon < 0 || colon == s.Length - 1) return null;
        return int.TryParse(s[(colon + 1)..].Trim().TrimEnd('/'), out int p) && p is > 0 and <= 65535 ? p : null;
    }

    public static bool IsPortListening(int port)
    {
        try
        {
            foreach (var ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                if (ep.Port == port) return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>Newest studio500-server-*.log in a folder, else null.</summary>
    public static string? LatestRollingLog(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return null;
        try
        {
            return new DirectoryInfo(directory).GetFiles("studio500-server-*.log")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Select(f => f.FullName)
                .FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>The live Server log to tail: the path published in the status file, else the newest rolling file beside it, else the stdout redirect log when it exists.</summary>
    public static string? ResolveLogPath(StatusFile? st)
    {
        if (!string.IsNullOrWhiteSpace(st?.LogPath) && File.Exists(st.LogPath)) return st.LogPath;
        if (!string.IsNullOrWhiteSpace(st?.LogPath))
        {
            var dir = Path.GetDirectoryName(st.LogPath);
            var latest = LatestRollingLog(dir);
            if (latest is not null) return latest;
        }
        var redirect = RedirectLogPath();
        if (File.Exists(redirect)) return redirect;
        return st?.LogPath;
    }

    public static string TailLog(string? path, int maxLines = 200)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "";
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            var lines = new List<string>();
            while (reader.ReadLine() is string line)
            {
                lines.Add(line);
                if (lines.Count > maxLines) lines.RemoveAt(0);
            }
            return string.Join(Environment.NewLine, lines);
        }
        catch { return ""; }
    }

    public static bool TryClaimUi()
    {
        var path = UiPidPath();
        try
        {
            if (File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), out int pid) && pid != Environment.ProcessId && IsAlive(pid))
                return false;
            File.WriteAllText(path, Environment.ProcessId.ToString() + "\n");
            return true;
        }
        catch { return true; }
    }

    public static int? ExistingUiPid()
    {
        try
        {
            var path = UiPidPath();
            if (!File.Exists(path)) return null;
            if (int.TryParse(File.ReadAllText(path).Trim(), out int pid) && pid != Environment.ProcessId && IsAlive(pid))
                return pid;
        }
        catch { }
        return null;
    }

    public static void ClearUiPid()
    {
        try { if (File.Exists(UiPidPath())) File.Delete(UiPidPath()); } catch { }
        try { if (File.Exists(UiRaisePath())) File.Delete(UiRaisePath()); } catch { }
    }

    public static void RequestRaise()
    {
        try { File.WriteAllText(UiRaisePath(), DateTime.UtcNow.ToString("o") + "\n"); } catch { }
    }

    public static bool ConsumeRaise()
    {
        var path = UiRaisePath();
        if (!File.Exists(path)) return false;
        try { File.Delete(path); } catch { }
        return true;
    }

    public static int? ParseSuiteParent(IReadOnlyList<string> args)
    {
        for (int i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == SuiteParentFlag
                && int.TryParse(args[i + 1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int pid)
                && pid > 0)
                return pid;
        }
        return null;
    }

    /// <summary>True when a suite parent pid was set and that process is no longer alive.</summary>
    public static bool SuiteParentGone(int? pid) => pid is int p && p > 0 && !IsAlive(p);

    /// <summary>Pid of a live interactive Studio 500 Launcher (not --start-server / --resolve / --version / --help / --capture).</summary>
    public static int? FindSuiteParentPid()
    {
        foreach (var (pid, cmd) in ListCommands())
        {
            if (!SuiteLayout.CommandRuns(cmd, "Studio500.Launcher"))
                continue;
            if (cmd.IndexOf("--start-server", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (cmd.IndexOf("--resolve", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (cmd.IndexOf("--version", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (cmd.IndexOf("--help", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (cmd.IndexOf("--capture", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            return pid;
        }
        return null;
    }

    /// <summary>Start the Server status window (tray icon) if it is not already open. Returns the pid, or null when the tray is not found.</summary>
    public static int? EnsureStatusWindow()
    {
        if (ExistingUiPid() is int pid) return pid;
        var tray = FindTrayDll();
        if (tray is null) return null;
        var (file, args) = CommandFor(tray, Array.Empty<string>());
        var psi = new ProcessStartInfo
        {
            FileName = file,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(tray) ?? AppContext.BaseDirectory
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return Process.Start(psi)?.Id;
    }

    public static void RequestUiExit()
    {
        try { File.WriteAllText(UiExitPath(), DateTime.UtcNow.ToString("o") + "\n"); } catch { }
    }

    /// <summary>Pid named by --suite-parent on a live headless Server, if any.</summary>
    public static int? SuiteParentOfRunningServer()
    {
        if (FindServerProcessPid() is not int pid) return null;
        foreach (var (p, cmd) in ListCommands())
        {
            if (p != pid) continue;
            return ParseSuiteParent(cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
        return null;
    }

    /// <summary>True when a close of the status window should hide it to the tray (a Server is running and listening). When false, a close should end the status process.</summary>
    public static bool HideStatusOnClose() =>
        FindRunning() is { Pid: > 0, ListenerUp: true };

    /// <summary>True when the status window and tray icon should exit: a recent UI-exit request, or the remembered suite-parent Launcher is gone.</summary>
    public static bool ShouldStatusUiExit(int? suiteParent, bool consumeExitFile = true)
    {
        if (consumeExitFile && ConsumeUiExit()) return true;
        return SuiteParentGone(suiteParent);
    }

    public static bool ConsumeUiExit()
    {
        var path = UiExitPath();
        if (!File.Exists(path)) return false;
        try
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
            File.Delete(path);
            // Ignore a leftover file from an earlier run (headless tests or a previous session).
            return age <= TimeSpan.FromSeconds(30);
        }
        catch
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            return false;
        }
    }

    /// <summary>Ask a live status window to exit. No-op when the status process is not running (headless --no-tray stays unchanged).</summary>
    public static void RequestUiExitIfStatusWindowOpen()
    {
        if (ExistingUiPid() is int pid && IsAlive(pid))
            RequestUiExit();
    }

    /// <summary>Ask the status window to exit, wait, then stop the process if it is still alive.</summary>
    public static void StopStatusWindow(int waitMs = 8000)
    {
        try { RequestUiExit(); } catch { }
        var until = DateTime.UtcNow.AddMilliseconds(Math.Max(250, waitMs));
        while (DateTime.UtcNow < until)
        {
            if (ExistingUiPid() is not int p || !IsAlive(p)) break;
            Thread.Sleep(200);
        }
        if (ExistingUiPid() is int killPid && IsAlive(killPid))
        {
            try
            {
                using var proc = Process.GetProcessById(killPid);
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: false);
                    proc.WaitForExit(3000);
                }
            }
            catch { }
        }
        ClearUiPid();
        try { if (File.Exists(UiExitPath())) File.Delete(UiExitPath()); } catch { }
    }

    /// <summary>Stop the headless Server and the status window. Used when the Studio 500 Launcher exits .</summary>
    public static bool StopSuiteServer(int waitMs = 15000)
    {
        int? pid = FindRunning()?.Pid ?? FindServerProcessPid();
        bool gone = true;
        if (pid is int p && p > 0)
            gone = StopHeadlessServer(p, waitMs).GetAwaiter().GetResult();
        else
            ClearStatus();
        StopStatusWindow(Math.Min(waitMs, 8000));
        return gone && (pid is not int left || !IsAlive(left));
    }

    public static (string File, List<string> Args) CommandFor(string path, string[] args)
    {
        path = SuiteLayout.PreferAppHost(path);
        var list = new List<string>();
        if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            list.Add(path);
            list.AddRange(args);
            var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (!string.IsNullOrWhiteSpace(root))
            {
                var unix = Path.Combine(root, "dotnet");
                var win = Path.Combine(root, "dotnet.exe");
                if (File.Exists(win)) return (win, list);
                if (File.Exists(unix)) return (unix, list);
            }
            return ("dotnet", list);
        }
        list.AddRange(args);
        return (path, list);
    }

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    public sealed class StatusFile
    {
        public int Pid { get; set; }
        public string? Listen { get; set; }
        public string? Endpoint { get; set; }
        public int Sessions { get; set; }
        public string? Status { get; set; }
        public string? LogPath { get; set; }
        public string[]? SessionNames { get; set; }
    }

    public readonly record struct RunningServer(int Pid, string? Listen, string? Endpoint, int Sessions, string[]? SessionNames, string? Status, string? LogPath, bool ListenerUp);
}
