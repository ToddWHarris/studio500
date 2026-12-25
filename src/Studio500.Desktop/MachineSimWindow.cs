// Copyright (c) Bartlow Enterprises. All rights reserved.
// Machine Sim editor (11/24: the authoring UI is the core of v1). Lives under the Emulator.
// Device list, add from template, address picker with search and live validation, travel times,
// WHEN/THEN grids for rules and generic transitions, one-line summaries, faults in red with a count.
// Edits a .sim.json only (JSON is storage, no DSL). No PLC contact. The editor itself never talks to the emulator;
// its "Operator Station..." button opens the runtime panel (OperatorStationWindow), which does, on 127.0.0.1 only.
// Replaces the SIM_SHIM IoSimWindow (kept until Setup retires). No Logic cross-reference yet.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Desktop;

/// <summary>ISimTable over an offline LadderProgram (element counts and initial words), for the validator.</summary>
public sealed class LadderSimTable : ISimTable
{
    readonly LadderProgram _p;
    public LadderSimTable(LadderProgram p) => _p = p;
    static char Letter(int type) => type switch
    {
        SimFileTypes.O => 'O', SimFileTypes.I => 'I', SimFileTypes.S => 'S', SimFileTypes.B => 'B', SimFileTypes.T => 'T',
        SimFileTypes.C => 'C', SimFileTypes.R => 'R', SimFileTypes.N => 'N', SimFileTypes.F => 'F', _ => '?',
    };
    DataFile? F(int file, int type) => _p.Data.TryGetValue($"{Letter(type)}{file}", out var d) ? d : null;
    public int ElementCount(int file, int type) => F(file, type)?.ElementCount ?? 0;
    public bool TryGetWord(int file, int type, int element, int sub, out ushort value)
    {
        value = 0;
        var d = F(file, type);
        if (d is null) return false;
        int i = element * Math.Max(1, d.WordsPerElement) + sub;
        if (i < 0 || i >= d.Words.Count) return false;
        value = (ushort)d.Words[i]; return true;
    }
    public bool TryGetBit(int file, int type, int element, int sub, int bit, out bool value)
    { value = false; if (!TryGetWord(file, type, element, sub, out var w)) return false; value = (w & (1 << bit)) != 0; return true; }
}

public enum PickKind { InputBit, OutputBit, InputWord, OutputWord, AnyBit, AnyWord }

public sealed class MachineSimWindow : Window
{
    readonly SimIoLayout _layout;
    readonly ISimTable? _table;
    readonly Documentation? _docs;
    readonly string _projectLabel;
    readonly string? _programPath;
    SimDocument _doc;
    string? _path;
    ComboBox? _simPicker;
    bool _suppressPicker;
    readonly SimDirtyTracker _clean = new();
    /// <summary>Logic 1.7.9: sim-&lt;pid&gt;.json, running only while the sim loop runs; deleted on close.</summary>
    readonly Studio500.Core.Studio.RunStateWriter _runState = new(Studio500.Core.Studio.RunStateFiles.Sim, "stopped");
    /// <summary>True only when the document differs from the last open, new or save (SimDirtyTracker).</summary>
    public bool IsDirty => _clean.IsDirty(_doc);
    object? _sel;
    bool _suppress;
    List<SimIssue> _issues = new();

    readonly ListBox _list = new() { MinWidth = 330 };
    readonly ScrollViewer _editor = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly StackPanel _issuePanel = new() { Spacing = 2, Margin = new Thickness(8, 4) };
    readonly TextBlock _status = new() { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _faultStatus = new() { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
    readonly List<(TextBlock Block, Func<string> Text)> _liveSummaries = new();

    public MachineSimWindow(string? path, SimIoLayout layout, ISimTable? table = null, Documentation? docs = null, string? projectLabel = null, string? programPath = null)
    {
        _layout = layout; _table = table; _docs = docs;
        _projectLabel = projectLabel ?? layout.Catalog;
        _programPath = programPath;
        Width = 1240; Height = 820; MinWidth = 900; MinHeight = 560;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; FontFamily = StudioUi.Sans;
        _doc = new SimDocument { Processor = layout.Catalog };
        if (path is not null && File.Exists(path))
        {
            var d = SimJson.Load(path, out var errs);
            if (d is not null) { _doc = d; _path = path; }
            else { _loadErrors = errs; _failedLoadName = Path.GetFileName(path); }   // D04: say so in the title and in a dialog; the file is not touched
        }
        else if (path is not null) _path = path;
        _clean.MarkClean(_doc);
        if (_path is not null && File.Exists(_path) && SimStationFiles.IsNativeSim(_path)) RecentStore.Record(_path, RecentKind.Sim);
        Content = Build();
        FillSimPicker();
        _list.SelectionChanged += (_, _) =>
        {
            if (_suppress) return;
            _sel = (_list.SelectedItem as Control)?.Tag;
            ShowEditor();
        };
        Refresh();
        if (_doc.Devices.Count > 0) Select(_doc.Devices[0]);
        Opened += (_, _) => StartSimRunPoll();
        // D04: a file that fails to load used to give an "untitled.s5s" window with the errors only in the Issues panel. Say so.
        Opened += (_, _) =>
        {
            if (_failedLoadName is not null && _loadErrors is { Count: > 0 })
                _ = Ui.Message(this, "Could not open " + _failedLoadName, string.Join("\n", _loadErrors) + "\n\nThe window shows an empty sim. The file on disk was not changed.");
        };
        // the owner Operator Station and Sequence View go with the Machine Sim window (stop their timers too).
        Closed += (_, _) => { StopSimRunPoll(); _runState.Stop(); try { _station?.Close(); } catch { } _station = null; try { _ioWin?.Close(); } catch { } _ioWin = null; try { _seqWin?.Close(); } catch { } _seqWin = null; };
        // the owner window X, File > Close and app shutdown with unsaved sim edits ask Save / Don't Save / Cancel.
        Guard = UnsavedGuard.Attach(this, () => IsDirty, () => Save(false), () => _path is null ? "this Machine Sim" : Path.GetFileName(_path));
    }

    /// <summary>the owner close / switch guard (also used by checks).</summary>
    public UnsavedGuard Guard { get; }

    /// <summary>Before New, Open, Recent, Import or a sim picker switch: true = go ahead (saved, nothing to save, or Don't Save).</summary>
    public Task<bool> ConfirmSwitch(string action) => Guard.ConfirmAsync(action, closing: false);
    List<string>? _loadErrors;
    string? _failedLoadName;

    /// <summary>The file part of the title: the real name, or the name of a file that failed to load, never a misleading "untitled".</summary>
    public static string FailedLoadLabel(string? failedName) => failedName + " (could not be loaded: empty sim shown, file not changed)";

    // ---------------- Logic 1.7.7: shared 2x2 running-status indicator in the Machine Sim header ----------------
    /// <summary>Header indicator: animating green while the emulator's sim is running, dim when paused, loaded, unloaded or no
    /// emulator answers, gray when the sim is faulted or comms are lost after a good connection. GET /sim/status on
    /// 127.0.0.1:StationAdminPort once a second (read only).</summary>
    public RunningStatusBadge SimRunBadge { get; } = new(Studio500.Core.Studio.RunningStatusIndicator.Default) { What = "Machine Sim", Margin = new Thickness(10, 4, 8, 4), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _simRunText = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold, Text = "Sim stopped" };
    Avalonia.Threading.DispatcherTimer? _simRunTimer;
    SimHostClient? _simRunClient;
    bool _simRunBusy, _simRunWasConnected;
    string? _simRunState;
    internal readonly Button _simRunBtn = new() { Content = "Run sim", IsEnabled = false, Margin = new Thickness(10, 2, 2, 2), Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Center };
    internal Button SimRunButtonForCheck => _simRunBtn;

    /// <summary>Run sim / Stop sim: POST /sim/run or /sim/pause on the emulator admin port, then poll again.</summary>
    internal async Task ToggleSimRun()
    {
        int port = StationAdminPort;
        if (port is < 1 or > 65535 || port == EmulatorTestModeAdapter.ForbiddenAdminPort) return;
        var stop = SimOperator.RunToggle(_simRunState).Stop;
        try
        {
            using var c = new SimHostClient(port, TimeSpan.FromSeconds(2));
            var (code, body) = stop ? await c.Pause() : await c.Run();
            _status.Text = (stop ? "Stop sim" : "Run sim") + (code == 200 ? ": OK" : ": HTTP " + code + " " + body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { _status.Text = "Run / Stop sim: no answer from 127.0.0.1:" + port; }
        await PollSimRun();
    }

    void StartSimRunPoll()
    {
        if (_simRunTimer is not null) return;
        _simRunTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _simRunTimer.Tick += async (_, _) => await PollSimRun();
        _simRunTimer.Start();
        _ = PollSimRun();
    }

    void StopSimRunPoll()
    {
        _simRunTimer?.Stop();
        _simRunTimer = null;
        _simRunClient?.Dispose();
        _simRunClient = null;
    }

    /// <summary>True while the header poll timer runs (checks: stopped when the window closes).</summary>
    public bool SimRunPollRunning => _simRunTimer?.IsEnabled == true;

    async Task PollSimRun()
    {
        if (_simRunBusy) return;
        int port = StationAdminPort;
        if (port is < 1 or > 65535 || port == EmulatorTestModeAdapter.ForbiddenAdminPort) { ShowSimRun(null, false); return; }
        _simRunBusy = true;
        try
        {
            if (_simRunClient is null || _simRunClient.Port != port) { _simRunClient?.Dispose(); _simRunClient = new SimHostClient(port, TimeSpan.FromMilliseconds(800)); }
            var (code, body) = await _simRunClient.Status();
            var st = code == 200 ? SimOperator.ParseStatus(body) : null;
            ShowSimRun(st?.State, st is not null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ObjectDisposedException) { ShowSimRun(null, false); }
        finally { _simRunBusy = false; }
    }

    /// <summary>Apply one /sim/status result to the header indicator (also used by checks).</summary>
    public void ShowSimRun(string? simState, bool reachable)
    {
        var state = Studio500.Core.Studio.RunningStatusIndicator.ForSim(simState, reachable, _simRunWasConnected);
        if (reachable) _simRunWasConnected = true;
        SimRunBadge.SetState(state);
        _simRunState = reachable ? simState : null;
        var tog = SimOperator.RunToggle(_simRunState);
        _simRunBtn.Content = tog.Label; _simRunBtn.IsEnabled = tog.Enabled;
        // Run-state file sim-<pid>.json: running only while the emulator reports the sim loop "running".
        _runState.Set(state == Studio500.Core.Studio.RunState.Running, reachable ? (simState ?? "stopped") : "stopped");
        _simRunText.Text = state switch
        {
            Studio500.Core.Studio.RunState.Running => "Sim running",
            Studio500.Core.Studio.RunState.Fault => reachable ? "Sim faulted" : "Sim comms lost (127.0.0.1:" + StationAdminPort + ")",
            _ => reachable ? "Sim " + (simState ?? "stopped") : "Sim stopped (no emulator on 127.0.0.1:" + StationAdminPort + ")",
        };
        _simRunText.Foreground = state switch
        {
            Studio500.Core.Studio.RunState.Running => StudioUi.OkBrush,
            Studio500.Core.Studio.RunState.Fault => StudioUi.MutedBrush,
            _ => StudioUi.MutedBrush,
        };
    }

    public void SelectForCapture(object o) => Select(o);

    readonly List<(Button Button, TextBox Filter)> _pickers = new();
    /// <summary>Screenshot mode: open the Nth address dropdown of the current editor.</summary>
    public void OpenPickerForCapture(int index, string filter)
    {
        if ((uint)index >= (uint)_pickers.Count) return;
        var (b, f) = _pickers[index];
        b.Flyout?.ShowAt(b);
        if (filter.Length > 0) f.Text = filter;
    }

    /// <summary>The document being edited (for tests and the capture).</summary>
    public SimDocument Document => _doc;
    public IReadOnlyList<SimIssue> Issues => _issues;

    // ---------------------------------------------------------------- layout

    Control Build()
    {
        var bar = new WrapPanel { Margin = new Thickness(6, 4) };
        Button B(string text, Action a, string tip)
        {
            var b = new Button { Content = text, Margin = new Thickness(2), Padding = new Thickness(10, 4) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => a();
            bar.Children.Add(b);
            return b;
        }
        B("New", NewDoc, "Start an empty sim for this project");
        B("Open...", () => _ = OpenDialog(), "Open a Machine Sim file (.s5s)");
        B("Save", () => _ = Save(false), "Save the Machine Sim file (.s5s)");
        B("Save As...", () => _ = Save(true), "Save to a new Machine Sim file (.s5s)");
        var recent = new Button { Content = "Recent", Margin = new Thickness(2), Padding = new Thickness(10, 4) };
        var recentFly = new MenuFlyout();
        recentFly.Opened += (_, _) => RebuildRecentMenu(recentFly);
        recent.Flyout = recentFly;
        ToolTip.SetTip(recent, "The last 5 Machine Sim files (.s5s) (same list as File > Recent Files)");
        bar.Children.Add(recent);
        _simPicker = new ComboBox { Width = 280, Margin = new Thickness(6, 2), MinHeight = 28 };
        ToolTip.SetTip(_simPicker, "Sim files next to this program (.s5s, and older .sim.json). The default is <station>.s5s, then <station>.sim.json. Changing the selection opens that file.");
        _simPicker.SelectionChanged += (_, _) =>
        {
            if (_suppressPicker || _simPicker.SelectedItem is not ComboBoxItem { Tag: string p } || string.Equals(p, _path, StringComparison.OrdinalIgnoreCase)) return;
            _ = SwitchTo(p, "open another sim");
        };
        bar.Children.Add(_simPicker);
        bar.Children.Add(new Border { Width = 1, Background = StudioUi.LineBrush, Margin = new Thickness(6, 2) });
        var add = new Button { Content = "Add device \u25BE", Margin = new Thickness(2), Padding = new Thickness(10, 4) };
        var fly = new MenuFlyout();
        foreach (var t in SimTemplates.All)
        {
            var mi = new MenuItem { Header = t.Title };
            ToolTip.SetTip(mi, t.Description);
            var key = t.Key;
            mi.Click += (_, _) => AddDevice(key);
            fly.Items.Add(mi);
        }
        add.Flyout = fly;
        ToolTip.SetTip(add, "Add a device from a template; then pick its I/O points");
        bar.Children.Add(add);
        var bh = B("Add input behavior...", () => AddBehavior(), "Pick an input from the program's real I/O (including expansion slots) and say what drives it: a switch, a PLC output it follows, a blinking timer, a one-shot pulse or a PLC step. No JSON to type.");
        bh.Name = "add-input-behavior";
        var slr = B("Save, load and run", () => _ = SaveLoadRun(), "Check the sim, save it, load it into the emulator on this computer (127.0.0.1) and run it. Problems are shown in plain words and nothing is loaded until they are fixed.");
        slr.Name = "save-load-run";
        B("Add rule", AddRule, "WHEN conditions THEN input actions (follow, latch, unlatch)");
        B("Add fault", AddFault, "Stuck sensor, chatter, jam or analog stuck-at");
        var addOp = new Button { Content = "Add operator control \u25BE", Margin = new Thickness(2), Padding = new Thickness(10, 4) };
        var opFly = new MenuFlyout();
        foreach (var k in SimOperator.AddKinds)
        {
            var mi = new MenuItem { Header = SimOperator.Title(k) };
            ToolTip.SetTip(mi, SimOperator.Help(k));
            string kind = k;
            mi.Click += (_, _) => AddOperator(kind);
            opFly.Items.Add(mi);
        }
        addOp.Flyout = opFly;
        ToolTip.SetTip(addOp, "Add a hard-wired operator input (pushbutton, E-stop or selector switch) to the Operator Station; then pick its configured I: point. Machine sensors and HMI controls stay off the station.");
        bar.Children.Add(addOp);
        B("Operator inputs...", () => { _sel = OperatorInputsPage.Instance; RebuildList(); ShowEditor(); }, "List the documented hard-wired I: inputs that read like operator inputs (E-stop, start, reset, key, mode or selector) and add them to the Operator Station");
        B("I/O modules...", () => OpenIoModules(), "Show the embedded I/O and the expansion modules of the project I/O config, with a lamp per point (live from the emulator on 127.0.0.1)").Name = "io-modules-button";
        B("Operator Station...", () => OpenStation(), "Open the runtime Operator Station panel; it drives the emulator through /sim/device on 127.0.0.1");
        B("Fault injection...", () => OpenFaults(), "Open the Fault injection window (fault injection): per input Stuck ON and Stuck OFF (part missing), plus a master FAULT ENABLE that clears all faults at once. Acts on the emulator at 127.0.0.1 (POST /sim/fault). Machine Sim only, not on the Operator Station.");
        B("Sequence...", () => OpenSequence(), "Show the station sequence view (active step and blocking condition). Stepping is a Studio 500 extra and stays greyed unless online to the emulator.");
        B("Duplicate", Duplicate, "Copy the selected item");
        B("Remove", Remove, "Remove the selected item");

        var head = new TextBlock
        {
            Text = $"Project controller: {_layout.Catalog}" + (_layout.Expansion.Count > 0 ? $" + {_layout.Expansion.Count} expansion module(s)" : ", no expansion")
                + ". The sim writes field I: inputs only and reads the output terminals."
                + (_layout.Slot0Note is { } n0 ? " " + n0 : ""),
            Foreground = StudioUi.MutedBrush, Margin = new Thickness(10, 0, 10, 4), TextWrapping = TextWrapping.Wrap,
        };

        var left = new Border { BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(0, 0, 1, 0), Background = StudioUi.CardBrush, Child = _list };
        _list.Background = StudioUi.CardBrush;
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("360,4,*") };
        Grid.SetColumn(left, 0);
        var splitter = new GridSplitter { Background = StudioUi.LineBrush };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(_editor, 2);
        split.Children.Add(left); split.Children.Add(splitter); split.Children.Add(_editor);

        var issuesHead = new TextBlock { Text = "Checks", FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 4, 8, 0) };
        var issues = new DockPanel { Height = 140, Background = StudioUi.CardBrush };
        DockPanel.SetDock(issuesHead, Dock.Top);
        issues.Children.Add(issuesHead);
        issues.Children.Add(new ScrollViewer { Content = _issuePanel });

        var statusBar = new DockPanel { Background = StudioUi.StatusBgBrush };
        DockPanel.SetDock(_faultStatus, Dock.Right);
        statusBar.Children.Add(_faultStatus);
        statusBar.Children.Add(_status);

        var root = new DockPanel();
        var top = new StackPanel { Background = StudioUi.ToolbarBgBrush };
        // Logic 1.7.11: Run sim / Stop sim on the main toolbar too.
        _simRunBtn.Click += async (_, _) => await ToggleSimRun();
        ToolTip.SetTip(_simRunBtn, "Run sim: POST /sim/run. Stop sim: POST /sim/pause (the sim loop stops; the indicator dims).");
        var runRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { SimRunBadge, _simRunText, _simRunBtn } };
        top.Children.Add(BuildFileMenu()); top.Children.Add(runRow); top.Children.Add(bar); top.Children.Add(head);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        DockPanel.SetDock(issues, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(statusBar);
        root.Children.Add(new Border { Height = 1, Background = StudioUi.LineBrush, [DockPanel.DockProperty] = Dock.Bottom });
        root.Children.Add(issues);
        root.Children.Add(split);
        return root;
    }

    // ---------------------------------------------------------------- list, title, checks

    void Changed() => Refresh();

    void Refresh()
    {
        _issues = SimValidator.Validate(_doc, _layout, _table);
        if (_loadErrors is { Count: > 0 })
            _issues.InsertRange(0, _loadErrors.Select(e => new SimIssue(SimSeverity.Error, "file", "", "", e)));
        int errs = _issues.Count(i => i.Severity == SimSeverity.Error), warns = _issues.Count - errs;
        int active = _doc.Faults.Count(f => f.Enabled && f.Mode != "master");  // the master FAULT ENABLE switch is not a fault
        string file = _path is null ? (_failedLoadName is null ? "untitled.s5s" : FailedLoadLabel(_failedLoadName))
            : SimStationFiles.IsLegacySim(_path) ? Path.GetFileName(_path) + " (older .sim.json: Save writes " + SimStationFiles.Stem(_path) + SimStationFiles.NativeExtension + ")"
            : SimJson.IsLegacyPlainS5s(_path) ? Path.GetFileName(_path) + " (older plaintext .s5s: Save writes the Studio 500 binary format)"
            : Path.GetFileName(_path);
        Title = $"Studio 500 Emulator - Machine Sim - {file}{(IsDirty ? " *" : "")}{(active > 0 ? $" - {active} FAULT{(active == 1 ? "" : "S")} ACTIVE" : "")}";
        _status.Text = $"{_doc.Devices.Count} devices, {_doc.Rules.Count} rules, {_doc.Faults.Count} faults, {_doc.OperatorStation?.Items.Count ?? 0} operator controls.  "
            + (errs == 0 ? "Ready to load: no errors" : $"{errs} error(s): the sim will not start") + (warns > 0 ? $", {warns} warning(s)" : "") + ".";
        _status.Foreground = errs == 0 ? StudioUi.OkBrush : StudioUi.DangerBrush;
        _faultStatus.Text = active > 0 ? $"{active} fault{(active == 1 ? "" : "s")} active" : "No faults active";
        _faultStatus.Foreground = active > 0 ? StudioUi.DangerBrush : StudioUi.MutedBrush;

        _issuePanel.Children.Clear();
        if (_issues.Count == 0) _issuePanel.Children.Add(new TextBlock { Text = "No problems found.", Foreground = StudioUi.OkBrush });
        foreach (var i in _issues)
        {
            var tb = new TextBlock
            {
                Text = (i.Severity == SimSeverity.Error ? "" : "Note: ") + SimBehaviors.PlainIssue(i, _doc), TextWrapping = TextWrapping.Wrap,
                Foreground = i.Severity == SimSeverity.Error ? StudioUi.DangerBrush : StudioUi.AmberTextBrush,
            };
            ToolTip.SetTip(tb, i.ToString());
            _issuePanel.Children.Add(tb);
        }
        foreach (var (b, t) in _liveSummaries) b.Text = t();
        RebuildList();
    }

    void RebuildList()
    {
        _suppress = true;
        var items = new List<Control>();
        Control Head(string t) => new TextBlock { Text = t, FontWeight = FontWeight.Bold, Foreground = StudioUi.MutedBrush, Margin = new Thickness(2, 8, 2, 2), IsHitTestVisible = false };
        Control Row(object tag, string id, string title, string summary, bool red, bool enabled)
        {
            int n = _issues.Count(i => i.Severity == SimSeverity.Error && i.ItemId == id);
            var sp = new StackPanel { Spacing = 1, Tag = tag, Margin = new Thickness(0, 2) };
            var t1 = new TextBlock { Text = title + (enabled ? "" : "  (disabled)") + (n > 0 ? $"  [{n} error{(n == 1 ? "" : "s")}]" : ""), FontWeight = FontWeight.SemiBold };
            if (red) t1.Foreground = StudioUi.DangerBrush; else if (n > 0) t1.Foreground = StudioUi.DangerBrush;
            var t2 = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = red ? StudioUi.DangerBrush : StudioUi.MutedBrush, MaxWidth = 320 };
            sp.Children.Add(t1); sp.Children.Add(t2);
            if (!enabled) sp.Opacity = 0.6;
            return sp;
        }
        var bhs = _doc.Behaviors ?? new();
        if (bhs.Count > 0)
        {
            items.Add(Head($"INPUT BEHAVIORS ({bhs.Count})"));
            foreach (var b in bhs) items.Add(Row(b, b.Id, $"{(string.IsNullOrWhiteSpace(b.Label) ? b.Input : b.Label + " (" + b.Input + ")")}  [{SimBehaviors.KindOf(b.Kind).Title}]", SimBehaviors.Describe(b, _layout), false, true));
        }
        items.Add(Head($"DEVICES ({_doc.Devices.Count})"));
        foreach (var d in _doc.Devices) items.Add(Row(d, d.Id, $"{d.Name}  [{d.TypeName}, {d.Id}]", SimSummary.Of(d, _layout), false, d.Enabled));
        items.Add(Head($"RULES ({_doc.Rules.Count})"));
        foreach (var r in _doc.Rules) items.Add(Row(r, r.Id, $"{r.Name}  [{r.Id}]", SimSummary.Of(r, _layout), false, r.Enabled));
        int active = _doc.Faults.Count(f => f.Enabled && f.Mode != "master");  // the master FAULT ENABLE switch is not a fault
        var fh = (TextBlock)Head($"FAULTS ({_doc.Faults.Count}, {active} active)");
        if (active > 0) fh.Foreground = StudioUi.DangerBrush;
        items.Add(fh);
        foreach (var f in _doc.Faults) items.Add(Row(f, f.Id, $"{f.Name}  [{f.Id}]", SimSummary.Of(f, _layout), f.Enabled, true));
        var ops = _doc.OperatorStation?.Items ?? new();
        items.Add(Head($"OPERATOR STATION ({ops.Count})"));
        foreach (var it in ops)
        {
            var dev = _doc.Devices.FirstOrDefault(d => d.Id == it.Device);
            string id = SimOperator.ItemId(_doc, it);
            var addrs = SimOperator.IsReadOnlyIndicator(it.Kind) ? new List<string> { it.Output ?? "" } : SimOperator.Inputs(dev);
            string where = string.Join(", ", addrs.Select(a => a.Length == 0 ? "(no address)" : a + (DocOf(a).Item1 is { } sy ? " " + sy : "")));
            string cap = !string.IsNullOrWhiteSpace(it.Label) ? it.Label! : dev?.Name ?? SimOperator.Title(it.Kind);
            items.Add(Row(it, id, $"{cap}  [{id}]", $"{SimOperator.Title(it.Kind)} on {where}" + (dev is null ? "" : $", device {dev.Id}"), false, dev?.Enabled ?? true));
        }
        _list.ItemsSource = items;
        _list.SelectedItem = items.FirstOrDefault(c => ReferenceEquals(c.Tag, _sel));
        _suppress = false;
    }

    void Select(object o)
    {
        _sel = o;
        RebuildList();
        ShowEditor();
    }

    // ---------------------------------------------------------------- commands

    async void NewDoc() { if (await ConfirmSwitch("start a new sim")) NewDocNow(); }

    /// <summary>A project is open: a saved .s5s, or an untitled sim with edits.</summary>
    public bool HasProject => _path is not null || IsDirty;
    /// <summary>File &gt; Close Project (checks).</summary>
    public MenuItem? CloseProjectItem { get; private set; }

    /// <summary>the owner File &gt; Close Project. Ask Save / Don't Save / Cancel when dirty; then pause the sim loop on the
    /// loopback emulator if it runs, close the operator station and sequence panels, and clear to an empty untitled sim
    /// (stopped / ready). Returns true when the project was closed.</summary>
    public async Task<bool> CloseProject()
    {
        if (!HasProject) return false;
        if (!await ConfirmSwitch("close the project")) return false;
        if (_runState.Running && StationAdminPort is > 0 and < 65536 && StationAdminPort != EmulatorTestModeAdapter.ForbiddenAdminPort)
        {
            try { using var c = new SimHostClient(StationAdminPort, TimeSpan.FromMilliseconds(800)); await c.Pause(); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        }
        _station?.Close(); _station = null;
        _seqWin?.Close(); _seqWin = null;
        NewDocNow();
        _simRunWasConnected = false;
        ShowSimRun(null, false);
        return true;
    }

    void NewDocNow() { _doc = new SimDocument { Processor = _layout.Catalog }; _path = null; _clean.MarkClean(_doc); _sel = null; _loadErrors = null; _failedLoadName = null; ShowEditor(); Refresh(); }

    void AddDevice(string key) { var d = SimTemplates.Create(key, _doc); _doc.Devices.Add(d); Select(d); Refresh(); }

    void AddOperator(string kind)
    {
        var it = SimOperator.Add(_doc, kind);
        Select(it); Refresh();
    }

    /// <summary>Admin port the runtime panel connects to (emulator default 17631; the capture uses a temp port).</summary>
    public int StationAdminPort { get; set; } = 17631;
    OperatorStationWindow? _station;

    SequenceViewWindow? _seqWin;
    LadderProgram? _seqProgram;
    IEmulatorTestModeApi _seqApi = new EmulatorTestModeAdapter();

    void BindSeqApi()
    {
        if (StationAdminPort is > 0 && StationAdminPort != EmulatorTestModeAdapter.ForbiddenAdminPort)
            _seqApi = EmulatorTestModeAdapter.ForLoopback(StationAdminPort);
    }


    public void SetLiveSequence(LadderProgram? program, LiveTable? live, Studio500.Core.Plc.PlcIdentityInfo? id, bool online)
    {
        _seqProgram = program;
        if (_seqWin is null) return;
        string? seqPath = SequenceDefinition.FindBeside(_path) ?? SequenceDefinition.FindBeside(_programPath);
        var def = seqPath is null ? null : SequenceDefinition.Load(seqPath, out _);
        Func<string, string?>? describe = null;
        if (program is not null)
            describe = a =>
            {
                var (sym, lines, _, _) = AddressAssist.ResolvedDocs(program, a);
                var d = string.Join(" ", lines ?? new List<string>());
                if (string.IsNullOrWhiteSpace(d)) d = sym;
                return string.IsNullOrWhiteSpace(d) ? null : d;
            };
        _seqWin.Panel.Bind(def, program ?? _seqProgram, live, describe);
        _seqWin.Panel.SetConnection(online, id);
    }

    void OpenSequence()
    {
        if (_seqWin is { IsVisible: true }) { _seqWin.Activate(); return; }
        _seqWin = new SequenceViewWindow();
        _seqWin.Panel.SetActions(
            async () =>
            {
                BindSeqApi();
                var r = await _seqApi.RungStep();
                await Ui.Message(this, StepThroughAccess.ExtraRungStep, r.Message);
            },
            async () =>
            {
                BindSeqApi();
                var r = await _seqApi.RunToBreakpoint();
                await Ui.Message(this, StepThroughAccess.ExtraRunToBreakpoint, r.Message);
            });
        _seqWin.Closed += (_, _) => _seqWin = null;
        string? seqPath = SequenceDefinition.FindBeside(_path) ?? SequenceDefinition.FindBeside(_programPath);
        var def = seqPath is null ? null : SequenceDefinition.Load(seqPath, out _);
        LadderProgram? program = _seqProgram;
        if (program is null && _programPath is string pp && File.Exists(pp))
        {
            try { program = LadderApi.LoadSlc(pp); _seqProgram = program; }
            catch (Exception) { /* definition still shows; blocking needs the program */ }
        }
        _seqWin.Panel.Bind(def, program, null, null);
        // No identity yet: stepping stays greyed (emulator identity, not IP).
        _seqWin.Panel.SetConnection(false, null);
        if (IsVisible) _seqWin.Show(this); else _seqWin.Show();
    }

    IoModulesWindow? _ioWin;
    public IoModulesWindow OpenIoModules()
    {
        _ioWin?.Close();
        _ioWin = new IoModulesWindow(_doc, _layout, _table, StationAdminPort);
        _ioWin.Show(this);
        return _ioWin;
    }

    public OperatorStationWindow OpenStation()
    {
        if (_station is { IsVisible: true })
        {
            if (_station.WindowState == WindowState.Minimized) _station.WindowState = WindowState.Normal;
            _station.RefreshStation();
            _station.Activate();
            return _station;
        }
        _station?.Close();
        var st = new OperatorStationWindow(_doc, _layout, _table, DocOf, StationAdminPort, _path, () => IsDirty);
        st.Closed += (_, _) => { if (ReferenceEquals(_station, st)) _station = null; };
        _station = st;
        // Independent top-level window (no Owner / WM_TRANSIENT_FOR) so minimizing Machine Sim leaves Operator Station open.
        st.Show();
        return st;
    }

    public OperatorStationWindow CreateStationForCapture() => new(_doc, _layout, _table, DocOf, StationAdminPort, _path, () => IsDirty);

    void RenameDevice(SimDevice d, string id)
    {
        if (_doc.OperatorStation is { } st) foreach (var it in st.Items) if (it.Device == d.Id) it.Device = id;
        d.Id = id;
    }

    // ---------------------------------------------------------------- input behaviors (wizard)

    /// <summary>Validate (plain words), save, then load the saved file into the emulator through the Operator Station and run it.</summary>
    internal async Task SaveLoadRun()
    {
        int errs = _issues.Count(i => i.Severity == SimSeverity.Error);
        if (errs > 0)
        {
            _status.Text = $"Not loaded: {errs} problem(s) to fix first (see Checks below, in plain words).";
            _status.Foreground = StudioUi.DangerBrush;
            return;
        }
        if (!await Save(false)) { _status.Text = "Not loaded: the sim was not saved."; return; }
        var st = OpenStation();
        if (_path is not null) st.SetSimPath(_path);
        await st.LoadAndRun();
        _status.Text = "Saved, loaded and run on the emulator at 127.0.0.1:" + StationAdminPort + ". See the Operator Station for the result.";
    }

    /// <summary>Open the Add input behavior wizard (also used by the automation checks). preInput = a start address.</summary>
    public InputBehaviorWindow CreateBehaviorWindow(SimBehavior? edit = null, string? preInput = null)
        => new(_doc, _layout, _table, DocOf, DocumentedTable(), edit, preInput);

    async void AddBehavior(SimBehavior? edit = null)
    {
        var w = CreateBehaviorWindow(edit);
        await w.ShowDialog(this);
        if (!w.Applied) return;
        _sel = _doc.Behaviors?.FirstOrDefault(b => b.Id == w.AppliedId);
        Changed();
        ShowEditor();
        _status.Text = (edit is null ? "Added input behavior " : "Saved input behavior ") + w.AppliedId + ". Press Save to keep it, then Load this sim in the Operator Station to run it.";
    }

    void BehaviorBanner(StackPanel p, string itemId)
    {
        var b = SimBehaviors.Owner(_doc, itemId);
        if (b is null) return;
        var row = new StackPanel { Spacing = 4 };
        row.Children.Add(new TextBlock { Text = $"Made by input behavior {b.Id}: {SimBehaviors.Describe(b, _layout)} Change it with the button instead of editing this item; edits here are replaced the next time the behavior is saved.", TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.InfoBrush });
        var btn = new Button { Content = "Change input behavior...", Padding = new Thickness(10, 4), HorizontalAlignment = HorizontalAlignment.Left };
        btn.Click += (_, _) => AddBehavior(b);
        row.Children.Add(btn);
        p.Children.Add(new Border { Background = StudioUi.InfoBgBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5), Child = row });
    }

    void BehaviorEditor(StackPanel p, SimBehavior b)
    {
        p.Children.Add(Section("Input behavior " + b.Id));
        p.Children.Add(new Border { Background = StudioUi.InfoBgBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5), Child = new TextBlock { Text = SimBehaviors.Describe(b, _layout), TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic, Foreground = StudioUi.InfoBrush } });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var ch = new Button { Content = "Change...", Padding = new Thickness(10, 4), Name = "behavior-change" }; ch.Click += (_, _) => AddBehavior(b);
        var rm = new Button { Content = "Remove behavior", Padding = new Thickness(10, 4), Name = "behavior-remove" }; rm.Click += (_, _) => Remove();
        row.Children.Add(ch); row.Children.Add(rm);
        p.Children.Add(row);
        p.Children.Add(new TextBlock { Text = "It made these items (they appear under DEVICES and RULES): " + string.Join(", ", b.Items), TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush });
    }

    void AddRule()
    {
        var r = new SimRule { Id = SimTemplates.NewId(_doc, "r"), Name = "Rule", When = { new SimCondition { Is = "on" } }, Then = { new SimAction { Action = "follow" } } };
        r.Name = "Rule " + r.Id[1..];
        _doc.Rules.Add(r); Select(r); Refresh();
    }

    void AddFault()
    {
        var f = new SimFault { Id = SimTemplates.NewId(_doc, "f"), Mode = "stuckOff", Enabled = false };
        f.Name = "Fault " + f.Id[1..];
        _doc.Faults.Add(f); Select(f); Refresh();
    }

    void Duplicate()
    {
        var clone = SimJson.Clone(_doc);
        switch (_sel)
        {
            case SimDevice d:
                var cd = clone.Devices[_doc.Devices.IndexOf(d)]; cd.Id = SimTemplates.NewId(_doc, d.TypeName[..Math.Min(3, d.TypeName.Length)]); cd.Name += " copy";
                _doc.Devices.Add(cd); Select(cd); break;
            case SimRule r:
                var cr = clone.Rules[_doc.Rules.IndexOf(r)]; cr.Id = SimTemplates.NewId(_doc, "r"); cr.Name += " copy";
                _doc.Rules.Add(cr); Select(cr); break;
            case SimFault f:
                var cf = clone.Faults[_doc.Faults.IndexOf(f)]; cf.Id = SimTemplates.NewId(_doc, "f"); cf.Name += " copy"; cf.Enabled = false;
                _doc.Faults.Add(cf); Select(cf); break;
            default: return;
        }
        Changed();
    }

    void Remove()
    {
        switch (_sel)
        {
            case SimBehavior bh: SimBehaviors.Remove(_doc, bh.Id); break;
            case SimDevice d when SimBehaviors.Owner(_doc, d.Id) is { } od: SimBehaviors.Remove(_doc, od.Id); _status.Text = $"{d.Name} belongs to input behavior {od.Id}; the whole behavior was removed."; break;
            case SimRule r when SimBehaviors.Owner(_doc, r.Id) is { } or: SimBehaviors.Remove(_doc, or.Id); _status.Text = $"The rule belongs to input behavior {or.Id}; the whole behavior was removed."; break;
            case SimDevice d:
                _doc.Devices.Remove(d);
                if (_doc.OperatorStation is { } st) foreach (var it in st.Items.Where(i => i.Device == d.Id).ToList()) SimOperator.Remove(_doc, it, false);
                break;
            case SimOperatorItem oi:
                SimOperator.Remove(_doc, oi, false);
                if (oi.Device is { } keep) _status.Text = $"Removed from the Operator Station. Device {keep} is kept and still owns its input; remove it under DEVICES if you do not need it.";
                break;
            case SimRule r: _doc.Rules.Remove(r); break;
            case SimFault f: _doc.Faults.Remove(f); break;
            default: return;
        }
        _sel = null; ShowEditor(); Changed();
    }

    /// <summary>File &gt; Open and toolbar Open (Logic 1.7.10): the Studio 500 Project Picker on .s5s sims,
    /// starting in the open sim's folder (which cannot be renamed or deleted from it). After a pick, Save / Don't Save /
    /// Cancel runs first; the opened sim stays stopped (opening never posts /sim/run).</summary>
    async Task OpenDialog()
    {
        var path = await ProjectPickerWindow.Pick(this, SimPickerOptions(_path));
        if (path is null) return;
        if (!await ConfirmSwitch("open another sim")) return;
        await OpenPath(path);
    }

    /// <summary>Checks: File &gt; Open as the menu runs it.</summary>
    internal Task OpenDialogForCheck() => OpenDialog();
    /// <summary>Checks: the open sim file and whether the sim loop counts as running.</summary>
    internal string? PathForCheck => _path;
    internal bool SimRunningForCheck => _runState.Running;

    internal static ProjectPickerOptions SimPickerOptions(string? current) => new()
    {
        Module = "Machine Sim",
        Extensions = new[] { ".s5s" },
        StartFolder = current is null ? null : Path.GetDirectoryName(current),
        OpenFiles = current is null ? Array.Empty<string>() : new[] { current },
    };

    public const string NativeFilterName = "Machine Sim (.s5s)";
    static readonly string[] NativePatterns = { "*.s5s", "*.S5S" };

    /// <summary>File &gt; Import &gt; Machine Sim JSON (.sim.json): read an older or emulator sim file. Nothing is written
    /// until Save, which writes NAME.s5s beside it (or asks Save As when that file already exists).</summary>
    async Task ImportSimJsonDialog()
    {
        if (!await ConfirmSwitch("import another sim")) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Machine Sim JSON (.sim.json)", AllowMultiple = false,
            SuggestedStartLocation = await ProjectsFolderUi.Start(StorageProvider),
            FileTypeFilter = new[] { new FilePickerFileType("Machine Sim JSON (.sim.json)") { Patterns = new[] { "*.sim.json", "*.SIM.JSON" } } },
        });
        if (files.Count == 0) return;
        await OpenPath(files[0].Path.LocalPath);
    }

    /// <summary>File &gt; Export &gt; Emulator sim (.sim.json): the emulator's /sim/load reads .sim.json. An existing file
    /// is copied to sim-backups first. The open .s5s is not changed.</summary>
    async Task ExportSimJsonDialog()
    {
        var stem = _path is null ? "machine" : SimStationFiles.Stem(_path);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Emulator sim (.sim.json)", DefaultExtension = "sim.json", SuggestedFileName = stem + SimStationFiles.Extension,
            SuggestedStartLocation = await ExportStart(),
            FileTypeChoices = new[] { new FilePickerFileType("Machine Sim JSON (.sim.json)") { Patterns = new[] { "*.sim.json" } } },
        });
        if (file is null) return;
        var dest = file.Path.LocalPath;
        if (!SimStationFiles.IsLegacySim(dest)) dest = SimStationFiles.Stem(dest) is var st && Path.GetDirectoryName(dest) is string dd ? Path.Combine(dd, st + SimStationFiles.Extension) : dest;
        if (Studio500.IO.S5Bin.RefuseWrite(dest) is string refused) { await Ui.Message(this, "Export refused", refused); return; }
        try
        {
            var bak = SimStationFiles.BackupOnSave(dest);
            SimJson.Save(_doc, dest);
            await Ui.Message(this, "Exported", "Wrote " + dest + (bak is null ? "" : "\nPrevious file copied to " + bak));
        }
        catch (Exception ex) { await Ui.Message(this, "Export failed", ex.Message); }
    }

    /// <summary>Recent Files and the sim picker: ask first; on Cancel the picker goes back to the open file.</summary>
    async Task SwitchTo(string p, string action)
    {
        if (await ConfirmSwitch(action)) { await OpenPath(p); return; }
        FillSimPicker();
    }

    async Task OpenPath(string p)
    {
        var d = SimJson.Load(p, out var errs);
        if (d is null) { await Ui.Message(this, "Open failed", string.Join("\n", errs)); return; }
        _doc = d; _path = p; _clean.MarkClean(_doc); _loadErrors = null; _failedLoadName = null; _sel = null;
        if (SimStationFiles.IsNativeSim(p)) RecentStore.Record(p, RecentKind.Sim);   // Recent Files: native only
        var off = SimValidator.DisableMissingPoints(_doc, _layout, _table);
        if (off.Count > 0)
        {
            await Ui.Message(this, "Controller I/O changed", "These rows use points that do not exist on " + _layout.Catalog
                + " with this I/O configuration. They were disabled, not removed:\n" + string.Join(", ", off));
        }
        FillSimPicker();
        Refresh();
        if (_doc.Devices.Count > 0) Select(_doc.Devices[0]); else ShowEditor();
    }

    /// <summary>Studio 500 File menu standard: Open in the Projects folder (.sim.json only), Recent Files
    /// (last 5), Save, Save As. Import and Export hold outside formats; Machine Sim has none yet. The toolbar buttons stay.</summary>
    Menu BuildFileMenu()
    {
        var file = new MenuItem { Header = "_File" };
        if (Environment.GetEnvironmentVariable("STUDIO500_SHOW_FILE_MENU") is { Length: > 0 } shot)
            Opened += (_, _) =>
            {
                // Screenshot aid: open File (and Import, Export or Recent Files) after the window shows.
                var t = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                t.Tick += (_, _) =>
                {
                    t.Stop();
                    file.IsSubMenuOpen = true;
                    var sub = file.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string)?.Replace("_", "") == shot switch { "recent" => "Recent Files", "import" => "Import", "export" => "Export", _ => "" });
                    if (sub is not null)
                    {
                        var t2 = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                        t2.Tick += (_, _) => { t2.Stop(); if (shot == "recent") FillRecentItems(sub.Items); sub.IsSubMenuOpen = true; };
                        t2.Start();
                    }
                };
                t.Start();
            };
        MenuItem Mi(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += (_, _) => a(); return m; }
        file.Items.Add(Mi("_New", NewDoc));
        file.Items.Add(Mi("_Open...", () => _ = OpenDialog()));
        var recent = new MenuItem { Header = "_Recent Files" };
        recent.Items.Add(new MenuItem { Header = RecentStore.NoRecentText, IsEnabled = false });
        recent.SubmenuOpened += (_, _) => FillRecentItems(recent.Items);
        file.Items.Add(recent);
        // the owner File > Close Project (disabled with no project open): Save / Don't Save / Cancel when dirty, then
        // stop the sim, close the station panel and clear the editor. The window stays open.
        var closeProject = Mi("Close _Project", () => _ = CloseProject());
        CloseProjectItem = closeProject;
        file.SubmenuOpened += (_, _) => closeProject.IsEnabled = HasProject;
        file.Items.Add(closeProject);
        file.Items.Add(new Separator());
        file.Items.Add(Mi("_Save", () => _ = Save(false)));
        file.Items.Add(Mi("Save _As...", () => _ = Save(true)));
        file.Items.Add(new Separator());
        var import = new MenuItem { Header = "_Import" };
        import.Items.Add(Mi("Machine Sim _JSON (.sim.json)...", () => _ = ImportSimJsonDialog()));
        file.Items.Add(import);
        var export = new MenuItem { Header = "_Export" };
        export.Items.Add(Mi("_Emulator sim (.sim.json)...", () => _ = ExportSimJsonDialog()));
        file.Items.Add(export);
        file.Items.Add(new Separator());
        file.Items.Add(Mi("_Close", Close));
        return new Menu { ItemsSource = new object[] { file } };
    }

    public const int RecentFilesCount = 5;

    void FillRecentItems(Avalonia.Controls.ItemCollection list) =>
        RecentMenu.Fill(list, RecentKind.Sim, path => SwitchTo(path, "open another sim"));

    void RebuildRecentMenu(MenuFlyout fly) => FillRecentItems(fly.Items);

    void FillSimPicker()
    {
        if (_simPicker is null) return;
        _suppressPicker = true;
        try
        {
            _simPicker.Items.Clear();
            var files = SimStationFiles.ListSims(_programPath ?? _path);
            foreach (var f in files)
            {
                var item = new ComboBoxItem { Content = Path.GetFileName(f), Tag = f };
                _simPicker.Items.Add(item);
                if (_path is not null && string.Equals(f, Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase))
                    _simPicker.SelectedItem = item;
            }
            if (_simPicker.SelectedItem is null && _simPicker.Items.Count > 0 && _path is null)
                _simPicker.SelectedIndex = 0;
        }
        finally { _suppressPicker = false; }
    }

    /// <summary>Export start folder (spec 6): &lt;Machine&gt;/Exports/ when the sim or program is in a machine folder.</summary>
    async Task<IStorageFolder?> ExportStart()
    {
        try
        {
            var m = (_path is null ? null : ProjectLayout.MachineDirForSource(_path)) ?? (_programPath is null ? null : ProjectLayout.MachineDirForSource(_programPath));
            if (m is not null)
            {
                var ex = Path.Combine(m, ProjectLayout.Exports);
                Directory.CreateDirectory(ex);
                if (await StorageProvider.TryGetFolderFromPathAsync(ex) is { } f) return f;
            }
            if (_path is not null && Path.GetDirectoryName(Path.GetFullPath(_path)) is string d && await StorageProvider.TryGetFolderFromPathAsync(d) is { } f2) return f2;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return await ProjectsFolderUi.Start(StorageProvider);
    }

    async Task<IStorageFolder?> SimSaveStart()
    {
        try
        {
            if ((SimStationFiles.SimFolderFor(_path) ?? SimStationFiles.SimFolderFor(_programPath)) is { } sim)
            {
                Directory.CreateDirectory(sim);
                if (await StorageProvider.TryGetFolderFromPathAsync(sim) is { } f) return f;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return await ProjectsFolderUi.Start(StorageProvider);
    }

    /// <summary>Save (or Save As). True when the file was written; false when Save As was cancelled or the save failed
    /// (the path and the dirty state stay as they were).</summary>
    async Task<bool> Save(bool saveAs)
    {
        // Native .s5s only. A file opened as .sim.json is saved as NAME.s5s beside it; when that file
        // already exists, Save As asks rather than replacing it.
        // Logic 1.7.6: a .s5s is written as S5BIN v1 (kind 2). A sim in a machine folder saves into <Machine>/Sim/ (spec 6);
        // a plaintext .s5s opened from before 1.7.6 is rewritten as S5BIN in place after a backup to backups/.
        string? target = _path;
        if (target is not null && SimStationFiles.IsLegacySim(target))
        {
            var native = SimStationFiles.NativeSaveTarget(target, _programPath);
            target = File.Exists(native) ? null : native;
        }
        if (saveAs || target is null)
        {
            var stem = _path is null ? "machine" : SimStationFiles.Stem(_path);
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Machine Sim", DefaultExtension = "s5s", SuggestedFileName = stem + SimStationFiles.NativeExtension,
                SuggestedStartLocation = await SimSaveStart(),
                FileTypeChoices = new[] { new FilePickerFileType(NativeFilterName) { Patterns = NativePatterns } },
            });
            if (file is null) return false;
            target = file.Path.LocalPath;
            if (SimStationFiles.IsLegacySim(target)) target = Path.Combine(Path.GetDirectoryName(target)!, SimStationFiles.Stem(target) + SimStationFiles.NativeExtension);
            else if (!SimStationFiles.IsNativeSim(target)) target += SimStationFiles.NativeExtension;
        }
        var dest = SimStationFiles.LowercaseNative(target);
        try
        {
            SimStationFiles.BackupOnSave(dest);
            SimJson.Save(_doc, dest);
            _path = dest;
            _clean.MarkClean(_doc);
            RecentStore.Record(_path, RecentKind.Sim);
            FillSimPicker();
            _station?.SetSimPath(_path);
            Refresh();
            return true;
        }
        catch (Exception ex) { await Ui.Message(this, "Save failed", ex.Message); return false; }
    }

    // ---------------------------------------------------------------- editors

    void ShowEditor()
    {
        _liveSummaries.Clear();
        var p = new StackPanel { Margin = new Thickness(14, 10), Spacing = 8, MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        _pickers.Clear();
        _pickSelf = _sel switch { SimDevice d0 => "device " + d0.Id, SimRule r0 => "rule " + r0.Id, SimOperatorItem { Device: { Length: > 0 } od } => "device " + od, _ => null };
        switch (_sel)
        {
            case SimBehavior bh: BehaviorEditor(p, bh); break;
            case SimDevice d: BehaviorBanner(p, d.Id); DeviceEditor(p, d); break;
            case SimRule r: BehaviorBanner(p, r.Id); RuleEditor(p, r); break;
            case SimFault f: FaultEditor(p, f); break;
            case SimOperatorItem oi: OperatorEditor(p, oi); break;
            case OperatorInputsPage: OperatorInputsEditor(p); break;
            default:
                p.Children.Add(new TextBlock { Text = "Add a device from a template, or select one on the left.", Foreground = StudioUi.MutedBrush });
                p.Children.Add(new TextBlock { Text = "Every I/O point is picked from a dropdown that lists only the points on " + _layout.Catalog + " and its configured slot modules, grouped by slot.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
                break;
        }
        _editor.Content = p;
        foreach (var (b, t) in _liveSummaries) b.Text = t();
    }

    TextBlock Summary(StackPanel p, Func<string> text)
    {
        var b = new TextBlock { TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic, Foreground = StudioUi.InfoBrush };
        var box = new Border { Background = StudioUi.InfoBgBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5), Child = b };
        p.Children.Add(box);
        _liveSummaries.Add((b, text));
        return b;
    }

    static TextBlock Section(string t) => new() { Text = t, FontWeight = FontWeight.Bold, FontSize = 15, Margin = new Thickness(0, 6, 0, 0) };
    static TextBlock Label(string t, double w = 150) => new() { Text = t, Width = w, VerticalAlignment = VerticalAlignment.Center };

    Control FieldRow(string label, Control c, string? hint = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(Label(label));
        row.Children.Add(c);
        if (hint is not null) row.Children.Add(new TextBlock { Text = hint, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    TextBox Text(string v, Action<string> set, double w = 240)
    {
        var t = new TextBox { Text = v, Width = w };
        t.TextChanged += (_, _) => { set(t.Text ?? ""); Changed(); };
        return t;
    }

    NumericUpDown Ms(int v, Action<int> set, int min = 0)
    {
        var n = new NumericUpDown { Value = v, Minimum = min, Maximum = SimValidator.MaxMs, Increment = 10, FormatString = "0", Width = 150 };
        n.ValueChanged += (_, e) => { set((int)(e.NewValue ?? 0)); Changed(); };
        return n;
    }

    NumericUpDown Num(double v, Action<double> set, double inc = 1, double min = -1e9, double max = 1e9)
    {
        var n = new NumericUpDown { Value = (decimal)v, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)inc, FormatString = "0.###", Width = 150 };
        n.ValueChanged += (_, e) => { set((double)(e.NewValue ?? 0)); Changed(); };
        return n;
    }

    NumericUpDown? NumOpt(double? v, Action<double?> set, double inc = 1)
    {
        var n = new NumericUpDown { Value = v is double d ? (decimal)d : null, Increment = (decimal)inc, FormatString = "0.###", Width = 110, Minimum = -1000000, Maximum = 1000000 };
        n.ValueChanged += (_, e) => { set(e.NewValue is decimal m ? (double)m : null); Changed(); };
        return n;
    }

    ComboBox Combo(string v, string[] options, Action<string> set, bool rebuild = false, double w = 150)
    {
        var c = new ComboBox { ItemsSource = options, SelectedItem = options.Contains(v) ? v : null, Width = w };
        c.SelectionChanged += (_, _) =>
        {
            if (c.SelectedItem is not string s || s == v) return;
            v = s; set(s); Changed();
            if (rebuild) ShowEditor();
        };
        return c;
    }

    CheckBox Check(string text, bool v, Action<bool> set, bool red = false)
    {
        var c = new CheckBox { Content = text, IsChecked = v };
        if (red) c.Foreground = StudioUi.DangerBrush;
        c.IsCheckedChanged += (_, _) => { set(c.IsChecked == true); Changed(); };
        return c;
    }

    // ----- the address dropdown (closed list, type-to-filter) plus live validation -----

    string? SymbolToAddress(string text)
    {
        if (_docs is null) return null;
        foreach (var (a, s) in _docs.Symbols) if (string.Equals(s, text.Trim(), StringComparison.OrdinalIgnoreCase)) return a;
        return null;
    }

    (bool Ok, string Message) CheckAddress(string? text, PickKind kind)
    {
        if (string.IsNullOrWhiteSpace(text)) return (false, "pick an address");
        string t = SymbolToAddress(text) ?? text;
        if (!SimAddress.TryResolve(t, _layout, _table, out var a, out var e)) return (false, e!);
        bool kindOk = kind switch
        {
            PickKind.InputBit => a.Kind == SimAddrKind.InputBit,
            PickKind.OutputBit => a.Kind == SimAddrKind.OutputBit,
            PickKind.InputWord => a.Kind == SimAddrKind.InputWord,
            PickKind.OutputWord => a.Kind == SimAddrKind.OutputWord,
            PickKind.AnyBit => a.IsBit,
            _ => a.IsWord,
        };
        string want = kind switch
        {
            PickKind.InputBit => "an I: bit", PickKind.OutputBit => "an O: bit", PickKind.InputWord => "an analog I: word",
            PickKind.OutputWord => "an analog O: word", PickKind.AnyBit => "a bit", _ => "a word",
        };
        if (!kindOk) return (false, $"{a.Text} is not {want}");
        string label = a.Kind is SimAddrKind.InputBit or SimAddrKind.InputWord ? _layout.Inputs[a.FlatWord].Label
            : a.Kind is SimAddrKind.OutputBit or SimAddrKind.OutputWord ? _layout.Outputs[a.FlatWord].Label : "data table";
        return (true, $"OK  {a.Text}  ({label})");
    }

    string? _pickSelf;

    static SimPickKind ToSim(PickKind k) => k switch
    {
        PickKind.InputBit => SimPickKind.InputBit, PickKind.OutputBit => SimPickKind.OutputBit,
        PickKind.InputWord => SimPickKind.InputWord, PickKind.OutputWord => SimPickKind.OutputWord,
        PickKind.AnyBit => SimPickKind.ConditionBit, _ => SimPickKind.ConditionWord,
    };

    (string?, string?) DocOf(string a)
    {
        if (_docs is null) return (null, null);
        string? sym = _docs.Symbols.TryGetValue(a, out var s0) && s0.Length > 0 ? s0 : null;
        string? desc = _docs.Descriptions.TryGetValue(a, out var dl) ? string.Join(" ", dl.Where(x => x.Length > 0)) : null;
        return (sym, string.IsNullOrWhiteSpace(desc) ? null : desc);
    }

    IEnumerable<string> DocumentedTable()
        => _docs is null ? Array.Empty<string>() : _docs.Symbols.Keys.Concat(_docs.Descriptions.Keys);

    sealed record PickHeader(string Title);

    /// <summary>
    /// Address dropdown: a closed list of the points this controller and its slot modules offer,
    /// grouped by slot, I: and O: in separate lists, filtered by what the field expects. Type-to-filter only;
    /// no free typing. Reserved words are never listed; points another writer owns are greyed with the owner.
    /// writer = the field makes the sim write that input (device feedback, rule THEN, generic state bit, analog input).
    /// </summary>
    Control Picker(string? value, PickKind kind, Action<string> set, double w = 170, bool compact = false, bool writer = false, Func<bool>? latch = null)
    {
        var sk = ToSim(kind);
        var lists = SimPicker.ListsFor(sk);
        string self = _pickSelf ?? "";
        bool isWriter = writer && _pickSelf is not null;
        var label = new TextBlock { FontFamily = StudioUi.Mono, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var btn = new Button { Width = w, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var inner = new DockPanel();
        var caret = new TextBlock { Text = "\u25BE", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        DockPanel.SetDock(caret, Dock.Right);
        inner.Children.Add(caret); inner.Children.Add(label);
        btn.Content = inner;
        ToolTip.SetTip(btn, "Pick from the points this controller and its slot modules offer. Type in the box to filter by address, symbol, description or slot.");
        var msg = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = compact ? w : 420 };
        string current = value ?? "";
        void Show()
        {
            var (sym, _) = DocOf(current);
            label.Text = current.Length == 0 ? "(pick)" : current + (sym is null ? "" : "  " + sym);
            if (current.Length == 0) label.Foreground = StudioUi.MutedBrush; else label.ClearValue(TextBlock.ForegroundProperty);
            var (ok, m) = CheckAddress(current, kind);
            msg.Text = m;
            msg.Foreground = ok ? StudioUi.OkBrush : StudioUi.DangerBrush;
            btn.BorderBrush = ok ? null : StudioUi.DangerBrush;
        }

        var filter = new TextBox { Watermark = "filter: address, symbol, description, slot", Width = 380 };
        var lb = new ListBox { Height = 300, Width = 380, SelectionMode = SelectionMode.Single };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var note = new TextBlock { FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 };
        SimPickList cur = lists[0];
        List<SimPickOption> all = new();
        void Fill()
        {
            var items = new List<object>();
            string? g = null;
            foreach (var o in SimPicker.Filter(all, filter.Text))
            {
                if (o.Group != g) { g = o.Group; items.Add(new PickHeader(g)); }
                items.Add(o);
            }
            lb.ItemsSource = items;
            note.Text = all.Count == 0
                ? (cur == SimPickList.DataTable ? "No documented data-table addresses of this kind in the project .EAS." : "This controller and its slot modules have no points of this kind.")
                : $"{items.OfType<SimPickOption>().Count()} of {all.Count} shown"
                  + (all.Any(o => !o.Selectable && o.Owner is not null) ? "; greyed points already have a writer (one writer per input)" : "")
                  + (all.Any(o => o.Note == SimPickOption.RangeUnknown) ? (isWriter ? "; range unknown words cannot be driven until the I/O config gives their raw range" : "; range unknown words show the raw value only") : "");
        }
        void Load(SimPickList l)
        {
            cur = l;
            all = SimPicker.Options(_layout, sk, l, new SimPickContext(self, isWriter, latch?.Invoke() ?? false), _doc, _table, DocOf, DocumentedTable());
            foreach (var c in tabs.Children.OfType<ToggleButton>()) c.IsChecked = Equals(c.Tag, l);
            Fill();
        }
        if (lists.Count > 1)
            foreach (var l in lists)
            {
                var tb = new ToggleButton { Tag = l, Content = l switch { SimPickList.Outputs => "O: outputs", SimPickList.Inputs => "I: inputs", _ => "Data table" } };
                tb.Click += (_, _) => Load(l);
                tabs.Children.Add(tb);
            }
        lb.ItemTemplate = new FuncDataTemplate<object>((item, _) =>
        {
            if (item is PickHeader h)
                return new TextBlock { Text = h.Title, FontWeight = FontWeight.Bold, Foreground = StudioUi.MutedBrush, Margin = new Thickness(0, 6, 0, 2) };
            if (item is not SimPickOption o) return new TextBlock();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(new TextBlock { Text = o.Address, FontFamily = StudioUi.Mono, Width = 70 });
            string side = string.Join("  ", new[] { o.Symbol, o.Description }.Where(x => !string.IsNullOrEmpty(x)));
            if (o.Owner is not null) side = (side.Length > 0 ? side + "  " : "") + "used by " + o.Owner;
            else if (side.Length == 0 && o.Label.Length > 0 && o.List != SimPickList.DataTable) side = o.Label.Contains(' ') ? o.Label[(o.Label.IndexOf(' ') + 1)..] : o.Label;
            if (o.Note is not null) side = o.Note + (side.Length > 0 ? "  " + side : "");
            var sideTb = new TextBlock { Text = side, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 280, VerticalAlignment = VerticalAlignment.Center };
            if (o.Owner is not null || o.Note is not null) sideTb.Foreground = StudioUi.MutedBrush;
            row.Children.Add(sideTb);
            if (!o.Selectable) row.Opacity = 0.45;
            row.Margin = new Thickness(0, -4);
            return row;
        }, true);
        lb.ContainerPrepared += (_, e) =>
        {
            if (e.Container is ListBoxItem li)
                li.IsEnabled = li.DataContext is SimPickOption { Selectable: true };
        };
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(4) };
        if (tabs.Children.Count > 0) panel.Children.Add(tabs);
        panel.Children.Add(filter); panel.Children.Add(lb); panel.Children.Add(note);
        var fly = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft };
        btn.Flyout = fly;
        _pickers.Add((btn, filter));
        fly.Opened += (_, _) =>
        {
            filter.Text = "";
            var start = lists[0];
            if (current.Length > 0 && SimAddress.TryResolve(current, _layout, _table, out var ca, out _))
                start = ca.Kind is SimAddrKind.InputBit or SimAddrKind.InputWord ? SimPickList.Inputs
                    : ca.Kind is SimAddrKind.OutputBit or SimAddrKind.OutputWord ? SimPickList.Outputs : SimPickList.DataTable;
            if (!lists.Contains(start)) start = lists[0];
            Load(start);
            Dispatcher.UIThread.Post(() => filter.Focus());
        };
        filter.TextChanged += (_, _) => Fill();
        filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                var first = (lb.ItemsSource as IEnumerable<object>)?.OfType<SimPickOption>().FirstOrDefault(o => o.Selectable);
                if (first is not null) { Choose(first); e.Handled = true; }
            }
            else if (e.Key == Key.Down) { lb.Focus(); }
        };
        void Choose(SimPickOption o)
        {
            if (!o.Selectable) return;
            current = o.Address;
            set(o.Address);
            Show();
            fly.Hide();
            Changed();
        }
        lb.SelectionChanged += (_, _) => { if (lb.SelectedItem is SimPickOption o) Choose(o); else lb.SelectedItem = null; };
        Show();
        if (compact)
        {
            var sp = new StackPanel { Spacing = 1 };
            sp.Children.Add(btn); sp.Children.Add(msg);
            return sp;
        }
        var outer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        outer.Children.Add(btn); outer.Children.Add(msg);
        msg.VerticalAlignment = VerticalAlignment.Center;
        return outer;
    }

    // ----- devices -----

    void Common(StackPanel p, string kind, Func<string> id, Action<string> setId, Func<string> name, Action<string> setName, bool enabled, Action<bool> setEnabled, string? typeLabel = null)
    {
        p.Children.Add(Section($"{kind}{(typeLabel is null ? "" : ": " + typeLabel)}"));
        p.Children.Add(FieldRow("Name", Text(name(), setName, 320)));
        p.Children.Add(FieldRow("Id", Text(id(), setId, 140), "used by faults and the event log"));
        p.Children.Add(Check("Enabled", enabled, setEnabled));
    }

    void DeviceEditor(StackPanel p, SimDevice d)
    {
        var title = SimTemplates.All.FirstOrDefault(t => t.Make().TypeName == d.TypeName)?.Title ?? d.TypeName;
        Common(p, "Device", () => d.Id, v => RenameDevice(d, v), () => d.Name, v => d.Name = v, d.Enabled, v => d.Enabled = v, d.TypeName);
        Summary(p, () => SimSummary.Of(d, _layout));
        switch (d)
        {
            case CylinderDevice c:
                p.Children.Add(FieldRow("Solenoid", Combo(c.Solenoid, new[] { "single", "double" }, v => c.Solenoid = v, rebuild: true), "single = spring return"));
                p.Children.Add(Section("Outputs the PLC drives"));
                p.Children.Add(FieldRow("Extend output", Picker(c.ExtendOutput, PickKind.OutputBit, v => c.ExtendOutput = v)));
                if (c.Solenoid == "double")
                {
                    p.Children.Add(FieldRow("Retract output", Picker(c.RetractOutput, PickKind.OutputBit, v => c.RetractOutput = v)));
                    p.Children.Add(FieldRow("Both coils on", Combo(c.BothOutputsOn, new[] { "hold", "extend", "retract" }, v => c.BothOutputsOn = v)));
                }
                p.Children.Add(Section("Sensors the sim sets"));
                p.Children.Add(FieldRow("Extended sensor", Picker(c.ExtendedSensor, PickKind.InputBit, v => c.ExtendedSensor = v.Length == 0 ? null : v, writer: true)));
                p.Children.Add(FieldRow("Retracted sensor", Picker(c.RetractedSensor, PickKind.InputBit, v => c.RetractedSensor = v.Length == 0 ? null : v, writer: true)));
                p.Children.Add(Section("Travel times"));
                p.Children.Add(FieldRow("Extend time", Ms(c.ExtendMs, v => c.ExtendMs = v, 1), "ms"));
                p.Children.Add(FieldRow("Retract time", Ms(c.RetractMs, v => c.RetractMs = v, 1), "ms"));
                p.Children.Add(FieldRow("Starts", Combo(c.Initial, new[] { "retracted", "extended" }, v => c.Initial = v)));
                break;
            case MotorDevice m:
                p.Children.Add(FieldRow("Run output", Picker(m.RunOutput, PickKind.OutputBit, v => m.RunOutput = v)));
                p.Children.Add(FieldRow("Aux contact input", Picker(m.AuxInput, PickKind.InputBit, v => m.AuxInput = v, writer: true)));
                p.Children.Add(FieldRow("Start time", Ms(m.StartMs, v => m.StartMs = v), "ms until the aux closes"));
                p.Children.Add(FieldRow("Stop time", Ms(m.StopMs, v => m.StopMs = v), "ms until the aux opens"));
                break;
            case ConveyorDevice cv:
                p.Children.Add(FieldRow("Run output", Picker(cv.RunOutput, PickKind.OutputBit, v => cv.RunOutput = v)));
                p.Children.Add(FieldRow("Part present input", Picker(cv.PartPresentInput, PickKind.InputBit, v => cv.PartPresentInput = v, writer: true)));
                p.Children.Add(FieldRow("Travel time", Ms(cv.TravelMs, v => cv.TravelMs = v, 1), "ms of running from place to sensor"));
                p.Children.Add(new TextBlock { Text = "Parts are placed by hand from the running sim (v1: manual part source).", Foreground = StudioUi.MutedBrush });
                break;
            case PushbuttonDevice pb:
                p.Children.Add(FieldRow("Input", Picker(pb.Input, PickKind.InputBit, v => pb.Input = v, writer: true)));
                p.Children.Add(FieldRow("Kind", Combo(pb.Kind, new[] { "momentary", "maintained" }, v => pb.Kind = v, rebuild: true)));
                p.Children.Add(Check("Normally closed contact", pb.NormallyClosed, v => pb.NormallyClosed = v));
                if (pb.Kind == "momentary") p.Children.Add(FieldRow("Press length", Ms(pb.PulseMs, v => pb.PulseMs = v, 1), "ms"));
                break;
            case SelectorDevice s: SelectorEditor(p, s); break;
            case GenericDevice g: GenericEditor(p, g); break;
            case AnalogDevice a: AnalogEditor(p, a); break;
        }
        if (d is PushbuttonDevice or SelectorDevice) StationLink(p, d);
    }

    void StationLink(StackPanel p, SimDevice d)
    {
        p.Children.Add(Section("Operator Station"));
        var on = _doc.OperatorStation?.Items.FirstOrDefault(i => i.Device == d.Id);
        if (on is not null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new TextBlock { Text = $"On the station as {SimOperator.ItemId(_doc, on)} ({SimOperator.Title(on.Kind)}).", VerticalAlignment = VerticalAlignment.Center });
            var go = new Button { Content = "Open control" };
            go.Click += (_, _) => Select(on);
            row.Children.Add(go);
            p.Children.Add(row);
            return;
        }
        var add = new Button { Content = "Show on Operator Station" };
        var why = new TextBlock { Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
        add.Click += (_, _) =>
        {
            var it = SimOperator.AddExisting(_doc, d, out var reason);
            if (it is null) { why.Text = reason; why.Foreground = StudioUi.DangerBrush; return; }
            Changed(); Select(it);
        };
        var k = SimOperator.KindOf(d);
        why.Text = k is null ? $"The station takes pushbuttons and selector switches (2 to {SimOperator.MaxPositions} positions on 1 to {SimOperator.MaxBits} input bits)." : $"Adds a {SimOperator.Title(k).ToLowerInvariant()} card for this device to the runtime panel.";
        var r2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        r2.Children.Add(add); r2.Children.Add(why);
        p.Children.Add(r2);
    }

    void OperatorEditor(StackPanel p, SimOperatorItem it)
    {
        var st = SimOperator.Station(_doc);
        var dev = _doc.Devices.FirstOrDefault(d => d.Id == it.Device);
        p.Children.Add(Section($"Operator control: {SimOperator.Title(it.Kind)}  [{SimOperator.ItemId(_doc, it)}]"));
        var help = new TextBlock { Text = SimOperator.Help(it.Kind), TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic, Foreground = StudioUi.InfoBrush };
        p.Children.Add(new Border { Background = StudioUi.InfoBgBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5), Child = help });
        string[] family = SimOperator.IsPushbutton(it.Kind) ? new[] { SimOperator.Momentary, SimOperator.Maintained, SimOperator.EStop }
            : SimOperator.IsSelector(it.Kind) ? new[] { SimOperator.Selector2, SimOperator.Selector3, SimOperator.SelectorN } : new[] { it.Kind };
        if (family.Length > 1)
            p.Children.Add(FieldRow("Kind", Combo(it.Kind, family, v => SimOperator.SetKind(_doc, it, v), rebuild: true, w: 250),
                SimOperator.IsSelector(it.Kind) ? "2- or 3-position resets the positions; Selector switch keeps them" : null));
        p.Children.Add(FieldRow("Caption", Text(it.Label ?? "", v => it.Label = v.Length == 0 ? null : v, 260), "blank = device name"));
        p.Children.Add(FieldRow("Station group", Text(it.Group ?? "", v => it.Group = v.Trim().Length == 0 ? null : v.Trim(), 200), "blank = top row; same name = one box (maintained pushbuttons show as compact toggles)"));
        if (it.Kind == SimOperator.Momentary)
        {
            // Logic 1.7.11: Minimum Hold Time, predetermined choices up to 500 ms (Studio 5000 View Designer style).
            var holds = SimOperator.HoldTimeChoices.Select(SimOperator.HoldTimeText).ToArray();
            p.Children.Add(FieldRow("Hold time", Combo(SimOperator.HoldTimeText(SimOperator.HoldTimeOf(it)), holds,
                v => it.HoldTimeMs = int.Parse(v.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture), w: 120),
                "minimum time the input stays on after a press, so a quick click is seen across PLC scans"));
        }
        int idx = st.Items.IndexOf(it);
        var order = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        order.Children.Add(new TextBlock { Text = $"{idx + 1} of {st.Items.Count}", VerticalAlignment = VerticalAlignment.Center, Width = 60 });
        var up = new Button { Content = "Move earlier", IsEnabled = idx > 0 };
        up.Click += (_, _) => { SimOperator.Move(_doc, it, -1); Changed(); Select(it); };
        var dn = new Button { Content = "Move later", IsEnabled = idx < st.Items.Count - 1 };
        dn.Click += (_, _) => { SimOperator.Move(_doc, it, 1); Changed(); Select(it); };
        order.Children.Add(up); order.Children.Add(dn);
        p.Children.Add(FieldRow("Panel order", order, "left to right, then the next row"));

        if (it.Kind == SimOperator.Readout)
        {
            p.Children.Add(Section("N: word the readout shows"));
            p.Children.Add(FieldRow("Word", Picker(it.Output, PickKind.AnyWord, v => it.Output = v.Length == 0 ? null : v)));
            p.Children.Add(FieldRow("Label", Text(it.Label ?? "", v => it.Label = v.Length == 0 ? null : v, 260)));
            p.Children.Add(FieldRow("Digits", Combo(it.Color ?? "amber", SimOperator.PilotColors, v => it.Color = v)));
            p.Children.Add(new TextBlock { Text = "Read-only. The panel reads the signed N: word from the emulator (POST /data/read) and never writes it.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        }
        else if (it.Kind == SimOperator.Pilot)
        {
            p.Children.Add(Section("O: bit or B: bit the light shows"));
            p.Children.Add(FieldRow("Output", Picker(it.Output, PickKind.AnyBit, v => it.Output = v.Length == 0 ? null : v)));
            p.Children.Add(FieldRow("Color", Combo(it.Color ?? "green", SimOperator.PilotColors, v => it.Color = v)));
            p.Children.Add(new TextBlock { Text = "Read-only. The panel reads O:0 bits from the emulator (/state, data table with forces). Expansion O: bits show \"no host read\" until the host gives a terminal read (gap G2).", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        }
        else if (dev is null)
            p.Children.Add(new TextBlock { Text = $"No device {it.Device}. Remove this control or add the device back.", Foreground = StudioUi.DangerBrush });
        else
        {
            p.Children.Add(Section($"Device {dev.Id} (owns its I: point)"));
            p.Children.Add(FieldRow("Device name", Text(dev.Name, v => dev.Name = v, 260)));
            p.Children.Add(Check("Enabled", dev.Enabled, v => dev.Enabled = v));
            var ins = SimOperator.Inputs(dev);
            int n = SimOperator.InputCount(it.Kind, dev);
            bool cfg = it.Kind == SimOperator.SelectorN && dev is SelectorDevice;
            for (int i = 0; i < n; i++)
            {
                int bit = i;
                string lab = cfg ? $"Input bit {bit + 1}" : n == 1 ? "Input" : bit == 0 ? "Input A (left)" : "Input B (right)";
                var pick = Picker(bit < ins.Count ? ins[bit] : "", PickKind.InputBit, v => SimOperator.SetInput(dev, bit, v), writer: true);
                if (cfg && n > 1)
                {
                    var rowB = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    rowB.Children.Add(pick);
                    var rmb = new Button { Content = "Remove bit" };
                    rmb.Click += (_, _) => { if (SimOperator.RemoveBit((SelectorDevice)dev, bit)) { Changed(); ShowEditor(); } };
                    rowB.Children.Add(rmb);
                    p.Children.Add(FieldRow(lab, rowB));
                }
                else p.Children.Add(FieldRow(lab, pick));
            }
            if (cfg)
            {
                var addB = new Button { Content = "+ input bit", IsEnabled = n < SimOperator.MaxBits };
                ToolTip.SetTip(addB, $"A selector switch writes 1 to {SimOperator.MaxBits} hard-wired I: bits");
                addB.Click += (_, _) => { if (SimOperator.AddBit((SelectorDevice)dev)) { Changed(); ShowEditor(); } };
                p.Children.Add(FieldRow("", addB, $"{n} of {SimOperator.MaxBits} bits"));
            }
            if (cfg && dev is SelectorDevice sn)
                SelectorMapping(p, sn);
            else if (dev is SelectorDevice s)
            {
                p.Children.Add(Section("Positions"));
                var bits = SimOperator.SelectorBits(s);
                foreach (var pos in s.Positions)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    var pp = pos;
                    var name = new TextBox { Text = pos.Name, Width = 160 };
                    name.TextChanged += (_, _) =>
                    {
                        string nv = name.Text ?? "";
                        if (s.Initial == pp.Name) s.Initial = nv;
                        pp.Name = nv; Changed();
                    };
                    row.Children.Add(name);
                    string pattern = string.Join("  ", bits.Select((b, i) => $"{(b.StartsWith('?') ? (n == 1 ? "input" : i == 0 ? "A" : "B") : b)} = {(pos.Inputs.TryGetValue(b, out var v) && v ? 1 : 0)}"));
                    row.Children.Add(new TextBlock { Text = pattern, FontFamily = StudioUi.Mono, VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.MutedBrush });
                    p.Children.Add(row);
                }
                p.Children.Add(FieldRow("Starts at", Combo(s.Initial, s.Positions.Select(x => x.Name).ToArray(), v => s.Initial = v)));
            }
            if (it.Kind == SimOperator.Momentary)
                p.Children.Add(new TextBlock { Text = "On the runtime panel the input is on while you hold the button. (Press length is only for the one-shot press from the sim tools.)", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
            if (it.Kind == SimOperator.EStop)
                p.Children.Add(new TextBlock { Text = "Normally closed: the sim writes 1 while released and 0 while pushed in. Wire your ladder E-stop logic to expect 1 = OK.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        }
        var acts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        if (dev is not null)
        {
            var open = new Button { Content = "Open device" };
            open.Click += (_, _) => Select(dev);
            acts.Children.Add(open);
        }
        var rm = new Button { Content = dev is null ? "Remove from station" : "Remove from station (keep device)" };
        rm.Click += (_, _) => { SimOperator.Remove(_doc, it, false); _sel = null; ShowEditor(); Changed(); };
        acts.Children.Add(rm);
        if (dev is not null)
        {
            var rmd = new Button { Content = "Remove control and device" };
            rmd.Click += (_, _) => { SimOperator.Remove(_doc, it, true); _sel = null; ShowEditor(); Changed(); };
            acts.Children.Add(rmd);
        }
        p.Children.Add(acts);
    }

    /// <summary>Position-to-input mapping table for a configurable selector switch: one row per
    /// position (rename, remove), one checkbox per input bit (on in that position), "+ position".</summary>
    void SelectorMapping(StackPanel p, SelectorDevice s)
    {
        p.Children.Add(Section($"Positions and input mapping ({s.Positions.Count} of {SimOperator.MaxPositions})"));
        var bits = SimOperator.SelectorBits(s);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("180," + string.Join(",", bits.Select(_ => "110")) + ",auto") };
        int row = 0;
        void Add(Control c, int col) { Grid.SetRow(c, row); Grid.SetColumn(c, col); grid.Children.Add(c); }
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Add(new TextBlock { Text = "Position", FontWeight = FontWeight.SemiBold }, 0);
        for (int b = 0; b < bits.Count; b++)
        {
            string a = bits[b].StartsWith('?') ? $"bit {b + 1} (pick)" : bits[b];
            string sym = bits[b].StartsWith('?') ? "" : DocOf(bits[b]).Item1 ?? "";
            Add(new TextBlock { Text = a + (sym.Length > 0 ? "\n" + sym : ""), FontFamily = StudioUi.Mono, FontSize = 11, TextWrapping = TextWrapping.Wrap }, b + 1);
        }
        for (int i = 0; i < s.Positions.Count; i++)
        {
            row++;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            int pi = i;
            var pos = s.Positions[i];
            var name = new TextBox { Text = pos.Name, Width = 170, Margin = new Thickness(0, 2) };
            name.LostFocus += (_, _) =>
            {
                if (!SimOperator.RenamePosition(s, pi, name.Text ?? "")) name.Text = s.Positions[pi].Name;
                Changed();
            };
            Add(name, 0);
            for (int b = 0; b < bits.Count; b++)
            {
                int bi = b;
                var cb = new CheckBox { IsChecked = pos.Inputs.TryGetValue(bits[b], out var v) && v, Content = "on", HorizontalAlignment = HorizontalAlignment.Center };
                cb.IsCheckedChanged += (_, _) => { SimOperator.SetMapping(s, pi, bi, cb.IsChecked == true); Changed(); };
                Add(cb, b + 1);
            }
            var rm = new Button { Content = "Remove", IsEnabled = s.Positions.Count > 2 };
            rm.Click += (_, _) => { if (SimOperator.RemovePosition(s, pi)) { Changed(); ShowEditor(); } };
            Add(rm, bits.Count + 1);
        }
        p.Children.Add(grid);
        var addP = new Button { Content = "+ position", IsEnabled = s.Positions.Count < SimOperator.MaxPositions };
        addP.Click += (_, _) => { if (SimOperator.AddPosition(s)) { Changed(); ShowEditor(); } };
        p.Children.Add(addP);
        p.Children.Add(FieldRow("Starts at", Combo(s.Initial, s.Positions.Select(x => x.Name).ToArray(), v => s.Initial = v)));
        if (SimOperator.DuplicatePatterns(s) is { Count: > 0 } dup)
            p.Children.Add(new TextBlock { Text = "Two positions write the same input pattern, so the PLC cannot tell them apart: " + string.Join("; ", dup), Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap });
        p.Children.Add(new TextBlock { Text = "Tick the input bits that are on in each position, as the switch is wired. One /sim/device select sets every bit in the same tick.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
    }

    // ---------------------------------------------------------------- fault injection window
    FaultInjectionWindow? _faultWin;

    /// <summary>Open (or raise) the separate Fault injection window of this process.</summary>
    public FaultInjectionWindow OpenFaults()
    {
        if (_faultWin is { } w && w.IsVisible) { w.Activate(); return w; }
        _faultWin = new FaultInjectionWindow(_doc, StationAdminPort);
        _faultWin.Show(this);
        return _faultWin;
    }

    public FaultInjectionWindow CreateFaultsForCapture() => new(_doc, StationAdminPort);

    /// <summary>Marker for the "Operator inputs..." page in the editor pane.</summary>
    sealed class OperatorInputsPage { public static readonly OperatorInputsPage Instance = new(); }

    /// <summary>
    /// 2026: the Operator Station shows ONLY hard-wired PLC inputs the operator works. This page lists
    /// the station as it is (with a warning on anything that reads like a sensor) and the documented I: bits on this
    /// controller that read like operator inputs, from the program's own symbols and descriptions.
    /// </summary>
    void OperatorInputsEditor(StackPanel p)
    {
        p.Children.Add(Section("Operator Station: hard-wired operator inputs only"));
        p.Children.Add(new Border { Background = StudioUi.InfoBgBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5), Child = new TextBlock { Text = SimValidator.StationOnlyInputs + " Machine sensors and cylinder switches are driven by sim rules; HMI controls belong in the HMI (Studio 500 View).", TextWrapping = TextWrapping.Wrap, FontStyle = FontStyle.Italic, Foreground = StudioUi.InfoBrush } });
        var items = _doc.OperatorStation?.Items ?? new();
        p.Children.Add(Section($"On the station now ({items.Count})"));
        foreach (var it in items)
        {
            var dev = _doc.Devices.FirstOrDefault(d => d.Id == it.Device);
            var addrs = SimOperator.IsReadOnlyIndicator(it.Kind) ? new List<string> { it.Output ?? "" } : SimOperator.Inputs(dev);
            var cls = it.Kind == SimOperator.Readout ? "N: word (numeric readout, read-only): not an operator input"
                : it.Kind == SimOperator.Pilot ? "PLC output or B: bit (pilot light): not an operator input"
                : addrs.Select(a => SimOperator.Classify(DocOf(a).Item1 ?? dev?.Name, DocOf(a).Item2)).Any(c => c == SimOperator.InputClass.Machine) ? SimOperator.ClassText(SimOperator.InputClass.Machine)
                : SimOperator.ClassText(SimOperator.Classify(dev?.Name, it.Label));
            bool bad = SimOperator.IsReadOnlyIndicator(it.Kind) || cls.StartsWith("machine", StringComparison.Ordinal);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var item = it;
            var open = new Button { Content = "Open" };
            open.Click += (_, _) => Select(item);
            row.Children.Add(open);
            row.Children.Add(new TextBlock { Text = $"{it.Label ?? dev?.Name ?? SimOperator.Title(it.Kind)}  [{string.Join(", ", addrs)}]: {cls}", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 640, Foreground = bad ? StudioUi.DangerBrush : StudioUi.TextBrush });
            p.Children.Add(row);
        }
        var sug = SimOperator.SuggestOperatorInputs(_doc, DocumentedTable(), a => DocOf(a))
            .Where(x => SimAddress.TryResolve(x.Address, _layout, _table, out var ad, out _) && ad.Kind == SimAddrKind.InputBit)
            .ToList();
        p.Children.Add(Section($"Documented operator inputs not on the station ({sug.Count})"));
        if (_docs is null)
            p.Children.Add(new TextBlock { Text = "No program documentation is loaded, so nothing can be suggested. Open Machine Sim from Logic with the program open.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        else if (sug.Count == 0)
            p.Children.Add(new TextBlock { Text = $"Every documented I: bit on {_layout.Catalog} that reads like an operator input is already on the station.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        foreach (var (addr, text, cls) in sug)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var ownerDev = _doc.Devices.FirstOrDefault(d => SimOperator.Inputs(d).Contains(addr));
            string owner = ownerDev?.Id ?? "";
            row.Children.Add(new TextBlock { Text = $"{addr}  {text}  ({SimOperator.ClassText(cls)})", FontFamily = StudioUi.Mono, VerticalAlignment = VerticalAlignment.Center, Width = 520, TextWrapping = TextWrapping.Wrap });
            if (ownerDev is not null && SimOperator.KindOf(ownerDev) is not null)
            {
                var show = new Button { Content = $"Show {owner}" };
                show.Click += (_, _) => { var it = SimOperator.AddExisting(_doc, ownerDev, out _); Changed(); if (it is not null) Select(it); };
                row.Children.Add(show);
            }
            else if (owner.Length == 0)
            {
                string kind = cls == SimOperator.InputClass.Selector ? SimOperator.SelectorN
                    : text.Contains("STOP", StringComparison.OrdinalIgnoreCase) ? SimOperator.EStop : SimOperator.Momentary;
                var add = new Button { Content = "Add as " + SimOperator.Title(kind).ToLowerInvariant() };
                ToolTip.SetTip(add, "Adds the control with this I: bit already picked. Check the kind against the wiring (normally closed E-stop, momentary or maintained, selector positions).");
                add.Click += (_, _) =>
                {
                    var it = SimOperator.Add(_doc, kind);
                    var d = _doc.Devices.First(x => x.Id == it.Device);
                    SimOperator.SetInput(d, 0, addr);
                    d.Name = text.Length > 0 ? $"{text} ({addr})" : addr;
                    Changed(); Select(it);
                };
                row.Children.Add(add);
            }
            else row.Children.Add(new TextBlock { Text = $"written by {owner}", Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
            p.Children.Add(row);
        }
    }

    void SelectorEditor(StackPanel p, SelectorDevice s)
    {
        p.Children.Add(FieldRow("Starts at", Combo(s.Initial, s.Positions.Select(x => x.Name).ToArray(), v => s.Initial = v)));
        p.Children.Add(Section("Positions"));
        foreach (var pos in s.Positions.ToList())
        {
            var card = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 6) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            head.Children.Add(Text(pos.Name, v => pos.Name = v, 160));
            var rm = new Button { Content = "Remove position" };
            rm.Click += (_, _) => { s.Positions.Remove(pos); Changed(); ShowEditor(); };
            var addIn = new Button { Content = "+ input" };
            addIn.Click += (_, _) => { pos.Inputs[$"?{pos.Inputs.Count}"] = true; Changed(); ShowEditor(); };
            head.Children.Add(addIn); head.Children.Add(rm);
            card.Children.Add(head);
            foreach (var key in pos.Inputs.Keys.ToList())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(20, 0, 0, 0) };
                string cur = key;
                row.Children.Add(Picker(key.StartsWith('?') ? "" : key, PickKind.InputBit, v =>
                {
                    bool val = pos.Inputs[cur]; pos.Inputs.Remove(cur);
                    cur = v.Length == 0 ? $"?{pos.Inputs.Count}" : v; pos.Inputs[cur] = val;
                }, 140, compact: true, writer: true));
                row.Children.Add(Check("on", pos.Inputs[key], v => pos.Inputs[cur] = v));
                card.Children.Add(row);
            }
            p.Children.Add(new Border { BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(8), Child = card });
        }
        var add = new Button { Content = "+ position" };
        add.Click += (_, _) => { s.Positions.Add(new SelectorPosition { Name = "Pos " + (s.Positions.Count + 1) }); Changed(); ShowEditor(); };
        p.Children.Add(add);
    }

    static readonly string[] BitOps = { "on", "off", "rising", "falling" };
    static readonly string[] AllOps = { "on", "off", "rising", "falling", "above", "below", "between" };

    Grid GridOf(string columns, params string[] heads)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < heads.Length; i++)
        {
            var h = new TextBlock { Text = heads[i], FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush, Margin = new Thickness(4, 2) };
            Grid.SetColumn(h, i); g.Children.Add(h);
        }
        return g;
    }

    static void Put(Grid g, int row, int col, Control c)
    {
        while (g.RowDefinitions.Count <= row) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        c.Margin = new Thickness(3, 2);
        c.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(c, row); Grid.SetColumn(c, col); g.Children.Add(c);
    }

    Control Wrap(Grid g) => new Border { BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(4), Child = g, Background = StudioUi.CardBrush };

    /// <summary>Condition cells shared by rule WHEN rows and generic transitions.</summary>
    void ConditionCells(Grid g, int row, int col, SimCondition c, bool bitsOnly)
    {
        bool word = c.Op is "above" or "below" or "between";
        Put(g, row, col, Picker(c.Address, word ? PickKind.AnyWord : PickKind.AnyBit, v => c.Address = v, 150, compact: true));
        Put(g, row, col + 1, Combo(c.Op.Length == 0 ? "on" : c.Op, bitsOnly ? BitOps : AllOps, v =>
        {
            if (c.Cond is not null && c.Is is null) c.Cond = v; else { c.Is = v; c.Cond = null; }
        }, rebuild: true, w: 100));
        var f = NumOpt(c.ForMs, v => c.ForMs = v is double d && d > 0 ? (int)d : null, 10)!;
        f.IsEnabled = c.Op is not ("rising" or "falling"); f.Width = 95; f.ShowButtonSpinner = false;
        Put(g, row, col + 2, f);
        if (!bitsOnly)
        {
            var v1 = NumOpt(c.Value, v => c.Value = v)!; v1.IsEnabled = word; v1.Width = 95; v1.ShowButtonSpinner = false;
            var v2 = NumOpt(c.High, v => c.High = v)!; v2.IsEnabled = c.Op == "between"; v2.Width = 95; v2.ShowButtonSpinner = false;
            var db = NumOpt(c.Deadband, v => c.Deadband = v)!; db.IsEnabled = word; db.Width = 95; db.ShowButtonSpinner = false;
            Put(g, row, col + 3, v1); Put(g, row, col + 4, v2); Put(g, row, col + 5, db);
        }
    }

    void RuleEditor(StackPanel p, SimRule r)
    {
        Common(p, "Rule", () => r.Id, v => r.Id = v, () => r.Name, v => r.Name = v, r.Enabled, v => r.Enabled = v);
        Summary(p, () => SimSummary.Of(r, _layout));
        p.Children.Add(FieldRow("Combine WHEN rows", Combo(r.Combine, new[] { "all", "any" }, v => r.Combine = v), "all = AND, any = OR"));
        p.Children.Add(Section("WHEN"));
        var g = GridOf("170,110,105,105,105,105,Auto", "Address", "Is", "For ms", "Value", "High", "Deadband", "");
        for (int i = 0; i < r.When.Count; i++)
        {
            var c = r.When[i];
            ConditionCells(g, i + 1, 0, c, bitsOnly: false);
            var rm = new Button { Content = "x" }; ToolTip.SetTip(rm, "Remove this condition");
            rm.Click += (_, _) => { r.When.Remove(c); Changed(); ShowEditor(); };
            Put(g, i + 1, 6, rm);
        }
        p.Children.Add(Wrap(g));
        var addW = new Button { Content = "+ condition" };
        addW.Click += (_, _) => { r.When.Add(new SimCondition { Is = "on" }); Changed(); ShowEditor(); };
        p.Children.Add(addW);
        p.Children.Add(Section("THEN (field inputs only)"));
        var t = GridOf("170,130,Auto", "Input", "Action", "");
        for (int i = 0; i < r.Then.Count; i++)
        {
            var a = r.Then[i];
            Put(t, i + 1, 0, Picker(a.Address, PickKind.InputBit, v => a.Address = v, 150, compact: true, writer: true, latch: () => a.Action is "latch" or "unlatch"));
            Put(t, i + 1, 1, Combo(a.Action, new[] { "follow", "latch", "unlatch" }, v => a.Action = v, w: 120));
            var rm = new Button { Content = "x" };
            rm.Click += (_, _) => { r.Then.Remove(a); Changed(); ShowEditor(); };
            Put(t, i + 1, 2, rm);
        }
        p.Children.Add(Wrap(t));
        var addT = new Button { Content = "+ action" };
        addT.Click += (_, _) => { r.Then.Add(new SimAction()); Changed(); ShowEditor(); };
        p.Children.Add(addT);
        p.Children.Add(new TextBlock
        {
            Text = "follow: the input is on while WHEN is true. latch / unlatch: fires once when WHEN turns true. An input has one follow writer or device, or only latch/unlatch rules.",
            Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap,
        });
    }

    void GenericEditor(StackPanel p, GenericDevice gd)
    {
        var names = gd.States.Select(s => s.Name).ToArray();
        p.Children.Add(FieldRow("Initial state", Combo(gd.InitialState, names, v => gd.InitialState = v)));
        p.Children.Add(Section("States (each sets I: bits)"));
        var sg = GridOf("150,*,Auto", "State", "Sets", "");
        for (int i = 0; i < gd.States.Count; i++)
        {
            var st = gd.States[i];
            Put(sg, i + 1, 0, Text(st.Name, v => st.Name = v, 130));
            var sets = new StackPanel { Spacing = 2 };
            foreach (var set in st.Set.ToList())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                row.Children.Add(Picker(set.Address, PickKind.InputBit, v => set.Address = v, 130, compact: true, writer: true));
                row.Children.Add(Combo(set.Value.ToString(), new[] { "1", "0" }, v => set.Value = v == "1" ? 1 : 0, w: 70));
                var rm = new Button { Content = "x" };
                rm.Click += (_, _) => { st.Set.Remove(set); Changed(); ShowEditor(); };
                row.Children.Add(rm);
                sets.Children.Add(row);
            }
            var addSet = new Button { Content = "+ bit" };
            addSet.Click += (_, _) => { st.Set.Add(new GenericSet { Value = 1 }); Changed(); ShowEditor(); };
            sets.Children.Add(addSet);
            Put(sg, i + 1, 1, sets);
            var rmS = new Button { Content = "x" }; ToolTip.SetTip(rmS, "Remove this state");
            rmS.Click += (_, _) => { gd.States.Remove(st); Changed(); ShowEditor(); };
            Put(sg, i + 1, 2, rmS);
        }
        p.Children.Add(Wrap(sg));
        var addSt = new Button { Content = "+ state" };
        addSt.Click += (_, _) => { gd.States.Add(new GenericState { Name = "State " + (gd.States.Count + 1) }); Changed(); ShowEditor(); };
        p.Children.Add(addSt);

        p.Children.Add(Section("Transitions: WHEN condition THEN go to state after delay"));
        var tg = GridOf("120,170,110,100,120,105,Auto", "From", "WHEN address", "Is", "For ms", "THEN to", "Delay ms", "");
        int r = 1;
        foreach (var t in gd.Transitions.ToList())
        {
            Put(tg, r, 0, Combo(t.From, names, v => t.From = v, w: 115));
            ConditionCells(tg, r, 1, t.When, bitsOnly: true);
            Put(tg, r, 4, Combo(t.To, names, v => t.To = v, w: 115));
            var dl = Ms(t.DelayMs, v => t.DelayMs = v); dl.Width = 100;
            Put(tg, r, 5, dl);
            var rm = new Button { Content = "x" };
            rm.Click += (_, _) => { gd.Transitions.Remove(t); Changed(); ShowEditor(); };
            Put(tg, r, 6, rm);
            var line = new TextBlock { FontStyle = FontStyle.Italic, Foreground = StudioUi.InfoBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 0, 6) };
            _liveSummaries.Add((line, () => SimSummary.Of(t, _layout)));
            Put(tg, r + 1, 0, line); Grid.SetColumnSpan(line, 7);
            r += 2;
        }
        p.Children.Add(Wrap(tg));
        var addT = new Button { Content = "+ transition" };
        addT.Click += (_, _) => { gd.Transitions.Add(new GenericTransition { From = names.FirstOrDefault() ?? "", To = names.Skip(1).FirstOrDefault() ?? names.FirstOrDefault() ?? "", When = new SimCondition { Cond = "on" } }); Changed(); ShowEditor(); };
        p.Children.Add(addT);
        p.Children.Add(new TextBlock { Text = "One transition per scan, first match in list order. A delay is cancelled if its condition stops first.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
    }

    void AnalogEditor(StackPanel p, AnalogDevice a)
    {
        p.Children.Add(FieldRow("Analog input word", Picker(a.Input, PickKind.InputWord, v => a.Input = v, writer: true)));
        string range = SimAddress.TryResolve(a.Input, _layout, _table, out var ad) && ad.Kind == SimAddrKind.InputWord
            ? $"raw {_layout.Inputs[ad.FlatWord].RawMin} to {_layout.Inputs[ad.FlatWord].RawMax}; values are clamped" : "pick the word to see its raw range";
        p.Children.Add(new TextBlock { Text = range, Foreground = StudioUi.MutedBrush, Margin = new Thickness(158, 0, 0, 0) });
        p.Children.Add(FieldRow("Mode", Combo(a.Mode, new[] { "constant", "ramp", "follow", "sensor" }, v => a.Mode = v, rebuild: true)));
        switch (a.Mode)
        {
            case "constant": p.Children.Add(FieldRow("Raw value", Num(a.Value, v => a.Value = v))); break;
            case "ramp":
                p.Children.Add(FieldRow("Start (raw)", Num(a.Value, v => a.Value = v)));
                p.Children.Add(FieldRow("Target (raw)", Num(a.Target, v => a.Target = v)));
                p.Children.Add(FieldRow("Ramp time", Ms(a.RampMs, v => a.RampMs = v, 1), "ms"));
                break;
            case "follow":
                p.Children.Add(FieldRow("Source output word", Picker(a.Source, PickKind.OutputWord, v => a.Source = v)));
                if (!_layout.Points().Any(x => !x.IsInput && x.Kind == SimWordKind.Analog))
                    p.Children.Add(new TextBlock { Text = "This controller and I/O configuration have no analog output word (the 1763-L16 and the 1766-L32BWA, AWA and BXB have none embedded; the 1766-L32BWAA, AWAA and BXBA have O:0.4 and O:0.5).", Foreground = StudioUi.AmberTextBrush, TextWrapping = TextWrapping.Wrap });
                p.Children.Add(FieldRow("Scale", Num(a.Scale, v => a.Scale = v, 0.1)));
                p.Children.Add(FieldRow("Offset (raw)", Num(a.Offset, v => a.Offset = v)));
                p.Children.Add(FieldRow("Lag", Ms(a.LagMs, v => a.LagMs = v), "ms, first-order time constant"));
                break;
            default:
                p.Children.Add(FieldRow("Units", Text(a.Units ?? "", v => a.Units = v, 100)));
                p.Children.Add(FieldRow("Range low", Num(a.EuMin, v => a.EuMin = v)));
                p.Children.Add(FieldRow("Range high", Num(a.EuMax, v => a.EuMax = v)));
                p.Children.Add(FieldRow("Value", Num(a.Eu, v => a.Eu = v, 0.5)));
                break;
        }
    }

    void FaultEditor(StackPanel p, SimFault f)
    {
        p.Children.Add(Section("Fault"));
        p.Children.Add(FieldRow("Name", Text(f.Name, v => f.Name = v, 320)));
        p.Children.Add(FieldRow("Id", Text(f.Id, v => f.Id = v, 140)));
        p.Children.Add(Check("ACTIVE (applied after devices and rules; overrides them)", f.Enabled, v => f.Enabled = v, red: true));
        Summary(p, () => SimSummary.Of(f, _layout));
        p.Children.Add(FieldRow("Mode", Combo(f.Mode, f.Mode == "master" ? new[] { "master" } : SimValidator.FaultModes, v => f.Mode = v, rebuild: true)));
        switch (f.Mode)
        {
            case "deviceJam":
                var ids = _doc.Devices.Where(d => d is CylinderDevice or MotorDevice or ConveyorDevice or GenericDevice).Select(d => d.Id).ToArray();
                p.Children.Add(FieldRow("Device", Combo(f.Target, ids, v => f.Target = v), "never reaches end of stroke"));
                break;
            case "stuckAt":
                p.Children.Add(FieldRow("Analog input", Picker(f.Target, PickKind.InputWord, v => f.Target = v)));
                p.Children.Add(FieldRow("Raw value", NumOpt(f.Value, v => f.Value = v)!));
                break;
            case "master":
                p.Children.Add(new TextBlock { Text = "Master fault enable (fault injection). ACTIVE = faults work. Off = every other fault is ignored and cleared. Use the Fault injection window.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
                break;
            default:
                p.Children.Add(FieldRow("Input", Picker(f.Target, PickKind.InputBit, v => f.Target = v)));
                if (f.Mode == "chatter") p.Children.Add(FieldRow("Period", NumOpt(f.PeriodMs, v => f.PeriodMs = v is double d ? (int)d : null, 10)!, "ms between changes"));
                break;
        }
        p.Children.Add(new TextBlock { Text = "Analog over-range and open-wire faults wait for the manual: how the controller reports them is not confirmed yet.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
    }
}
