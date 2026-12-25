// Copyright (c) Bartlow Enterprises. All rights reserved.
// Operator Station runtime panel. Opened from the Machine Sim window. Talks to the emulator
// admin port on 127.0.0.1 only: POST /sim/device/{id} {"pressed":true,"holdMs":500} every 250 ms while a
// momentary button is held, {"pressed":false} on release, {"pressed":bool} or {"select":name} for the other
// controls, GET /sim/status for device states, GET /sim/outputs for pilot lights (embedded and expansion O:).
// Older emulators without /sim/outputs still use GET /state for O:0. A held momentary button is also released
// when the pointer is lost, when the window loses focus or closes, and when the connection drops.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.Core.Studio;
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Desktop;

public sealed partial class OperatorStationWindow : Window
{
    readonly SimDocument _doc;
    readonly SimIoLayout _layout;
    readonly ISimTable? _table;
    readonly Func<string, (string?, string?)> _docOf;
    string? _simPath;
    bool _autoLoaded;
    readonly Func<bool> _isDirty;
    SimHostClient? _client;
    readonly NumericUpDown _port;
    readonly TextBlock _conn = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0), TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _last = new() { Margin = new Thickness(10, 3), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    readonly WrapPanel _cards = new() { Margin = new Thickness(10), Background = Brushes.Transparent };
    /// <summary>station boxes packed into balanced columns under the ungrouped operator controls.</summary>
    readonly MasonryPanel _groups = new() { Margin = new Thickness(10, 0, 10, 10), MinColumnWidth = 290, MaxColumnWidth = 420, ColumnSpacing = 12, RowSpacing = 12 };
    /// <summary>named groups whose groupLayouts entry is "row": full-width boxes under the station columns, cards in a wrapping row.</summary>
    readonly StackPanel _rows = new() { Margin = new Thickness(10, 0, 10, 10), Spacing = 12, Background = Brushes.Transparent };
    readonly ScrollViewer _scroll;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly HashSet<string> _held = new(StringComparer.Ordinal);
    readonly HashSet<string> _releasing = new(StringComparer.Ordinal);
    readonly Dictionary<string, DateTime> _pressedAt = new(StringComparer.Ordinal);
    /// <summary>The wait before the last momentary release (checks).</summary>
    internal int LastReleaseDelayMs { get; private set; } = -1;
    readonly List<Action> _updaters = new();
    SimHostStatus? _status;
    SimHostOutputs? _outputs;
    string? _stateJson;
    /// <summary>Last POST /data/read values for read-only B: pilots and N: readouts. Null = not read (older emulator or no reply).</summary>
    Dictionary<string, int>? _dataValues;
    List<string> _dataAddrs = new();
    bool _busy, _connected;
    bool _hasOutputs;
    readonly Button _loadBtn, _runBtn;

    public OperatorStationWindow(SimDocument doc, SimIoLayout layout, ISimTable? table, Func<string, (string?, string?)> docOf, int adminPort, string? simPath, Func<bool> isDirty)
    {
        _doc = doc; _layout = layout; _table = table; _docOf = docOf; _simPath = simPath; _isDirty = isDirty;
        Title = "Studio 500 Emulator - " + (doc.OperatorStation?.Title ?? "Operator Station");
        Width = 1040; Height = 700; MinWidth = 560; MinHeight = 380;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; FontFamily = StudioUi.Sans;

        var bar = new WrapPanel { Margin = new Thickness(8, 6) };
        bar.Children.Add(new TextBlock { Text = "Emulator admin 127.0.0.1:", VerticalAlignment = VerticalAlignment.Center });
        _port = new NumericUpDown { Value = adminPort, Minimum = 1, Maximum = 65535, Increment = 1, FormatString = "0", Width = 130, Margin = new Thickness(4, 0) };
        bar.Children.Add(_port);
        var connect = new Button { Content = "Connect", Margin = new Thickness(2), Padding = new Thickness(10, 4) };
        connect.Click += (_, _) => Connect();
        ToolTip.SetTip(connect, "Connect to the emulator admin port on this computer (127.0.0.1 only)");
        bar.Children.Add(connect);
        _loadBtn = new Button { Content = "Load this sim", Margin = new Thickness(2), Padding = new Thickness(10, 4) };
        _loadBtn.Click += async (_, _) => await LoadSim();
        ToolTip.SetTip(_loadBtn, "POST /sim/load with the saved sim file (save first; a .s5s is passed as a .sim.json copy). Existing /sim/load only.");
        bar.Children.Add(_loadBtn);
        var pick = _pick = new ComboBox { Width = 280, Margin = new Thickness(6, 0), MinHeight = 28 };
        ToolTip.SetTip(pick, "Other sim files (.s5s, .sim.json) next to this program. Changing the selection, then Load, posts that file to /sim/load.");
        foreach (var f in SimStationFiles.ListSims(_simPath))
        {
            var item = new ComboBoxItem { Content = System.IO.Path.GetFileName(f), Tag = f };
            pick.Items.Add(item);
            if (_simPath is not null && string.Equals(f, System.IO.Path.GetFullPath(_simPath), StringComparison.OrdinalIgnoreCase))
                pick.SelectedItem = item;
        }
        pick.SelectionChanged += (_, _) =>
        {
            if (pick.SelectedItem is ComboBoxItem { Tag: string p }) _simPath = p;
        };
        bar.Children.Add(pick);
        _runBtn = new Button { Content = "Run sim", Margin = new Thickness(2), Padding = new Thickness(10, 4) };
        // Logic 1.7.11: one Run sim / Stop sim toggle.
        _runBtn.Click += async (_, _) =>
        {
            if (SimOperator.RunToggle(_status?.State).Stop) await Act(c => c.Pause(), "stop sim");
            else await Act(c => c.Run(), "run sim");
        };
        ToolTip.SetTip(_runBtn, "Run sim: POST /sim/run (the sim ticks with the PLC scan). Stop sim: POST /sim/pause (the sim loop stops).");
        bar.Children.Add(_runBtn);
        bar.Children.Insert(0, RunBadge);
        bar.Children.Add(_conn);

        var note = new TextBlock
        {
            Text = "Each control drives its sim device through /sim/device, which writes the I: field input; the ladder sees it on the next input scan. "
                + "A held momentary button sends {\"pressed\":true,\"holdMs\":500} every 250 ms, and {\"pressed\":false} when you let go. "
                + "Pilot lights read GET /sim/outputs, including expansion O:. Older emulators without that endpoint still use GET /state for O:0, and expansion lights show \"no host read\" instead of a guess.",
            Foreground = StudioUi.MutedBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 10, 6),
        };
        var top = new StackPanel { Background = StudioUi.ToolbarBgBrush };
        top.Children.Add(bar); top.Children.Add(note);
        var status = new Border { Background = StudioUi.StatusBgBrush, Child = _last };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(status);
        // the window is capped to the screen work area on open (FitToScreen), so this ScrollViewer scrolls instead of the
        // bottom controls (KEY_RESET at 175% scaling) hanging off the screen.
        var body = new StackPanel { Background = Brushes.Transparent }; body.Children.Add(_cards); body.Children.Add(_groups); body.Children.Add(_rows); body.Children.Add(_io);
        // Horizontal scrolling disabled so panels measure at the viewport width; transparent background keeps empty space hit-testable for mouse wheel scrolling.
        // Freeform layout: the automatic body and the freeform canvas share _host (InitLayout).
        _scroll = new ScrollViewer
        {
            Content = _host,
            Background = Brushes.Transparent,
            AllowAutoHide = false,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        root.Children.Add(_scroll);
        Content = root;
        InitLayout(body, bar);
        AddHandler(PointerWheelChangedEvent, OnWindowPointerWheelChanged, Avalonia.Interactivity.RoutingStrategies.Bubble);
        // Tunnel so Up/Down/Page/Home/End scroll even when a button or toggle inside the console has keyboard focus.
        AddHandler(KeyDownEvent, OnWindowKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        BuildCards();
        _io.Rebuild(_doc, _layout, _table);
        _timer.Tick += async (_, _) => await Poll();
        Opened += (_, _) => { FitToScreen(); Connect(); _timer.Start(); };
        Deactivated += (_, _) => { _optoKey = false; _optoMouse = null; ReleaseHeld("window lost focus"); };
        Closing += (_, _) => { _timer.Stop(); ReleaseHeld("window closed", wait: true); _client?.Dispose(); _client = null; };
    }

    /// <summary>Logic 1.7.7: the shared 2x2 running-status indicator (animating while the sim runs, dim when paused or
    /// stopped, gray when faulted or comms are lost after a good connection). Driven by the 250 ms Poll.</summary>
    public RunningStatusBadge RunBadge { get; } = new(Studio500.Core.Studio.RunningStatusIndicator.Default) { What = "Machine Sim", Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    bool _everConnected;

    /// <summary>For the capture and tests: the cards the panel shows.</summary>
    public int CardCount => _updaters.Count;
    public bool Connected => _connected;
    public SimHostStatus? HostStatus => _status;

    void Connect()
    {
        _client?.Dispose();
        _client = new SimHostClient((int)(_port.Value ?? 17631));
        _connected = false;
        _conn.Text = $"connecting to 127.0.0.1:{_client.Port}...";
        _conn.Foreground = StudioUi.MutedBrush;
        _ = Poll();
    }

    ComboBox? _pick;
    readonly IoModulesPanel _io = new();
    SimHostIo? _ioImage;

    /// <summary>The Machine Sim saved the sim under a new or renamed file: point this window at it and refresh the list, so
    /// "Load this sim" loads what was just saved (not the file the window was opened with).</summary>
    public void SetSimPath(string path)
    {
        _simPath = path;
        if (_pick is null) return;
        string full = System.IO.Path.GetFullPath(path);
        var items = new List<ComboBoxItem>();
        foreach (var f in SimStationFiles.ListSims(path)) items.Add(new ComboBoxItem { Content = System.IO.Path.GetFileName(f), Tag = f });
        if (!items.Any(i => string.Equals(System.IO.Path.GetFullPath((string)i.Tag!), full, StringComparison.OrdinalIgnoreCase)))
            items.Add(new ComboBoxItem { Content = System.IO.Path.GetFileName(full), Tag = full });
        _pick.Items.Clear();
        foreach (var i in items) _pick.Items.Add(i);
        _pick.SelectedItem = items.First(i => string.Equals(System.IO.Path.GetFullPath((string)i.Tag!), full, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Load the saved sim into the emulator and run it (Machine Sim "Save, load and run").</summary>
    public async Task LoadAndRun()
    {
        _autoLoaded = true;   // this call does the load; the first-poll auto load must not race it
        // A just opened window connects in its Opened handler: wait (up to 3 s) for the client.
        for (int i = 0; i < 15 && _client is null; i++) await Task.Delay(200);
        await LoadSim();
        // Read the status directly here: the 250 ms timer poll may be in flight (Poll() then returns without updating) and its
        // reply can still describe the OLD sim as "running". So "running" only counts once it is read three times in a row
        // (about 0.6 s); "loaded", "paused" or "stopped" runs the sim at once.
        int running = 0;
        for (int i = 0; i < 15; i++)
        {
            string? state = null;
            if (_client is { } c)
            {
                try { var (code, body) = await c.Status(); if (code == 200) state = SimOperator.ParseStatus(body)?.State; }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            }
            if (state is "loaded" or "paused" or "stopped") { await Act(cl => cl.Run(), "run sim"); return; }
            running = state is "running" ? running + 1 : 0;
            if (running >= 3) { await Poll(); return; }
            await Task.Delay(200);
        }
    }

    async Task LoadSim()
    {
        if (_simPath is null) { Say("Save the sim first: the emulator loads the .sim.json file", true); return; }
        if (_isDirty()) { Say("Save the sim first: the emulator loads the file on disk, and this window has unsaved changes", true); return; }
        // Identity guard (SimCapabilities.IdentityGuard): never send a 1766 sim to an emulator that reports 1100 identity.
        if (SimHostIdentity.Check(_doc.Processor, _status?.Catalog) is { } idErr) { Say("Load refused: " + idErr, true); return; }
        // A .s5s is handed to /sim/load as a byte-identical .sim.json in the run cache (/sim/load is unchanged).
        string loadPath;
        try { loadPath = SimStationFiles.EmulatorSimPath(_simPath); }
        catch (Exception ex) { Say("Load refused: " + ex.Message, true); return; }
        await Act(c => c.Load(loadPath), "load " + System.IO.Path.GetFileName(_simPath));
    }

    async Task Act(Func<SimHostClient, Task<(int Code, string Body)>> call, string what)
    {
        var c = _client;
        if (c is null) return;
        try
        {
            var (code, body) = await call(c);
            Say(code == 200 ? $"{what}: OK" : $"{what}: HTTP {code} {Trim(body)}", code != 200);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Say($"{what}: no answer from 127.0.0.1:{c.Port} ({ex.Message})", true); }
        await Poll();
    }

    async Task Send(SimOperatorCard card, string action, string? position = null)
    {
        if (card.DeviceId is null) return;
        string body = SimOperator.Body(card.Kind, action, position);
        if (card.Kind == SimOperator.Momentary)
        {
            var id = card.DeviceId;
            if (action == "down")
            {
                // Logic 1.7.11: no new press until the Minimum Hold Time of the last one has run out.
                if (_releasing.Contains(id) || _held.Contains(id)) return;
                _held.Add(id); _pressedAt[id] = DateTime.UtcNow;
            }
            else
            {
                if (!_held.Contains(id) || !_releasing.Add(id)) return;
                double heldMs = _pressedAt.TryGetValue(id, out var at) ? (DateTime.UtcNow - at).TotalMilliseconds : double.MaxValue;
                int wait = SimOperator.ReleaseDelayMs(card.HoldTimeMs, heldMs);
                LastReleaseDelayMs = wait;
                try { if (wait > 0) await Task.Delay(wait); }
                finally { _releasing.Remove(id); }
                if (!_held.Remove(id)) return;   // already released (window closed, focus lost, connection lost)
            }
        }
        await Act(c => c.Device(card.DeviceId, body), $"{card.DeviceId} {action}{(position is null ? "" : " " + position)}");
    }

    void ReleaseHeld(string why, bool wait = false)
    {
        _optoKey = false; _optoMouse = null;
        var c = _client;
        if (c is null || _held.Count == 0) return;
        var ids = _held.ToList();
        _held.Clear();
        var t = Task.Run(async () =>
        {
            foreach (var id in ids) { try { await c.Device(id, SimOperator.Body(SimOperator.Momentary, "up")); } catch { } }
        });
        if (wait) t.Wait(TimeSpan.FromSeconds(2));
        Say($"released {string.Join(", ", ids)} ({why})", false);
    }

    void Say(string text, bool bad)
    {
        _last.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + text;
        _last.Foreground = bad ? StudioUi.DangerBrush : StudioUi.MutedBrush;
    }

    static string Trim(string s) { s = s.Replace('\n', ' '); return s.Length > 200 ? s[..200] + "..." : s; }

    public async Task Poll()
    {
        var c = _client;
        if (c is null || _busy) return;
        _busy = true;
        try
        {
            // G1: renew the hold lease while the button is still down (every tick is 250 ms).
            if (_held.Count > 0)
            {
                foreach (var id in _held.ToList())
                {
                    try { await c.Device(id, SimOperator.Body(SimOperator.Momentary, "down")); }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
                }
            }
            var (code, body) = await c.Status();
            var st = code == 200 ? SimOperator.ParseStatus(body) : null;
            SimHostOutputs? outputs = null;
            string? state = null;
            try
            {
                var (cOut, bOut) = await c.Outputs();
                if (cOut == 200) outputs = SimOperator.ParseOutputs(bOut);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            if (outputs is null && code == 200) outputs = SimOperator.ParseOutputs(body);
            _hasOutputs = outputs is not null;
            if (outputs is null)
            {
                try { var (c2, b2) = await c.State(); if (c2 == 200) state = b2; } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            }
            _status = st; _outputs = outputs; _stateJson = state; _connected = st is not null;
            // Read-only indicators on B: bits and N: words: one read-only POST /data/read per poll. Never writes.
            Dictionary<string, int>? dataValues = null;
            if (st is not null && _dataAddrs.Count > 0)
            {
                try { var (cD, bD) = await c.DataRead(_dataAddrs); if (cD == 200) dataValues = SimOperator.ParseDataRead(bD); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            }
            _dataValues = dataValues;
            _ioImage = null;
            if (st is not null)
            {
                try { var (cIo, bIo) = await c.Io(); if (cIo == 200) _ioImage = SimOperator.ParseIo(bIo); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            }
            RunBadge.SetState(Studio500.Core.Studio.RunningStatusIndicator.ForSim(st?.State, st is not null, _everConnected));
            if (st is not null) _everConnected = true;
            if (st is null) { _conn.Text = $"127.0.0.1:{c.Port} answered HTTP {code}, not the emulator sim status"; _conn.Foreground = StudioUi.DangerBrush; }
            else
            {
                _conn.Text = $"connected 127.0.0.1:{c.Port}   sim {st.State}{(st.File is null ? "" : "  " + System.IO.Path.GetFileName(st.File))}{(st.Mode is null ? "" : "   PLC " + st.Mode)}{(st.Fault is null ? "" : "   fault: " + st.Fault)}";
                _conn.Foreground = st.State == "running" ? StudioUi.OkBrush : st.State == "faulted" ? StudioUi.DangerBrush : StudioUi.AmberTextBrush;
                if (!_autoLoaded && _simPath is not null && !_isDirty() && (st.State == "unloaded" || string.IsNullOrEmpty(st.File)))
                {
                    _autoLoaded = true;
                    _ = LoadSim();
                }
                else if (!_autoLoaded) _autoLoaded = true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (_connected || _conn.Text?.StartsWith("connecting") == true) { _conn.Text = $"no emulator on 127.0.0.1:{c.Port} ({ex.Message})"; _conn.Foreground = StudioUi.DangerBrush; }
            _connected = false; _status = null; _outputs = null; _stateJson = null; _hasOutputs = false;
            RunBadge.SetState(Studio500.Core.Studio.RunningStatusIndicator.ForSim(null, false, _everConnected));
            if (_held.Count > 0) ReleaseHeld("connection lost");
        }
        finally { _busy = false; }
        _loadBtn.IsEnabled = _client is not null && _simPath is not null;
        var tog = SimOperator.RunToggle(_status?.State);
        _runBtn.Content = tog.Label; _runBtn.IsEnabled = tog.Enabled;
        foreach (var u in _updaters) u();
        _io.Update(_connected, _outputs, _status?.Devices, _ioImage);
    }

    // ---------------------------------------------------------------- cards

    void BuildCards()
    {
        _cards.Children.Clear(); _groups.Children.Clear(); _rows.Children.Clear(); _updaters.Clear();
        var cards = SimOperator.Cards(_doc, _layout, _table, _docOf);
        _dataAddrs = SimOperator.DataReadAddresses(cards);
        if (cards.Count == 0)
            _cards.Children.Add(new TextBlock { Text = "No operator controls yet. In the Machine Sim window use \"Add operator control\", or open a pushbutton or selector device and choose \"Show on Operator Station\".", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10) });
        // named groups (in file order) are boxes of compact toggles packed into balanced columns below the ungrouped controls.
        foreach (var (group, list) in SimOperator.GroupCards(cards))
        {
            if (group.Length == 0) { foreach (var card in list) _cards.Children.Add(Card(card)); continue; }
            var col = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Stretch };
            col.Children.Add(new TextBlock { Text = group.ToUpperInvariant(), FontSize = 13, FontWeight = FontWeight.Bold, Foreground = StudioUi.MutedBrush });
            string gname = "group-" + group.Replace(' ', '-').ToLowerInvariant();
            if (SimOperator.IsRowGroup(_doc, group))
            {
                // A row group spans the full width below the station columns; its cards sit side by side and wrap when narrow.
                var rowBox = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Stretch };
                rowBox.Children.Add(new TextBlock { Text = group.ToUpperInvariant(), FontSize = 13, FontWeight = FontWeight.Bold, Foreground = StudioUi.MutedBrush });
                var wrap = new EqualRowWrapPanel { ItemSpacing = 8, LineSpacing = 8 };
                foreach (var card in list) wrap.Children.Add(SimOperator.IsReadOnlyIndicator(card.Kind) ? RowIndicator(card) : Card(card));
                rowBox.Children.Add(wrap);
                _rows.Children.Add(new Border
                {
                    Child = rowBox, Background = Brushes.Transparent, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, Name = gname,
                });
                continue;
            }
            foreach (var card in list) col.Children.Add(Card(card));
            _groups.Children.Add(new Border
            {
                Child = col, Background = Brushes.Transparent, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, Name = gname,
            });
        }
        BuildHmiCards();
        AfterBuildCards();
    }

    internal void RefreshStation()
    {
        BuildCards();
        _io.Rebuild(_doc, _layout, _table);
        foreach (var u in _updaters) u();
    }

    void OnWindowPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || Math.Abs(e.Delta.Y) < 1e-6) return;
        if (e.Source is Visual v && v.GetSelfAndVisualAncestors().Any(a => a is NumericUpDown or ComboBox)) return;
        double maxY = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
        if (maxY <= 0) return;
        double nextY = Math.Clamp(_scroll.Offset.Y - e.Delta.Y * 50, 0, maxY);
        _scroll.Offset = new Vector(_scroll.Offset.X, nextY);
        e.Handled = true;
    }

    /// <summary>Keyboard scrolling of the console: Up/Down one line (60), PageUp/PageDown most of a page, Home/End to the
    /// top/bottom. Skipped when Ctrl or Alt is held, or when the key belongs to an editable field or the sim picker
    /// (TextBox, NumericUpDown, ComboBox, including the port field's inner text box and an open picker drop-down).</summary>
    void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (e.Key is not (Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)) return;
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt)) != 0) return;
        if (EditableKeyTarget(e.Source) || EditableKeyTarget(FocusManager?.GetFocusedElement())) return;
        double maxY = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
        double page = Math.Max(120, _scroll.Viewport.Height * 0.85);
        double y = _scroll.Offset.Y;
        double nextY = e.Key switch
        {
            Key.Up => y - 60,
            Key.Down => y + 60,
            Key.PageUp => y - page,
            Key.PageDown => y + page,
            Key.Home => 0,
            _ => maxY,
        };
        _scroll.Offset = new Vector(_scroll.Offset.X, Math.Clamp(nextY, 0, maxY));
        e.Handled = true;
    }

    static bool EditableKeyTarget(object? src)
    {
        if (src is TextBox or NumericUpDown or ComboBox or ComboBoxItem) return true;
        return src is Visual v && v.GetSelfAndVisualAncestors().Any(a => a is TextBox or NumericUpDown or ComboBox or ComboBoxItem);
    }

    /// <summary>cap the window to the screen work area (device independent units, so 175% scaling is counted) and keep it on the
    /// screen; the ScrollViewer takes the rest. Pure rule: SimOperator.FitHeight.</summary>
    void FitToScreen()
    {
        try
        {
            var scr = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (scr is null) return;
            double sc = scr.Scaling <= 0 ? 1 : scr.Scaling;
            double h = SimOperator.FitHeight(Height, scr.WorkingArea.Height / sc), w = SimOperator.FitHeight(Width, scr.WorkingArea.Width / sc, 8);
            Height = h; Width = w; MaxHeight = Math.Max(h, scr.WorkingArea.Height / sc - 8); MaxWidth = Math.Max(w, scr.WorkingArea.Width / sc - 8);
            Position = new PixelPoint(Math.Max(scr.WorkingArea.X, Math.Min(Position.X, scr.WorkingArea.Right - (int)(w * sc))), scr.WorkingArea.Y);
        }
        catch (Exception) { /* a headless or unusual host: keep the designed size */ }
    }

    /// <summary>Card content width (card Width 220; the Border adds 12 px padding each side).</summary>
    public const double CardInnerWidth = 220;

    /// <summary>a maintained toggle in a station group is a compact row: a switch light, the caption, the address and symbol.
    /// Same /sim/device on / off bodies as the round card (SimOperator.Body maintained).</summary>
    Control CompactToggle(SimOperatorCard card)
    {
        Func<string?> devState = () => card.DeviceId is not null && _status?.Devices.TryGetValue(card.DeviceId, out var s) == true ? s : null;
        bool Live() => card.Problem is null && card.Enabled && _connected && _status is { Active: true } && devState() is not null;
        var lamp = new Ellipse { Width = 26, Height = 26, StrokeThickness = 2, VerticalAlignment = VerticalAlignment.Center };
        var state = new TextBlock { FontWeight = FontWeight.Bold, FontSize = 12, Width = 34, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(new TextBlock { Text = card.Caption, FontWeight = FontWeight.SemiBold, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        var line = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        line.Inlines!.Add(new Avalonia.Controls.Documents.Run(string.Join(", ", card.Addresses)) { FontFamily = StudioUi.Mono, Foreground = StudioUi.AddrBrush });
        if (card.Symbols.FirstOrDefault(s => s is not null) is { } sym) line.Inlines.Add(new Avalonia.Controls.Documents.Run("  " + sym) { FontWeight = FontWeight.SemiBold });
        text.Children.Add(line);
        var problem = new TextBlock { FontSize = 11.5, Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        text.Children.Add(problem);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*,34") };
        lamp.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(lamp, 0); Grid.SetColumn(text, 1); Grid.SetColumn(state, 2);
        grid.Children.Add(lamp); grid.Children.Add(text); grid.Children.Add(state);
        var row = new Border
        {
            Child = grid, Background = StudioUi.CardBrush, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6), Cursor = new Cursor(StandardCursorType.Hand), Name = "toggle-" + (card.DeviceId ?? card.Index.ToString()),
        };
        ToolTip.SetTip(row, SimOperator.Help(card.Kind) + " Presence toggle: ON = the part is there. A Machine Sim \"part missing\" override forces it OFF for the PLC.");
        row.PointerReleased += async (_, _) => { if (Live()) await Send(card, devState() == "Pressed" ? "off" : "on"); };
        _updaters.Add(() =>
        {
            bool on = devState() == "Pressed";
            lamp.Fill = new SolidColorBrush(Color.Parse(on ? "#2ECC71" : "#2B5F3F"));
            lamp.Stroke = new SolidColorBrush(Color.Parse(on ? "#B8F5CF" : "#16432B"));
            state.Text = on ? "ON" : "OFF";
            row.Opacity = card.Enabled ? 1 : 0.5;
            string? why = card.Problem ?? (!card.Enabled ? "device disabled in the sim" : !_connected ? "not connected to the emulator" : _status is not { Active: true } ? "no sim loaded in the emulator" : devState() is null ? $"the loaded sim has no device {card.DeviceId}: load this sim" : null);
            problem.Text = why ?? ""; problem.IsVisible = why is not null;
        });
        return row;
    }

    /// <summary>Width of one compact read-only indicator card inside a row group.</summary>
    public const double RowCardWidth = 232;

    /// <summary>Compact read-only pilot light or numeric readout for a row group: caption, a small lens or digit box with its
    /// state, the address and symbol, and the read-only note. Same POST /data/read, /sim/outputs and /state reads as the
    /// full card; never sends anything.</summary>
    Control RowIndicator(SimOperatorCard card)
    {
        bool pilot = card.Kind == SimOperator.Pilot;
        var sp = new StackPanel { Spacing = 4 };
        sp.Children.Add(new TextBlock { Text = SimOperator.CardTitle(card.Kind).ToUpperInvariant(), FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = card.Caption, FontSize = 13.5, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, MinHeight = 36 });
        var face = new Grid { Height = 64, HorizontalAlignment = HorizontalAlignment.Center };
        var stateText = new TextBlock { FontWeight = FontWeight.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var mid = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        mid.Children.Add(face); mid.Children.Add(stateText);
        sp.Children.Add(mid);
        for (int i = 0; i < card.Addresses.Count; i++)
        {
            string a = card.Addresses[i].Length == 0 ? "(not picked)" : card.Addresses[i];
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
            line.Inlines!.Add(new Avalonia.Controls.Documents.Run(a) { FontFamily = StudioUi.Mono, Foreground = StudioUi.AddrBrush });
            if (card.Symbols[i] is { } sym) line.Inlines.Add(new Avalonia.Controls.Documents.Run("  " + sym) { FontWeight = FontWeight.SemiBold });
            sp.Children.Add(line);
            if (card.Descriptions[i] is { } desc) sp.Children.Add(new TextBlock { Text = desc, FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        }
        sp.Children.Add(new TextBlock { Text = "read-only, writes nothing", FontSize = 11, Foreground = StudioUi.MutedBrush, HorizontalAlignment = HorizontalAlignment.Center });
        var problem = new TextBlock { FontSize = 11, Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        sp.Children.Add(problem);
        var border = new Border
        {
            Child = sp, Width = RowCardWidth, Background = StudioUi.CardBrush, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6), VerticalAlignment = VerticalAlignment.Stretch,
        };
        ToolTip.SetTip(border, SimOperator.Help(card.Kind));

        if (pilot)
        {
            var bezel = new Ellipse { Width = 58, Height = 58, Fill = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#282F47" : "#C9D1DA")) };
            var lens = new Ellipse { Width = 42, Height = 42, StrokeThickness = 2 };
            var glow = new Ellipse { Width = 64, Height = 64, IsVisible = false };
            face.Width = 64;
            face.Children.Add(glow); face.Children.Add(bezel); face.Children.Add(lens);
            var (on, off) = PilotColors(card.Color ?? "green");
            SimAddr pa = default;
            bool resolved = card.Addresses.Count == 1 && SimAddress.TryResolve(card.Addresses[0], _layout, _table, out pa);
            bool tableBit = resolved && pa.Kind == SimAddrKind.TableBit;
            _updaters.Add(() =>
            {
                bool? v = !resolved || !_connected ? null
                    : tableBit ? (SimOperator.DataValue(_dataValues, card.Addresses[0]) is { } dv ? dv != 0 : null)
                    : SimOperator.PilotValue(pa, _outputs, _stateJson);
                lens.Fill = new SolidColorBrush(v == true ? on : off);
                lens.Stroke = new SolidColorBrush(v == true ? Colors.White : Color.Parse("#20262E"));
                glow.IsVisible = v == true;
                glow.Fill = new SolidColorBrush(Color.FromArgb(90, on.R, on.G, on.B));
                stateText.Text = !resolved ? "" : !_connected ? "" : v is null ? (tableBit || _hasOutputs || _outputs is not null || pa.FlatWord == 0 ? (tableBit ? "no host read" : "") : "no host read") : v.Value ? "ON" : "OFF";
            });
        }
        else
        {
            var (digits, _) = PilotColors(card.Color ?? "amber");
            var num = new TextBlock
            {
                Text = "----", FontFamily = StudioUi.Mono, FontSize = 32, FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(Color.Parse("#3A4250")),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            };
            var box = new Border
            {
                Child = num, Width = 124, Height = 54, Padding = new Thickness(8, 2), CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.Parse("#0B0F14")),
                BorderBrush = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#4A5470" : "#8A94A3")), BorderThickness = new Thickness(3),
                VerticalAlignment = VerticalAlignment.Center,
            };
            face.Children.Add(box);
            stateText.IsVisible = false;
            SimAddr ra = default;
            bool resolved = card.Addresses.Count == 1 && SimAddress.TryResolve(card.Addresses[0], _layout, _table, out ra) && SimOperator.IsReadoutAddress(ra);
            _updaters.Add(() =>
            {
                int? v = resolved && _connected ? SimOperator.DataValue(_dataValues, card.Addresses[0]) : null;
                num.Text = v is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "----";
                num.Foreground = new SolidColorBrush(v is null ? Color.Parse("#3A4250") : digits);
            });
        }

        _updaters.Add(() =>
        {
            if (!pilot)
            {
                int? rv = _connected && card.Addresses.Count == 1 ? SimOperator.DataValue(_dataValues, card.Addresses[0]) : null;
                problem.Text = _connected && rv is null ? "no host read" : "";
            }
            string why = card.Problem ?? (!card.Enabled ? "device disabled in the sim" : !_connected ? "not connected to the emulator" : _status is not { Active: true } ? "no sim loaded in the emulator" : "");
            if (why.Length > 0) problem.Text = why;
            problem.IsVisible = (problem.Text ?? "").Length > 0;
            problem.Foreground = card.Problem is not null ? StudioUi.DangerBrush : StudioUi.MutedBrush;
            sp.Opacity = card.Problem is null && card.Enabled ? 1 : 0.45;
            border.BorderBrush = card.Problem is not null ? StudioUi.DangerBrush : StudioUi.LineBrush;
        });
        return border;
    }

    Control Card(SimOperatorCard card)
    {
        // Operator panel (17 Dec 2026): cosmetic panel items are drawn only and never reach Send().
        if (card.Kind == SimOperator.Cosmetic) return CosmeticCard(card);
        if (SimOperator.IsOptoTouch(card.Kind, card.Style)) return OptoTouchCard(card);
        if (card.Group is not null && card.Kind == SimOperator.Maintained) return CompactToggle(card);
        var sp = new StackPanel { Spacing = 6, Width = 220 };
        // Logic 1.7.5: the header wraps instead of clipping, and the selector switch uses the short label.
        sp.Children.Add(new TextBlock { Text = SimOperator.CardTitle(card.Kind).ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = card.Caption, FontSize = 15, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
        var face = new Grid { Height = 120, HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(face);
        // Logic 1.7.5: a WrapPanel, so 2 to 8 selector positions wrap inside the 220 px card and never overflow it.
        var controls = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = CardInnerWidth };
        sp.Children.Add(controls);
        var stateText = new TextBlock { FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(stateText);
        var addr = new StackPanel { Spacing = 1 };
        for (int i = 0; i < card.Addresses.Count; i++)
        {
            string a = card.Addresses[i].Length == 0 ? "(not picked)" : card.Addresses[i];
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            line.Inlines!.Add(new Avalonia.Controls.Documents.Run(a) { FontFamily = StudioUi.Mono, Foreground = StudioUi.AddrBrush });
            if (card.Symbols[i] is { } sym) line.Inlines.Add(new Avalonia.Controls.Documents.Run("  " + sym) { FontWeight = FontWeight.SemiBold });
            addr.Children.Add(line);
            if (card.Descriptions[i] is { } desc) addr.Children.Add(new TextBlock { Text = desc, FontSize = 11.5, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        }
        sp.Children.Add(addr);
        var written = new TextBlock { FontSize = 11.5, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
        sp.Children.Add(written);
        var problem = new TextBlock { FontSize = 11.5, Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        sp.Children.Add(problem);
        var border = new Border
        {
            Child = sp, Background = StudioUi.CardBrush, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0, 0, 12, 12),
        };

        Func<string?> devState = () => card.DeviceId is not null && _status?.Devices.TryGetValue(card.DeviceId, out var s) == true ? s : null;
        bool roInd = SimOperator.IsReadOnlyIndicator(card.Kind);
        bool Live() => card.Problem is null && card.Enabled && _connected && _status is { Active: true } && (roInd || devState() is not null);
        string Why()
        {
            if (card.Problem is not null) return card.Problem;
            if (!card.Enabled) return "device disabled in the sim";
            if (!_connected) return "not connected to the emulator";
            if (_status is not { Active: true }) return "no sim loaded in the emulator";
            if (!roInd && devState() is null) return $"the loaded sim has no device {card.DeviceId}: load this sim";
            return "";
        }

        switch (card.Kind)
        {
            case SimOperator.Momentary:
            case SimOperator.Maintained:
            {
                var guard = new Ellipse { Width = 104, Height = 104, Fill = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#282F47" : "#C9D1DA")) };
                var cap = new Ellipse { Width = 80, Height = 80, StrokeThickness = 3 };
                var lbl = new TextBlock { FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
                var hit = new Grid { Width = 110, Height = 110, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
                hit.Children.Add(guard); hit.Children.Add(cap); hit.Children.Add(lbl);
                face.Children.Add(hit);
                ToolTip.SetTip(hit, SimOperator.Help(card.Kind));
                if (card.Kind == SimOperator.Momentary)
                {
                    hit.PointerPressed += async (_, e) => { if (!Live()) return; e.Pointer.Capture(hit); await Send(card, "down"); };
                    hit.PointerReleased += async (_, e) => { if (card.DeviceId is not null && _held.Contains(card.DeviceId)) { e.Pointer.Capture(null); await Send(card, "up"); } };
                    hit.PointerCaptureLost += async (_, _) => { if (card.DeviceId is not null && _held.Contains(card.DeviceId)) await Send(card, "up"); };
                }
                else hit.PointerReleased += async (_, _) => { if (Live()) await Send(card, devState() == "Pressed" ? "off" : "on"); };
                _updaters.Add(() =>
                {
                    bool on = devState() == "Pressed";
                    var baseC = Color.Parse(on ? "#1F8A4C" : "#2B5F3F");
                    cap.Fill = new SolidColorBrush(on ? Color.Parse("#2ECC71") : baseC);
                    cap.Stroke = new SolidColorBrush(on ? Color.Parse("#B8F5CF") : Color.Parse("#16432B"));
                    cap.Width = cap.Height = on ? 74 : 80;
                    lbl.Text = card.Kind == SimOperator.Momentary ? (on ? "HELD" : "PRESS") : (on ? "ON" : "OFF");
                });
                break;
            }
            case SimOperator.EStop:
            {
                // E-stop restyle (17 Dec 2026): red mushroom head on a yellow legend plate
                // reading EMERGENCY STOP. Same latching normally closed behavior as before (click to push, Pull out to release).
                face.Height = 126;
                var plate = new Border
                {
                    Width = 104, Height = 112, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.Parse("#F5D400")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#B89A00")), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Top,
                };
                var plateText = new TextBlock
                {
                    Text = "EMERGENCY\nSTOP", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brushes.Black, TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0),
                };
                var shadow = new Ellipse { Width = 86, Height = 86, Fill = new SolidColorBrush(Color.Parse("#5A0F0A")), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2) };
                var head = new Ellipse { Width = 80, Height = 80, StrokeThickness = 3, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8) };
                var gloss = new Ellipse { Width = 26, Height = 12, Fill = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(-18, 0, 0, 66), IsHitTestVisible = false };
                var hit = new Grid { Width = 112, Height = 124, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
                hit.Children.Add(plate); hit.Children.Add(plateText); hit.Children.Add(shadow); hit.Children.Add(head); hit.Children.Add(gloss);
                face.Children.Add(hit);
                ToolTip.SetTip(hit, SimOperator.Help(card.Kind) + " Click to push it in; use Pull out to release it.");
                hit.PointerReleased += async (_, _) => { if (Live() && devState() != "Pressed") await Send(card, "push"); };
                var pull = new Button { Content = "Pull out (release)", Padding = new Thickness(8, 3), Margin = new Thickness(2) };
                pull.Click += async (_, _) => { if (Live()) await Send(card, "pull"); };
                controls.Children.Add(pull);
                _updaters.Add(() =>
                {
                    bool pushed = devState() == "Pressed";
                    head.Fill = new SolidColorBrush(Color.Parse(pushed ? "#8E1B12" : "#D9281C"));
                    head.Stroke = new SolidColorBrush(Color.Parse(pushed ? "#4A0D08" : "#FF7A6E"));
                    head.Width = head.Height = pushed ? 72 : 80;
                    head.Margin = new Thickness(0, 0, 0, pushed ? 4 : 8);
                    shadow.IsVisible = !pushed;
                    gloss.Margin = new Thickness(-18, 0, 0, pushed ? 60 : 66);
                    stateText.Text = devState() is null ? "" : pushed ? "PRESSED / TRIPPED (NC=0)" : "RELEASED (NC=1)";
                    pull.IsEnabled = pushed && Live();
                });
                break;
            }
            case SimOperator.Selector2:
            case SimOperator.Selector3:
            case SimOperator.SelectorN:
            {
                var plate = new Ellipse { Width = 104, Height = 104, Fill = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#282F47" : "#C9D1DA")) };
                var knob = new Border { Width = 26, Height = 92, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(Color.Parse("#1D232B")), BorderBrush = new SolidColorBrush(Color.Parse("#5B6878")), BorderThickness = new Thickness(2) };
                var mark = new Border { Width = 6, Height = 30, CornerRadius = new CornerRadius(3), Background = Brushes.White, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) };
                var rot = new RotateTransform(0);
                var knobGrid = new Grid { Width = 104, Height = 104, RenderTransform = rot, RenderTransformOrigin = RelativePoint.Center };
                knobGrid.Children.Add(knob); knobGrid.Children.Add(mark);
                face.Children.Add(plate); face.Children.Add(knobGrid);
                ToolTip.SetTip(face, SimOperator.Help(card.Kind));
                var buttons = new List<Avalonia.Controls.Primitives.ToggleButton>();
                foreach (var pos in card.Positions)
                {
                    // Content is a TextBlock, not a string: a string Content treats "_" as an access key, so SEL_BIT_1 showed as SELBIT_1.
                    var tb = new Avalonia.Controls.Primitives.ToggleButton
                    {
                        Content = new TextBlock { Text = pos, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis },
                        Padding = new Thickness(8, 3), MinWidth = 58, MaxWidth = CardInnerWidth - 4, Margin = new Thickness(2),
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                    };
                    ToolTip.SetTip(tb, pos);
                    string p = pos;
                    tb.Click += async (_, _) => { if (Live()) await Send(card, "select", p); };
                    buttons.Add(tb); controls.Children.Add(tb);
                }
                // 2: -45/45, 3: -45/0/45, more: spread evenly from -60 to 60 (configurable selector switch).
                int np = card.Positions.Count;
                double[] angles = np == 3 ? new[] { -45.0, 0, 45 } : np <= 2 ? new[] { -45.0, 45 } : Enumerable.Range(0, np).Select(i => -60.0 + 120.0 * i / (np - 1)).ToArray();
                _updaters.Add(() =>
                {
                    int k = card.Positions.ToList().IndexOf(devState() ?? "");
                    rot.Angle = k >= 0 && k < angles.Length ? angles[k] : 0;
                    for (int i = 0; i < buttons.Count; i++) { buttons[i].IsChecked = i == k; buttons[i].IsEnabled = Live(); }
                });
                break;
            }
            case SimOperator.Pilot:
            {
                var bezel = new Ellipse { Width = 92, Height = 92, Fill = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#282F47" : "#C9D1DA")) };
                var lens = new Ellipse { Width = 66, Height = 66, StrokeThickness = 2 };
                var glow = new Ellipse { Width = 104, Height = 104, IsVisible = false };
                face.Children.Add(glow); face.Children.Add(bezel); face.Children.Add(lens);
                ToolTip.SetTip(face, SimOperator.Help(card.Kind));
                var (on, off) = PilotColors(card.Color ?? "green");
                SimAddr pa = default;
                bool resolved = card.Addresses.Count == 1 && SimAddress.TryResolve(card.Addresses[0], _layout, _table, out pa);
                // A B: pilot is read with POST /data/read; an O: pilot keeps the existing /sim/outputs and /state reads.
                bool tableBit = resolved && pa.Kind == SimAddrKind.TableBit;
                _updaters.Add(() =>
                {
                    bool? v = !resolved || !_connected ? null
                        : tableBit ? (SimOperator.DataValue(_dataValues, card.Addresses[0]) is { } dv ? dv != 0 : null)
                        : SimOperator.PilotValue(pa, _outputs, _stateJson);
                    lens.Fill = new SolidColorBrush(v == true ? on : off);
                    lens.Stroke = new SolidColorBrush(v == true ? Colors.White : Color.Parse("#20262E"));
                    glow.IsVisible = v == true;
                    glow.Fill = new SolidColorBrush(Color.FromArgb(90, on.R, on.G, on.B));
                    // When /sim/outputs exists, never show "no host read". On older hosts, expansion bits stay unread.
                    stateText.Text = !resolved ? "" : !_connected ? "" : v is null ? (tableBit || _hasOutputs || _outputs is not null || pa.FlatWord == 0 ? (tableBit ? "no host read" : "") : "no host read") : v.Value ? "ON" : "OFF";
                });
                break;
            }
            case SimOperator.Readout:
            {
                // Industrial numeric display: dark recessed box, bright monospace digits.
                var (digits, _) = PilotColors(card.Color ?? "amber");
                var num = new TextBlock
                {
                    Text = "----", FontFamily = StudioUi.Mono, FontSize = 40, FontWeight = FontWeight.Bold,
                    Foreground = new SolidColorBrush(Color.Parse("#3A4250")),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                };
                var box = new Border
                {
                    Child = num, Width = 150, Height = 66, Padding = new Thickness(10, 2), CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(Color.Parse("#0B0F14")),
                    BorderBrush = new SolidColorBrush(Color.Parse(StudioUi.IsDark ? "#4A5470" : "#8A94A3")), BorderThickness = new Thickness(3),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                face.Children.Add(box);
                ToolTip.SetTip(face, SimOperator.Help(card.Kind));
                SimAddr ra = default;
                bool resolved = card.Addresses.Count == 1 && SimAddress.TryResolve(card.Addresses[0], _layout, _table, out ra) && SimOperator.IsReadoutAddress(ra);
                _updaters.Add(() =>
                {
                    int? v = resolved && _connected ? SimOperator.DataValue(_dataValues, card.Addresses[0]) : null;
                    num.Text = v is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "----";
                    num.Foreground = new SolidColorBrush(v is null ? Color.Parse("#3A4250") : digits);
                });
                break;
            }
        }

        _updaters.Add(() =>
        {
            bool live = Live();
            string? s = devState();
            if (card.Kind == SimOperator.Readout)
            {
                int? rv = _connected && card.Addresses.Count == 1 ? SimOperator.DataValue(_dataValues, card.Addresses[0]) : null;
                stateText.Text = _connected && rv is null ? "no host read" : "";
            }
            else if (card.Kind != SimOperator.Pilot && card.Kind != SimOperator.EStop) stateText.Text = s ?? "";
            if (card.Device is { } d && SimOperator.Written(d, s) is { } bits && bits.Count == card.Addresses.Count)
                written.Text = "sim writes " + string.Join(", ", card.Addresses.Select((a, i) => $"{a} = {(bits[i] ? 1 : 0)}"));
            else written.Text = roInd ? "read-only, writes nothing" : "";
            string why = live ? "" : Why();
            problem.Text = why; problem.IsVisible = why.Length > 0;
            problem.Foreground = card.Problem is not null ? StudioUi.DangerBrush : StudioUi.MutedBrush;
            face.Opacity = controls.Opacity = live || roInd ? 1 : 0.45;
            border.BorderBrush = card.Problem is not null ? StudioUi.DangerBrush : StudioUi.LineBrush;
        });
        return border;
    }

    static (Color On, Color Off) PilotColors(string c) => c switch
    {
        "red" => (Color.Parse("#FF3B30"), Color.Parse("#4A1714")),
        "amber" => (Color.Parse("#FFB020"), Color.Parse("#4A3510")),
        "white" => (Color.Parse("#F4F6F8"), Color.Parse("#3A3F45")),
        "blue" => (Color.Parse("#3D8BFF"), Color.Parse("#142846")),
        _ => (Color.Parse("#2ECC71"), Color.Parse("#173A26")),
    };

    void BuildHmiCards()
    {
        var buttons = _doc.HmiButtons ?? new();
        var whitelist = _doc.HmiWhitelist ?? new();
        // Logic 1.7.4: HMI controls belong in the HMI, so a whitelist with no buttons shows nothing here.
        if (buttons.Count == 0) return;
        var head = new StackPanel { Spacing = 4, Width = 460, Margin = new Thickness(4, 8, 4, 4) };
        head.Children.Add(new TextBlock
        {
            Text = HmiSimulation.GroupLabel,
            FontSize = 16,
            FontWeight = FontWeight.Bold,
        });
        head.Children.Add(new TextBlock
        {
            Text = HmiSimulation.WriteNote,
            FontSize = 11.5,
            Foreground = StudioUi.MutedBrush,
            TextWrapping = TextWrapping.Wrap,
        });
        string list = whitelist.Count == 0
            ? "Whitelist is empty: every HMI simulation write is refused."
            : "Whitelist: " + string.Join(", ", whitelist);
        head.Children.Add(new TextBlock
        {
            Text = list,
            FontSize = 11.5,
            FontFamily = StudioUi.Mono,
            TextWrapping = TextWrapping.Wrap,
        });
        _cards.Children.Add(new Border
        {
            Child = head,
            Background = StudioUi.CardBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10),
            Margin = new Thickness(4),
        });
        foreach (var b in buttons) _cards.Children.Add(HmiCard(b, whitelist));
    }

    Control HmiCard(SimHmiButton button, IReadOnlyList<string> whitelist)
    {
        var sp = new StackPanel { Spacing = 6, Width = 220 };
        sp.Children.Add(new TextBlock
        {
            Text = HmiSimulation.GroupLabel.ToUpperInvariant(),
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioUi.MutedBrush,
        });
        sp.Children.Add(new TextBlock
        {
            Text = button.Label,
            FontSize = 15,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap,
        });
        var addr = new TextBlock
        {
            Text = button.Address,
            FontFamily = StudioUi.Mono,
            FontSize = 12,
            Foreground = StudioUi.AddrBrush,
            TextWrapping = TextWrapping.Wrap,
        };
        sp.Children.Add(addr);
        if (!string.IsNullOrWhiteSpace(button.Flag))
            sp.Children.Add(new TextBlock { Text = button.Flag, FontSize = 11.5, Foreground = StudioUi.MutedBrush });
        var written = new TextBlock { FontSize = 11.5, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
        var problem = new TextBlock { FontSize = 11.5, Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        bool allowed = HmiSimulation.Allows(whitelist, button.Address);
        var onBtn = new Button { Content = "Set " + button.Value, Padding = new Thickness(10, 4), Margin = new Thickness(0, 4, 4, 0) };
        var offBtn = new Button { Content = "Set 0", Padding = new Thickness(10, 4), Margin = new Thickness(0, 4, 0, 0) };
        onBtn.Click += async (_, _) => await WriteHmi(button.Address, button.Value, written, problem);
        offBtn.Click += async (_, _) => await WriteHmi(button.Address, 0, written, problem);
        ToolTip.SetTip(onBtn, HmiSimulation.WriteNote);
        ToolTip.SetTip(offBtn, HmiSimulation.WriteNote);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        row.Children.Add(onBtn);
        row.Children.Add(offBtn);
        sp.Children.Add(row);
        sp.Children.Add(written);
        sp.Children.Add(problem);
        var border = new Border
        {
            Child = sp, Background = StudioUi.CardBrush, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10), Margin = new Thickness(4),
        };
        _updaters.Add(() =>
        {
            bool live = _connected && _client is not null && !_isDirty();
            string why = !allowed ? (button.Address + " is not on the HMI simulation whitelist")
                : !_connected ? "connect to the emulator admin port first"
                : _isDirty() ? "save the sim file first"
                : "";
            problem.Text = why; problem.IsVisible = why.Length > 0;
            onBtn.IsEnabled = offBtn.IsEnabled = live && allowed;
            border.Opacity = live && allowed ? 1 : 0.7;
        });
        return border;
    }

    async Task WriteHmi(string address, int value, TextBlock written, TextBlock problem)
    {
        if (_client is null) return;
        try
        {
            var (code, body) = await _client.HmiWrite(address, value);
            bool ok = code is >= 200 and < 300 && (body.Length == 0 || !body.Contains("\"ok\":false"));
            written.Text = (ok ? "HMI simulation wrote " : "HMI simulation refused ") + address + " = " + value
                + (body.Length > 0 && body.Length < 300 ? "  " + body : "");
            problem.Text = ok ? "" : body;
            problem.IsVisible = !ok;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            problem.Text = ex.Message; problem.IsVisible = true;
        }
    }

    // ---------------------------------------------------------------- Operator panel: OptoTouch and cosmetic items (17 Dec 2026)

    static Border NoPlcIoBadge() => new()
    {
        Child = new TextBlock { Text = SimOperator.NoPlcIo, FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
        Background = new SolidColorBrush(Color.Parse("#6B7280")), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1),
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    static Border PanelCard(Control content, string name) => new()
    {
        Child = content, Background = StudioUi.CardBrush, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0, 0, 12, 12), Name = name,
    };

    /// <summary>Cosmetic panel items drawn from the panel photos: CONTROL POWER ON, a small RESET legend label and the
    /// Schneider reader. No device, no address, no event handler that sends: they never call Send() or any HTTP endpoint.</summary>
    Control CosmeticCard(SimOperatorCard card)
    {
        var sp = new StackPanel { Spacing = 6, Width = 220 };
        sp.Children.Add(new TextBlock { Text = "PANEL ITEM (COSMETIC)", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush });
        sp.Children.Add(new TextBlock { Text = card.Caption, FontSize = 15, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
        var face = new Grid { Height = 150, HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(face);
        var note = new TextBlock { FontSize = 11.5, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
        switch (card.Style)
        {
            case SimOperator.StyleControlPower:
            {
                var legend = new Border
                {
                    Width = 120, Height = 44, Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.Parse("#9CA3AF")), BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = "CONTROL\nPOWER ON", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Black, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                var bezel = new Ellipse { Width = 84, Height = 84, Fill = new SolidColorBrush(Color.Parse("#C7CCD1")), Stroke = new SolidColorBrush(Color.Parse("#8A9099")), StrokeThickness = 3, VerticalAlignment = VerticalAlignment.Bottom };
                var cap = new Ellipse { Width = 62, Height = 62, Fill = new SolidColorBrush(Color.Parse("#F3EFE2")), Stroke = new SolidColorBrush(Color.Parse("#D6D0BE")), StrokeThickness = 2, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 11) };
                face.Children.Add(legend); face.Children.Add(bezel); face.Children.Add(cap);
                note.Text = "Round white pushbutton with chrome bezel. Drawn only.";
                break;
            }
            case SimOperator.StyleSafetyModule:
            {
                var body = new Border
                {
                    Width = 190, Height = 120, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.Parse("#3B3F45")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#23262B")), BorderThickness = new Thickness(2),
                };
                var g = new Grid { Width = 186, Height = 116 };
                var leds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                for (int c = 0; c < 2; c++)
                {
                    var col = new StackPanel { Spacing = 3 };
                    for (int k = 0; k < 6; k++)
                        col.Children.Add(new Border { Width = 7, Height = 9, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(Color.Parse("#FF2A1A")) });
                    leds.Children.Add(col);
                }
                var window = new Border { Width = 40, Height = 78, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.Parse("#1A1C20")), BorderBrush = new SolidColorBrush(Color.Parse("#5B6169")), BorderThickness = new Thickness(1), Child = leds, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var reset = new TextBlock { Text = "RESET", FontSize = 9, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#C9CDD3")), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 10, 8) };
                var brand = new TextBlock { Text = "Schneider\nElectric", FontSize = 8.5, Foreground = new SolidColorBrush(Color.Parse("#C9CDD3")), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 8) };
                g.Children.Add(window); g.Children.Add(reset); g.Children.Add(brand);
                body.Child = g;
                face.Children.Add(body);
                note.Text = "Schneider Electric reader with lit red LEDs. Drawn only.";
                break;
            }
            default:
            {
                var legend = new Border
                {
                    MinWidth = 90, Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.Parse("#9CA3AF")), BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 4), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = card.Caption, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Black, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                };
                face.Height = 70;
                face.Children.Add(legend);
                note.Text = "Legend plate. Drawn only.";
                break;
            }
        }
        sp.Children.Add(note);
        sp.Children.Add(NoPlcIoBadge());
        if (card.Problem is { } p) sp.Children.Add(new TextBlock { Text = p, FontSize = 11.5, Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap });
        ToolTip.SetTip(face, SimOperator.Help(SimOperator.Cosmetic));
        return PanelCard(sp, "cosmetic-" + card.Index);
    }

    /// <summary>The single Banner OptoTouch START pad (panel photo): black hooded housing, recessed black touch pad,
    /// small red LED on the left inner block (dim red idle, bright red while touched). Momentary: press and hold with the mouse or
    /// hold [Space]; same /sim/device momentary bodies and hold renew as the round momentary button.</summary>
    Control OptoTouchCard(SimOperatorCard card)
    {
        Func<string?> devState = () => card.DeviceId is not null && _status?.Devices.TryGetValue(card.DeviceId, out var s) == true ? s : null;
        bool Live() => card.Problem is null && card.Enabled && _connected && _status is { Active: true } && devState() is not null;
        var sp = new StackPanel { Spacing = 6, Width = 220 };
        sp.Children.Add(new TextBlock { Text = "BANNER OPTOTOUCH START (MOMENTARY)", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(new TextBlock { Text = card.Caption, FontSize = 15, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });

        var hood = new Border
        {
            Width = 170, Height = 112, CornerRadius = new CornerRadius(10, 10, 6, 6), Background = new SolidColorBrush(Color.Parse("#15171A")),
            BorderBrush = new SolidColorBrush(Color.Parse("#3A3D42")), BorderThickness = new Thickness(2), Padding = new Thickness(8, 14, 8, 8),
        };
        var cavity = new Border { CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.Parse("#0A0B0C")), BorderBrush = new SolidColorBrush(Color.Parse("#2A2D31")), BorderThickness = new Thickness(1) };
        var inner = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*"), Margin = new Thickness(4) };
        var leftBlock = new Border { Background = new SolidColorBrush(Color.Parse("#1C1E22")), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 4, 0) };
        var led = new Ellipse { Width = 9, Height = 9, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0) };
        leftBlock.Child = led;
        var pad = new Border { Background = new SolidColorBrush(Color.Parse("#050505")), BorderBrush = new SolidColorBrush(Color.Parse("#26292D")), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(3) };
        var padText = new TextBlock { Text = "START", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#6B7280")), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        pad.Child = padText;
        Grid.SetColumn(leftBlock, 0); Grid.SetColumn(pad, 1);
        inner.Children.Add(leftBlock); inner.Children.Add(pad);
        cavity.Child = inner;
        hood.Child = cavity;
        var hit = new Grid { Width = 176, Height = 116, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), HorizontalAlignment = HorizontalAlignment.Center };
        hit.Children.Add(hood);
        sp.Children.Add(hit);
        ToolTip.SetTip(hit, "Banner OptoTouch START: press and hold on the pad, or hold [Space]. The input is on while you hold it and off when you let go.");
        hit.PointerPressed += async (_, e) => { if (!Live()) return; e.Pointer.Capture(hit); _optoMouse = card; await Send(card, "down"); };
        hit.PointerReleased += async (_, e) => { e.Pointer.Capture(null); await OptoRelease(card); };
        hit.PointerCaptureLost += async (_, _) => await OptoRelease(card);

        var keyHint = new TextBlock { Text = "Mouse: press and hold the pad.   Keyboard: hold [Space].", FontSize = 11.5, Foreground = StudioUi.MutedBrush, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        sp.Children.Add(keyHint);
        var stateText = new TextBlock { FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(stateText);
        var addr = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        for (int i = 0; i < card.Addresses.Count; i++)
        {
            if (i > 0) addr.Inlines!.Add(new Avalonia.Controls.Documents.Run(", "));
            addr.Inlines!.Add(new Avalonia.Controls.Documents.Run(card.Addresses[i].Length == 0 ? "(not picked)" : card.Addresses[i]) { FontFamily = StudioUi.Mono, Foreground = StudioUi.AddrBrush });
            if (card.Symbols[i] is { } sym) addr.Inlines!.Add(new Avalonia.Controls.Documents.Run("  " + sym) { FontWeight = FontWeight.SemiBold });
        }
        sp.Children.Add(addr);
        var written = new TextBlock { FontSize = 11.5, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
        sp.Children.Add(written);
        var problem = new TextBlock { FontSize = 11.5, Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        sp.Children.Add(problem);

        _optoCard = card;
        if (!_optoKeysHooked)
        {
            _optoKeysHooked = true;
            AddHandler(KeyDownEvent, OptoKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, OptoKeyUp, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }
        _updaters.Add(() =>
        {
            bool live = Live();
            bool on = devState() == "Pressed";
            bool touched = on || (card.DeviceId is not null && _held.Contains(card.DeviceId));
            led.Fill = new SolidColorBrush(Color.Parse(touched ? "#FF1A0D" : "#5A120C"));
            led.Stroke = new SolidColorBrush(Color.Parse(touched ? "#FFB3AC" : "#2A0A07"));
            led.StrokeThickness = touched ? 2 : 1;
            pad.Background = new SolidColorBrush(Color.Parse(touched ? "#1A1A1A" : "#050505"));
            stateText.Text = !live ? "" : touched ? "HELD (START on)" : "READY (press and hold)";
            if (card.Device is { } d && SimOperator.Written(d, devState()) is { } bits && bits.Count == card.Addresses.Count)
                written.Text = "sim writes " + string.Join(", ", card.Addresses.Select((a, i) => $"{a} = {(bits[i] ? 1 : 0)}"));
            else written.Text = "";
            string why = live ? "" : card.Problem ?? (!card.Enabled ? "device disabled in the sim" : !_connected ? "not connected to the emulator" : _status is not { Active: true } ? "no sim loaded in the emulator" : $"the loaded sim has no device {card.DeviceId}: load this sim");
            problem.Text = why; problem.IsVisible = why.Length > 0;
            hit.Opacity = live ? 1 : 0.45;
        });
        return PanelCard(sp, "optotouch-" + (card.DeviceId ?? card.Index.ToString()));
    }

    SimOperatorCard? _optoCard, _optoMouse;
    bool _optoKey, _optoKeysHooked;

    async Task OptoRelease(SimOperatorCard card)
    {
        if (_optoMouse == card) _optoMouse = null;
        if (_optoKey) return;   // still held with [Space]
        if (card.DeviceId is not null && _held.Contains(card.DeviceId)) await Send(card, "up");
    }

    static bool TypingInText(object? src) => src is TextBox || (src is Visual v && v.GetSelfAndVisualAncestors().Any(a => a is TextBox or NumericUpDown));

    async void OptoKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || _optoCard is not { } card || TypingInText(e.Source)) return;
        e.Handled = true;
        if (_optoKey) return;   // key repeat: already held
        bool live = card.Problem is null && card.Enabled && _connected && _status is { Active: true } && card.DeviceId is not null && _status.Devices.ContainsKey(card.DeviceId);
        if (!live) return;
        _optoKey = true;
        await Send(card, "down");
    }

    async void OptoKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !_optoKey || _optoCard is not { } card) return;
        e.Handled = true;
        _optoKey = false;
        if (_optoMouse is not null) return;   // still held with the mouse
        if (card.DeviceId is not null && _held.Contains(card.DeviceId)) await Send(card, "up");
    }
}
