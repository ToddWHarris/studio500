// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.3: the shared Studio 500 run-state file (contract agreed with for Launcher 1.1.12).
// One file per process: <dir>/view-<pid>.json with module, pid, running, mode, updated_utc.
// Written atomically (view-<pid>.json.tmp then rename), on every state change and every 2.5 s as a heartbeat,
// and deleted on Dispose (clean exit). I/O errors are swallowed so the UI never crashes on them.
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Studio500.View.Comms;

public static class RunStateModes
{
    public const string Runtime = "runtime";
    public const string TestRun = "test_run";
    public const string Edit = "edit";
    public const string Stopped = "stopped";
    public const string Fault = "fault";

    /// <summary>View Runtime: running/"runtime" only while polling with good polls; "fault" on comms lost; "stopped" otherwise.</summary>
    public static (bool Running, string Mode) ForRuntime(RunIndicatorState s) => s switch
    {
        RunIndicatorState.Running => (true, Runtime),
        RunIndicatorState.Fault => (false, Fault),
        _ => (false, Stopped),
    };

    /// <summary>View Designer: running/"test_run" only while a Test Run is running; "edit" otherwise.</summary>
    public static (bool Running, string Mode) ForDesigner(bool testRunRunning) => testRunRunning ? (true, TestRun) : (false, Edit);
}

public sealed class RunStateFile : IDisposable
{
    /// <summary>Overrides the directory (tests); the real directory is never touched when it is set.</summary>
    public const string DirEnv = "STUDIO500_RUN_STATE_DIR";
    public const int HeartbeatMs = 2500;

    readonly object _lock = new();
    readonly Func<DateTime> _utcNow;
    Timer? _timer;
    bool _disposed;

    public string Module { get; }
    public int Pid { get; }
    public string Directory { get; }
    public string FilePath { get; }
    public bool Running { get; private set; }
    public string Mode { get; private set; }
    /// <summary>Number of successful writes (tests).</summary>
    public int Writes { get; private set; }

    /// <summary>~/.local/state/studio500/run-state on Linux and macOS, %LOCALAPPDATA%\studio500\run-state on Windows,
    /// or STUDIO500_RUN_STATE_DIR when set.</summary>
    public static string DefaultDirectory()
    {
        var o = Environment.GetEnvironmentVariable(DirEnv);
        if (!string.IsNullOrWhiteSpace(o)) return o;
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "studio500", "run-state");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "state", "studio500", "run-state");
    }

    /// <param name="heartbeat">false in tests that drive Heartbeat() themselves.</param>
    public RunStateFile(string? directory = null, string module = "view", int? pid = null, bool running = false,
        string mode = RunStateModes.Stopped, Func<DateTime>? utcNow = null, bool heartbeat = true)
    {
        Module = module;
        Pid = pid ?? Environment.ProcessId;
        Directory = directory ?? DefaultDirectory();
        FilePath = Path.Combine(Directory, $"{module}-{Pid}.json");
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        Running = running;
        Mode = mode;
        Write();
        if (heartbeat) _timer = new Timer(_ => Heartbeat(), null, HeartbeatMs, HeartbeatMs);
    }

    /// <summary>Writes at once when the state changes; no write when it is the same.</summary>
    public void Set(bool running, string mode)
    {
        lock (_lock)
        {
            if (_disposed || (running == Running && mode == Mode)) return;
            Running = running;
            Mode = mode;
            WriteLocked();
        }
    }

    public void Set((bool Running, string Mode) s) => Set(s.Running, s.Mode);

    /// <summary>Refreshes updated_utc (the timer calls it every 2.5 s).</summary>
    public void Heartbeat() => Write();

    void Write() { lock (_lock) { if (!_disposed) WriteLocked(); } }

    public static string ToJson(string module, int pid, bool running, string mode, DateTime utc)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("module", module);
            w.WriteNumber("pid", pid);
            w.WriteBoolean("running", running);
            w.WriteString("mode", mode);
            w.WriteString("updated_utc", utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    void WriteLocked()
    {
        var tmp = FilePath + ".tmp";
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(tmp, ToJson(Module, Pid, Running, Mode, _utcNow()), new UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
            Writes++;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    /// <summary>Stops the heartbeat and deletes view-&lt;pid&gt;.json (clean exit).</summary>
    public void Dispose()
    {
        Timer? t;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            t = _timer; _timer = null;
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { /* ignore */ }
            try { if (File.Exists(FilePath + ".tmp")) File.Delete(FilePath + ".tmp"); } catch { /* ignore */ }
        }
        t?.Dispose();
    }
}
