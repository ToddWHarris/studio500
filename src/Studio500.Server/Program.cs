// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio 500 OPC UA server. Cross-platform: Windows and Linux.
// Reads every configured tag. Writes only whitelisted tags (WritePolicy) for
// users with the Operator role, after checking the PLC permissive, with an
// append-only audit log. Anonymous sessions are read-only.
//
// Usage: Studio500.Server --config <path-to-project.json> [--validate]
//        Studio500.Server --list-users
//        Studio500.Server --set-user <name> [--role Engineer|Operator|Observer] [--password-env <VAR>]
//        Studio500.Server --remove-user <name>
//        Studio500.Server --reset-password <name> [--password-env <VAR>]
//        Studio500.Server --users-file <path>   (shared store override; default ~/.config/studio500/users.json)
//        Studio500.Server --config <file> --regenerate-cert [--backup-dir <folder>]
//        Studio500.Server --browse [<driver name>] [--connections <file>]   (Device Browser browse, prints the device rows)
//        Studio500.Server --list-interfaces   (local IPv4 interfaces for the EtherNet/IP Driver browse picker)
//
// The server watches its config file. When the file changes and the new config
// is valid, the server stops and restarts with the new address space (clients
// reconnect). An invalid edit is logged and ignored; the old config keeps running.

using System.Net;
using System.Text;
using System.Globalization;
using Studio500.Core;
using Studio500.Core.Studio;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Logging;
using Studio500.Core.Security;
using Studio500.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Server;
using Opc.Ua.Server.Hosting;

if (args.Contains("--version") || args.Contains("-V"))
{
    Console.WriteLine(ServerRevision.VersionText());
    return 0;
}

if (args.Contains("--list-interfaces"))
{
    foreach (var i in NetworkBrowse.LocalIPv4Interfaces()) Console.WriteLine(i.Display);
    return 0;
}

if (args.Contains("--browse"))
    return await BrowseCommand(args).ConfigureAwait(false);

if (IsUserStoreCommand(args))
{
    try { return SharedUserCommand(args); }
    catch (PasswordInputException ex) { Console.Error.WriteLine(ex.Message); return 2; }
}

if (args.Contains("--self-test-single-instance"))
    return await SingleInstanceSelfTest().ConfigureAwait(false);

bool selfTestListen = args.Contains("--self-test-listen");
string? configPath = ArgValue(args, "--config") ?? FirstPositional(args);
string? plcIpOverride = ArgValue(args, "--plc-ip");
string? plcPortOverride = ArgValue(args, "--plc-port");

// --target picks a station from the local RSLinx-style connections list (default: last selected, else bench).
Action? saveSelection = null;
ServerInstanceLock? instanceLock = null;
PlcStation? targetStation = null;
string? targetArg = ArgValue(args, "--target");
string? connectionsPath = ArgValue(args, "--connections");
if (!selfTestListen && !args.Contains("--help") && !args.Contains("-h") && (targetArg is not null || configPath is null))
{
    var listPath = connectionsPath ?? PlcConnectionStore.ResolvePath();
    PlcContactGuard.ConnectionsPath = listPath;
    var list = PlcConnectionStore.LoadOrSeed(listPath);
    var station = targetArg is null
        ? PlcConnectionStore.Selected(list)
        : PlcConnectionStore.FindStation(list, targetArg);
    if (station is null)
    {
        Console.Error.WriteLine("No station matches --target " + (targetArg ?? "(default)") + ". Edit Communications > Configure Drivers, or seed " + listPath + ".");
        return 1;
    }
    if (NetworkBrowse.IsExcluded(list, station.Ip))
    {
        Console.Error.WriteLine("Refusing --target " + station.Name + ": " + PlcContactGuard.RefusalText(station.Ip.Trim()));
        return 1;
    }
    if (targetArg is not null)
    {
        // Saved only after the single-instance lock is taken, so a second server never writes the shared list.
        string stationId = station.Id;
        saveSelection = () => { PlcConnectionStore.Select(list, stationId); try { PlcConnectionStore.Save(list, listPath); } catch { } };
    }
    if (configPath is null)
    {
        try { configPath = PlcConnectionStore.ResolveTagMap(station, listPath); }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
    targetStation = station;
    Console.WriteLine("Target: " + station.Name + "  " + station.Ip + ":" + station.Port + "  (" + PlcConnectionStore.WritePolicyText(station) + ")");
    Console.WriteLine("Config: " + configPath);
}

if (args.Contains("--help") || args.Contains("-h") || (configPath is null && !selfTestListen))
{
    Console.WriteLine(ServerRevision.HelpText());
    return configPath is null && !selfTestListen ? 1 : 0;
}

string? selfTestDir = null;
if (selfTestListen)
{
    if (ListenBind.RunBuiltInTests() is string unitFail)
    {
        Console.Error.WriteLine("self-test-listen unit checks FAILED: " + unitFail);
        return 2;
    }
    Console.WriteLine("self-test-listen unit checks PASS");
    // Always use a throwaway config and a free loopback port. Do not touch a project config.
    selfTestDir = Path.Combine(Path.GetTempPath(), "studio500-listen-self-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(selfTestDir);
    int testPort = ListenBind.FreeTcpPort();
    configPath = Path.Combine(selfTestDir, "self-test.json");
    File.WriteAllText(configPath, $$"""
{
  "projectName": "ListenSelfTest",
  "server": {
    "endpointUrl": "opc.tcp://127.0.0.1:{{testPort}}/Studio500",
    "listenAddress": "127.0.0.1",
    "pkiRoot": "pki",
    "logDirectory": "logs",
    "auditLogDirectory": "logs",
    "usersFile": "users.json",
    "watchConfigFile": false,
    "writesEnabled": false
  },
  "machines": []
}
""");
    Console.WriteLine($"self-test-listen: temp config {configPath} listen 127.0.0.1:{testPort}");
}
configPath = Path.GetFullPath(configPath!);
string? usersFileOverride = ArgValue(args, "--users-file");

while (true)
{
    ProjectConfig cfg;
    try
    {
        cfg = ConfigStore.Load(configPath);
        ApplyEndpointOverrides(cfg, targetStation, plcIpOverride, plcPortOverride);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Cannot read config {configPath}: {ex.Message}");
        return 2;
    }
    List<string> errors = ConfigStore.Validate(cfg);
    if (errors.Count > 0)
    {
        Console.Error.WriteLine($"Config {configPath} has {errors.Count} problem(s):");
        errors.ForEach(e => Console.Error.WriteLine("  " + e));
        return 2;
    }
    if (args.Contains("--set-user") || args.Contains("--remove-user") || args.Contains("--list-users"))
    {
        try { return UserCommand(cfg, configPath, args); }
        catch (PasswordInputException ex) { Console.Error.WriteLine(ex.Message); return 2; }
    }
    if (args.Contains("--regenerate-cert"))
    {
        return await RegenerateCertCommand(cfg, configPath, args).ConfigureAwait(false);
    }
    if (args.Contains("--validate"))
    {
        Console.WriteLine($"Config OK: project {cfg.ProjectName}, {cfg.Machines.Count} machine(s), {cfg.Machines.Sum(m => m.Tags.Count)} tag(s).");
        return 0;
    }

    if (instanceLock is null)
    {
        // Single instance per port, checked before the PKI, logs, users file or libplctag are touched (11/24 crash).
        var listenUri = new Uri(cfg.Server.ResolvedListenUrl());
        IPAddress listenIp = IPAddress.TryParse(listenUri.Host.Trim('[', ']'), out var lip) ? lip : IPAddress.Loopback;
        instanceLock = ServerInstanceLock.TryAcquire(listenIp, listenUri.Port, configPath, out string? lockMsg);
        if (instanceLock is null)
        {
            Console.Error.WriteLine(lockMsg);
            return 4;
        }
        saveSelection?.Invoke();
        saveSelection = null;
        Console.WriteLine($"libplctag library: {Studio500.Core.Plc.PlctagNative.Prepare()}.");
    }

    if (args.Contains("--offline"))
    {
        // Disable in memory only. No poller is constructed, so no PLC traffic,
        // ping, TCP connection or libplctag handle can be created in this mode.
        foreach (var machine in cfg.Machines) machine.Enabled = false;
        cfg.Server.WritesEnabled = false;
        Console.WriteLine("OFFLINE: all PLC machines disabled, writes disabled. Config file unchanged.");
    }
    RunOutcome outcome = await RunOnceAsync(cfg, configPath, selfTestListen, usersFileOverride, ServerTraySupport.ParseSuiteParent(args)).ConfigureAwait(false);
    if (selfTestDir is not null)
    {
        try { Directory.Delete(selfTestDir, recursive: true); } catch { /* best effort */ }
    }
    if (outcome == RunOutcome.Fail)
    {
        ServerTrayLifetime.Stop();
        return 3;
    }
    if (outcome == RunOutcome.Stop)
    {
        ServerTrayLifetime.Stop();
        return 0;
    }
    Console.WriteLine("Config changed. Restarting server with the new config.");
}

// --self-test-single-instance (11/24): start this same Studio500.Server.dll as child processes on temp ports with temp
// configs (--offline, never a PLC), from the same bin folder as the real server. A second instance on the same port
// must exit 4 with "already running" and the first must survive; an instance on another port must not crash the first
// and must not rewrite libplctag in place. Never touches the project config, its port, PKI or logs.
static async Task<int> SingleInstanceSelfTest()
{
    int fails = 0;
    void Check(string label, bool ok, string detail = "")
    {
        if (!ok) fails++;
        Console.WriteLine($"- {(ok ? "PASS" : "FAIL")}: {label}{(detail.Length > 0 ? " " + detail : "")}");
    }
    string dll = Path.Combine(AppContext.BaseDirectory, "Studio500.Server.dll");
    string host = Environment.ProcessPath ?? "dotnet";
    string dir = Path.Combine(Path.GetTempPath(), "studio500-single-instance-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    int portA = ListenBind.FreeTcpPort(), portC = ListenBind.FreeTcpPort();
    if (portC == portA) portC = ListenBind.FreeTcpPort();
    string Cfg(string name, int port)
    {
        string path = Path.Combine(dir, name + ".json");
        File.WriteAllText(path, $$"""
{
  "projectName": "SingleInstanceSelfTest",
  "server": {
    "endpointUrl": "opc.tcp://127.0.0.1:{{port}}/Studio500",
    "listenAddress": "127.0.0.1",
    "pkiRoot": "pki",
    "logDirectory": "logs-{{name}}",
    "auditLogDirectory": "logs-{{name}}",
    "usersFile": "users.json",
    "watchConfigFile": false,
    "writesEnabled": false
  },
  "machines": []
}
""");
        return path;
    }
    string cfgA = Cfg("a", portA), cfgC = Cfg("c", portC);
    Console.WriteLine($"single-instance self-test: temp folder {dir}, ports {portA} and {portC} on 127.0.0.1, offline, same bin folder {AppContext.BaseDirectory}");
    string so = Path.Combine(AppContext.BaseDirectory, PlctagNative.LibraryFor()?.FileName ?? "libplctag.so");
    var procs = new List<(System.Diagnostics.Process P, System.Text.StringBuilder Out)>();
    (System.Diagnostics.Process P, System.Text.StringBuilder Out) Start(string cfg)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(host) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, WorkingDirectory = dir };
        if (!string.Equals(Path.GetFileNameWithoutExtension(host), "Studio500.Server", StringComparison.OrdinalIgnoreCase)) psi.ArgumentList.Add(dll);
        foreach (var a in new[] { "--config", cfg, "--offline", "--users-file", Path.Combine(dir, "users.json") }) psi.ArgumentList.Add(a);
        var sb = new System.Text.StringBuilder();
        var p = new System.Diagnostics.Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (sb) sb.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (sb) sb.AppendLine(e.Data); };
        p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
        procs.Add((p, sb));
        return (p, sb);
    }
    static string Text(System.Text.StringBuilder sb) { lock (sb) return sb.ToString(); }
    async Task<bool> Listening(System.Diagnostics.Process p, int port)
    {
        for (int i = 0; i < 300 && !p.HasExited; i++)
        {
            if (ServerInstanceLock.PortInUse(IPAddress.Loopback, port) is not null) return true;
            await Task.Delay(100).ConfigureAwait(false);
        }
        return false;
    }
    try
    {
        var a = Start(cfgA);
        bool upA = await Listening(a.P, portA).ConfigureAwait(false);
        Check($"first instance listens on 127.0.0.1:{portA}", upA, upA ? $"(pid {a.P.Id})" : Text(a.Out));
        await Task.Delay(1500).ConfigureAwait(false); // let it finish loading libplctag and the PKI
        bool soThere = File.Exists(so);
        DateTime soTime = soThere ? File.GetLastWriteTimeUtc(so) : default;
        var b = Start(cfgA);
        bool bExited = b.P.WaitForExit(30000);
        string bOut = Text(b.Out);
        Check("second instance on the same port exits 4 with 'already running' and the pid of the first",
            bExited && b.P.ExitCode == 4 && bOut.Contains("already running", StringComparison.Ordinal) && bOut.Contains($"pid {a.P.Id}", StringComparison.Ordinal),
            bExited ? $"(exit {b.P.ExitCode}: {bOut.Trim().Replace(Environment.NewLine, " | ")})" : "(still running after 30 s)");
        Check("second instance did not create a log folder (it stopped before logs, PKI, users and libplctag)",
            !Directory.Exists(Path.Combine(dir, "logs-a")) || Directory.GetFiles(Path.Combine(dir, "logs-a")).Length == 1, string.Join(", ", Directory.Exists(Path.Combine(dir, "logs-a")) ? Directory.GetFiles(Path.Combine(dir, "logs-a")).Select(Path.GetFileName) : Array.Empty<string>()));
        await Task.Delay(2000).ConfigureAwait(false);
        Check("first instance still running and listening after the second one", !a.P.HasExited && ServerInstanceLock.PortInUse(IPAddress.Loopback, portA) is not null,
            a.P.HasExited ? $"(exited {a.P.ExitCode})" : "");
        var c = Start(cfgC);
        bool upC = await Listening(c.P, portC).ConfigureAwait(false);
        await Task.Delay(3000).ConfigureAwait(false);
        Check($"an instance on another port ({portC}) from the same bin folder starts and the first survives (the old crash)",
            upC && !c.P.HasExited && !a.P.HasExited, a.P.HasExited ? $"(first exited {a.P.ExitCode})" : c.P.HasExited ? Text(c.Out) : "");
        Check("the native libplctag library in the bin folder was not rewritten by the later instances",
            soThere && File.Exists(so) && File.GetLastWriteTimeUtc(so) == soTime, soThere ? $"({so} {soTime:HH:mm:ss.fff} -> {File.GetLastWriteTimeUtc(so):HH:mm:ss.fff} UTC)" : $"({so} missing after the first start)");
    }
    catch (Exception ex) { Check("self-test ran", false, ex.Message); }
    finally
    {
        foreach (var (p, _) in procs)
        {
            try { if (!p.HasExited) { p.Kill(entireProcessTree: true); p.WaitForExit(5000); } } catch { }
            p.Dispose();
        }
        try { Directory.Delete(dir, recursive: true); } catch { }
    }
    Console.WriteLine($"single-instance self-test: {(fails == 0 ? "PASS" : fails + " FAIL")}");
    return fails == 0 ? 0 : 1;
}

static async Task<RunOutcome> RunOnceAsync(ProjectConfig cfg, string configPath, bool selfTestListen, string? usersFileOverride, int? suiteParent = null)
{
    string pkiRoot = ConfigStore.ResolveRelative(configPath, cfg.Server.PkiRoot);
    string logDir = ConfigStore.ResolveRelative(configPath, cfg.Server.LogDirectory);
    string usersFile = UsersLocation.Resolve(usersFileOverride, configPath);
    var audit = new WriteAuditLog(ConfigStore.ResolveRelative(configPath, cfg.Server.AuditLogDirectory));

    HostApplicationBuilder builder = Host.CreateApplicationBuilder();
    builder.Logging.ClearProviders();
    builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
    builder.Logging.AddProvider(new RollingFileLoggerProvider(logDir, "studio500-server", cfg.Server.LogMaxFileBytes, cfg.Server.LogMaxFiles));
    builder.Logging.SetMinimumLevel(LogLevel.Information);
    // The OPC UA stack is very chatty at Information (certificate stores, resource
    // isolation). Keep its warnings and errors; our own categories stay at Information.
    builder.Logging.AddFilter("Opc.Ua", LogLevel.Warning);

    // No effect when run from a console. Lets the same exe run as a Windows
    // service or a systemd unit later.
    builder.Services.AddWindowsService(o => o.ServiceName = "Studio500Server");
    builder.Services.AddSystemd();

    string host = System.Net.Dns.GetHostName();
    builder.Services
        .AddOpcUa()
        .AddServer(o =>
        {
            o.ApplicationName = "Studio500.Server";
            // Keep application identity stable across endpoints. The stack puts
            // this URI and the configured endpoint DNS host in certificate SANs.
            o.ApplicationUri = $"urn:{host}:BartlowEnterprises:Studio500.Server";
            o.ProductUri = "urn:bartlow-enterprises:studio500:server";
            o.PkiRoot = pkiRoot;
            // Self-signed application certificate is created in pkiRoot on first start.
            o.AutoAcceptUntrustedCertificates = cfg.Server.AutoAcceptClientCertificatesForLocalTest;
            // Basic256Sha256 (and the other RSA policies) with SignAndEncrypt.
            o.IncludeSignAndEncryptPolicies = true;
            // SecurityPolicy None only when the config explicitly allows it for a local bench test.
            o.IncludeUnsecurePolicyNone = cfg.Server.AllowInsecureForLocalTest;
            // Listen URL uses server.listenAddress when set (loopback for the emulator config).
            o.EndpointUrls.Add(cfg.Server.ResolvedListenUrl());
            // Anonymous sessions may read. UserName sessions are checked against
            // the hashed users file; only the Operator role may write.
            o.UserTokenPolicies.Add(new OpcUaUserTokenPolicy { TokenType = UserTokenType.Anonymous });
            o.UserTokenPolicies.Add(new OpcUaUserTokenPolicy { TokenType = UserTokenType.UserName });
        })
        .AddIdentityAuthenticator(new UserNamePasswordAuthenticator((token, ct) => AuthenticateUser(usersFile, token)))
        .ConfigureServerProperties(p =>
        {
            p.ManufacturerName = StudioProduct.Company;
            p.ProductName = StudioProduct.Title(StudioProduct.AppServer);
            p.SoftwareVersion = ServerRevision.Version;
            p.BuildNumber = ServerRevision.Version;
            if (DateTime.TryParseExact(ServerRevision.BuildDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var built))
                p.BuildDate = built;
        })
        .AddNodeManagers((sp, appConfig) =>
            [new StudioNodeManagerFactory(cfg, sp.GetRequiredService<ILoggerFactory>(), audit)]);

    using IHost app = builder.Build();
    ILogger log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Studio500.Server");
    IHostApplicationLifetime lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();

    log.LogInformation("Starting Studio500.Server. Config {Config}. Advertised {Endpoint}. Listen {Listen}. PKI {Pki}. Logs {Logs}.",
        configPath, cfg.Server.ResolvedEndpointUrl(), cfg.Server.ResolvedListenUrl(), pkiRoot, logDir);
    log.LogInformation(cfg.Server.WritesEnabled
        ? "Writes ENABLED for Operator users on whitelisted tags. Users file {Users}. Audit log {Audit}."
        : "Writes disabled (server.writesEnabled false): every node is read-only. Users file {Users}. Audit log {Audit}.",
        usersFile, audit.PathFor(DateTimeOffset.Now));
    log.LogInformation("libplctag native core {Version}.", Studio500.Core.Plc.MicroLogixReader.NativeVersion);
    if (cfg.Server.AutoAcceptClientCertificatesForLocalTest)
    {
        log.LogWarning("autoAcceptClientCertificatesForLocalTest is TRUE: any client certificate is trusted. Bench test only.");
    }
    if (cfg.Server.AllowInsecureForLocalTest)
    {
        log.LogWarning("allowInsecureForLocalTest is TRUE: SecurityPolicy None is offered. Bench test only. Set it to false after testing.");
    }

    var configChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using FileSystemWatcher? watcher = cfg.Server.WatchConfigFile ? CreateWatcher(configPath, log, configChanged) : null;

    await app.StartAsync().ConfigureAwait(false);
    string listenUrl = cfg.Server.ResolvedListenUrl();
    int listenPort = ListenBind.PortOf(listenUrl);
    // The transport may bind after StartAsync returns (certificate creation on first run).
    // Retry the same socket check on Windows and Linux until it appears or we time out.
    string? bindErr = null;
    for (int attempt = 0; attempt < 40; attempt++)
    {
        await Task.Delay(250).ConfigureAwait(false);
        bindErr = ListenBind.CheckBoundSockets(cfg.Server.ListenAddress, listenPort);
        if (bindErr is null || (attempt == 39) || !bindErr.StartsWith("No TCP listener", StringComparison.Ordinal))
            break;
    }
    if (bindErr is not null)
    {
        log.LogError("{Msg}", bindErr);
        await app.StopAsync().ConfigureAwait(false);
        return RunOutcome.Fail;
    }
    string bound = string.Join(", ", ListenBind.ListenersOnPort(listenPort).Select(ListenBind.Format));
    log.LogInformation("OPC UA server starting at {Listen} (advertised {Endpoint}). Bound sockets: {Bound}. Security: Basic256Sha256 SignAndEncrypt{None}.",
        listenUrl, cfg.Server.ResolvedEndpointUrl(), bound,
        cfg.Server.AllowInsecureForLocalTest ? " plus None (local test)" : "");
    if (selfTestListen)
    {
        log.LogInformation("self-test-listen PASS (bound {Bound})", bound);
        Console.WriteLine("self-test-listen PASS bound " + bound);
        await app.StopAsync().ConfigureAwait(false);
        return RunOutcome.Stop;
    }

    // Server 1.1.2: always publish live status and honor the stop file.
    // --no-tray is still accepted (the status window starts the Server with it). The headless Server does not
    // auto-start the status window. --suite-parent <pid> stops the Server when that Launcher process exits.
    ServerTrayLifetime.EnsureStarted(lifetime, log, cfg.Server.ListenAddress ?? "127.0.0.1", listenPort, cfg.Server.ResolvedListenUrl(), app.Services, logDir, suiteParent);

    // Server 1.0.5: run-state file server-<pid>.json, running = true while the OPC UA listener is bound
    // (heartbeat every 2 s); deleted when the server stops. The Launcher Server tile reads it.
    using var runState = new Studio500.Core.Studio.RunStateWriter(Studio500.Core.Studio.RunStateFiles.Server, "listening");
    runState.Set(true, "listening");

    var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using CancellationTokenRegistration reg = lifetime.ApplicationStopping.Register(() => stopping.TrySetResult());

    Task first = await Task.WhenAny(stopping.Task, configChanged.Task).ConfigureAwait(false);
    // Decide before StopAsync, because StopAsync itself raises ApplicationStopping.
    RunOutcome outcome = first == configChanged.Task && !stopping.Task.IsCompleted ? RunOutcome.Restart : RunOutcome.Stop;
    runState.Set(false, "stopped");
    await app.StopAsync().ConfigureAwait(false);
    runState.Stop();
    return outcome;
}

static FileSystemWatcher CreateWatcher(string configPath, ILogger log, TaskCompletionSource changed)
{
    var w = new FileSystemWatcher(Path.GetDirectoryName(configPath)!, Path.GetFileName(configPath))
    {
        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
    };
    Timer? debounce = null;
    void Kick(object? _, FileSystemEventArgs __)
    {
        // Editors and the config app write in several steps; wait for it to settle.
        debounce?.Dispose();
        debounce = new Timer(_ =>
        {
            try
            {
                ProjectConfig next = ConfigStore.Load(configPath);
                List<string> errs = ConfigStore.Validate(next);
                if (errs.Count > 0)
                {
                    log.LogError("Config file changed but is invalid; keeping the running config. Problems: {Errors}", string.Join(" | ", errs));
                    return;
                }
                log.LogInformation("Config file changed and is valid. Reloading.");
                changed.TrySetResult();
            }
            catch (Exception ex)
            {
                log.LogError("Config file changed but could not be read; keeping the running config: {Message}", ex.Message);
            }
        }, null, 1500, Timeout.Infinite);
    }
    w.Changed += Kick;
    w.Created += Kick;
    w.Renamed += (s, e) => Kick(s, e);
    w.EnableRaisingEvents = true;
    return w;
}

static ValueTask<IUserIdentity> AuthenticateUser(string usersFile, UserNameIdentityTokenHandler token)
{
    byte[] password = token.DecryptedPassword ?? [];
    IReadOnlyList<string>? roles;
    try
    {
        roles = string.IsNullOrEmpty(token.UserName) ? null : UserStore.Authenticate(usersFile, token.UserName, password);
    }
    catch (Exception ex)
    {
        throw new ServiceResultException(new ServiceResult(StatusCodes.BadIdentityTokenRejected, new LocalizedText("en", "User file error: " + ex.Message)));
    }
    if (roles is null)
    {
        // Slow down guessing a little. Bad user and bad password look the same.
        Thread.Sleep(500);
        throw new ServiceResultException(StatusCodes.BadUserAccessDenied);
    }
    var granted = new List<Role> { Role.AuthenticatedUser };
    if (roles.Contains(UserStore.OperatorRole, StringComparer.Ordinal)) granted.Add(Role.Operator);
    if (roles.Contains("Observer", StringComparer.Ordinal)) granted.Add(Role.Observer);
    IUserIdentity identity = new RoleBasedIdentity(new UserIdentity(token), granted, new NamespaceTable());
    return new ValueTask<IUserIdentity>(identity);
}

static async Task<int> RegenerateCertCommand(ProjectConfig cfg, string configPath, string[] args)
{
    int self = Environment.ProcessId;
    if (System.Diagnostics.Process.GetProcessesByName("Studio500.Server").Any(p => p.Id != self))
    {
        Console.Error.WriteLine("A Studio500.Server process is running. Stop it first, then regenerate. Nothing changed.");
        return 1;
    }
    string pkiRoot = ConfigStore.ResolveRelative(configPath, cfg.Server.PkiRoot);
    string backupParent = ArgValue(args, "--backup-dir") ?? Path.Combine(Path.GetDirectoryName(configPath)!, "cert-backups");
    Studio500.Ua.CertRegenResult r = await Studio500.Ua.ServerCertificateTool.RegenerateAsync(pkiRoot, backupParent, cfg.Server.CertificateExtraDomains).ConfigureAwait(false);
    Console.WriteLine($"Backup of {pkiRoot}: {r.BackupFolder}");
    Console.WriteLine($"Removed old RSA certificate(s): {(r.RemovedThumbprints.Count == 0 ? "none" : string.Join(", ", r.RemovedThumbprints))}");
    Console.WriteLine($"New server certificate {r.Thumbprint}");
    Console.WriteLine($"  Subject  {r.Subject}");
    Console.WriteLine($"  URI      {Studio500.Ua.ServerCertificateTool.ApplicationUri()}");
    Console.WriteLine($"  SAN      {string.Join(", ", r.Domains)}");
    Console.WriteLine($"  Valid    {r.NotBeforeUtc:yyyy-MM-dd HH:mm} UTC to {r.NotAfterUtc:yyyy-MM-dd HH:mm} UTC");
    Console.WriteLine("Clients that trusted the old certificate must trust this one (their pki rejected folder, or --trust-server for a bench test).");
    return 0;
}


static bool IsUserStoreCommand(string[] a) =>
    a.Contains("--list-users") || a.Contains("--set-user") || a.Contains("--remove-user") || a.Contains("--reset-password");

static int SharedUserCommand(string[] args)
{
    string usersFile = UsersLocation.Resolve(ArgValue(args, "--users-file"));
    if (args.Contains("--list-users"))
    {
        UserFile f = UserStore.Load(usersFile);
        Console.WriteLine($"Users file {usersFile}: {f.Users.Count} user(s).");
        foreach (UserEntry u in f.Users)
            Console.WriteLine($"  {u.UserName}  roles: {string.Join(",", u.Roles)}  updated {u.UpdatedUtc:yyyy-MM-dd HH:mm} UTC");
        return 0;
    }
    if (ArgValue(args, "--remove-user") is string gone)
    {
        bool removed = UserStore.RemoveUser(usersFile, gone);
        Console.WriteLine(removed ? $"Removed user {gone} from {usersFile}." : $"No user {gone} in {usersFile}.");
        return removed ? 0 : 1;
    }
    if (ArgValue(args, "--reset-password") is string resetName)
    {
        byte[] password;
        if (ArgValue(args, "--password-env") is string envReset)
        {
            string? fromEnv = Environment.GetEnvironmentVariable(envReset);
            if (string.IsNullOrEmpty(fromEnv))
            {
                Console.Error.WriteLine($"Environment variable {envReset} is empty.");
                return 1;
            }
            password = Encoding.UTF8.GetBytes(fromEnv);
        }
        else
        {
            password = UserStore.ReadPasswordFromConsole($"New password for {resetName} (min {UserStore.MinPasswordLength} characters): ");
            byte[] again = UserStore.ReadPasswordFromConsole("Repeat the password: ");
            if (!password.AsSpan().SequenceEqual(again))
            {
                Console.Error.WriteLine("Passwords do not match. Nothing changed.");
                return 1;
            }
        }
        try
        {
            string code = UserStore.ResetPasswordLocal(usersFile, resetName, password);
            Console.WriteLine($"Reset password for {resetName} in {usersFile}.");
            Console.WriteLine("New recovery code (shown once; store it now): " + code);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        finally { Array.Clear(password); }
    }
    string name = ArgValue(args, "--set-user") ?? throw new ArgumentException("--set-user needs a user name.");
    string role = ArgValue(args, "--role") ?? UserStore.OperatorRole;
    if (!UserStore.KnownRoles.Contains(role, StringComparer.Ordinal))
    {
        Console.Error.WriteLine($"--role must be one of: {string.Join(", ", UserStore.KnownRoles)}.");
        return 1;
    }
    byte[] setPassword;
    if (ArgValue(args, "--password-env") is string envName)
    {
        string? fromEnv = Environment.GetEnvironmentVariable(envName);
        if (string.IsNullOrEmpty(fromEnv))
        {
            Console.Error.WriteLine($"Environment variable {envName} is empty.");
            return 1;
        }
        setPassword = Encoding.UTF8.GetBytes(fromEnv);
    }
    else
    {
        setPassword = UserStore.ReadPasswordFromConsole($"New password for {name} (min {UserStore.MinPasswordLength} characters): ");
        byte[] again = UserStore.ReadPasswordFromConsole("Repeat the password: ");
        if (!setPassword.AsSpan().SequenceEqual(again))
        {
            Console.Error.WriteLine("Passwords do not match. Nothing changed.");
            return 1;
        }
    }
    try
    {
        string code = UserStore.SetUser(usersFile, name, [role], setPassword);
        Console.WriteLine($"Set user {name} with role {role} in {usersFile} (password stored as a salted PBKDF2-SHA256 hash).");
        Console.WriteLine("Recovery code (shown once; store it now): " + code);
        return 0;
    }
    catch (ArgumentException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
    finally { Array.Clear(setPassword); }
}

static int UserCommand(ProjectConfig cfg, string configPath, string[] args)
{
    string usersFile = ConfigStore.ResolveRelative(configPath, cfg.Server.UsersFile);
    if (args.Contains("--list-users"))
    {
        UserFile f = UserStore.Load(usersFile);
        Console.WriteLine($"Users file {usersFile}: {f.Users.Count} user(s).");
        foreach (UserEntry u in f.Users)
        {
            Console.WriteLine($"  {u.UserName}  roles: {string.Join(",", u.Roles)}  updated {u.UpdatedUtc:yyyy-MM-dd HH:mm} UTC");
        }
        return 0;
    }
    if (ArgValue(args, "--remove-user") is string gone)
    {
        bool removed = UserStore.RemoveUser(usersFile, gone);
        Console.WriteLine(removed ? $"Removed user {gone} from {usersFile}." : $"No user {gone} in {usersFile}.");
        return removed ? 0 : 1;
    }
    string name = ArgValue(args, "--set-user") ?? throw new ArgumentException("--set-user needs a user name.");
    string role = ArgValue(args, "--role") ?? UserStore.OperatorRole;
    if (!UserStore.KnownRoles.Contains(role, StringComparer.Ordinal))
    {
        Console.Error.WriteLine($"--role must be one of: {string.Join(", ", UserStore.KnownRoles)}.");
        return 1;
    }
    byte[] password;
    if (ArgValue(args, "--password-env") is string envName)
    {
        string? fromEnv = Environment.GetEnvironmentVariable(envName);
        if (string.IsNullOrEmpty(fromEnv))
        {
            Console.Error.WriteLine($"Environment variable {envName} is empty.");
            return 1;
        }
        password = Encoding.UTF8.GetBytes(fromEnv);
    }
    else
    {
        password = UserStore.ReadPasswordFromConsole($"New password for {name} (min {UserStore.MinPasswordLength} characters): ");
        byte[] again = UserStore.ReadPasswordFromConsole("Repeat the password: ");
        if (!password.AsSpan().SequenceEqual(again))
        {
            Console.Error.WriteLine("Passwords do not match. Nothing changed.");
            return 1;
        }
    }
    try
    {
        UserStore.SetUser(usersFile, name, [role], password);
    }
    catch (ArgumentException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
    finally
    {
        Array.Clear(password);
    }
    Console.WriteLine($"Set user {name} with role {role} in {usersFile} (password stored as a salted PBKDF2-SHA256 hash).");
    return 0;
}

/// <summary>
/// Apply the selected station or --plc-ip / --plc-port onto the loaded project (in memory only).
/// Used so a fallback tag map (emulator-test.json, bench-mint.json, setup.json) polls the station
/// that was selected or started, instead of the IP/port baked into the shipped file.
/// </summary>
static void ApplyEndpointOverrides(ProjectConfig cfg, PlcStation? station, string? ip, string? portText)
{
    string? useIp = !string.IsNullOrWhiteSpace(ip) ? ip.Trim() : station?.Ip;
    int? usePort = null;
    if (int.TryParse(portText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed is > 0 and <= 65535)
        usePort = parsed;
    else if (station is { Port: > 0 })
        usePort = station.Port;
    if (string.IsNullOrWhiteSpace(useIp) && usePort is null) return;
    foreach (var m in cfg.Machines)
    {
        if (!string.IsNullOrWhiteSpace(useIp)) m.PlcIp = useIp;
        if (usePort is int port) m.Port = port;
    }
}

static string? ArgValue(string[] args, string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

/// <summary>
/// First argument that is not a flag and is not the value of a value-taking option
/// such as --connections or --target. --offline, --validate, --help and similar
/// flags do not consume the following token. This stops run-server.sh
/// (--connections plc-connections.json --offline) from treating the connections
/// file as a project config.
/// </summary>
static string? FirstPositional(string[] args)
{
    var flags = new HashSet<string>(StringComparer.Ordinal)
    {
        "--offline", "--validate", "--self-test-listen",
        "--help", "-h", "--version", "-V",
        "--list-users", "--regenerate-cert", "--no-tray", "--list-interfaces"
    };
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i].StartsWith("--", StringComparison.Ordinal))
            continue;
        if (i > 0 && args[i - 1].StartsWith("--", StringComparison.Ordinal) && !flags.Contains(args[i - 1]))
            continue;
        return args[i];
    }
    return null;
}


/// <summary>Headless Device Browser: one discovery cycle per driver, same rules as Logic's Device Browser (NetworkBrowse).</summary>
static async Task<int> BrowseCommand(string[] args)
{
    int at = Array.IndexOf(args, "--browse");
    string? only = at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : null;
    string path = ArgValue(args, "--connections") ?? PlcConnectionStore.ResolvePath();
    PlcContactGuard.ConnectionsPath = path;
    var file = PlcConnectionStore.LoadOrSeed(path);
    var drivers = file.Drivers.Where(d => only is null || string.Equals(d.Name, only, StringComparison.OrdinalIgnoreCase)).ToList();
    if (drivers.Count == 0) { Console.Error.WriteLine("No driver named " + only + " in " + path + "."); return 2; }
    var ex = NetworkBrowse.ExcludeFilter(file.BrowseExclude);
    var ifaces = NetworkBrowse.LocalIPv4Interfaces();
    Console.WriteLine("Connections: " + path);
    Console.WriteLine("Exclude List: " + string.Join(", ", file.BrowseExclude ?? new()));
    foreach (var d in drivers)
    {
        var rows = new List<BrowseRow>();
        Console.WriteLine();
        Console.WriteLine(d.Name + ", " + d.Type);
        if (d.Type == PlcDriver.EtherNetIp)
        {
            var plan = NetworkBrowse.PlanAutoBrowse(d, ifaces, out var why);
            if (plan is null) Console.WriteLine("  " + why);
            else
            {
                var res = await NetworkBrowse.AutoBrowseAsync(d.Name, plan, ex).ConfigureAwait(false);
                Console.WriteLine("  List Identity on " + plan.Subnet + " from " + plan.BindAddress + " to " + plan.Destination + ": " + res.Rows.Count + " found, " + res.Dropped + " excluded reply(s) dropped" + (res.Error is null ? "" : ", " + res.Error));
                rows.AddRange(res.Rows);
            }
        }
        foreach (var h in await NetworkBrowse.BrowseHostListAsync(d, ex).ConfigureAwait(false))
            if (!rows.Any(r => r.Key == h.Key)) rows.Add(h);
        Console.Write(NetworkBrowse.FormatTable(rows));
    }
    return 0;
}

enum RunOutcome { Stop, Restart, Fail }
