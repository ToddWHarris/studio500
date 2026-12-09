// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Show the 4.0 s splash, then make the launch view visible at the same size and
// position. The launch view is not shown (and is not hidden behind the splash)
// until the hold is over.
using Avalonia.Controls;
using Studio500.Core.Studio;
using Avalonia.Controls.ApplicationLifetimes;

namespace Studio500.Launcher;

static class SplashStartup
{
    public static void Run(IClassicDesktopStyleApplicationLifetime desktop, string[] args)
    {
        // Launcher 1.1.14: open centered on the screen (WindowCentering also fixes Cinnamon placement).
        Studio500.Desktop.WindowCentering.Install();
        desktop.Exit += (_, _) => ServerTraySupport.StopSuiteServer();
        if (args.Contains("--no-splash"))
        {
            desktop.MainWindow = new LauncherWindow();
            Studio500.Desktop.AppExit.Install(desktop);
            return;
        }

        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var bounds = LauncherBounds.ForStartup();
        var splash = new SplashWindow();
        LauncherBounds.Apply(splash, bounds);
        bool handed = false;

        void HandOff()
        {
            if (handed) return;
            handed = true;
            try
            {
                var live = LauncherBounds.FromWindow(splash);
                var main = new LauncherWindow();
                LauncherBounds.Apply(main, live);
                desktop.MainWindow = main;
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                main.Show();
                main.Activate();
                Studio500.Desktop.AppExit.Install(desktop);
                splash.AllowClose();
            }
            catch (Exception ex)
            {
                try { Console.Error.WriteLine(ex); } catch { }
                desktop.Shutdown(1);
            }
        }

        splash.Finished += (_, _) => HandOff();
        splash.Show();
    }
}
