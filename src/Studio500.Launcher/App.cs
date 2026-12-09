// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Studio500.Desktop;

namespace Studio500.Launcher;

public sealed class App : Application
{
    public static string? CaptureDirectory { get; set; }

    public override void Initialize() => StudioUi.Apply(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? Array.Empty<string>();
            if (!string.IsNullOrWhiteSpace(CaptureDirectory))
                LauncherCapture.Start(desktop, CaptureDirectory);
            else
                SplashStartup.Run(desktop, args);
            // local automation port, off unless --automation-port N or STUDIO500_AUTOMATION_PORT=N.
            // Launcher 1.2.2: with it on, each app started from a tile gets its own port (ChildPorts: N+1 Logic,
            // N+2 Emulator, N+3 Server status window, N+4 Machine Sim, N+5 View, N+6 Admin Settings, N+7 I/O Sim Panel); GET /children lists them.
            if (Studio500.Core.Automation.AutomationServer.RequestedPort(args) is int autoPort)
            {
                ChildPorts.Enable(autoPort);
                Studio500.Desktop.AutomationUi.Start(desktop, "Studio 500 Launcher", autoPort, s =>
                    s.Add("children", "Apps started from the tiles and the automation port each got: N+1 Logic, N+2 Emulator, N+3 Server status window, N+4 Machine Sim, N+5 View, N+6 Admin Settings, N+7 I/O Sim Panel (127.0.0.1 only; the headless Server takes none). Shows pid, whether it still runs, whether the port listens, and why a port was not passed (in use, or not supported).",
                        _ => System.Threading.Tasks.Task.FromResult(Studio500.Core.Automation.AutomationServer.Ok(ChildPorts.ToJson()))));
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
