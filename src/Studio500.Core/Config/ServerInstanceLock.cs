// Copyright (c) Bartlow Enterprises. All rights reserved.
// One Studio500.Server per listen port (Mint 11/24: a second server on 4840 got "Address already in use", and starting it
// crashed the first one; see Plc/PlctagNative.cs for the crash). The second instance must find the running one
// before it touches any shared state (PKI, logs, users file, libplctag, the connections list) and exit nonzero.
//
// Two checks, both before anything else is opened:
//   1. an exclusive lock on <runtime dir>/studio500-server-<port>.lock, held for the life of the process
//      (.NET FileShare.None, an flock on Linux; released by the kernel if the process dies, so no stale lock);
//   2. a bind probe on the listen address and port (SO_REUSEADDR, never listen, closed at once), which also catches
//      a server from an older build that takes no lock. Nothing connects to the running server.
using System.Net;
using System.Net.Sockets;

namespace Studio500.Core.Config;

public sealed class ServerInstanceLock : IDisposable
{
    // Held here so the GC can never finalize the FileStream (and drop the lock) while the server runs.
    static readonly List<ServerInstanceLock> Held = new();
    readonly FileStream _lock;
    readonly string _infoPath;
    public string LockPath { get; }
    public int Port { get; }

    ServerInstanceLock(FileStream fs, string lockPath, string infoPath, int port) { _lock = fs; LockPath = lockPath; _infoPath = infoPath; Port = port; }

    /// <summary>XDG_RUNTIME_DIR (per user, tmpfs) when set, else the temp folder.</summary>
    public static string RuntimeDirectory(string? overrideDir = null)
        => overrideDir ?? (Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } x && Directory.Exists(x) ? x : Path.GetTempPath());

    /// <summary>
    /// Take the lock for this listen address and port. Null with a user-facing message when another Studio500.Server
    /// holds it or something already listens there. Touches only the lock and info files in the runtime directory.
    /// </summary>
    public static ServerInstanceLock? TryAcquire(IPAddress listen, int port, string configPath, out string? message, string? runtimeDir = null)
    {
        message = null;
        string dir = RuntimeDirectory(runtimeDir);
        string lockPath = Path.Combine(dir, $"studio500-server-{port}.lock");
        string infoPath = Path.Combine(dir, $"studio500-server-{port}.pid");
        FileStream? fs = null;
        try { fs = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None); }
        catch (IOException)
        {
            message = AlreadyRunning(port, ReadInfo(infoPath), "it holds " + lockPath);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            message = $"Studio500.Server cannot create its single-instance lock {lockPath}: {ex.Message}. Not starting.";
            return null;
        }
        if (PortInUse(listen, port) is string busy)
        {
            fs.Dispose();
            message = AlreadyRunning(port, ReadInfo(infoPath), busy);
            return null;
        }
        try
        {
            string tmp = infoPath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(tmp, $"pid {Environment.ProcessId}\nport {port}\nlisten {listen}\nconfig {configPath}\nstarted {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}\n");
            File.Move(tmp, infoPath, overwrite: true);
        }
        catch { /* the lock is what matters; the info file is for the message only */ }
        var held = new ServerInstanceLock(fs, lockPath, infoPath, port);
        lock (Held) Held.Add(held);
        return held;
    }

    /// <summary>Null when the address and port are free to bind; otherwise why not. Never listens, never connects.</summary>
    public static string? PortInUse(IPAddress listen, int port)
    {
        try
        {
            using var s = new Socket(listen.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            // SO_REUSEADDR: TIME_WAIT from a server that just stopped is not "in use"; a LISTEN socket still is.
            s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            s.Bind(new IPEndPoint(listen, port));
            return null;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            return $"{listen}:{port} is already in use";
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied)
        {
            // Windows: another program holds the port with exclusive use (WSAEACCES, 10013), which is what a
            // TcpListener does by default there. That is an instance clash, not a crash. Linux never gets here.
            return $"{listen}:{port} is already in use (another program holds it exclusively)";
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressNotAvailable)
        {
            return null; // not an instance clash; the OPC UA stack reports the bad listen address itself
        }
    }

    static string? ReadInfo(string infoPath)
    {
        try
        {
            var lines = File.ReadAllLines(infoPath);
            string? Get(string k) => lines.FirstOrDefault(l => l.StartsWith(k + " ", StringComparison.Ordinal))?[(k.Length + 1)..];
            return Get("pid") is string pid ? $"pid {pid}, started {Get("started") ?? "?"}, config {Get("config") ?? "?"}" : null;
        }
        catch { return null; }
    }

    static string AlreadyRunning(int port, string? info, string why)
        => $"Studio500.Server is already running on port {port}" + (info is null ? "" : $" ({info})") + $": {why}. "
         + "This instance exits without touching the PKI, logs, users file or libplctag. Stop the running server first, or use another port.";

    public void Dispose()
    {
        try { if (File.Exists(_infoPath) && File.ReadAllText(_infoPath).StartsWith($"pid {Environment.ProcessId}\n", StringComparison.Ordinal)) File.Delete(_infoPath); } catch { }
        _lock.Dispose();
        lock (Held) Held.Remove(this);
    }
}
