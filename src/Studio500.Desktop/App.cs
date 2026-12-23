// Copyright (c) Bartlow Enterprises. All rights reserved.
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class App : Application
{
    public override void Initialize()
    {
        StudioUi.Apply(this);
        Studio500.Ladder.AddressDisplay.Load();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? Array.Empty<string>();
            // the owner Logic, Machine Sim and Setup end their process when the main window closes (AppExit).
            if (!args.Any(a => a.StartsWith("--capture-", StringComparison.Ordinal) || a == "--check-machine-sim-dirty" || a == "--check-xref-jump" || a == "--check-rung-menu" || a == "--check-toggle-bit" || a == "--check-full-width" || a == "--check-forces" || a == "--check-branches" || a == "--check-rss-open" || a == "--check-reports" || a == "--check-trend" || a == "--check-dtm" || a == "--check-compare-goto" || a == "--check-ml1400-upload" || a == "--check-recovery")) { AppExit.Install(desktop); WindowCentering.Install(); }
            if (args.Contains("--capture-machine-sim"))
            {
                MachineSimLaunch.Capture(desktop, Next(args, "--capture-machine-sim") ?? "docs");
            }
            else if (args.Contains("--capture-operator-station"))
            {
                MachineSimLaunch.CaptureStation(desktop, Next(args, "--capture-operator-station") ?? "docs", Next(args, "--sim"), Next(args, "--io-config"), Next(args, "--ladder"),
                    int.TryParse(Next(args, "--admin-port"), out var cp) ? cp : 0);
            }
            else if (args.Contains("--check-machine-sim-dirty"))
            {
                MachineSimLaunch.DirtyCheck(desktop, Next(args, "--check-machine-sim-dirty"), Next(args, "--catalog"), Next(args, "--io-config"), Next(args, "--ladder"));
            }
            else if (args.Contains("--machine-sim"))
            {
                var simWin = MachineSimLaunch.Create(Next(args, "--machine-sim"), Next(args, "--catalog"), Next(args, "--io-config"), Next(args, "--ladder"));
                simWin.WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen;
                desktop.MainWindow = simWin;
                if (simWin is MachineSimWindow msw)
                {
                    if (int.TryParse(Next(args, "--admin-port"), out var ap) && ap is > 0 and < 65536) msw.StationAdminPort = ap;
                    if (args.Contains("--operator-station")) msw.Opened += (_, _) => msw.OpenStation();
                    // the owner process-exit check: open Operator Station, then say ready (the box script closes the window).
                    if (Environment.GetEnvironmentVariable(MainWindow.ExitCheckEnv) is { Length: > 0 } ec)
                        msw.Opened += async (_, _) =>
                        {
                            await System.Threading.Tasks.Task.Delay(800);
                            var st = msw.OpenStation();
                            await System.Threading.Tasks.Task.Delay(800);
                            System.IO.Directory.CreateDirectory(ec);
                            System.IO.File.WriteAllLines(System.IO.Path.Combine(ec, "sim-ready.txt"), new[] { "pid " + Environment.ProcessId, "station open " + st.IsVisible });
                            msw.Activate();
                        };
                }
            }
            else if (args.Contains("--capture-io-config"))
            {
                IoConfigCapture.Start(desktop, Next(args, "--capture-io-config") ?? "docs", Next(args, "--ladder"));
            }
            else if (args.Contains("--capture-splash"))
            {
                SplashCapture.Start(desktop, Next(args, "--capture-splash") ?? "docs");
            }
            else if (args.Contains("--capture-dark"))
            {
                DarkCapture.Start(desktop, Next(args, "--capture-dark") ?? "docs", Next(args, "--ladder"));
            }
            else if (args.Contains("--check-forces"))
            {
                WindowCentering.Install();
                string? path = Next(args, "--check-forces") ?? Next(args, "--ladder");
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunForceCheckAsync(desktop, Next(args, "--plc") ?? "127.0.0.1:44818", Next(args, "--shots"));
            }
            else if (args.Contains("--check-reports"))
            {
                WindowCentering.Install();
                string? path = Next(args, "--check-reports") ?? Next(args, "--ladder");
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunReportsCheckAsync(desktop, Next(args, "--shots"), Next(args, "--out"));
            }
            else if (args.Contains("--check-trend"))
            {
                WindowCentering.Install();
                string? path = Next(args, "--check-trend") ?? Next(args, "--ladder");
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunTrendCheckAsync(desktop, Next(args, "--plc") ?? "127.0.0.1:0", int.TryParse(Next(args, "--admin"), out var ap) ? ap : 0, Next(args, "--shots"), Next(args, "--out"));
            }
            else if (args.Contains("--check-branches"))
            {
                WindowCentering.Install();
                string? path = Next(args, "--check-branches") ?? Next(args, "--ladder");
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunBranchCheckAsync(desktop, Next(args, "--shots"), Next(args, "--save-as"));
            }
            else if (args.Contains("--check-full-width"))
            {
                WindowCentering.Install();
                string? path = Next(args, "--check-full-width") ?? Next(args, "--ladder");
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunFullWidthCheckAsync(desktop);
            }
            else if (args.Contains("--check-toggle-bit"))
            {
                WindowCentering.Install();
                string? path = Next(args, "--check-toggle-bit") ?? Next(args, "--ladder");
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunToggleBitCheckAsync(desktop, Next(args, "--plc"));
            }
            else if (args.Contains("--check-rung-menu"))
            {
                WindowCentering.Install();
                string? path = Next(args, "--check-rung-menu") ?? Next(args, "--ladder");
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunRungMenuCheckAsync(desktop);
            }
            else if (args.Contains("--check-ml1400-upload"))
            {
                WindowCentering.Install();
                string path = Next(args, "--check-ml1400-upload") ?? "";
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunMl1400UploadCheckAsync(desktop, path, Next(args, "--bench"), Next(args, "--shots"));
            }
            else if (args.Contains("--check-rss-open"))
            {
                WindowCentering.Install();
                string path = Next(args, "--check-rss-open") ?? "";
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunRssOpenCheckAsync(desktop, path, Next(args, "--shots"));
            }
            else if (args.Contains("--check-dtm"))
            {
                WindowCentering.Install();
                var w = new MainWindow(Next(args, "--check-dtm"), false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunDtmCheckAsync(desktop, Next(args, "--shots"));
            }
            else if (args.Contains("--check-compare-goto"))
            {
                WindowCentering.Install();
                string path = Next(args, "--check-compare-goto") ?? "";
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunCompareGotoCheckAsync(desktop, path, Next(args, "--variant") ?? "", Next(args, "--rss"), Next(args, "--upload"), Next(args, "--shots"), Next(args, "--work") ?? Path.GetTempPath(), Next(args, "--variant2"), Next(args, "--rss1a"));
            }
            else if (args.Contains("--check-recovery"))
            {
                WindowCentering.Install();
                string phase = Next(args, "--check-recovery") ?? "";
                string path = Next(args, "--project") ?? "";
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunRecoveryCheckAsync(desktop, phase, path, Next(args, "--shots"));
            }
            else if (args.Contains("--check-xref-jump"))
            {
                WindowCentering.Install();
                string? path = Next(args, "--check-xref-jump") ?? Next(args, "--ladder")
                    ?? args.FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal) && !string.Equals(a, "--check-xref-jump", StringComparison.Ordinal));
                var w = new MainWindow(path, false, false, false, false, false, null, false) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                desktop.MainWindow = w;
                w.Opened += (_, _) => _ = w.RunXrefJumpCheckAsync(desktop);
            }
            else if (args.Contains("--admin") || args.Contains("--setup"))
            {
                // Setup is retired (Dec 2026): --setup still works and opens Admin Settings on the same config file.
                string? cfg = Next(args, "--admin") ?? Next(args, "--setup") ?? Next(args, "--config")
                    ?? args.FirstOrDefault(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !a.StartsWith("-", StringComparison.Ordinal));
                var doc = cfg is not null && System.IO.File.Exists(cfg) ? Studio500.Core.Studio.ServerConfigDoc.Load(cfg) : Studio500.Core.Studio.ServerConfigDoc.OpenDefaultOrNew();
                desktop.MainWindow = new AdminSettingsWindow(doc) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
            }
            else if (args.Contains("--io-sim"))
            {
                // The I/O sim panel lives under the Emulator (Dec 2026): opened from the Launcher's Emulator tile.
                string? cfg = Next(args, "--io-sim") ?? Next(args, "--config")
                    ?? args.FirstOrDefault(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !a.StartsWith("-", StringComparison.Ordinal));
                var doc = cfg is not null && System.IO.File.Exists(cfg) ? Studio500.Core.Studio.ServerConfigDoc.Load(cfg) : Studio500.Core.Studio.ServerConfigDoc.OpenDefaultOrNew();
                var cfgObj = Studio500.Core.Config.TopicPolicy.Publish(doc.Config);
                string endpoint = string.IsNullOrWhiteSpace(cfgObj.Server.ListenAddress) ? cfgObj.Server.ResolvedEndpointUrl() : cfgObj.Server.ResolvedEndpointUrl();
                desktop.MainWindow = new IoSimWindow(cfgObj, endpoint, args.Contains("--trust"), null) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
            }
            else
            {
                bool demo = args.Contains("--demo-windows");
                bool showRungMenu = args.Contains("--show-rung-menu");
                bool showDragDemo = args.Contains("--demo-drag");
                bool demoDataEdit = args.Contains("--demo-data-edit");
                bool goOnline = args.Contains("--go-online");
                // Logic 1.7.8: --online host:port (Launcher Start Station) opens the project and goes online there, no form.
                if (Studio500.Core.Studio.StartStation.ParseOnlineTarget(Next(args, Studio500.Core.Studio.StartStation.OnlineFlag)) is { } onlineAt)
                {
                    MainWindow.StartupOnline = onlineAt;
                    goOnline = true;
                }
                bool uploadAtStart = args.Contains("--upload");
                int? startupZoom = ParseZoom(args);
                string? path = null;
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] is "--help" or "-h" or "--demo-windows" or "--show-rung-menu" or "--demo-drag" or "--demo-data-edit" or "--go-online" or "--upload") continue;
                    if (args[i] == Studio500.Core.Studio.StartStation.OnlineFlag) { if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal)) i++; continue; }
                    if (args[i] == "--zoom") { if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal)) i++; continue; }
                    if (args[i] == Studio500.Core.Automation.AutomationServer.Flag) { if (i + 1 < args.Length) i++; continue; }
                    if (args[i] == "--ladder" && i + 1 < args.Length) { path = args[++i]; continue; }
                    if (!args[i].StartsWith("-", StringComparison.Ordinal)) { path = args[i]; break; }
                }
                desktop.MainWindow = new MainWindow(path, demo, showRungMenu, showDragDemo, demoDataEdit, goOnline, startupZoom, uploadAtStart) { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
                // Logic 1.6.10: the navy-brand splash belongs to the Studio 500 launcher only.
                // Opening Logic directly, or from a launcher tile, does not show it. --no-splash is still accepted and has no effect.
            }
            // (Logic 1.10.0): local automation port, off unless --automation-port N or STUDIO500_AUTOMATION_PORT=N.
            if (Studio500.Core.Automation.AutomationServer.RequestedPort(args) is int autoPort)
                AutomationUi.Start(desktop, desktop.MainWindow switch
                {
                    MainWindow => "Studio 500 Logic",
                    MachineSimWindow => "Studio 500 Machine Sim",
                    AdminSettingsWindow => "Studio 500 Admin Settings",
                    IoSimWindow => "Studio 500 Emulator I/O Sim Panel",
                    _ => "Studio 500",
                }, autoPort, s =>
                {
                    AutomationDialogs.Add(s);
                    if (desktop.MainWindow is MainWindow mw) mw.RegisterAutomation(s);
                });
        }
        base.OnFrameworkInitializationCompleted();
    }

    static int? ParseZoom(string[] args)
    {
        var t = Next(args, "--zoom");
        if (t is null) return null;
        if (!int.TryParse(t, out int p)) return null;
        return LadderZoom.Percent(p / 100.0);
    }

    static string? Next(string[] args, string flag)
    {
        int i = Array.IndexOf(args, flag);
        if (i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
            return args[i + 1];
        return null;
    }
}
