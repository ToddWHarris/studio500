// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.8: one-click Start Station from Logic (Comms > Start Station, Tools >
// Start Station, command palette) and the Launcher's --online host:port start.
// Start Station takes the machine folder of the open .s5l, starts (or reuses) the loopback emulator on 127.0.0.1:44838
// with that project in RUN, loads and runs Sim/*.s5s, then goes online with no Go Online form. Feedback is the status bar.
using Avalonia.Controls.ApplicationLifetimes;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

partial class MainWindow
{
    /// <summary>Set by App from --online host:port (loopback only, StartStation.ParseOnlineTarget).</summary>
    internal static (string Host, int Port)? StartupOnline { get; set; }

    /// <summary>Last Start Station result in this window (checks and the status bar).</summary>
    internal StationResult? LastStation { get; private set; }

    internal const string StartStationText = "Start Station";
    internal const string StartStationTip = "Start Station: start (or reuse) the loopback emulator on 127.0.0.1:44838 with this machine's Logic/*.s5l in RUN, load and run Sim/*.s5s, then go online. Saved project only.";

    bool _stationBusy;

    internal async Task StartStationFromLogic()
    {
        if (_stationBusy) return;
        var path = _doc?.CurrentPath;
        if (_doc is null || string.IsNullOrWhiteSpace(path) || !LogicProjectArchive.IsProjectPath(path))
        {
            _status.Text = "Start Station: open a saved Logic project (.s5l) in a machine folder first.";
            return;
        }
        if (_edit is not null) { _status.Text = "Start Station: accept or cancel the rung edit first."; return; }
        StationPlan plan;
        try { plan = StartStation.Plan(path); }
        catch (InvalidOperationException ex) { _status.Text = "Start Station: " + ex.Message; return; }
        if (_monitor.IsOnline && !(_monitor.Live.PlcIp == plan.Host && _monitor.Live.Port == plan.EnipPort))
        {
            _status.Text = "Start Station: Logic is online at " + _monitor.Live.PlcIp + ":" + _monitor.Live.Port + ". Go offline first.";
            return;
        }
        _stationBusy = true;
        try
        {
            _status.Text = "Start Station: starting " + plan.Title + " on " + plan.Endpoint + (_doc.Dirty ? " (saved .s5l; unsaved edits are not in the emulator)" : "") + "...";
            var emu = StationProcess.FindEmulator();
            var backend = new HttpStationBackend(args => emu is null ? null : StationProcess.Start(emu, args));
            var r = await Task.Run(() => StartStation.Run(plan, backend));
            LastStation = r;
            if (!r.Ok)
            {
                _status.Text = "Start Station: " + (emu is null && r.StartedPid is null && !r.Reused ? "the Studio 500 Emulator was not found. " : "") + r.Message;
                return;
            }
            if (_monitor.IsOnline) { _status.Text = r.Message + " Already online."; return; }
            await GoOnlineQuiet(plan.Host, plan.EnipPort, r.Message);
        }
        finally { _stationBusy = false; }
    }

    /// <summary>Go online to host:port with no form and no modal: the status bar says what happened.</summary>
    internal async Task GoOnlineQuiet(string ip, int port, string? prefix = null)
    {
        if (_doc is null || _monitor.IsOnline) return;
        _status.Text = (prefix is null ? "" : prefix + " ") + "Connecting to " + ip + ":" + port + "...";
        var err = await _monitor.StartAsync(ip, port, _doc.Program);
        if (err is not null) { _status.Text = (prefix is null ? "" : prefix + " ") + "Offline. " + err; return; }
        ApplyLive();
        OeAfterGoOnline();
        _status.Text = (prefix is null ? "" : prefix + " ") + "Online at " + ip + ":" + port + " (" + TargetWord + "). Polling 0xA2 every " + _monitor.PollMs + " ms.";
    }

    /// <summary>Box / Mint check: STUDIO500_STATION_CHECK=&lt;dir&gt;[|logic]. Waits for the Launcher's --online start (or
    /// runs Start Station from Logic with "|logic"), writes station-check.txt and a screenshot, then exits.</summary>
    internal const string StationCheckEnv = "STUDIO500_STATION_CHECK";

    internal async void RunStationCheck(string spec)
    {
        var parts = spec.Split('|');
        var dir = parts[0]; bool fromLogic = parts.Length > 1 && parts[1] == "logic";
        Directory.CreateDirectory(dir);
        var log = new System.Text.StringBuilder();
        try
        {
            if (fromLogic) await StartStationFromLogic();
            for (int i = 0; i < 60 && !_monitor.IsOnline; i++) await Task.Delay(250);
            await Task.Delay(1200);
            log.AppendLine("mode: " + (fromLogic ? "Logic Start Station" : "Launcher --online"));
            log.AppendLine("project: " + _doc?.CurrentPath);
            log.AppendLine("online: " + _monitor.IsOnline + " target " + _monitor.Live.PlcIp + ":" + _monitor.Live.Port + " (" + TargetWord + ")");
            log.AppendLine("status: " + _status.Text);
            if (LastStation is { } r) { log.AppendLine("station ok: " + r.Ok + " reused: " + r.Reused + " pid: " + r.StartedPid); foreach (var st in r.Steps) log.AppendLine("  " + st); }
            log.AppendLine("write state: " + WriteStateLabel());
            await ShotSelf(Path.Combine(dir, fromLogic ? "station-logic.png" : "station-launcher-online.png"));
        }
        catch (Exception ex) { log.AppendLine("ERROR " + ex.Message); }
        File.WriteAllText(Path.Combine(dir, fromLogic ? "station-check-logic.txt" : "station-check.txt"), log.ToString());
        GoOffline();
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lt) lt.Shutdown(0);
    }
}
