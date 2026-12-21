// Copyright (c) Bartlow Enterprises. All rights reserved.
// Avalonia status / faceplate for the loopback ML1100 emulator. No new PCCC features.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.Core;
using Studio500.Core.Studio;
using Studio500.Desktop;
using Studio500Emulator;

namespace Studio500Emulator.Ui;

sealed class StatusWindow : Window
{
    readonly EmulatorHost _host;
    readonly DispatcherTimer _timer;
    /// <summary>Emulator 1.1.5: the shared Studio 500 2x2 running-status indicator. Animating green in RUN, dim in PROG /
    /// stopped, gray on a major fault. Its own 250 ms timer stops when the window closes.</summary>
    public RunningStatusBadge RunBadge { get; } = new(RunningStatusIndicator.Default) { What = "Studio 500 Emulator", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 12, 0) };
    readonly ComboBox _mode = new() { MinWidth = 200 };
    readonly ToggleSwitch _comms = new() { OnContent = "Online", OffContent = "Offline", IsChecked = true };
    readonly TextBlock _modeValue = Field(), _program = Field(), _processor = Field(),
        _endpoint = Field(), _scan = Field(), _fault = Field(), _forces = Field(),
        _commsLine = Field(), _uptime = Field(), _lastWrite = Field(), _serialSource = Field(), _badge = new();
    readonly TextBox _serialBox = new() { MinWidth = 96, FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"), FontSize = 13, Padding = new Thickness(4, 2), MaxLength = 10 };
    readonly Button _serialSet = new() { Content = "Set", Padding = new Thickness(8, 2), Margin = new Thickness(6, 0, 0, 0) };
    readonly Led _run = new("RUN", Color.Parse("#2ECC71")),
        _faultLed = new("FAULT", Color.Parse("#E74C3C")),
        _forceLed = new("FORCE", Color.Parse("#F5A623")),
        _commLed = new("COMM", Color.Parse("#4DA3FF"));
    readonly LedBar _inputs = new("I:0"), _outputs = new("O:0");
    readonly IoModulesPanel _ioPanel;
    internal IoModulesPanel IoPanelForCheck => _ioPanel;
    readonly TextBlock _titleMode = new() { FontSize = 13, FontWeight = FontWeight.SemiBold };
    // Emulator 1.1.6: the loaded program, prominent in the header.
    readonly TextBlock _loadedProgram = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    internal string LoadedProgramForCheck => _loadedProgram.Text ?? "";

    // Emulator 1.1.6: Expand / Condense. Condensed keeps the header (2x2 indicator, loaded program, mode
    // line) and the Mode (keyswitch) and Comms controls in a slim window; Expanded shows everything. The window stays
    // on screen in both (never hidden or minimized by this).
    public const double CondensedHeight = 250, CondensedMinHeight = 200, ExpandedMinHeight = 600;
    readonly Button _sizeToggle = new() { Content = "Condense", Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 2, 0, 0) };
    readonly List<Control> _fullOnly = new();
    double _expandedHeight = 720;
    public bool IsCondensed { get; private set; }
    public static string ToggleText(bool condensed) => condensed ? "Expand" : "Condense";

    /// <summary>Box check (Emulator 1.1.6): STUDIO500_EMU_VIEW_CHECK=OUTDIR writes emu-view-check.txt (loaded program in
    /// the header and title, centered on the screen, Condense / Expand keeps the window shown) and closes the window.</summary>
    async System.Threading.Tasks.Task RunViewCheck(string dir)
    {
        var lines = new List<string>(); int pass = 0, fail = 0;
        void C(string l, bool ok, string d = "") { if (ok) pass++; else fail++; lines.Add((ok ? "PASS " : "FAIL ") + l + (d.Length > 0 ? "  [" + d + "]" : "")); }
        async System.Threading.Tasks.Task Settle(int ms = 600) { await System.Threading.Tasks.Task.Delay(ms); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
        try
        {
            await Settle(1200);
            var prog = _host.LoadedProgramText();
            C("header shows the loaded program", LoadedProgramForCheck == "Program: " + prog && prog != EmulatorRevision.NoProgramText, LoadedProgramForCheck);
            C("title bar names the loaded program", (Title ?? "").Contains(prog, StringComparison.Ordinal), Title ?? "");
            var scr = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (scr is not null)
            {
                var want = Studio500.Desktop.WindowCentering.CenteredPosition(scr.WorkingArea, new PixelSize((int)Math.Ceiling((FrameSize ?? ClientSize).Width * RenderScaling), (int)Math.Ceiling((FrameSize ?? ClientSize).Height * RenderScaling)));
                C("window opened centered on the screen (within 40 px)", Math.Abs(Position.X - want.X) <= 40 && Math.Abs(Position.Y - want.Y) <= 40, $"at {Position.X},{Position.Y} want {want.X},{want.Y} work {scr.WorkingArea}");
            }
            C("starts expanded with a Condense button", !IsCondensed && (_sizeToggle.Content as string) == "Condense");
            _sizeToggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); await Settle();
            C("Condense: slim window, faceplate and details hidden, header and Mode / Comms kept, still shown", IsCondensed && Height <= CondensedHeight + 1 && _fullOnly.All(c => !c.IsVisible) && _mode.IsEffectivelyVisible && _loadedProgram.IsEffectivelyVisible && RunBadge.IsEffectivelyVisible && IsVisible && WindowState != WindowState.Minimized, $"height {Height}");
            RenderToFile(System.IO.Path.Combine(dir, "emu-condensed.png"));
            _sizeToggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); await Settle();
            C("Expand: full view back (faceplate and details), still shown", !IsCondensed && Height >= ExpandedMinHeight && _fullOnly.All(c => c.IsVisible) && IsVisible && WindowState != WindowState.Minimized, $"height {Height}");
            RenderToFile(System.IO.Path.Combine(dir, "emu-expanded.png"));
            var slots = _host.IoSlots();
            C("I/O panel shows every configured slot with its catalog", _ioPanel.SlotCount == slots.Count && slots.All(x => _ioPanel.SlotHeaders.Any(h => h.EndsWith(x.Catalog, StringComparison.Ordinal))), string.Join("; ", _ioPanel.SlotHeaders));
            var firstIn = slots.Where(x => !x.Embedded).SelectMany(x => x.Inputs).FirstOrDefault(x => x.Kind == "Discrete");
            if (firstIn is not null)
            {
                int bit = Enumerable.Range(0, 16).First(b => (firstIn.PointMask & (1 << b)) != 0);
                _host.SetSimInput(firstIn.Slot, firstIn.WordInSlot, bit, true, null);
                await Settle(500);
                var after = _host.IoSlots().SelectMany(x => x.Inputs).First(x => x.Address == firstIn.Address);
                C("an expansion input point can be set and shows in the panel", ((after.Value >> bit) & 1) == 1, firstIn.Address + "/" + bit);
                _host.SetSimInput(firstIn.Slot, firstIn.WordInSlot, bit, false, null);
            }
            var snap = _host.TakeSnapshot();
            C("Serial row shows this instance's serial, not the bench serial, and names the source",
                !string.IsNullOrEmpty(snap.Serial) && snap.Serial != "404F03C6" && !string.IsNullOrEmpty(snap.SerialSource)
                && (_serialBox.Text ?? "") == snap.Serial, snap.Serial + " " + snap.SerialSource);
            RenderToFile(System.IO.Path.Combine(dir, "emu-io-modules.png"));
        }
        catch (Exception ex) { C("view check ran", false, ex.Message); }
        lines.Add($"emulator view check: {pass} PASS, {fail} FAIL");
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, "emu-view-check.txt"), lines);
        Close();
    }

    void RenderToFile(string path)
    {
        try
        {
            var sz = new PixelSize(Math.Max(1, (int)Bounds.Width), Math.Max(1, (int)Bounds.Height));
            using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(sz);
            bmp.Render(this);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            bmp.Save(path);
        }
        catch { }
    }

    public void SetCondensed(bool condensed)
    {
        if (condensed == IsCondensed) return;
        if (condensed) _expandedHeight = Height > CondensedHeight ? Height : 720;
        IsCondensed = condensed;
        foreach (var c in _fullOnly) c.IsVisible = !condensed;
        MinHeight = condensed ? CondensedMinHeight : ExpandedMinHeight;
        Height = condensed ? CondensedHeight : Math.Max(_expandedHeight, ExpandedMinHeight);
        _sizeToggle.Content = ToggleText(condensed);
        ToolTip.SetTip(_sizeToggle, condensed ? "Show the full Emulator window" : "Show a slim status bar (indicator, program, mode, keyswitch)");
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
    }
    bool _syncing;
    long _seenPackets;
    int _commGlow;

    static readonly (string Label, EmulatorHost.FaceplateMode Mode)[] Modes =
    {
        ("Program", EmulatorHost.FaceplateMode.Program),
        ("Remote Program", EmulatorHost.FaceplateMode.RemoteProgram),
        ("Run", EmulatorHost.FaceplateMode.Run),
        ("Remote Run", EmulatorHost.FaceplateMode.RemoteRun),
        ("Remote Test Continuous", EmulatorHost.FaceplateMode.TestContinuous),
        ("Remote Test Single Scan", EmulatorHost.FaceplateMode.TestSingleScan),
        ("Fault", EmulatorHost.FaceplateMode.Fault),
    };

    /// <summary>Loaded processor family, for Help > Contents.</summary>
    public string ModelName => _host.ModelName;

    public StatusWindow(EmulatorHost host)
    {
        _host = host;
        _ioPanel = new IoModulesPanel(host);
        Title = StudioProduct.Title(StudioProduct.AppEmulator);
        FontFamily = StudioUi.Sans;
        Width = 540;
        Height = 720;
        MinWidth = 480;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Environment.GetEnvironmentVariable("STUDIO500_EMU_VIEW_CHECK") is { Length: > 0 } viewCheck) Opened += async (_, _) => await RunViewCheck(viewCheck);
        FontFamily = new FontFamily("Inter, IBM Plex Sans, Noto Sans, sans-serif");
        FontSize = 13;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        StudioUi.Changed += () => { Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; };

        foreach (var (label, mode) in Modes)
            _mode.Items.Add(new ComboBoxItem { Content = label, Tag = mode });

        _mode.SelectionChanged += (_, _) =>
        {
            if (_syncing) return;
            if (_mode.SelectedItem is ComboBoxItem { Tag: EmulatorHost.FaceplateMode m })
                _host.SetProcessorMode(m);
        };
        _comms.IsCheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            _host.SetCommsOnline(_comms.IsChecked == true);
        };

        var menu = BuildMenu();
        menu.MinHeight = 30;
        menu.Margin = new Thickness(4, 0, 4, 0);
        var root = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);
        root.Children.Add(BuildBody());
        Content = root;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => Refresh();
        Opened += (_, _) => { _timer.Start(); Refresh(); };
        Closed += (_, _) => _timer.Stop();
        KeyDown += (_, e) => { if (e.Key == Key.F1) { HelpWindows.ShowContents(this); e.Handled = true; } };
    }

    Menu BuildMenu()
    {
        var menu = new Menu();
        var file = new MenuItem { Header = "_File" };
        file.Items.Add(Item("_Copy status", CopyStatus));
        file.Items.Add(new Separator());
        file.Items.Add(Item("_Quit", Close));
        var view = new MenuItem { Header = "_View" };
        view.Items.Add(Item("View _Log…", () => { var w = new LogWindow(); w.Show(this); }));
        var top = new MenuItem { Header = "_Always on top" };
        top.Click += (_, _) =>
        {
            Topmost = !Topmost;
            top.Header = Topmost ? "_Always on top  ✓" : "_Always on top";
        };
        view.Items.Add(top);
        var theme = new MenuItem { Header = "_Theme" };
        theme.Items.Add(Item("_Light", () => StudioUi.Set(ThemeVariant.Light)));
        theme.Items.Add(Item("_Dark", () => StudioUi.Set(ThemeVariant.Dark)));
        theme.Items.Add(Item("_System", () => StudioUi.Set(ThemeVariant.Default)));
        view.Items.Add(theme);
        var help = new MenuItem { Header = "_Help" };
        help.Items.Add(Item("_Contents", () => HelpWindows.ShowContents(this)));
        help.Items.Add(Item("_Keyboard Shortcuts", () => HelpWindows.ShowShortcuts(this)));
        help.Items.Add(new Separator());
        help.Items.Add(Item("_About " + StudioProduct.Title(StudioProduct.AppEmulator) + "...", () => HelpWindows.ShowAbout(this)));
        menu.Items.Add(file);
        menu.Items.Add(view);
        menu.Items.Add(help);
        return menu;
    }

    static MenuItem Item(string header, Action act) { var i = new MenuItem { Header = header }; i.Click += (_, _) => act(); return i; }

    Control BuildBody()
    {
        var header = new DockPanel { Margin = new Thickness(16, 12, 16, 8) };
        var title = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = StudioProduct.Title(StudioProduct.AppEmulator), FontSize = 20, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = EmulatorRevision.VersionLine(), Opacity = 0.7, FontSize = 12 },
                _loadedProgram,
                _titleMode
            }
        };
        _badge.Text = "Not a real PLC";
        _badge.Padding = new Thickness(8, 4, 8, 4);
        _badge.FontSize = 11;
        _badge.FontWeight = FontWeight.SemiBold;
        _badge.Foreground = StudioUi.OnNavyBrush;
        var badgeBorder = new Border
        {
            Background = StudioUi.TitleBarBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Top,
            Child = _badge,
            Margin = new Thickness(8, 2, 0, 0)
        };
        DockPanel.SetDock(badgeBorder, Dock.Right);
        header.Children.Add(badgeBorder);
        _sizeToggle.Click += (_, _) => SetCondensed(!IsCondensed);
        ToolTip.SetTip(_sizeToggle, "Show a slim status bar (indicator, program, mode, keyswitch)");
        DockPanel.SetDock(_sizeToggle, Dock.Right);
        header.Children.Add(_sizeToggle);
        DockPanel.SetDock(RunBadge, Dock.Left);
        header.Children.Add(RunBadge);
        header.Children.Add(title);

        var leds = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 12),
            Children = { _run, _faultLed, _forceLed, _commLed }
        };

        var io = new StackPanel { Spacing = 6, Margin = new Thickness(12, 0, 12, 12), Children = { _inputs, _outputs } };

        var controls = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,8,*,12,Auto,8,Auto"),
            Margin = new Thickness(16, 0, 16, 12)
        };
        controls.Children.Add(LabelCell("Mode", 0));
        Grid.SetColumn(_mode, 2);
        controls.Children.Add(_mode);
        var commsLbl = new TextBlock { Text = "Comms", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
        Grid.SetColumn(commsLbl, 4);
        controls.Children.Add(commsLbl);
        Grid.SetColumn(_comms, 6);
        controls.Children.Add(_comms);

        var lastWrap = new StackPanel { Margin = new Thickness(16, 0, 16, 12), Spacing = 2 };
        lastWrap.Children.Add(new TextBlock { Text = "Last write", Opacity = 0.7, FontSize = 11 });
        _lastWrite.TextWrapping = TextWrapping.Wrap;
        lastWrap.Children.Add(_lastWrite);

        var faceplate = new Border
        {
            Background = StudioUi.TitleBarBrush,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 12, 8, 8),
            Margin = new Thickness(16, 0, 16, 12),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = EmulatorRevision.FaceplateLabel(_host.ModelName),
                        Foreground = StudioUi.OnNavyBrush,
                        Opacity = 0.85,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        FontSize = 12,
                        Margin = new Thickness(0, 0, 0, 8)
                    },
                    leds, io
                }
            }
        };
        // I/O labels need to stay readable on navy
        _inputs.SetOnFaceplate();
        _outputs.SetOnFaceplate();
        _run.SetOnFaceplate();
        _faultLed.SetOnFaceplate();
        _forceLed.SetOnFaceplate();
        _commLed.SetOnFaceplate();

        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("140,*"),
            Margin = new Thickness(16, 0, 16, 16)
        };
        void Row(int r, string name, TextBlock value)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var k = new TextBlock { Text = name, Opacity = 0.7, Margin = new Thickness(0, 3, 8, 3) };
            Grid.SetRow(k, r); grid.Children.Add(k);
            Grid.SetRow(value, r); Grid.SetColumn(value, 1); value.Margin = new Thickness(0, 3, 0, 3); grid.Children.Add(value);
        }
        Row(0, "Mode", _modeValue);
        Row(1, "Program", _program);
        Row(2, "Processor", _processor);
        var serialRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        serialRow.Children.Add(_serialBox);
        serialRow.Children.Add(_serialSet);
        serialRow.Children.Add(_serialSource);
        _serialSet.Click += (_, _) => ApplySerialFromBox();
        _serialBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplySerialFromBox(); e.Handled = true; } };
        ToolTip.SetTip(_serialBox, "This instance's CIP serial (eight hex digits). Saved in the Studio 500 state file and, for an .SLC, in NAME.controller.json. The bench serial 404F03C6 is only for a bench 1400 image.");
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var serialLbl = new TextBlock { Text = "Serial", Opacity = 0.7, Margin = new Thickness(0, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(serialLbl, 3); grid.Children.Add(serialLbl);
        Grid.SetRow(serialRow, 3); Grid.SetColumn(serialRow, 1); serialRow.Margin = new Thickness(0, 3, 0, 3); grid.Children.Add(serialRow);
        Row(4, "IP:port", _endpoint);
        Row(5, "Scan time", _scan);
        Row(6, "Major fault", _fault);
        Row(7, "Forces", _forces);
        Row(8, "Comms", _commsLine);
        Row(9, "Uptime", _uptime);

        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(faceplate);
        body.Children.Add(_ioPanel);
        body.Children.Add(controls);
        body.Children.Add(lastWrap);
        body.Children.Add(grid);
        _fullOnly.AddRange(new Control[] { faceplate, _ioPanel, lastWrap, grid });
        return new ScrollViewer { Content = body };
    }

    static TextBlock Field() => new() { FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap };
    static Control LabelCell(string text, int col)
    {
        var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
        Grid.SetColumn(t, col);
        return t;
    }


    void ApplySerialFromBox()
    {
        try
        {
            var json = _host.SetSerialJson("{\"serial\":\"" + (_serialBox.Text ?? "").Trim() + "\"}");
            _serialSource.Foreground = null;
        }
        catch (Exception ex)
        {
            ToolTip.SetTip(_serialBox, ex.Message);
            _serialSource.Text = ex.Message;
        }
    }

    void Refresh()
    {
        var s = _host.TakeSnapshot();
        _syncing = true;
        try
        {
            _modeValue.Text = s.Mode + "  (S:1=0x" + s.S21.ToString("X4") + ")";
            _program.Text = s.LoadedProgram;
            _loadedProgram.Text = "Program: " + s.LoadedProgram;
            _processor.Text = s.Processor;
            if (!_serialBox.IsFocused)
            {
                _serialBox.Text = string.IsNullOrEmpty(s.Serial) ? "" : s.Serial;
                _serialBox.IsEnabled = !string.IsNullOrEmpty(s.Serial) || s.Processor.Contains("1400", StringComparison.OrdinalIgnoreCase);
                _serialSet.IsEnabled = _serialBox.IsEnabled;
            }
            _serialSource.Text = string.IsNullOrEmpty(s.SerialSource) ? "" : ("(" + s.SerialSource + (s.SerialGenerated ? ", emulator 454Dxxxx" : "") + ")");
            _serialSource.Opacity = 0.7;
            _endpoint.Text = s.Endpoint + (string.IsNullOrEmpty(s.Admin) ? "" : "   admin " + s.Admin);
            _scan.Text = s.LastScanMs.ToString("0.00", CultureInfo.InvariantCulture) + " ms this scan  ·  period " + s.ScanPeriodMs + " ms  ·  " + s.ScanCount.ToString("N0") + " scans";
            _fault.Text = s.MajorFault ? ("Yes  -  S:6=0x" + s.FaultCode.ToString("X4")) : "None";
            _forces.Text = s.ForcesOn ? ("On  (I:0 mask 0x" + s.ForcesMask.ToString("X4") + ")") : "Off";
            var last = s.LastClient ?? "no client yet";
            var when = s.LastCommsUtc is DateTime u
                ? u.ToLocalTime().ToString("h:mm:ss tt") + " ET"
                : "";
            _commsLine.Text = (s.CommsOnline ? "Online" : "Offline") + "  ·  " + s.Packets + " packets  ·  last " + last + (when == "" ? "" : " at " + when);
            _uptime.Text = FormatUptime(s.Uptime);
            _lastWrite.Text = s.LastWrite is null ? "none yet" : s.LastWrite + (s.LastWriteAt is DateTime a ? "   (" + a.ToString("h:mm:ss tt") + " ET)" : "");
            _titleMode.Text = s.Mode + "  ·  " + (s.CommsOnline ? "comms online" : "comms offline") + "  ·  " + s.Endpoint;

            _run.Lit = s.RunEnabled && !s.MajorFault;
            RunBadge.SetState(RunningStatusIndicator.ForEmulator(s.RunEnabled, s.MajorFault));
            _faultLed.Lit = s.MajorFault;
            _forceLed.Lit = s.ForcesOn;
            if (s.Packets != _seenPackets)
            {
                _seenPackets = s.Packets;
                _commGlow = 3;
            }
            if (_commGlow > 0) _commGlow--;
            _commLed.Lit = s.CommsOnline && _commGlow > 0;
            _commLed.Dim = s.CommsOnline;
            _inputs.Value = s.Inputs;
            _outputs.Value = s.Outputs;
            _ioPanel.Refresh();

            var want = GuessMode(s);
            int idx = Array.FindIndex(Modes, m => m.Mode == want);
            if (idx >= 0 && _mode.SelectedIndex != idx) _mode.SelectedIndex = idx;
            if (_comms.IsChecked != s.CommsOnline) _comms.IsChecked = s.CommsOnline;
            Title = EmulatorRevision.WindowTitle(StudioProduct.Title(StudioProduct.AppEmulator), s.LoadedProgram, s.Mode, s.CommsOnline);
        }
        finally { _syncing = false; }
    }

    static EmulatorHost.FaceplateMode GuessMode(EmulatorSnapshot s)
    {
        if (s.MajorFault && (s.S21 & 0x2000) != 0) return EmulatorHost.FaceplateMode.Fault;
        int low = s.S21 & 0x1F;
        bool remote = (s.S21 & 0x20) != 0;
        return low switch
        {
            0x11 => EmulatorHost.FaceplateMode.Program,
            0x01 => remote ? EmulatorHost.FaceplateMode.RemoteProgram : EmulatorHost.FaceplateMode.Program,
            0x1E => EmulatorHost.FaceplateMode.Run,
            0x06 => remote ? EmulatorHost.FaceplateMode.RemoteRun : EmulatorHost.FaceplateMode.Run,
            0x07 => EmulatorHost.FaceplateMode.TestContinuous,
            0x08 => EmulatorHost.FaceplateMode.TestSingleScan,
            _ => remote ? EmulatorHost.FaceplateMode.RemoteProgram : EmulatorHost.FaceplateMode.Program
        };
    }

    static string FormatUptime(TimeSpan t)
    {
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m {t.Seconds:00}s";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds:00}s";
        return $"{t.Seconds}s";
    }

    async void CopyStatus()
    {
        var s = _host.TakeSnapshot();
        var text =
            StudioProduct.Title(StudioProduct.AppEmulator) + " (not a real PLC)\n" +
            "Mode: " + s.Mode + " (S:1=0x" + s.S21.ToString("X4") + ")\n" +
            "Program: " + s.ProgramName + "\n" +
            "Processor: " + s.Processor + "\n" +
            "Endpoint: " + s.Endpoint + "\n" +
            "Scan: " + s.LastScanMs.ToString("0.00") + " ms / period " + s.ScanPeriodMs + " ms / " + s.ScanCount + " scans\n" +
            "Fault: " + (s.MajorFault ? "S:6=0x" + s.FaultCode.ToString("X4") : "none") + "\n" +
            "Forces: " + (s.ForcesOn ? "0x" + s.ForcesMask.ToString("X4") : "off") + "\n" +
            "Comms: " + (s.CommsOnline ? "online" : "offline") + "  last " + (s.LastClient ?? "none") + "\n" +
            "Uptime: " + FormatUptime(s.Uptime) + "\n" +
            "Last write: " + (s.LastWrite ?? "none") + "\n";
        if (GetTopLevel(this)?.Clipboard is { } clip)
            await clip.SetTextAsync(text);
    }
}

sealed class Led : StackPanel
{
    readonly Ellipse _dot = new() { Width = 18, Height = 18, StrokeThickness = 1.5 };
    readonly TextBlock _label;
    readonly Color _on;
    bool _lit, _dim;

    public Led(string name, Color on)
    {
        _on = on;
        _label = new TextBlock { Text = name, FontSize = 11, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        Orientation = Orientation.Vertical;
        HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(_dot);
        Children.Add(_label);
        Paint();
    }

    public bool Lit { get => _lit; set { if (_lit == value) return; _lit = value; Paint(); } }
    public bool Dim { get => _dim; set { if (_dim == value) return; _dim = value; Paint(); } }

    public void SetOnFaceplate()
    {
        _label.Foreground = StudioUi.OnNavyBrush;
        _dot.Stroke = new SolidColorBrush(StudioUi.TiaLine);
    }

    void Paint()
    {
        if (_lit)
            _dot.Fill = new SolidColorBrush(_on);
        else if (_dim)
            _dot.Fill = new SolidColorBrush(Color.FromArgb(80, _on.R, _on.G, _on.B));
        else
            _dot.Fill = new SolidColorBrush(StudioUi.TiaNavy);
    }
}

sealed class LedBar : StackPanel
{
    readonly Ellipse[] _leds = new Ellipse[16];
    readonly TextBlock _label;
    ushort _value;

    public LedBar(string name)
    {
        Orientation = Orientation.Horizontal;
        Spacing = 3;
        VerticalAlignment = VerticalAlignment.Center;
        _label = new TextBlock { Text = name, Width = 36, VerticalAlignment = VerticalAlignment.Center, FontSize = 11, FontWeight = FontWeight.SemiBold };
        Children.Add(_label);
        for (int i = 0; i < 16; i++)
        {
            var e = new Ellipse { Width = 12, Height = 12, StrokeThickness = 1, Stroke = new SolidColorBrush(StudioUi.TiaLine), Fill = new SolidColorBrush(StudioUi.TiaNavy) };
            ToolTip.SetTip(e, name + "/" + i);
            _leds[i] = e;
            Children.Add(e);
        }
    }

    public void SetOnFaceplate() => _label.Foreground = StudioUi.OnNavyBrush;

    public ushort Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            for (int i = 0; i < 16; i++)
                _leds[i].Fill = new SolidColorBrush(((value >> i) & 1) != 0 ? Color.Parse("#2ECC71") : StudioUi.TiaNavy);
        }
    }
}
