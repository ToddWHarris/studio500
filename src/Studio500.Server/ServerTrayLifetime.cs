// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Publishes live Server status (pid, endpoint, real session count, log path) and stops the server
// when the status window asks (stop file). Does not auto-start the status window; the Launcher Server
// tile opens it. Stops the Server when --suite-parent names a Launcher that has exited.
using System.Diagnostics;
using Studio500.Core.Studio;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Opc.Ua.Server;

namespace Studio500.Server;

static class ServerTrayLifetime
{
    static Timer? _timer;
    static int _port;
    static string _listen = "";
    static string _endpoint = "";
    static string? _logDir;
    static IServiceProvider? _services;
    static int? _suiteParent;

    public static void EnsureStarted(IHostApplicationLifetime lifetime, ILogger log, string listenAddress, int port, string endpoint, IServiceProvider? services = null, string? logDir = null, int? suiteParent = null)
    {
        _suiteParent = suiteParent is int p && p > 0 ? p : null;
        _port = port;
        _listen = string.IsNullOrWhiteSpace(listenAddress) ? "127.0.0.1" : listenAddress;
        if (!_listen.Contains(':')) _listen += ":" + port;
        _endpoint = endpoint;
        _services = services;
        _logDir = logDir;
        try { if (File.Exists(ServerTraySupport.StopPath())) File.Delete(ServerTraySupport.StopPath()); } catch { }
        Publish();
        _timer ??= new Timer(_ =>
        {
            try
            {
                if (ServerTraySupport.StopRequested())
                {
                    log.LogInformation("Server status window requested a clean shutdown.");
                    lifetime.StopApplication();
                    return;
                }
                if (ServerTraySupport.SuiteParentGone(_suiteParent))
                {
                    log.LogInformation("Studio 500 Launcher (pid {Parent}) is gone; stopping the Server.", _suiteParent);
                    ServerTraySupport.RequestUiExitIfStatusWindowOpen();
                    lifetime.StopApplication();
                    return;
                }
                Publish();
            }
            catch (Exception ex) { log.LogDebug("Server status: {Message}", ex.Message); }
        }, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
        // Server 1.0.6 / 1.1.2: the Launcher Server tile opens the status window. The headless Server no longer
        // auto-starts a tray companion; Start Station and --start-server call EnsureStatusWindow instead.
        log.LogInformation("Server status publisher is running for {Listen} (pid {Pid}).", _listen, Environment.ProcessId);
    }

    public static void Stop()
    {
        try { _timer?.Dispose(); } catch { }
        _timer = null;
        ServerTraySupport.ClearStatus();
    }

    static void Publish()
    {
        var (sessions, names) = LiveSessions();
        var logPath = ServerTraySupport.LatestRollingLog(_logDir) ?? ServerTraySupport.RedirectLogPath();
        ServerTraySupport.WriteStatus(Environment.ProcessId, _listen, _endpoint, sessions, "running", logPath, names);
    }

    /// <summary>Real OPC UA SessionManager count and names when the hosted server exposes them; otherwise the real number of established TCP connections on the listen port. Never invents a count.</summary>
    static (int Count, IReadOnlyList<string> Names) LiveSessions()
    {
        try
        {
            var sm = ResolveSessionManager();
            if (sm is not null)
            {
                var list = sm.GetSessions();
                var names = new List<string>();
                if (list is not null)
                {
                    foreach (var item in list)
                    {
                        if (item is ISession s)
                        {
                            var label = ((s.SessionName is { Length: > 0 } n) ? n : "session") + " " + s.Id;
                            names.Add(label.Trim());
                        }
                    }
                }
                return (names.Count, names);
            }
        }
        catch { }
        int tcp = _port > 0 ? ServerTraySupport.EstablishedOn(_port) : 0;
        return (tcp, Array.Empty<string>());
    }

    static ISessionManager? ResolveSessionManager()
    {
        var sp = _services;
        if (sp is null) return null;
        try
        {
            var sm = sp.GetService<ISessionManager>();
            if (sm is not null) return sm;
        }
        catch { }
        try
        {
            var intern = sp.GetService<IServerInternal>();
            if (intern?.SessionManager is ISessionManager sm2) return sm2;
        }
        catch { }
        try
        {
            var std = sp.GetService<StandardServer>();
            if (std is IServerInternal intern2) return intern2.SessionManager;
        }
        catch { }
        return null;
    }
}
