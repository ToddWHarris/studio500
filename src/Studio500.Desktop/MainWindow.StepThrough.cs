// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.6.8 step-through: RSLogix Test modes via the emulator admin API (never PCCC),
// Studio 500 extras (rung step, breakpoints, sequence view). Extras stay visible but greyed
// unless online to the emulator (serial EMU1 or EMU product name, not IP).
using Avalonia.Controls;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    readonly StepThroughSession _step = new();
    IEmulatorTestModeApi _testApi = new EmulatorTestModeAdapter();
    SequenceViewWindow? _seqWin;
    MenuItem? _rungStepItem, _runToItem;
    bool _stepReady;

    bool OnlineToEmulator => _monitor.IsOnline && StepThroughAccess.IdentityIsEmulator(_monitor.Identity);

    void BindTestApi()
    {
        var id = _monitor.Identity;
        if (id is null || !OnlineToEmulator || !EmulatorTestModeAdapter.IsLoopbackHost(id.Host))
            return;
        int? ap = EmulatorTestModeAdapter.TryResolveAdminPort(id.Host, id.Port);
        if (ap is int p && !EmulatorTestModeAdapter.IsForbiddenAdminPort(p))
            _testApi = EmulatorTestModeAdapter.ForLoopback(p);
    }

    async Task ApplyDebugStatus()
    {
        BindTestApi();
        var st = await _testApi.GetStatus();
        if (st is null) return;
        _step.CurrentFile = st.CurrentFile;
        _step.CurrentRung = st.CurrentRung;
        RefreshStepThroughUi();
    }

    void WireStepThrough()
    {
        _view.GutterClicked += OnGutterClicked;
        _chrome.AddStepThroughButtons(
            () => _ = RunExtra(StepThroughAccess.ExtraRungStep, () => _testApi.RungStep()),
            () => _ = RunExtra(StepThroughAccess.ExtraRunToBreakpoint, () => _testApi.RunToBreakpoint()));
        _stepReady = true;
        RefreshStepThroughUi();
    }

    void RefreshStepThroughUi()
    {
        if (!_stepReady) return;
        var id = _monitor.Identity;
        bool online = _monitor.IsOnline;
        _chrome.SetStepThrough(online, id);
        _view.BreakpointsEnabled = StepThroughAccess.ExtrasEnabled(online, id);
        _view.RungBreakpoints = _step.RungBreakpoints
            .Where(x => x.File == _file)
            .Select(x => x.Rung)
            .ToHashSet();
        _view.CurrentStepRung = _step.CurrentFile is int f && f == _file ? _step.CurrentRung : null;
        if (_rungStepItem is not null)
            StyleExtra(_rungStepItem, StepThroughAccess.ExtraRungStep, online, id);
        if (_runToItem is not null)
            StyleExtra(_runToItem, StepThroughAccess.ExtraRunToBreakpoint, online, id);
        _seqWin?.Panel.SetConnection(online, id);
        if (_seqWin is not null) RefreshSequenceView();
        _view.InvalidateVisual();
    }

    static void StyleExtra(MenuItem m, string header, bool online, PlcIdentityInfo? id)
    {
        bool on = StepThroughAccess.ExtrasEnabled(online, id);
        m.Header = header;
        m.IsEnabled = on;
        ToolTip.SetTip(m, StepThroughAccess.ExtrasDisabledTooltip(online, id) ?? StepThroughAccess.ExtraLabel);
        ToolTip.SetShowOnDisabled(m, true);
    }

    void OnGutterClicked(int rung)
    {
        if (!StepThroughAccess.ExtrasEnabled(_monitor.IsOnline, _monitor.Identity))
        {
            _status.Text = StepThroughAccess.ExtraTooltip;
            return;
        }
        bool on = _step.ToggleRungBreakpoint(_file, rung);
        _status.Text = (on ? "Breakpoint on " : "Breakpoint cleared ") + _file + ":" + rung.ToString("0000")
            + " (" + StepThroughAccess.ExtraLabel + ")";
        _ = PushBreakpoints();
        RefreshStepThroughUi();
    }

    void ToggleBitBreakpoint(string addr)
    {
        if (!StepThroughAccess.ExtrasEnabled(_monitor.IsOnline, _monitor.Identity))
        {
            _status.Text = StepThroughAccess.ExtraTooltip;
            return;
        }
        bool on = _step.ToggleBitBreakpoint(addr);
        _status.Text = (on ? "Will break when " : "Cleared bit-change break on ") + addr
            + " (" + StepThroughAccess.ExtraLabel + ")";
        _ = PushBreakpoints();
    }

    async Task PushBreakpoints()
    {
        BindTestApi();
        // One POST /debug/breakpoints replaces the whole list (s14). Do not post rungs then bits separately.
        var r = await _testApi.SetBreakpoints(_step.RungBreakpoints.ToList(), _step.BitBreakpoints.ToList());
        if (!r.Ok)
            _status.Text = (_status.Text ?? "") + "  (" + r.Message + ")";
    }

    async Task SetEmulatorTestMode(EmulatorTestModeKind mode, string label)
    {
        if (!StepThroughAccess.RsLogixTestModeEnabled(_monitor.IsOnline, _monitor.Identity))
        {
            await Ui.Message(this, label, StepThroughAccess.TestModeNoCaptureTooltip);
            return;
        }
        BindTestApi();
        var r = await _testApi.SetMode(mode);
        await ApplyDebugStatus();
        // Logic 1.7.8 (Item 3): a mode change on the local loopback emulator is reversible: status bar, no modal.
        // A failure still shows the message.
        if (r.Ok) _status.Text = "Emulator mode: " + label + ". " + r.Message;
        else await Ui.Message(this, label, r.Message);
    }

    async Task GoSingleScan()
    {
        const string label = StepThroughAccess.MenuGoSingleScan;
        if (!StepThroughAccess.RsLogixTestModeEnabled(_monitor.IsOnline, _monitor.Identity))
        {
            await Ui.Message(this, label, StepThroughAccess.TestModeNoCaptureTooltip);
            return;
        }
        BindTestApi();
        var r = await _testApi.SingleScan();
        await ApplyDebugStatus();
        await Ui.Message(this, label, r.Message);
    }

    async Task RunExtra(string label, Func<Task<EmulatorTestModeResult>> act)
    {
        if (!StepThroughAccess.ExtrasEnabled(_monitor.IsOnline, _monitor.Identity))
        {
            await Ui.Message(this, label, StepThroughAccess.ExtraTooltip);
            return;
        }
        BindTestApi();
        var r = await act();
        await ApplyDebugStatus();
        await Ui.Message(this, label, r.Message);
    }

    void ShowSequenceView()
    {
        if (_seqWin is { IsVisible: true })
        {
            _seqWin.Activate();
            RefreshSequenceView();
            return;
        }
        _seqWin = new SequenceViewWindow();
        _seqWin.Panel.SetActions(
            () => RunExtra(StepThroughAccess.ExtraRungStep, () => _testApi.RungStep()),
            () => RunExtra(StepThroughAccess.ExtraRunToBreakpoint, () => _testApi.RunToBreakpoint()));
        _seqWin.Closed += (_, _) => _seqWin = null;
        RefreshSequenceView();
        _seqWin.Panel.SetConnection(_monitor.IsOnline, _monitor.Identity);
        if (IsVisible) _seqWin.Show(this); else _seqWin.Show();
    }

    void RefreshSequenceView()
    {
        if (_seqWin is null) return;
        string? path = _doc?.CurrentPath;
        string? seq = SequenceDefinition.FindBeside(path);
        SequenceDefinition? def = null;
        if (seq is not null) def = SequenceDefinition.Load(seq, out _);
        Func<string, string?>? describe = null;
        if (_doc is not null)
        {
            describe = a =>
            {
                var (sym, lines, _, _) = AddressAssist.ResolvedDocs(_doc.Program, a);
                var d = string.Join(" ", lines ?? new List<string>());
                if (string.IsNullOrWhiteSpace(d)) d = sym;
                return string.IsNullOrWhiteSpace(d) ? null : d;
            };
        }
        _seqWin.Panel.Bind(def, _doc?.Program, _monitor.IsOnline ? _monitor.Live : null, describe);
        // Current-rung highlight comes from GET /sim/status + GET /debug/state, not from the blocking condition.
        _ = ApplyDebugStatus();
    }
}
