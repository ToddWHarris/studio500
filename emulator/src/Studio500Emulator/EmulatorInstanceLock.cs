// One emulator per port. Modeled on Studio500.Core ServerInstanceLock (Studio500.Server 1.0.2).
// Before anything shared is touched, for each fixed listen port (ENIP and admin; port 0 = ephemeral is skipped):
//   1. an exclusive lock on <runtime dir>/studio500-ml1100-emulator-<port>.lock, held for the life of the process
//      (.NET FileShare.None = flock on Linux; the kernel drops it when the process dies, so no stale lock);
//   2. a bind probe on the address and port (SO_REUSEADDR only, never listens, closed at once). It catches an
//      emulator from an older build that takes no lock, and anything else listening there.
// The runtime dir is XDG_RUNTIME_DIR when set and present, else the temp folder (/tmp on Linux).
// <port>.pid next to the lock holds "pid N" and the ports for the second instance's message.
using System.Net;
using System.Net.Sockets;

namespace Studio500Emulator;

public sealed class EmulatorInstanceLock : IDisposable
{
    /// <summary>Exit code when another emulator already holds a port.</summary>
    public const int AlreadyRunningExitCode = 3;

    private static readonly List<EmulatorInstanceLock> Held = new();
    private readonly List<(FileStream Lock, string Info)> _files = new();

    public IReadOnlyList<string> LockPaths { get; }

    private EmulatorInstanceLock(List<(FileStream, string)> files, List<string> paths) { _files = files; LockPaths = paths; }

    public static string RuntimeDirectory(string? overrideDir = null)
        => overrideDir ?? (Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } x && Directory.Exists(x) ? x : Path.GetTempPath());

    public static string LockPath(int port, string? runtimeDir = null) => Path.Combine(RuntimeDirectory(runtimeDir), $"studio500-ml1100-emulator-{port}.lock");
    private static string InfoPath(int port, string? runtimeDir) => Path.Combine(RuntimeDirectory(runtimeDir), $"studio500-ml1100-emulator-{port}.pid");

    /// <summary>Lock every nonzero port. Null with a message when one is taken; nothing is left held in that case.</summary>
    public static EmulatorInstanceLock? TryAcquire(IPAddress bind, IReadOnlyList<int> ports, out string? message, string? runtimeDir = null)
    {
        message = null;
        var files = new List<(FileStream, string)>();
        var paths = new List<string>();
        string portList = string.Join(", ", ports.Where(p => p != 0));
        foreach (int port in ports.Distinct())
        {
            if (port == 0) continue;
            string lockPath = LockPath(port, runtimeDir), info = InfoPath(port, runtimeDir);
            FileStream fs;
            try { fs = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None); }
            catch (IOException)
            {
                Release(files);
                message = AlreadyRunning(port, ReadInfo(info), "it holds " + lockPath);
                return null;
            }
            catch (UnauthorizedAccessException ex)
            {
                Release(files);
                message = $"Emulator cannot create its single-instance lock {lockPath}: {ex.Message}. Not starting.";
                return null;
            }
            files.Add((fs, info));
            paths.Add(lockPath);
            if (PortInUse(bind, port) is string busy)
            {
                Release(files);
                message = AlreadyRunning(port, ReadInfo(info), busy);
                return null;
            }
        }
        foreach (var (_, info) in files)
        {
            try
            {
                string tmp = info + "." + Environment.ProcessId + ".tmp";
                File.WriteAllText(tmp, $"pid {Environment.ProcessId}\nports {portList}\nbind {bind}\nstarted {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}\n");
                File.Move(tmp, info, overwrite: true);
            }
            catch { /* the lock is what matters; the info file only feeds the message */ }
        }
        var held = new EmulatorInstanceLock(files, paths);
        lock (Held) Held.Add(held);
        return held;
    }

    /// <summary>Null when the port is free to bind; otherwise why not. Never listens, never connects.</summary>
    public static string? PortInUse(IPAddress bind, int port)
    {
        try
        {
            using var s = new Socket(bind.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            // Linux: raw SO_REUSEADDR only (SOL_SOCKET 1, SO_REUSEADDR 2), so TIME_WAIT left by an emulator that just
            // stopped is not "in use" but a LISTEN socket is. Not .NET ReuseAddress: on Linux that also sets
            // SO_REUSEPORT, and then the probe would bind next to an older emulator build that listens with
            // SO_REUSEPORT and report the port free. Other OSes: no option (Windows SO_REUSEADDR allows a hijack bind).
            if (OperatingSystem.IsLinux()) s.SetRawSocketOption(1, 2, BitConverter.GetBytes(1));
            s.Bind(new IPEndPoint(bind, port));
            return null;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            return $"{bind}:{port} is already in use";
        }
    }

    private static string? ReadInfo(string info)
    {
        try
        {
            var lines = File.ReadAllLines(info);
            string? Get(string k) => lines.FirstOrDefault(l => l.StartsWith(k + " ", StringComparison.Ordinal))?[(k.Length + 1)..];
            return Get("pid") is string pid ? $"pid {pid}, ports {Get("ports") ?? "?"}, started {Get("started") ?? "?"}" : null;
        }
        catch { return null; }
    }

    private static string AlreadyRunning(int port, string? info, string why)
        => $"Emulator already running on port {port}" + (info is null ? "" : $" ({info})") + $": {why}. "
         + "This instance exits without binding or loading anything. Stop the running emulator first, or use other ports (--port, --admin-port).";

    private static void Release(List<(FileStream Lock, string Info)> files)
    {
        foreach (var (fs, _) in files) fs.Dispose();
        files.Clear();
    }

    public void Dispose()
    {
        foreach (var (fs, info) in _files)
        {
            try { if (File.Exists(info) && File.ReadAllText(info).StartsWith($"pid {Environment.ProcessId}\n", StringComparison.Ordinal)) File.Delete(info); } catch { }
            fs.Dispose();
        }
        _files.Clear();
        lock (Held) Held.Remove(this);
    }
}
