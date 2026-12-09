// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Server 1.1.3 / Launcher 1.2.3 / Verify 1.2.12:
// The Server shows a tray icon when running (keep --no-tray for headless only) and stops when the
// Studio 500 Launcher exits, so the listen port is not left bound. The status / tray process also
// exits when that parent is gone (including SIGTERM of the Launcher), and a close of a Stopped
// status window ends the status process.
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

static class ServerAutoCloseChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel)
        {
            var p = Path.Combine(root, "src", rel);
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }

        Info("Server 1.1.3 / Launcher 1.2.3: tray icon when running, stop when the Launcher exits, status window exits too");
        C("ServerRevision.Version is 1.1.3 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Server/ServerRevision.cs"), "1.1.3"));
        C("LauncherRevision.Version is 1.2.3 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.3"));
        C("VerifyRevision.Version is 1.2.12 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Ladder.Verify/VerifyRevision.cs"), "1.2.12"));

        var support = Src("Studio500.Core/Studio/ServerTraySupport.cs");
        var life = Src("Studio500.Server/ServerTrayLifetime.cs");
        var serverProg = Src("Studio500.Server/Program.cs");
        var launch = Src("Studio500.Launcher/Program.cs");
        var sl = Src("Studio500.Launcher/SuiteLaunch.cs");
        var start = Src("Studio500.Core/Studio/StartStation.cs");
        var trayApp = Src("Studio500.Server.Tray/App.cs");
        var trayWin = Src("Studio500.Server.Tray/ServerStatusWindow.cs");

        C("--no-tray remains the headless flag; --suite-parent is the Launcher watchdog flag",
            support.Contains("public const string NoTrayFlag = \"--no-tray\"", StringComparison.Ordinal)
            && support.Contains("public const string SuiteParentFlag = \"--suite-parent\"", StringComparison.Ordinal)
            && support.Contains("ParseSuiteParent(", StringComparison.Ordinal)
            && support.Contains("SuiteParentGone(", StringComparison.Ordinal));
        C("StartHeadlessServer still starts with --no-tray and adds --suite-parent when a Launcher is running",
            support.Contains("var argv = new List<string> { NoTrayFlag };", StringComparison.Ordinal)
            && support.Contains("FindSuiteParentPid()", StringComparison.Ordinal)
            && support.Contains("argv.Add(SuiteParentFlag)", StringComparison.Ordinal));
        C("Launcher --start-server still starts the headless Server with --no-tray, then opens the status window for the tray icon",
            sl.Contains("StartApp(app, true, \"studio500-server\", ServerTraySupport.NoTrayFlag)", StringComparison.Ordinal)
            && sl.Contains("ServerTraySupport.EnsureStatusWindow()", StringComparison.Ordinal)
            && launch.Contains("SuiteLaunch.StartServer()", StringComparison.Ordinal));
        C("Start Station starts or attaches the Server and ensures the status window (tray icon) is open",
            start.Contains("StartHeadlessServer(configPath: map, plcIp: plan.Host, plcPort: plan.EnipPort)", StringComparison.Ordinal)
            && start.Split("ServerTraySupport.EnsureStatusWindow()", StringSplitOptions.None).Length - 1 >= 2);
        C("The Server honors --suite-parent and stops when that Launcher pid is gone",
            serverProg.Contains("ServerTraySupport.ParseSuiteParent(args)", StringComparison.Ordinal)
            && life.Contains("SuiteParentGone(_suiteParent)", StringComparison.Ordinal)
            && life.Contains("lifetime.StopApplication()", StringComparison.Ordinal));
        C("When the suite parent is gone, a live status window is asked to exit (RequestUiExitIfStatusWindowOpen); headless --no-tray is unchanged",
            life.Contains("RequestUiExitIfStatusWindowOpen()", StringComparison.Ordinal)
            && support.Contains("public static void RequestUiExitIfStatusWindowOpen", StringComparison.Ordinal)
            && support.Contains("if (ExistingUiPid() is int pid && IsAlive(pid))", StringComparison.Ordinal));
        C("The Launcher stops the Server and the status window when it exits (StopSuiteServer)",
            launch.Contains("ServerTraySupport.StopSuiteServer()", StringComparison.Ordinal)
            && Src("Studio500.Launcher/SplashStartup.cs").Contains("desktop.Exit += (_, _) => ServerTraySupport.StopSuiteServer()", StringComparison.Ordinal)
            && support.Contains("public static bool StopSuiteServer", StringComparison.Ordinal)
            && support.Contains("StopHeadlessServer(", StringComparison.Ordinal)
            && support.Contains("StopStatusWindow(", StringComparison.Ordinal));
        C("Closing the status window hides it to the tray icon while the Server is running (does not drop the icon)",
            trayApp.Contains("ShutdownMode.OnExplicitShutdown", StringComparison.Ordinal)
            && trayApp.Contains("e.Cancel = true;", StringComparison.Ordinal)
            && trayApp.Contains("w.Hide();", StringComparison.Ordinal)
            && trayApp.Contains("HideStatusOnClose()", StringComparison.Ordinal));
        C("Closing a Stopped status window ends the status process (Shutdown when HideStatusOnClose is false)",
            trayApp.Contains("if (!CheckStatus && !ServerTraySupport.HideStatusOnClose())", StringComparison.Ordinal)
            && trayApp.Contains("desktop.Shutdown(0)", StringComparison.Ordinal)
            && support.Contains("public static bool HideStatusOnClose()", StringComparison.Ordinal)
            && support.Contains("ListenerUp: true", StringComparison.Ordinal));
        C("The status / tray process watches the suite parent for the life of the process (including when hidden) and exits when the parent is gone",
            trayApp.Contains("StartSuiteWatch(", StringComparison.Ordinal)
            && trayApp.Contains("ShouldStatusUiExit(_suiteParent)", StringComparison.Ordinal)
            && support.Contains("public static bool ShouldStatusUiExit", StringComparison.Ordinal)
            && support.Contains("SuiteParentOfRunningServer()", StringComparison.Ordinal));
        C("fixture resolver looks at the box path and at ~/Bartlow/bench/rev0",
            Src("Studio500.Ladder.Verify/PunchListChecks.cs").Contains("ResolveBenchRev0Slc()", StringComparison.Ordinal)
            && PunchListChecks.BenchRev0Candidates().Any(p => p == Path.Combine(VerifyPaths.Bench + "/rev0", "BENCH_R0_ML1100.SLC"))
            && PunchListChecks.BenchRev0Candidates().Any(p => p.Replace('\\', '/').EndsWith("Bartlow/bench/rev0/BENCH_R0_ML1100.SLC", StringComparison.Ordinal)));

        RunUiExitHelperTests(C, Info);
        RunParentWatchdogProcessTest(C, Info, root);
    }

    static void RunUiExitHelperTests(Action<string, bool, string?> C, Action<string> Info)
    {
        if (ServerTraySupport.ExistingUiPid() is int ui && ServerTraySupport.IsAlive(ui))
        {
            Info("- SKIP: UI-exit helper tests (a status window is already running, pid " + ui + "; not writing the exit file)");
            C("UI-exit helpers: fresh exit file is consumed, stale file is ignored, dead suite parent means exit, no parent and no file means stay", false,
                "not tested: a status window is already running (pid " + ui + "); re-run Verify when the box is idle");
            return;
        }

        var path = ServerTraySupport.UiExitPath();
        try { if (File.Exists(path)) File.Delete(path); } catch { }

        bool noParent = !ServerTraySupport.ShouldStatusUiExit(null);
        bool deadParent = ServerTraySupport.ShouldStatusUiExit(2_147_483_647, consumeExitFile: false);
        bool hide = ServerTraySupport.HideStatusOnClose();
        bool hideOk = ServerTraySupport.FindRunning() is null ? hide == false : true;

        bool fresh = false, stale = false;
        try
        {
            File.WriteAllText(path, DateTime.UtcNow.ToString("o") + "\n");
            fresh = ServerTraySupport.ConsumeUiExit() && !File.Exists(path);
            File.WriteAllText(path, "stale\n");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
            stale = ServerTraySupport.ConsumeUiExit() == false && !File.Exists(path);
        }
        catch (Exception ex)
        {
            C("UI-exit helpers: fresh exit file is consumed, stale file is ignored, dead suite parent means exit, no parent and no file means stay", false, ex.Message);
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            return;
        }
        finally
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        C("UI-exit helpers: fresh exit file is consumed, stale file is ignored, dead suite parent means exit, no parent and no file means stay",
            noParent && deadParent && hideOk && fresh && stale,
            "noParentStay=" + noParent + " deadParentExit=" + deadParent + " hideOnClose=" + hide + " hideOk=" + hideOk + " fresh=" + fresh + " staleIgnored=" + stale);
    }

    static void RunParentWatchdogProcessTest(Action<string, bool, string?> C, Action<string> Info, string root)
    {
        if (ServerTraySupport.FindServerProcessPid() is int existing)
        {
            Info("- SKIP: parent-watchdog process test (a Server is already running, pid " + existing + "; not starting or stopping it)");
            C("parent-watchdog process test ran (Server exits and the listen port is free when the suite parent exits)", false,
                "not tested: a Server is already running (pid " + existing + "); re-run Verify when the box is idle");
            return;
        }

        var serverDll = FindServerDll(root);
        if (serverDll is null)
        {
            Info("- SKIP: parent-watchdog process test (Studio500.Server.dll not built yet)");
            C("parent-watchdog process test ran (Server exits and the listen port is free when the suite parent exits)", false,
                "not tested: Studio500.Server.dll was not found; build Studio500.Server then re-run Verify");
            return;
        }

        string? work = null;
        Process? parent = null;
        Process? server = null;
        int port = 0;
        try
        {
            work = Path.Combine(Path.GetTempPath(), "studio500-autoclose-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            port = FreeLoopbackPort();
            var srcCfg = Path.Combine(root, "src", "config", "emulator-test.json");
            if (!File.Exists(srcCfg))
            {
                C("parent-watchdog process test ran (Server exits and the listen port is free when the suite parent exits)", false,
                    "not tested: src/config/emulator-test.json is missing");
                return;
            }
            var cfgText = File.ReadAllText(srcCfg)
                .Replace("opc.tcp://127.0.0.1:4841/Studio500", "opc.tcp://127.0.0.1:" + port + "/Studio500", StringComparison.Ordinal)
                .Replace("\"pkiRoot\": \"pki\"", "\"pkiRoot\": \"" + work.Replace("\\", "\\\\") + "/pki\"", StringComparison.Ordinal)
                .Replace("\"logDirectory\": \"logs-emulator\"", "\"logDirectory\": \"" + work.Replace("\\", "\\\\") + "/logs\"", StringComparison.Ordinal)
                .Replace("\"auditLogDirectory\": \"logs-emulator\"", "\"auditLogDirectory\": \"" + work.Replace("\\", "\\\\") + "/logs\"", StringComparison.Ordinal);
            var cfg = Path.Combine(work, "autoclose.json");
            File.WriteAllText(cfg, cfgText);

            parent = Process.Start(new ProcessStartInfo
            {
                FileName = OperatingSystem.IsWindows() ? "ping" : "sleep",
                Arguments = OperatingSystem.IsWindows() ? "-n 60 127.0.0.1" : "60",
                UseShellExecute = false
            });
            if (parent is null)
            {
                C("parent-watchdog process test ran (Server exits and the listen port is free when the suite parent exits)", false,
                    "not tested: could not start a dummy parent process (sleep)");
                return;
            }

            var (file, args) = ServerTraySupport.CommandFor(serverDll, new[]
            {
                "--config", cfg, "--offline", ServerTraySupport.NoTrayFlag,
                ServerTraySupport.SuiteParentFlag, parent.Id.ToString()
            });
            var psi = new ProcessStartInfo
            {
                FileName = file,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = work,
                CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            var output = new System.Text.StringBuilder();
            server = new Process { StartInfo = psi, EnableRaisingEvents = true };
            server.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
            server.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
            if (!server.Start())
            {
                C("parent-watchdog process test ran (Server exits and the listen port is free when the suite parent exits)", false,
                    "not tested: Studio500.Server failed to start");
                return;
            }
            server.BeginOutputReadLine();
            server.BeginErrorReadLine();

            var until = DateTime.UtcNow.AddSeconds(25);
            while (DateTime.UtcNow < until && !server.HasExited && !ServerTraySupport.IsPortListening(port))
                Thread.Sleep(200);
            if (server.HasExited || !ServerTraySupport.IsPortListening(port))
            {
                string log;
                lock (output) log = output.ToString();
                C("parent-watchdog process test ran (Server exits and the listen port is free when the suite parent exits)", false,
                    "Server did not bind 127.0.0.1:" + port + " (exit=" + (server.HasExited ? server.ExitCode.ToString() : "still running") + "): " + OneLine(log));
                TryStop(server);
                return;
            }

            try { parent.Kill(entireProcessTree: false); } catch { }
            try { parent.WaitForExit(3000); } catch { }

            var stopUntil = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < stopUntil && !server.HasExited)
                Thread.Sleep(200);
            bool exited = server.HasExited;
            if (!exited) TryStop(server);
            // Give the OS a moment to release the listen port after exit.
            var freeUntil = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < freeUntil && ServerTraySupport.IsPortListening(port))
                Thread.Sleep(100);
            bool free = !ServerTraySupport.IsPortListening(port);
            C("parent-watchdog process test ran (Server exits and the listen port is free when the suite parent exits)",
                exited && free,
                "port " + port + " exited=" + exited + " portFree=" + free);
        }
        catch (Exception ex)
        {
            C("parent-watchdog process test ran (Server exits and the listen port is free when the suite parent exits)", false, ex.Message);
            TryStop(server);
        }
        finally
        {
            try { if (parent is { HasExited: false }) parent.Kill(); } catch { }
            try { parent?.Dispose(); } catch { }
            try { server?.Dispose(); } catch { }
            try { if (work is not null) Directory.Delete(work, true); } catch { }
        }
    }

    static void TryStop(Process? p)
    {
        if (p is null) return;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(5000);
            }
        }
        catch { }
    }

    static int FreeLoopbackPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static string? FindServerDll(string root)
    {
        foreach (var p in new[]
        {
            Path.Combine(root, "src", "Studio500.Server", "bin", "Release", "net10.0", "Studio500.Server.dll"),
            Path.Combine(root, "src", "Studio500.Server", "bin", "Debug", "net10.0", "Studio500.Server.dll"),
        })
        {
            if (File.Exists(p)) return p;
        }
        var fromSupport = ServerTraySupport.FindServerDll(root);
        return fromSupport is not null && File.Exists(fromSupport) ? fromSupport : null;
    }

    static string OneLine(string s)
    {
        s = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return s.Length > 240 ? s[..240] : s;
    }
}
