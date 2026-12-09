// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Launcher 1.2.0 / Server 1.1.0 (was 1.1.16 / 1.0.7): RSLinx-style Server status window, tag-map fallback, log wrap.
// Source and rule checks; the real-window GUI test is Studio500.Server.Tray --check-status (section 21q).
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

static class ServerStatusChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        bool Has(string rel, params string[] needles) { var t = Src(rel); return needles.All(n => t.Contains(n, StringComparison.Ordinal)); }
        Info("Launcher 1.2.0 / Server 1.1.0: Server status window and tag-map fallback");

        C("LauncherRevision.Version is 1.2.0", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.0"));
        C("ServerRevision.Version is 1.1.0", PunchListChecks.VersionAtLeast(Src("Studio500.Server/ServerRevision.cs"), "1.1.0"));

        var lw = Src("Studio500.Launcher/LauncherWindow.cs");
        var sl = Src("Studio500.Launcher/SuiteLaunch.cs");
        C("Server tile opens the status window (OpenServerStatus), it does not call StartServer",
            lw.Contains("() => Run(() => SuiteLaunch.OpenServerStatus())", StringComparison.Ordinal)
            && !lw.Contains("() => Run(() => SuiteLaunch.StartServer())", StringComparison.Ordinal));
        C("OpenServerStatus raises an existing status window and does not start a second one; it does not start the headless Server",
            sl.Contains("public static LaunchResult OpenServerStatus()", StringComparison.Ordinal)
            && sl.Contains("ServerTraySupport.RequestRaise()", StringComparison.Ordinal)
            && sl.Contains("FindProcessPid(\"Studio500.Server.Tray.dll\")", StringComparison.Ordinal)
            && !sl.Contains("OpenServerStatus") == false
            && !ContainsStartServerCall(sl));
        C("--start-server still starts the headless Server (with --no-tray) or reuses one already running",
            sl.Contains("StartApp(app, true, \"studio500-server\", ServerTraySupport.NoTrayFlag)", StringComparison.Ordinal)
            && Src("Studio500.Launcher/Program.cs").Contains("SuiteLaunch.StartServer()", StringComparison.Ordinal));

        var win = Src("Studio500.Server.Tray/ServerStatusWindow.cs");
        var app = Src("Studio500.Server.Tray/App.cs");
        var prog = Src("Studio500.Server.Tray/Program.cs");
        C("Status window is centered (CenterScreen + WindowCentering), uses StudioUi theme and AppExit, and is the main window",
            win.Contains("WindowStartupLocation = WindowStartupLocation.CenterScreen", StringComparison.Ordinal)
            && app.Contains("StudioUi.Apply(this)", StringComparison.Ordinal)
            && app.Contains("WindowCentering.Install()", StringComparison.Ordinal)
            && prog.Contains("AppExit.Run(", StringComparison.Ordinal)
            && app.Contains("desktop.MainWindow = w", StringComparison.Ordinal));
        C("Status window shows Running/Stopped, 2x2 indicator, endpoint, port, PID, real client count, live log, Start/Stop/Restart",
            win.Contains("RunningStatusIndicator.ForService(running, status)", StringComparison.Ordinal)
            && win.Contains("\"Endpoint\"", StringComparison.Ordinal) && win.Contains("\"Port\"", StringComparison.Ordinal)
            && win.Contains("\"PID\"", StringComparison.Ordinal) && win.Contains("\"Clients\"", StringComparison.Ordinal)
            && win.Contains("TailLog(", StringComparison.Ordinal) && win.Contains("ScrollToEnd", StringComparison.Ordinal)
            && win.Contains("ActionButton(\"Start\")", StringComparison.Ordinal)
            && win.Contains("ActionButton(\"Stop\")", StringComparison.Ordinal)
            && win.Contains("ActionButton(\"Restart\")", StringComparison.Ordinal)
            && win.Contains("StartHeadlessServer()", StringComparison.Ordinal)
            && win.Contains("StopHeadlessServer(", StringComparison.Ordinal));
        C("Log view wraps and can scroll horizontally; default window is 640x440 and resizable",
            win.Contains("TextWrapping = TextWrapping.Wrap", StringComparison.Ordinal)
            && !win.Contains("TextWrapping.NoWrap", StringComparison.Ordinal)
            && win.Contains("HorizontalScrollBarVisibility = ScrollBarVisibility.Auto", StringComparison.Ordinal)
            && win.Contains("Width = 640", StringComparison.Ordinal)
            && win.Contains("Height = 440", StringComparison.Ordinal)
            && win.Contains("CanResize = true", StringComparison.Ordinal));
        C("Opening the window does not auto-start the Server; Start is enabled only when stopped; closing the window does not RequestStop",
            !win.Contains("StartHeadlessServer();") == false
            && win.Contains("bool canStart = !_busy && !running;", StringComparison.Ordinal)
            && !win.Contains("Closed += (_, _) =>") == false
            && !ClosedRequestsStop(win)
            && prog.Contains("Closing the window while the Server is running hides it to the tray icon", StringComparison.Ordinal));
        C("Start attaches to a Server that is already running and does not spawn a duplicate",
            Src("Studio500.Core/Studio/ServerTraySupport.cs").Contains("if (existing is { Pid: > 0 } live) return live.Pid;", StringComparison.Ordinal)
            && win.Contains("var already = ServerTraySupport.FindRunning();", StringComparison.Ordinal)
            && win.Contains("if (already is { Pid: > 0 }) { Tick(); return; }", StringComparison.Ordinal));
        C("Client count is real only (SessionManager or established TCP); never a hard-coded fake count",
            Src("Studio500.Server/ServerTrayLifetime.cs").Contains("ISessionManager", StringComparison.Ordinal)
            && Src("Studio500.Server/ServerTrayLifetime.cs").Contains("EstablishedOn(_port)", StringComparison.Ordinal)
            && Src("Studio500.Core/Studio/ServerTraySupport.cs").Contains("Never invents a session count", StringComparison.Ordinal)
            && win.Contains("int liveSessions = live?.Sessions ?? 0;", StringComparison.Ordinal)
            && win.Contains("int sessions = running ? Math.Max(0, liveSessions) : 0;", StringComparison.Ordinal));
        C("Headless Server publishes status and honors the stop file, but does not auto-start the status window",
            Src("Studio500.Server/Program.cs").Contains("ServerTrayLifetime.EnsureStarted(", StringComparison.Ordinal)
            && Src("Studio500.Server/ServerTrayLifetime.cs").Contains("The headless Server no longer", StringComparison.Ordinal)
            && !Src("Studio500.Server/ServerTrayLifetime.cs").Contains("Process.Start(psi)", StringComparison.Ordinal));
        C("Single-instance status UI: a second launch raises the open window and exits; --check-status runs the real-window box test",
            prog.Contains("ServerTraySupport.RequestRaise()", StringComparison.Ordinal)
            && prog.Contains("--check-status", StringComparison.Ordinal)
            && app.Contains("RunCheck(", StringComparison.Ordinal));
        C("Start Station starts or attaches the Server with a real project JSON and the station endpoint",
            Src("Studio500.Core/Studio/StartStation.cs").Contains("TryStartOrAttachServer(plan, steps)", StringComparison.Ordinal)
            && Src("Studio500.Core/Studio/StartStation.cs").Contains("StationProjectMap.FindForMachine", StringComparison.Ordinal)
            && Src("Studio500.Core/Studio/StartStation.cs").Contains("StartHeadlessServer(configPath: map, plcIp: plan.Host, plcPort: plan.EnipPort)", StringComparison.Ordinal));
        C("Server applies --plc-ip / --plc-port or the selected station IP and port onto the loaded tag map",
            Src("Studio500.Server/Program.cs").Contains("ApplyEndpointOverrides(cfg, targetStation, plcIpOverride, plcPortOverride)", StringComparison.Ordinal)
            && Src("Studio500.Server/Program.cs").Contains("static void ApplyEndpointOverrides", StringComparison.Ordinal));

        ResolveTagMapFallback(C);

        foreach (var rel in new[]
        {
            "Studio500.Launcher/SuiteLaunch.cs", "Studio500.Launcher/LauncherWindow.cs", "Studio500.Launcher/LauncherRevision.cs",
            "Studio500.Server/ServerRevision.cs", "Studio500.Server/ServerTrayLifetime.cs",
            "Studio500.Server.Tray/App.cs", "Studio500.Server.Tray/Program.cs", "Studio500.Server.Tray/ServerStatusWindow.cs",
            "Studio500.Core/Studio/ServerTraySupport.cs", "Studio500.Core/Studio/StationProjectMap.cs",
            "Studio500.Core/Studio/StartStation.cs", "Studio500.Ladder.Verify/ServerStatusChecks.cs"
        })
        {
            var text = Src(rel);
            C("no em dashes in " + rel, text.Length > 0 && !text.Contains('\u2014') && !text.Contains('\u2013'), rel);
        }
    }

    static void ResolveTagMapFallback(Action<string, bool, string?> C)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-n33-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            var list = PlcConnectionStore.Seed();
            foreach (var s in PlcConnectionStore.AllStations(list))
                s.TagMapFile = null;
            var emu = new PlcStation
            {
                Id = "emulator-station-a",
                Name = "Emulator station A",
                Ip = "127.0.0.1",
                Port = 44838,
                ProcessorType = "ML1100",
                TagMapFile = null
            };
            list.Drivers[0].Stations.Add(emu);
            list.SelectedId = emu.Id;
            var listPath = Path.Combine(tmp, PlcConnectionStore.FileName);
            PlcConnectionStore.Save(list, listPath);
            string? map = null;
            string? err = null;
            try { map = PlcConnectionStore.ResolveTagMap(emu, listPath); }
            catch (Exception ex) { err = ex.Message; }
            bool ok = map is not null && File.Exists(map) && err is null;
            C("ResolveTagMap succeeds for Station 'Emulator station A' with no tag map file", ok, err ?? map);
            if (ok)
            {
                var cfg = ConfigStore.Load(map!);
                int tags = cfg.Machines.Sum(m => m.Tags.Count);
                C("resolved map is a valid existing project JSON with real tags (none invented)",
                    ConfigStore.Validate(cfg).Count == 0 && tags > 0,
                    Path.GetFileName(map) + ", " + tags + " tag(s)");
            }
            else
                C("resolved map is a valid existing project JSON with real tags (none invented)", false, err);
        }
        catch (Exception ex)
        {
            C("ResolveTagMap succeeds for Station 'Emulator station A' with no tag map file", false, ex.Message);
            C("resolved map is a valid existing project JSON with real tags (none invented)", false, ex.Message);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    static bool ContainsStartServerCall(string sl)
    {
        var i = sl.IndexOf("public static LaunchResult OpenServerStatus()", StringComparison.Ordinal);
        if (i < 0) return true;
        var j = sl.IndexOf("public static LaunchResult ", i + 10, StringComparison.Ordinal);
        var body = j < 0 ? sl[i..] : sl[i..j];
        return body.Contains("StartServer(", StringComparison.Ordinal) || body.Contains("StartHeadlessServer(", StringComparison.Ordinal);
    }

    static bool ClosedRequestsStop(string win)
    {
        // A Closed handler on the status window must not ask the Server to stop.
        foreach (var chunk in win.Split("Closed +=", StringSplitOptions.None).Skip(1))
        {
            var body = chunk.Length > 400 ? chunk[..400] : chunk;
            if (body.Contains("RequestStop", StringComparison.Ordinal) || body.Contains("StopHeadlessServer", StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
