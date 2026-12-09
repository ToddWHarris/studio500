// Copyright (c) Bartlow Enterprises. All rights reserved.
// Fault injection (revised spec): the fault-injection window of the Machine Sim process. Per input a "Stuck ON" and a
// "Stuck OFF" (part missing, dead bus dropped) box, and one master "FAULT ENABLE" box: off = every fault is ignored by the sim and cleared,
// so one click between scenarios. Faults are applied after the Operator Station toggles and the rules and before the PLC scan reads the
// inputs (SimModel.ComposeFaults). It acts on the emulator at 127.0.0.1 only (POST /sim/fault/{id}, GET /sim/status), never edits the file,
// and is not part of the Operator Station.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500.Sim;

namespace Studio500.Desktop;

public sealed class FaultInjectionWindow : Window
{
    readonly SimDocument _doc;
    readonly int _port;
    readonly string? _masterId;
    readonly List<SimOperator.FaultRow> _rows;
    readonly CheckBox _master;
    readonly Button _clearAll;
    readonly TextBlock _status = new() { Margin = new Thickness(10, 4), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.Ordinal); // fault id -> box
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    SimHostClient? _client;
    SimHostStatus? _live;
    bool _suppress, _busy, _writing;

    public FaultInjectionWindow(SimDocument doc, int adminPort)
    {
        _doc = doc; _port = adminPort;
        _masterId = SimOperator.FaultMasterId(doc);
        _rows = SimOperator.FaultRows(doc);
        Title = "Studio 500 Machine Sim - Fault injection";
        Width = 1040; Height = 680; MinWidth = 560; MinHeight = 380;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; FontFamily = StudioUi.Sans;

        var top = new StackPanel { Margin = new Thickness(10, 8), Spacing = 6 };
        top.Children.Add(new TextBlock { Text = "FAULT INJECTION  (emulator admin 127.0.0.1:" + adminPort + ")", FontWeight = FontWeight.Bold, FontSize = 15 });
        _master = new CheckBox
        {
            Content = new TextBlock { Text = _masterId is null ? "FAULT ENABLE (this sim has no master: faults act as ticked)" : "FAULT ENABLE   untick = every fault ignored and cleared (one click between scenarios)", FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
            Name = "fault-master",
            IsEnabled = _masterId is not null,
        };
        _master.IsCheckedChanged += async (_, _) => { if (!_suppress && _masterId is not null) await Set(_masterId, _master.IsChecked == true); };
        ToolTip.SetTip(_master, "Master fault enable. Off: the sim ignores all faults and every Stuck ON / Stuck OFF box is cleared. On: the boxes below work. Nothing is ticked after turning it on again.");
        top.Children.Add(_master);
        _clearAll = new Button { Content = "Clear all faults (stay enabled)", Padding = new Thickness(10, 4), HorizontalAlignment = HorizontalAlignment.Left, Name = "fault-clear-all" };
        _clearAll.Click += async (_, _) => await ClearAll();
        ToolTip.SetTip(_clearAll, "Unticks every Stuck ON / Stuck OFF box and leaves FAULT ENABLE on.");
        top.Children.Add(_clearAll);
        top.Children.Add(new Border
        {
            Background = StudioUi.InfoBgBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5),
            Child = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Stuck ON: the PLC sees the input ON whatever the Operator Station toggle or a rule says. Stuck OFF: the PLC sees it OFF (part missing, dead bus dropped). "
                     + "Faults are applied after the toggles and rules and before the PLC scan. If both are ticked for one input, OFF wins. I:0.0/3 light curtain reads 1 when clear, so Stuck OFF = blocked. "
                     + "This acts on the running emulator now; it does not edit the sim file, and Load this sim puts everything back to the file.",
            },
        });

        var cols = new WrapPanel { Margin = new Thickness(10, 4, 10, 10) }; // station columns wrap under each other on a narrow window (175% scaling)
        foreach (var g in _rows.GroupBy(r => r.Group))
        {
            var col = new StackPanel { Spacing = 3, MinWidth = 330, Margin = new Thickness(0, 0, 18, 12) };
            col.Children.Add(new TextBlock { Text = g.Key.ToUpperInvariant(), FontWeight = FontWeight.Bold, Foreground = StudioUi.MutedBrush });
            col.Children.Add(HeaderRow());
            foreach (var r in g) col.Children.Add(Row(r));
            cols.Children.Add(col);
        }
        if (_rows.Count == 0)
            cols.Children.Add(new TextBlock { Text = "This sim has no fault rows. Add stuckOff faults with ids starting \"" + SimOperator.PartMissingPrefix + "\" and stuckOn faults with ids starting \"" + SimOperator.StuckOnPrefix + "\".", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        DockPanel.SetDock(_status, Dock.Bottom); root.Children.Add(_status);
        root.Children.Add(new ScrollViewer { Content = cols, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = root;

        _timer.Tick += async (_, _) => await Poll();
        Opened += (_, _) => { FitToScreen(); _timer.Start(); _ = Poll(); };
        Closed += (_, _) => { _timer.Stop(); _client?.Dispose(); };
        Apply();
    }

    static Control HeaderRow()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,64,64") };
        g.Children.Add(new TextBlock { Text = "Input", Foreground = StudioUi.MutedBrush, FontSize = 11 });
        var a = new TextBlock { Text = "Stuck ON", Foreground = StudioUi.MutedBrush, FontSize = 11 }; Grid.SetColumn(a, 1); g.Children.Add(a);
        var b = new TextBlock { Text = "Stuck OFF", Foreground = StudioUi.MutedBrush, FontSize = 11 }; Grid.SetColumn(b, 2); g.Children.Add(b);
        return g;
    }

    Control Row(SimOperator.FaultRow r)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,64,64") };
        g.Children.Add(new TextBlock { Text = r.Label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 190, FontSize = 12 });
        void Box(string? id, int col, string kind)
        {
            if (id is null) return;
            var cb = new CheckBox { Name = id, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Left };
            string target = r.Target;
            ToolTip.SetTip(cb, $"{kind}: the PLC sees {target} {(kind == "Stuck ON" ? "ON" : "OFF")} whatever its toggle or rule says (fault {id}).");
            cb.IsCheckedChanged += async (_, _) => { if (!_suppress) await Toggle(id, cb.IsChecked == true, r); };
            Grid.SetColumn(cb, col); g.Children.Add(cb); _boxes[id] = cb;
        }
        Box(r.OnId, 1, "Stuck ON"); Box(r.OffId, 2, "Stuck OFF");
        return g;
    }

    SimHostClient Client() => _client ??= new SimHostClient(_port, TimeSpan.FromSeconds(2));
    bool PortOk => _port is >= 1 and <= 65535 && _port != EmulatorTestModeAdapter.ForbiddenAdminPort;

    async Task Toggle(string id, bool on, SimOperator.FaultRow r)
    {
        // One mode per input: ticking one box unticks the other first.
        if (on)
        {
            string? other = id == r.OnId ? r.OffId : r.OnId;
            if (other is not null && _boxes.TryGetValue(other, out var ob) && ob.IsChecked == true) await Set(other, false);
        }
        await Set(id, on);
    }

    async Task ClearAll()
    {
        foreach (var r in _rows)
        {
            if (r.OnId is not null) await Set(r.OnId, false, quiet: true);
            if (r.OffId is not null) await Set(r.OffId, false, quiet: true);
        }
        _status.Text = "All faults cleared. FAULT ENABLE stays on.";
        await Poll();
    }

    async Task Set(string id, bool on, bool quiet = false)
    {
        if (!PortOk) return;
        _writing = true;
        try
        {
            var (code, body) = await Client().Fault(id, on);
            if (!quiet) _status.Text = $"{id} {(on ? "ON" : "off")}: " + (code == 200 ? "OK" : "HTTP " + code + " " + body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ObjectDisposedException) { _status.Text = $"{id}: no answer from 127.0.0.1:{_port}"; }
        finally { _writing = false; }
        if (!quiet) await Poll();
    }

    public async Task Poll()
    {
        if (_busy || _writing || !PortOk) return;
        _busy = true;
        try
        {
            var (code, body) = await Client().Status();
            _live = code == 200 ? SimOperator.ParseStatus(body) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ObjectDisposedException) { _live = null; }
        finally { _busy = false; }
        Apply();
    }

    /// <summary>Show the emulator's live state (GET /sim/status faults) in the boxes. Boxes are greyed with no connection or with the master off.</summary>
    public void Apply()
    {
        _suppress = true;
        try
        {
            bool connected = _live is not null;
            bool armed = _masterId is null || (connected && _live!.Faults.TryGetValue(_masterId, out var m) && m);
            if (_masterId is not null)
            {
                _master.IsEnabled = connected;
                _master.IsChecked = armed;
            }
            _clearAll.IsEnabled = connected && armed;
            foreach (var (id, box) in _boxes)
            {
                bool known = connected && _live!.Faults.ContainsKey(id);
                box.IsEnabled = known && armed;
                box.IsChecked = known && armed && _live!.Faults[id];
            }
            if (connected && _status.Text is { } t0 && t0.StartsWith("No answer", StringComparison.Ordinal)) _status.Text = "Connected to the emulator at 127.0.0.1:" + _port + ".";
            if (!connected) _status.Text = $"No answer from the emulator at 127.0.0.1:{_port}. Start it and load the sim (Machine Sim: Load this sim).";
        }
        finally { _suppress = false; }
    }

    internal SimHostStatus? Live { get => _live; set { _live = value; Apply(); } }
    internal IReadOnlyDictionary<string, CheckBox> Boxes => _boxes;
    internal CheckBox MasterBox => _master;
    internal int RowCount => _rows.Count;

    void FitToScreen()
    {
        var scr = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (scr is null) return;
        double s = scr.Scaling <= 0 ? 1 : scr.Scaling;
        var wa = scr.WorkingArea;
        Height = SimOperator.FitHeight(Height, wa.Height / s);
        Width = Math.Min(Width, wa.Width / s - 20);
        Position = new PixelPoint(wa.X + 10, wa.Y);
    }
}
