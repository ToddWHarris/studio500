// Copyright (c) Bartlow Enterprises. All rights reserved.
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;

namespace Studio500Emulator.Ui;

public sealed class App : Application
{
    public static EmulatorHost? Host { get; set; }

    public override void OnFrameworkInitializationCompleted()
    {
        StudioUi.Apply(this);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desk && Host is not null)
        {
            // Emulator 1.1.6: open centered on the screen, also on Linux Mint Cinnamon.
            Studio500.Desktop.WindowCentering.Install();
            desk.MainWindow = new StatusWindow(Host);
            // Emulator 1.2.2: local automation port for the Emulator window, off unless --automation-port N or
            // STUDIO500_AUTOMATION_PORT=N. The admin API (always loopback) still drives the processor itself.
            if (Studio500.Core.Automation.AutomationServer.RequestedPort(desk.Args ?? Array.Empty<string>()) is int autoPort)
            {
                var host = Host;
                Studio500.Desktop.AutomationUi.Start(desk, "Studio 500 Emulator", autoPort, s =>
                {
                    s.Add("state", "Emulator state, the same JSON as the admin API /health.", _ =>
                        Task.FromResult(Studio500.Core.Automation.AutomationServer.Ok(System.Text.Json.Nodes.JsonNode.Parse(host.HealthJson()) as System.Text.Json.Nodes.JsonObject)));
                });
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
