// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 Server status window. Closing this UI while the Server is running hides it to the tray icon.
// Closing it while the Server is stopped ends the status process. When a suite-parent Server stops because the Launcher is gone, this process exits too.
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using Studio500.Core.Studio;
using Studio500.Core.Plc;
using Studio500.Desktop;

namespace Studio500.Server.Tray;

public sealed class App : Application
{
    public static bool CheckStatus { get; set; }
    public static int CheckExitCode { get; set; } = 1;
    TrayIcon? _icon;
    ServerStatusWindow? _window;
    DispatcherTimer? _watch;
    int? _suiteParent;

    public override void Initialize() => StudioUi.Apply(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            WindowCentering.Install();
            if (CheckStatus)
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            else
            {
                // Stay in the tray while the Server is running. AppExit (OnMainWindowClose) would end the
                // process when the window is hidden, which would drop the tray icon and leave a headless Server.
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            }
            var w = new ServerStatusWindow();
            _window = w;
            desktop.MainWindow = w;
            if (!CheckStatus)
            {
                w.Closing += (_, e) =>
                {
                    if (ServerTraySupport.HideStatusOnClose())
                    {
                        e.Cancel = true;
                        w.Hide();
                        return;
                    }
                    // Server is not running: let the window close, then end this process.
                    Dispatcher.UIThread.Post(() => desktop.Shutdown(0), DispatcherPriority.Background);
                };
            }
            w.Closed += (_, _) =>
            {
                ServerTraySupport.ClearUiPid();
                try { _icon?.Dispose(); } catch { }
                _icon = null;
                if (!CheckStatus && !ServerTraySupport.HideStatusOnClose())
                    desktop.Shutdown(0);
            };
            _icon = BuildIcon();
            TrayIcon.SetIcons(this, new TrayIcons { _icon });
            if (!CheckStatus)
                StartSuiteWatch(desktop);
            // local automation port for the Server window, off unless --automation-port N or STUDIO500_AUTOMATION_PORT=N.
            if (Studio500.Core.Automation.AutomationServer.RequestedPort(desktop.Args ?? Array.Empty<string>()) is int autoPort)
                Studio500.Desktop.AutomationUi.Start(desktop, "Studio 500 Server", autoPort);
            if (CheckStatus)
                w.Opened += (_, _) => Dispatcher.UIThread.Post(() => _ = RunCheck(desktop, w), DispatcherPriority.Background);
        }
        base.OnFrameworkInitializationCompleted();
    }

    TrayIcon BuildIcon()
    {
        var icon = new TrayIcon
        {
            ToolTipText = "Studio 500 Server",
            IsVisible = true
        };
        try
        {
            icon.Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Studio500.Server.Tray/Assets/studio500-server.ico")));
        }
        catch { }
        var menu = new NativeMenu();
        var status = new NativeMenuItem("Server status");
        status.Click += (_, _) => ShowStatusWindow();
        var shut = new NativeMenuItem("Shut down server");
        shut.Click += (_, _) => _ = _window?.StopAsync(confirm: true);
        var open = new NativeMenuItem("Open Studio 500");
        open.Click += (_, _) => OpenLauncher();
        menu.Items.Add(status);
        menu.Items.Add(shut);
        menu.Items.Add(open);
        icon.Menu = menu;
        icon.Clicked += (_, _) => ShowStatusWindow();
        return icon;
    }

    void ShowStatusWindow()
    {
        if (_window is null) return;
        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
        WindowCentering.Center(_window);
    }

    static async Task RunCheck(IClassicDesktopStyleApplicationLifetime desktop, ServerStatusWindow w)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name + (string.IsNullOrWhiteSpace(detail) ? "" : ": " + detail));
        }
        string? previousConnections = Studio500.Core.LegacyNames.GetEnv("STUDIO500_CONNECTIONS_FILE");
        string? n33Dir = null;
        try
        {
            await Task.Delay(400);
            WindowCentering.Center(w);
            await Task.Delay(200);
            var preexisting = ServerTraySupport.FindRunning();
            if (preexisting is { Pid: > 0 } pre)
            {
                Ok("box was idle (no Server already running)", false, "pid " + pre.Pid + " is already running; not starting or stopping it");
                CheckExitCode = 2;
                desktop.Shutdown(2);
                return;
            }
            try
            {
                n33Dir = Path.Combine(Path.GetTempPath(), "studio500-n33-gui-" + Environment.ProcessId);
                Directory.CreateDirectory(n33Dir);
                var list = PlcConnectionStore.Seed();
                foreach (var s in PlcConnectionStore.AllStations(list)) s.TagMapFile = null;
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
                var n33List = Path.Combine(n33Dir, PlcConnectionStore.FileName);
                PlcConnectionStore.Save(list, n33List);
                Environment.SetEnvironmentVariable("STUDIO500_CONNECTIONS_FILE", n33List);
            }
            catch { /* Start still has shipped maps as a fallback */ }

            w.Tick();
            Ok("window is visible", w.IsVisible && w.Last.Visible);
            Ok("indicator is dim (Stopped) before Start", w.Last.Indicator == RunState.Stopped, w.Last.Indicator.ToString());
            Ok("PID shows - or Not running before Start", w.Last.PidText == "-" && !w.Last.Running, "pid=" + w.Last.PidText);
            bool centered = IsCentered(w);
            Ok("window is centered on the working area", centered, "pos=" + w.Position);

            await w.StartAsync();
            Ok("Start: Server is Running with a live PID", w.Last.Running && w.Last.Pid is > 0, "running=" + w.Last.Running + " pid=" + w.Last.PidText + " endpoint=" + w.Last.Endpoint);
            Ok("Start works with a station that has no tag-map path (Emulator station A)",
                w.Last.Running && w.Last.Pid is > 0 && !(w.Last.Log ?? "").Contains("has no tag map file", StringComparison.Ordinal),
                (w.Last.Log ?? "").Split('\n')[0]);
            Ok("Start: endpoint is a real listen address (not Not running)",
                w.Last.Running && !string.IsNullOrWhiteSpace(w.Last.Endpoint) && w.Last.Endpoint != "Not running" && w.Last.Endpoint != "-",
                w.Last.Endpoint);
            Ok("Start: 2x2 indicator is Running", w.Last.Indicator == RunState.Running, w.Last.Indicator.ToString());
            Ok("Start: session count is a real value (0 when no client is connected)", w.Last.Sessions >= 0, "sessions=" + w.Last.Sessions);
            var logWait = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < logWait && string.IsNullOrWhiteSpace(w.Last.Log.Replace("(waiting for log lines)", "").Trim()))
            {
                w.Tick();
                await Task.Delay(250);
            }
            Ok("Start: log view has real Server log lines",
                !string.IsNullOrWhiteSpace(w.Last.Log) && !w.Last.Log.Trim().Equals("(waiting for log lines)", StringComparison.Ordinal),
                (w.Last.Log ?? "").Split('\n').Length + " lines");
            int? pidBefore = w.Last.Pid;

            await w.RestartAsync();
            Ok("Restart: Server is Running with a live PID", w.Last.Running && w.Last.Pid is > 0, "pid=" + w.Last.PidText + " was=" + pidBefore);
            Ok("Restart: new PID", w.Last.Pid is int rp && rp > 0 && rp != pidBefore, "pid=" + w.Last.PidText + " was=" + pidBefore);

            await w.StopAsync(confirm: false);
            Ok("Stop: Server is Stopped and the 2x2 indicator is dim", !w.Last.Running && w.Last.Indicator == RunState.Stopped, "running=" + w.Last.Running + " " + w.Last.Indicator);
            Ok("Stop: PID is gone", w.Last.PidText == "-" && w.Last.Pid is null, "pid=" + w.Last.PidText);
            Ok("Stop: no headless Server process left", ServerTraySupport.FindRunning() is null);

            var sw = Stopwatch.StartNew();
            w.Close();
            var until = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < until && desktop.MainWindow is { IsVisible: true })
                await Task.Delay(50);
            sw.Stop();
            Ok("close window: UI is down in under 2 s (AppExit), headless Server was already stopped",
                sw.ElapsedMilliseconds < 2000 && (desktop.MainWindow is null || !desktop.MainWindow.IsVisible),
                sw.ElapsedMilliseconds + " ms");
            CheckExitCode = fails.Count == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL: check threw  (" + ex.Message + ")");
            fails.Add(ex.Message);
            CheckExitCode = 1;
            try { await w.StopAsync(confirm: false); } catch { }
        }
        finally
        {
            try { Environment.SetEnvironmentVariable("STUDIO500_CONNECTIONS_FILE", previousConnections); } catch { }
            try { if (n33Dir is not null) Directory.Delete(n33Dir, true); } catch { }
        }
        Console.WriteLine(fails.Count == 0 ? "server-status-check: PASS" : "server-status-check: " + fails.Count + " FAIL");
        desktop.Shutdown(CheckExitCode);
    }

    static bool IsCentered(Window w)
    {
        try
        {
            var screens = w.Screens;
            var screen = screens.ScreenFromWindow(w) ?? screens.Primary;
            if (screen is null) return false;
            double scale = w.RenderScaling > 0 ? w.RenderScaling : screen.Scaling;
            var size = w.FrameSize ?? w.ClientSize;
            var px = new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale));
            var expected = WindowCentering.CenteredPosition(screen.WorkingArea, px);
            return Math.Abs(w.Position.X - expected.X) <= 32 && Math.Abs(w.Position.Y - expected.Y) <= 32;
        }
        catch { return false; }
    }

    /// <summary>Watch that stays running while this process is alive, including when the status window is hidden to the tray. Exits when the Launcher (suite parent) is gone or a UI-exit is requested, so a SIGTERM of the Launcher does not leave a Stopped status window behind.</summary>
    void StartSuiteWatch(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _suiteParent = ServerTraySupport.FindSuiteParentPid()
            ?? ServerTraySupport.SuiteParentOfRunningServer();
        _watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _watch.Tick += (_, _) =>
        {
            if (_suiteParent is not int parent || parent <= 0)
                _suiteParent = ServerTraySupport.FindSuiteParentPid()
                    ?? ServerTraySupport.SuiteParentOfRunningServer();
            if (ServerTraySupport.ShouldStatusUiExit(_suiteParent))
            {
                _watch?.Stop();
                desktop.Shutdown(0);
            }
        };
        _watch.Start();
    }

    static void OpenLauncher()
    {
        try
        {
            // Release layout: this program is in Server/, the Launcher in the folder above (or beside it).
            foreach (var launcher in SuiteLayout.LauncherCandidates(AppContext.BaseDirectory))
            {
                if (!File.Exists(launcher)) continue;
                var (lfile, largs) = ServerTraySupport.CommandFor(launcher, []);
                var lpsi = new ProcessStartInfo { FileName = lfile, UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(launcher) ?? AppContext.BaseDirectory };
                foreach (var a in largs) lpsi.ArgumentList.Add(a);
                Process.Start(lpsi);
                return;
            }
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var script = Path.Combine(home, "Bartlow", "Studio500", "run", "run-launcher.sh");
            if (!File.Exists(script)) script = Path.Combine(home, "Bartlow", Studio500.Core.LegacyNames.InstallFolder, "run", "run-launcher.sh");
            if (File.Exists(script) && !OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo { FileName = script, UseShellExecute = false });
                return;
            }
            // Windows package (flat folder): the Launcher sits beside this program.
            var beside = Path.Combine(AppContext.BaseDirectory, "Studio500.Launcher.dll");
            if (OperatingSystem.IsWindows() && File.Exists(beside))
            {
                var (bfile, bargs) = ServerTraySupport.CommandFor(beside, []);
                var bpsi = new ProcessStartInfo { FileName = bfile, UseShellExecute = false };
                foreach (var a in bargs) bpsi.ArgumentList.Add(a);
                Process.Start(bpsi);
                return;
            }
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
            {
                var dll = Path.Combine(dir.FullName, "Studio500.Launcher", "bin", "Release", "net10.0", "Studio500.Launcher.dll");
                var alt = Path.Combine(dir.FullName, "src", "Studio500.Launcher", "bin", "Release", "net10.0", "Studio500.Launcher.dll");
                var path = File.Exists(dll) ? dll : (File.Exists(alt) ? alt : null);
                if (path is null) continue;
                var (file, args) = ServerTraySupport.CommandFor(path, []);
                var psi = new ProcessStartInfo { FileName = file, UseShellExecute = false };
                foreach (var a in args) psi.ArgumentList.Add(a);
                Process.Start(psi);
                return;
            }
        }
        catch { }
    }
}
