// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 Server status window. If a status window is already open, this process asks it to raise
// and exits. Closing the window while the Server is running hides it to the tray icon.
// Closing it while the Server is stopped ends this process. The process also exits when the suite-parent Launcher is gone.
using Avalonia;
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Server.Tray;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Any(a => a == "--check-status")) App.CheckStatus = true;
        if (!App.CheckStatus)
        {
            var existing = ServerTraySupport.ExistingUiPid();
            if (existing is int pid)
            {
                ServerTraySupport.RequestRaise();
                Environment.Exit(0);
                return;
            }
            if (!ServerTraySupport.TryClaimUi())
            {
                ServerTraySupport.RequestRaise();
                Environment.Exit(0);
                return;
            }
        }
        try
        {
            AppExit.Run(() =>
            {
                int rc = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
                return App.CheckStatus ? App.CheckExitCode : rc;
            });
        }
        finally
        {
            ServerTraySupport.ClearUiPid();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
