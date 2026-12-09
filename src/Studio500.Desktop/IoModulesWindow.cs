// Copyright (c) Bartlow Enterprises. All rights reserved.
// Machine Sim "I/O modules..." window: the slot cards for the sim being edited, with live lamps from the emulator
// admin port on 127.0.0.1 (read only: GET /sim/status and GET /sim/outputs).
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia;
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Desktop;

public sealed class IoModulesWindow : Window
{
    readonly IoModulesPanel _panel = new();
    readonly TextBlock _conn = new() { Margin = new Thickness(10, 6), Foreground = StudioUi.MutedBrush };
    readonly SimHostClient _client;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool _busy;

    public IoModulesPanel Panel => _panel;

    public IoModulesWindow(SimDocument doc, SimIoLayout layout, ISimTable? table, int adminPort)
    {
        Title = "Studio 500 Machine Sim - I/O modules";
        Width = 760; Height = 520; MinWidth = 420; MinHeight = 240;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; FontFamily = StudioUi.Sans;
        _client = new SimHostClient(adminPort);
        _panel.Rebuild(doc, layout, table);
        var root = new DockPanel();
        DockPanel.SetDock(_conn, Dock.Top);
        root.Children.Add(_conn);
        root.Children.Add(new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = root;
        _conn.Text = $"Checking the emulator on 127.0.0.1:{adminPort}...";
        _timer.Tick += async (_, _) => await Poll(adminPort);
        Opened += async (_, _) => { await Poll(adminPort); _timer.Start(); };
        Closing += (_, _) => { _timer.Stop(); _client.Dispose(); };
    }

    async Task Poll(int port)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var (c, b) = await _client.Status();
            var st = c == 200 ? SimOperator.ParseStatus(b) : null;
            SimHostOutputs? outs = null;
            if (st is not null) { var (c2, b2) = await _client.Outputs(); if (c2 == 200) outs = SimOperator.ParseOutputs(b2); }
            _conn.Text = st is null ? $"No emulator sim answering on 127.0.0.1:{port}: the lamps show the module layout only."
                : $"Live from the emulator on 127.0.0.1:{port} (sim {st.State}).";
            SimHostIo? io = null;
            if (st is not null) { var (c3, b3) = await _client.Io(); if (c3 == 200) io = SimOperator.ParseIo(b3); }
            _panel.Update(st is not null, outs, st?.Devices, io);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _conn.Text = $"No emulator answering on 127.0.0.1:{port}: the lamps show the module layout only.";
            _panel.Update(false, null, null);
        }
        finally { _busy = false; }
    }
}
