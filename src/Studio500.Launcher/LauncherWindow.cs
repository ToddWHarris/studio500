// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Studio 500 launcher window. Compact 1.1.0 layout (1.1.1 adds the New Project catalog dropdown). Stays open after starting
// an app. No I/O Sim tile. Desktop shortcuts stay in place.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Studio500.Core;
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Launcher;

sealed class LauncherWindow : Window
{
    readonly ListBox _recentList = new();
    bool _recentWired;
    Border? _lightBtn, _darkBtn;

    public LauncherWindow()
    {
        Title = StudioProduct.Name;
        Width = LauncherBounds.DefaultWidth;
        Height = LauncherBounds.DefaultHeight;
        MinWidth = LauncherBounds.MinWidth;
        MinHeight = LauncherBounds.MinHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = StudioUi.Sans;
        LauncherBounds.Apply(this, LauncherBounds.ForStartup());
        Closing += (_, _) => LauncherBounds.Save(this);
        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Studio500.Launcher/Assets/studio500-launcher.ico")));
        }
        catch { /* icon optional */ }

        KeyDown += OnKey;
        StudioUi.Changed += Rebuild;
        // Launcher 1.1.9 focus guard: any user input in the Launcher ends the guard (LaunchFocus.ShouldReRaise).
        AddHandler(PointerPressedEvent, (_, _) => _userInputSinceLaunch = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => _userInputSinceLaunch = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        Activated += OnActivatedDuringGuard;
        Rebuild();
        Opened += (_, _) => StartStatusPoll();
        Closed += (_, _) => StopStatusPoll();
    }

    // ---------------- Launcher 1.1.10: 2x2 running-status indicator on each module tile ----------------
    readonly Dictionary<SuiteModule, RunningStatusBadge> _moduleBadges = new();
    HashSet<SuiteModule> _running = new();
    DispatcherTimer? _statusTimer;
    bool _statusBusy;

    /// <summary>Tile indicators by module (checks).</summary>
    internal IReadOnlyDictionary<SuiteModule, RunningStatusBadge> ModuleBadges => _moduleBadges;
    internal bool StatusPollRunning => _statusTimer?.IsEnabled == true;
    /// <summary>Process scan interval: 1.5 s on Linux (/proc), 5 s on Windows (one PowerShell process list per scan).</summary>
    internal static TimeSpan StatusPollInterval => OperatingSystem.IsWindows() ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(1500);

    void StartStatusPoll()
    {
        if (_statusTimer is not null) return;
        _statusTimer = new DispatcherTimer { Interval = StatusPollInterval };
        _statusTimer.Tick += async (_, _) => await PollModules();
        _statusTimer.Start();
        _ = PollModules();
    }

    void StopStatusPoll()
    {
        _statusTimer?.Stop();
        _statusTimer = null;
    }

    internal async Task PollModules()
    {
        if (_statusBusy) return;
        _statusBusy = true;
        try
        {
            var set = await Task.Run(() => { try { return SuiteLaunch.RunningModules(); } catch { return new HashSet<SuiteModule>(); } });
            ApplyRunning(set);
        }
        finally { _statusBusy = false; }
    }

    /// <summary>Paint every tile indicator from a set of running modules (also used by checks).</summary>
    internal void ApplyRunning(HashSet<SuiteModule> running)
    {
        _running = running;
        foreach (var (m, b) in _moduleBadges) b.SetState(RunningStatusIndicator.ForService(running.Contains(m)));
    }

    RunningStatusBadge TileBadge(SuiteModule module, string title)
    {
        var b = new RunningStatusBadge(RunningStatusIndicator.Compact)
        {
            What = title,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
        };
        b.SetState(RunningStatusIndicator.ForService(_running.Contains(module)));
        _moduleBadges[module] = b;
        return b;
    }

    // ---------------- Launcher 1.1.9: launched app keeps focus (LaunchFocus) ----------------
    DateTime _guardUntilUtc;
    int? _guardPid;
    bool _userInputSinceLaunch;

    /// <summary>
    /// Start an app after a Launcher dialog closed (View tile, New Project, View tile Create New...). Avalonia's ShowDialog
    /// activates the Launcher when the dialog closes; 1.1.8 then blocked the UI thread in StartAndWatch for up to 2.5 s, so
    /// the close and the activation reached the window manager after View had mapped and the Launcher came up over it.
    /// Now: settle, start off the UI thread, raise the app's window when it maps, guard against a late Launcher activation.
    /// The Launcher never activates itself here.
    /// </summary>
    internal async Task RunAfterDialog(Func<LaunchResult> act)
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Task.Delay(LaunchFocus.SettleMs);
        LaunchResult result;
        try { result = await Task.Run(act); }
        catch (Exception ex) { HelpDialog.Alert(this, "Could not start", ex.Message); return; }
        if (result.AlreadyRunning) { HelpDialog.Alert(this, "Already running", result.Message); return; }
        if (result.Failed) { HelpDialog.Alert(this, "Could not start", result.Message); return; }
        if (result.Pid is not int pid) return;
        _userInputSinceLaunch = false;
        _guardPid = pid;
        _guardUntilUtc = DateTime.MaxValue;   // until the first raise is done
        bool raised = await Task.Run(() => SuiteLaunch.RaiseStartedApp(pid));
        _guardUntilUtc = raised ? DateTime.UtcNow.AddMilliseconds(LaunchFocus.GuardMs) : DateTime.MinValue;
        LastLaunchFocus = (pid, raised);
    }

    /// <summary>Last RunAfterDialog launch: pid and whether its window was raised (box focus check).</summary>
    internal (int Pid, bool Raised)? LastLaunchFocus { get; private set; }

    void OnActivatedDuringGuard(object? sender, EventArgs e)
    {
        if (_guardPid is not int pid) return;
        if (!LaunchFocus.ShouldReRaise(DateTime.UtcNow, _guardUntilUtc, _userInputSinceLaunch)) return;
        if (_guardUntilUtc == DateTime.MaxValue) return;   // the first raise is still waiting for the window
        _guardUntilUtc = DateTime.MinValue;               // re-raise once
        _ = Task.Run(() => SuiteLaunch.RaiseStartedApp(pid, 1500));
    }

    void Rebuild()
    {
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        var root = new DockPanel();
        var header = BuildHeader();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(BuildBody());
        Content = root;
        FillRecent();
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1) { HelpDialog.Contents(this); e.Handled = true; }
        else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key == Key.N && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _ = NewProject(); e.Handled = true; }
        else if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _ = OpenExisting(); e.Handled = true; }
    }

    Control BuildHeader()
    {
        Image? icon = null;
        try
        {
            icon = new Image
            {
                Width = 24, Height = 24,
                Source = new Bitmap(AssetLoader.Open(new Uri("avares://Studio500.Launcher/Assets/studio500-launcher-32.png"))),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
        }
        catch { }

        var title = new TextBlock
        {
            Text = StudioProduct.Name,
            FontSize = 22,
            FontWeight = FontWeight.Bold,
            Foreground = StudioUi.OnNavyBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        var meta = new TextBlock
        {
            Text = "Version " + LauncherRevision.Version + "    Built " + FormatDate(LauncherRevision.BuildDate),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(210, 255, 255, 255)),
            Margin = new Thickness(0, 2, 0, 0)
        };
        var left = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) titleRow.Children.Add(icon);
        titleRow.Children.Add(title);
        left.Children.Add(titleRow);
        left.Children.Add(meta);

        var company = new TextBlock
        {
            Text = StudioProduct.Company,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(210, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        _lightBtn = ThemeChip("Light", ThemeVariant.Light);
        _darkBtn = ThemeChip("Dark", ThemeVariant.Dark);
        var themeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 6, 0, 0)
        };
        themeRow.Children.Add(AdminChip());
        themeRow.Children.Add(new TextBlock
        {
            Text = "Theme:",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center
        });
        themeRow.Children.Add(_lightBtn);
        themeRow.Children.Add(_darkBtn);
        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(company);
        right.Children.Add(themeRow);
        DockPanel.SetDock(right, Dock.Right);

        return new Border
        {
            Background = StudioUi.TitleBarBrush,
            Padding = new Thickness(16, 10, 16, 10),
            Child = new DockPanel { Children = { right, left } }
        };
    }

    Border ThemeChip(string label, ThemeVariant variant)
    {
        var on = StudioUi.CurrentVariant == variant ||
                 (variant == ThemeVariant.Light && StudioUi.CurrentVariant != ThemeVariant.Dark && StudioUi.CurrentVariant != ThemeVariant.Default && !StudioUi.IsDark) ||
                 (variant == ThemeVariant.Dark && StudioUi.IsDark);
        var b = new Border
        {
            Background = on ? new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) : Brushes.Transparent,
            BorderBrush = on ? StudioUi.OnNavyBrush : new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new TextBlock { Text = label, FontSize = 11, Foreground = StudioUi.OnNavyBrush, FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal }
        };
        b.PointerPressed += (_, e) => { StudioUi.Set(variant); e.Handled = true; };
        Studio500.Desktop.AutomationUi.Clickable(b, label, () => StudioUi.Set(variant));
        return b;
    }

    static readonly string[] Months =
        ["January","February","March","April","May","June","July","August","September","October","November","December"];

    static string FormatDate(string ymd)
    {
        if (DateTime.TryParse(ymd, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d))
            return d.Day.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + Months[d.Month - 1] + " " + d.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ymd;
    }

    internal const string IoSimLinkText = "I/O Sim Panel";
    internal const string AdminButtonText = "Admin Settings";

    /// <summary>The Emulator tile with the I/O sim panel under it (Dec 2026: the panel lives under the Emulator, Setup is retired).
    /// Right-click the tile for the same entry.</summary>
    Control EmulatorTile()
    {
        var tile = AppIcon("emulator", StudioProduct.AppEmulator, StudioProduct.Title(StudioProduct.AppEmulator), () => Run(() => SuiteLaunch.StartEmulatorForCurrentProgram()), module: SuiteModule.Emulator);
        var link = new TextBlock
        {
            Text = IoSimLinkText, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = StudioUi.AccentBrush, TextDecorations = TextDecorations.Underline, Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(link, "Open the Emulator's I/O sim panel: simulated inputs and outputs over loopback OPC UA.");
        link.PointerPressed += (_, e) => { if (e.GetCurrentPoint(link).Properties.IsLeftButtonPressed) { Run(() => SuiteLaunch.StartIoSim()); e.Handled = true; } };
        Studio500.Desktop.AutomationUi.Clickable(link, IoSimLinkText, () => Run(() => SuiteLaunch.StartIoSim()));
        var menu = new ContextMenu();
        var mi = new MenuItem { Header = IoSimLinkText + "..." };
        mi.Click += (_, _) => Run(() => SuiteLaunch.StartIoSim());
        menu.Items.Add(mi);
        tile.ContextMenu = menu;
        return new StackPanel { Spacing = 3, Children = { tile, link } };
    }

    Border AdminChip()
    {
        var b = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderBrush = StudioUi.OnNavyBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3),
            Margin = new Thickness(0, 0, 14, 0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new TextBlock { Text = AdminButtonText, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.OnNavyBrush }
        };
        ToolTip.SetTip(b, "Users, Topics (what outside OPC UA clients can see) and Server settings.");
        b.PointerPressed += (_, e) => { if (e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) { Run(() => SuiteLaunch.StartAdmin()); e.Handled = true; } };
        Studio500.Desktop.AutomationUi.Clickable(b, AdminButtonText, () => Run(() => SuiteLaunch.StartAdmin()));
        return b;
    }

    void ShowManuals()
    {
        var w = new Studio500.Desktop.UserManualsWindow();
        w.Show(this);
        _ = w.Panel.AddButton; // the list is opened first so a person sees what is already attached
    }

    Control BuildBody()
    {
        var apps = new StackPanel { Spacing = 6 };
        apps.Children.Add(Section("Applications"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _moduleBadges.Clear();
        row.Children.Add(AppIcon("logic", StudioProduct.AppLogic, StudioProduct.Title(StudioProduct.AppLogic), () => Run(() => SuiteLaunch.StartLogic()), module: SuiteModule.Logic));
        row.Children.Add(AppIcon("server", StudioProduct.AppServer, StudioProduct.Title(StudioProduct.AppServer), () => Run(() => SuiteLaunch.OpenServerStatus()), module: SuiteModule.Server));
        row.Children.Add(EmulatorTile());
        row.Children.Add(AppIcon(MachineSimTileKey, MachineSimTileName, MachineSimTileTitle, () => _ = OpenMachineSim(), tip: MachineSimTileTip, module: SuiteModule.MachineSim));
        row.Children.Add(HmiTile());
        apps.Children.Add(row);

        var cols = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            ColumnSpacing = 16,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var create = Column("Create",
            Line("New Project", NewProjectKindDialog.LineTip, () => _ = NewProject()),
            Line("From Import", "Import an RSLogix 500 .SLC into a new Logic project (.s5l).", () => _ = FromImport()),
            SampleLine("From Sample Project", "Copy the bundled sample into a new folder and open it in Logic.", () => _ = FromSampleProject()));
        var open = Column("Open",
            Line("Existing Project", "Open a Logic project (.s5l), Machine Sim (.s5s), View project (.s5v, Designer), View runtime (.s5r, panel), .hmi.json or Studio 500 project file.", () => _ = OpenExisting()),
            Line("View Project", "Choose a View project (.s5v) in the Projects folder, or create one, and open it in the View Designer.", () => _ = OpenView()),
            SampleLine("Sample Project", "Open a working copy of the bundled sample.", () => OpenSampleProject()),
            RecentFilesLine(),
            Line("From Upload", "Start Logic and upload from the selected driver and node into a new project.", () => Run(() => SuiteLaunch.StartLogicUpload())));
        var explore = Column("Explore",
            Line("Help", "Contents for this window, including keyboard shortcuts.", () => HelpDialog.Contents(this)),
            Line("Release Notes", "Shipped component revisions from the project brief.", () => HelpDialog.ReleaseNotes(this)),
            Line("Add Reference Manual", "Attach your own PDF manual so it is one click away. Studio 500 only remembers where the file is.", () => ShowManuals()),
            Line("Settings", "Projects folder and other suite settings.", () => _ = OpenSettings()),
            Line("About", "Name, version, build date, company, processors, and licenses.", () => HelpDialog.About(this)));
        Grid.SetColumn(create, 0);
        Grid.SetColumn(open, 1);
        Grid.SetColumn(explore, 2);
        cols.Children.Add(create);
        cols.Children.Add(open);
        cols.Children.Add(explore);

        var stations = BuildStations();

        var recent = new StackPanel { Margin = new Thickness(0, 14, 0, 0), Spacing = 6 };
        recent.Children.Add(Section("Recent Projects"));
        // the owner / a scrollable list like Studio 5000's, last 20 Studio 500 native projects across apps
        // (.s5l, .s5s, .s5v), newest first. Double-click opens in the right app; right-click Remove from list.
        _recentList.MaxHeight = 260;
        _recentList.Background = Brushes.Transparent;
        _recentList.SelectionMode = SelectionMode.Single;
        ScrollViewer.SetHorizontalScrollBarVisibility(_recentList, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(_recentList, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        if (!_recentWired)
        {
        _recentWired = true;
        _recentList.DoubleTapped += (_, e) =>
        {
            if (_recentList.SelectedItem is ListBoxItem { Tag: RecentItem it } && File.Exists(it.Path)) { OpenPath(it.Path, it.Kind); e.Handled = true; }
        };
        _recentList.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && _recentList.SelectedItem is ListBoxItem { Tag: RecentItem it } && File.Exists(it.Path)) { OpenPath(it.Path, it.Kind); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Delete && _recentList.SelectedItem is ListBoxItem { Tag: RecentItem it2 }) { RecentStore.Remove(it2.Path); FillRecent(); e.Handled = true; }
        };
        }
        if (_recentList.Parent is Panel oldParent) oldParent.Children.Remove(_recentList);   // Build runs again on a theme change
        recent.Children.Add(_recentList);

        var body = new StackPanel { Margin = new Thickness(16, 12, 16, 12), Spacing = 0 };
        body.Children.Add(apps);
        body.Children.Add(cols);
        // Launcher 1.1.14: the bottom is STATIONS only; recent projects moved to OPEN > Recent Files.
        body.Children.Add(stations);
        return new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    // ---------------- Launcher 1.1.11: machine-grouped STATIONS list ----------------
    readonly StackPanel _stationRows = new() { Spacing = 4 };
    readonly TextBlock _stationStatus = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap };
    /// <summary>Rows shown in the STATIONS list (checks).</summary>
    internal IReadOnlyList<StationRow> StationRows { get; private set; } = [];
    internal string StationStatusText => _stationStatus.Text ?? "";
    internal const string StartStationTip = "Start Station: start (or reuse) the loopback emulator on 127.0.0.1:44838 with this machine's Logic project in RUN, load and run its Machine Sim, then open Logic online.";

    Control BuildStations()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0), Spacing = 6 };
        // Launcher 1.1.14: group management is in Settings; the header row stays clean.
        panel.Children.Add(Section("Stations"));
        _stationStatus.Foreground = StudioUi.MutedBrush;
        // Build runs again on a theme change: detach the kept controls from the old tree first.
        if (_stationRows.Parent is ScrollViewer old) old.Content = null;
        if (_stationStatus.Parent is Panel p2) p2.Children.Remove(_stationStatus);
        var scroll = new ScrollViewer { MaxHeight = 230, Content = _stationRows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        panel.Children.Add(scroll);
        panel.Children.Add(_stationStatus);
        FillStations();
        return panel;
    }

    /// <summary>Scan &lt;Projects&gt;/&lt;Customer&gt;/&lt;Machine&gt;/ (read-only) and draw one row per machine.</summary>
    internal void FillStations()
    {
        _stationRows.Children.Clear();
        string root;
        try { root = ProjectsFolder.Current(); } catch { root = ""; }
        StationRows = StationFolders.Scan(root);
        if (StationRows.Count == 0)
        {
            _stationRows.Children.Add(new TextBlock
            {
                Text = "No machine folders yet. Stations appear here for each Customer / Machine folder under " + (string.IsNullOrWhiteSpace(root) ? "the Projects folder" : root) + " with Logic, Sim, View or Runtime files.",
                FontSize = 12, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        // Launcher 1.1.14: one collapsible group per customer folder. Collapsed (default) still shows the
        // ready stations (or the top one), so Start Station / the pills are one click away without expanding.
        _groupConfig = StationGroupStore.Load();
        StationGroups = StationGroupStore.Group(_groupConfig, StationRows);
        foreach (var g in StationGroups)
        {
            bool expanded = _expandedGroups.Contains(g.Key);
            _stationRows.Children.Add(GroupHeader(g, expanded));
            foreach (var r in g.Visible(expanded)) _stationRows.Children.Add(StationRowControl(r));
        }
    }

    readonly HashSet<string> _expandedGroups = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Groups shown in the STATIONS list (checks).</summary>
    internal IReadOnlyList<StationGroup> StationGroups { get; private set; } = [];
    internal bool IsGroupExpanded(string key) => _expandedGroups.Contains(key);
    internal void ToggleGroup(string key)
    {
        if (!_expandedGroups.Remove(key)) _expandedGroups.Add(key);
        FillStations();
    }

    StationGroupConfig _groupConfig = new();
    string? GroupNameProblem(string name, string? exceptKey) => StationGroupStore.NameProblem(_groupConfig, StationRows, name, exceptKey);
    void SaveGroups(string? message = null)
    {
        try { StationGroupStore.Save(_groupConfig); if (message is not null) _stationStatus.Text = message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _stationStatus.Text = "Could not save station groups: " + ex.Message; }
        FillStations();
    }

    async Task RenameGroup(StationGroup g)
    {
        var name = await StationGroupDialogs.AskName(this, "Rename Group", g.Customer, n => GroupNameProblem(n, g.Key));
        if (name is null) return;
        StationGroupStore.Rename(_groupConfig, g.Key, name);
        SaveGroups();
    }

    ContextMenu GroupMenu(StationGroup g)
    {
        var rename = new MenuItem { Header = "Rename Group..." };
        rename.Click += (_, _) => _ = RenameGroup(g);
        var manage = new MenuItem { Header = "Manage Groups..." };
        ToolTip.SetTip(manage, "Settings > Station groups: create, edit, delete groups and move stations.");
        manage.Click += (_, _) => _ = OpenSettings();
        return new ContextMenu { ItemsSource = new object[] { rename, new Separator(), manage } };
    }

    internal static string GroupChevron(bool expanded) => expanded ? "\u25BE" : "\u25B8";

    Control GroupHeader(StationGroup g, bool expanded)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new TextBlock { Text = GroupChevron(expanded), FontSize = 13, Width = 12, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = g.Header, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.TextBrush, VerticalAlignment = VerticalAlignment.Center });
        if (!expanded && g.HiddenWhenCollapsed > 0)
            row.Children.Add(new TextBlock { Text = "+" + g.HiddenWhenCollapsed + " more", FontSize = 11, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button
        {
            Content = row, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(2, 3),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Tag = g
        };
        ToolTip.SetTip(b, expanded ? "Collapse: show only the stations with project files" : "Expand: show all " + g.Rows.Count + " stations");
        b.Click += (_, _) => ToggleGroup(g.Key);
        b.ContextMenu = GroupMenu(g);
        return b;
    }

    Control StationRowControl(StationRow r)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*, Auto, 104"), ColumnSpacing = 10 };
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock { Text = r.Customer, FontSize = 13, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
        name.Children.Add(new TextBlock { Text = "  /  ", FontSize = 13, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
        name.Children.Add(new TextBlock { Text = r.Machine, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.TextBrush, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        ToolTip.SetTip(name, r.MachineDir);
        grid.Children.Add(name);
        var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (pill, path) in r.Pills) pills.Children.Add(Pill(pill, path));
        if (!r.HasFiles)
        {
            // Launcher 1.1.14: say why there are no Logic / Sim / View / Runtime / Start Station buttons.
            var none = new TextBlock { Text = StationRow.NoFilesText, FontSize = 11, FontStyle = FontStyle.Italic, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(none, "No .s5l, .s5s, .s5v or .s5r in this machine's Logic, Sim, View or Runtime folder yet.");
            pills.Children.Add(none);
        }
        Grid.SetColumn(pills, 1);
        grid.Children.Add(pills);
        if (r.CanStart)
        {
            var start = new Button { Content = "Start Station", FontSize = 12, Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            ToolTip.SetTip(start, StartStationTip + "\n" + System.IO.Path.GetFileName(r.Logic) + (r.Sim is null ? "" : " + " + System.IO.Path.GetFileName(r.Sim)));
            start.Click += (_, _) => _ = StartStationRow(r);
            Grid.SetColumn(start, 2);
            grid.Children.Add(start);
        }
        return new Border
        {
            Padding = new Thickness(8, 5),
            Margin = new Thickness(14, 0, 0, 0),
            CornerRadius = new CornerRadius(6),
            Background = StudioUi.CardBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            Child = grid,
            Tag = r
        };
    }

    Control Pill(string pill, string path)
    {
        var b = new Border
        {
            Padding = new Thickness(9, 2),
            CornerRadius = new CornerRadius(9),
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new TextBlock { Text = pill, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.TextBrush },
            Tag = path
        };
        ToolTip.SetTip(b, System.IO.Path.GetFileName(path) + "\n" + PillTip(pill));
        b.PointerEntered += (_, _) => b.Background = StudioUi.BtnHoverBrush;
        b.PointerExited += (_, _) => b.Background = Brushes.Transparent;
        b.PointerPressed += (_, e) => { OpenPill(pill, path); e.Handled = true; };
        return b;
    }

    internal static string PillTip(string pill) => pill switch
    {
        "Logic" => "Open in Studio 500 Logic",
        "Sim" => "Open in Machine Sim",
        "View" => "Open in the View Designer (--design)",
        "Runtime" => "Run the View panel (no --design)",
        _ => ""
    };

    /// <summary>Pill click: same launch rules as Recent Projects and Open (.s5v --design, .s5r runtime, --endpoint when one
    /// emulator runs); the launched app keeps focus.</summary>
    internal void OpenPill(string pill, string path)
    {
        if (!File.Exists(path)) { _stationStatus.Text = System.IO.Path.GetFileName(path) + " is no longer there."; FillStations(); return; }
        if (pill == "Logic")
        {
            RecentStore.Record(path, RecentKind.Logic);
            _ = RunAfterDialog(() => SuiteLaunch.StartLogic(path));
        }
        else OpenPath(path, pill is "View" or "Runtime" ? RecentKind.View : pill == "Sim" ? RecentKind.Sim : null);
        FillRecent();
    }

    bool _stationBusy;

    async Task StartStationRow(StationRow r)
    {
        if (_stationBusy) return;
        _stationBusy = true;
        _stationStatus.Text = "Starting " + r.Title + " on 127.0.0.1:44838...";
        StationResult? station = null;
        try
        {
            await RunAfterDialog(() => SuiteLaunch.StartStationFor(r.MachineDir, out station));
            _stationStatus.Text = station is null ? "" : station.Ok ? station.Message + " Logic opens online." : "Start Station: " + station.Message;
        }
        finally { _stationBusy = false; FillRecent(); }
    }

    /// <summary>A sample-project line, hidden when no bundled sample is installed next to the launcher.</summary>
    Control SampleLine(string title, string tip, Action click)
    {
        var line = Line(title, tip, click);
        line.IsVisible = SuiteLaunch.FindSampleDirectory() is not null;
        return line;
    }

    Control Column(string title, params Control[] lines)
    {
        var col = new StackPanel { Spacing = 2 };
        col.Children.Add(Section(title));
        foreach (var line in lines) col.Children.Add(line);
        return col;
    }

    Control Line(string title, string tip, Action click)
    {
        var text = new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioUi.TextBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(text, tip);
        var row = new Border
        {
            Padding = new Thickness(2, 4),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = text
        };
        ToolTip.SetTip(row, tip);
        row.PointerEntered += (_, _) => row.Background = StudioUi.BtnHoverBrush;
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.PointerPressed += (_, e) => { click(); e.Handled = true; };
        Studio500.Desktop.AutomationUi.Clickable(row, title, click);
        return row;
    }

    Control AppIcon(string key, string shortName, string fullTitle, Action? click, bool coming = false, bool available = true, string? statusText = null, string? tip = null, SuiteModule module = SuiteModule.None)
    {
        bool muted = coming || !available;
        var icon = LoadIcon("avares://Studio500.Launcher/Assets/studio500-" + key + "-32.png", 24);
        var name = new TextBlock
        {
            Text = shortName,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = muted ? StudioUi.MutedBrush : StudioUi.TextBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
        string? subText = coming ? "Coming" : (!available ? (statusText ?? "Not installed") : statusText);
        var sub = subText is not null
            ? new TextBlock { Text = subText, FontSize = 10, Foreground = StudioUi.MutedBrush, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center }
            : null;
        var col = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 72 };
        if (icon is not null)
        {
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(icon);
        }
        col.Children.Add(name);
        if (sub is not null) col.Children.Add(sub);
        Control content = col;
        if (module != SuiteModule.None)
        {
            // 2x2 running-status indicator (compact 20x20) in the tile's top-right corner.
            var g = new Grid();
            g.Children.Add(col);
            var badge = TileBadge(module, fullTitle);
            badge.Margin = new Thickness(0, -2, -4, 0);
            g.Children.Add(badge);
            col.Margin = new Thickness(0, 0, 14, 0);
            content = g;
        }
        var box = new Border
        {
            Padding = new Thickness(8, 6),
            CornerRadius = new CornerRadius(8),
            Background = StudioUi.CardBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            Child = content,
            Opacity = muted ? 0.6 : 1
        };
        string tipText = tip ?? (coming ? fullTitle + " (Coming)" : fullTitle);
        ToolTip.SetTip(box, tipText);
        if (!muted && click is not null)
        {
            box.Cursor = new Cursor(StandardCursorType.Hand);
            box.PointerPressed += (_, e) => { if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed) return; click(); e.Handled = true; };
            Studio500.Desktop.AutomationUi.Clickable(box, shortName, click);
        }
        else if (muted) box.IsEnabled = false;
        return box;
    }

    // ---------------- Launcher 1.1.14: OPEN > Recent Files flyout ----------------
    internal const string RecentFilesTitle = "Recent Files";
    internal const string NoRecentText = "(No recent projects)";
    internal const string RecentFilesTip = "Recent Studio 500 projects (.s5l, .s5s, .s5v, .s5r), newest first. Click one to open it in the right app.";
    Control? _recentLine;

    Control RecentFilesLine()
    {
        Control? line = null;
        line = Line(RecentFilesTitle + "  \u25B8", RecentFilesTip, () => { if (line is not null) ShowRecentFlyout(line); });
        _recentLine = line;
        return line;
    }

    /// <summary>The Recent Files menu items: one per recent native project, or a disabled "(No recent projects)", then
    /// a separator and Clear Recent (disabled when there is nothing to clear).</summary>
    internal List<object> RecentFlyoutItems()
    {
        var items = RecentStore.NativeRecent();
        var list = new List<object>();
        if (items.Count == 0) list.Add(new MenuItem { Header = NoRecentText, IsEnabled = false });
        foreach (var it in items)
        {
            var mi = new MenuItem { Header = System.IO.Path.GetFileName(it.Path) + "    " + (System.IO.Path.GetDirectoryName(it.Path) ?? ""), Tag = it };
            ToolTip.SetTip(mi, it.Path);
            var item = it;
            mi.Click += (_, _) =>
            {
                if (File.Exists(item.Path)) OpenPath(item.Path, item.Kind);
                else { RecentStore.Remove(item.Path); _stationStatus.Text = System.IO.Path.GetFileName(item.Path) + " is no longer there; removed from Recent Files."; }
                FillRecent();
            };
            list.Add(mi);
        }
        list.Add(new Separator());
        var clear = new MenuItem { Header = "Clear Recent", IsEnabled = items.Any(i => !i.Pinned) };
        clear.Click += (_, _) => { RecentStore.ClearNative(); FillRecent(); };
        list.Add(clear);
        return list;
    }

    void ShowRecentFlyout(Control target)
    {
        var f = new MenuFlyout { Placement = PlacementMode.RightEdgeAlignedTop };
        foreach (var o in RecentFlyoutItems()) f.Items.Add(o);
        f.ShowAt(target);
    }

    void FillRecent()
    {
        _recentList.Items.Clear();
        var items = RecentStore.NativeRecent();
        if (items.Count == 0)
        {
            _recentList.Items.Add(new ListBoxItem
            {
                IsEnabled = false,
                Content = new TextBlock { Text = "No recent projects yet. Studio 500 projects (.s5l, .s5s, .s5v, .s5r) appear here after you open or save them.", FontSize = 12, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap }
            });
            return;
        }
        foreach (var it in items) _recentList.Items.Add(RecentRow(it));
    }

    internal static string RecentIconKey(string path) => RecentStore.NativeKind(path) switch
    {
        RecentKind.Sim => "emulator",
        RecentKind.View => "hmi",
        _ => "logic"
    };

    ListBoxItem RecentRow(RecentItem item)
    {
        bool exists = File.Exists(item.Path);
        var fg = exists ? StudioUi.TextBrush : StudioUi.MutedBrush;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("30, *, Auto") };
        var icon = LoadIcon("avares://Studio500.Launcher/Assets/studio500-" + RecentIconKey(item.Path) + "-32.png", 22);
        if (icon is not null) { icon.Opacity = exists ? 1 : 0.4; icon.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(icon); }
        var text = new StackPanel { Spacing = 0, Margin = new Thickness(6, 0, 6, 0) };
        var nameText = System.IO.Path.GetFileName(item.Path);
        text.Children.Add(Cell(string.IsNullOrWhiteSpace(nameText) ? item.Path : nameText + (exists ? "" : "  (not found)"), fg, 13, exists));
        text.Children.Add(Cell(System.IO.Path.GetDirectoryName(item.Path) ?? "", StudioUi.MutedBrush, 11, false));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var when = Cell(item.OpenedUtc == default ? "" : RecentStore.FormatOpened(item.OpenedUtc), StudioUi.MutedBrush, 11, false);
        Grid.SetColumn(when, 2);
        row.Children.Add(when);
        var li = new ListBoxItem { Content = row, Tag = item, Padding = new Thickness(4, 3) };
        ToolTip.SetTip(li, item.Path + (exists ? "\nDouble-click to open in " + KindLabel(RecentStore.NativeKind(item.Path) ?? item.Kind) : "\nFile not found. Right-click to remove it from the list."));
        var open = new MenuItem { Header = "_Open", IsEnabled = exists };
        open.Click += (_, _) => OpenPath(item.Path, item.Kind);
        var remove = new MenuItem { Header = "_Remove from list" };
        remove.Click += (_, _) => { RecentStore.Remove(item.Path); FillRecent(); };
        li.ContextMenu = new ContextMenu { ItemsSource = new object[] { open, remove } };
        return li;
    }

    static TextBlock Cell(string text, IBrush fg, double size, bool bold) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = fg,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    static string KindLabel(string kind) => kind switch
    {
        RecentKind.Setup => "Admin Settings",
        RecentKind.Project => "Project",
        RecentKind.Sim => "Machine Sim",
        RecentKind.View => "View",
        _ => "Logic"
    };

    static Image? LoadIcon(string uri, double size)
    {
        try
        {
            return new Image
            {
                Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left,
                Source = new Bitmap(AssetLoader.Open(new Uri(uri)))
            };
        }
        catch { return null; }
    }

    static TextBlock Section(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 11,
        FontWeight = FontWeight.Bold,
        Foreground = StudioUi.MutedBrush,
        Margin = new Thickness(0, 0, 0, 4)
    };

    void Run(Action act)
    {
        try { act(); }
        catch (Exception ex) { HelpDialog.Alert(this, "Could not start", ex.Message); }
    }

    void Run(Func<LaunchResult> act)
    {
        try
        {
            var result = act();
            if (result.AlreadyRunning)
                HelpDialog.Alert(this, "Already running", result.Message);
            else if (result.Failed)
                HelpDialog.Alert(this, "Could not start", result.Message);
            else if (result.Notice is { Length: > 0 } notice)
                HelpDialog.Alert(this, "Machine Sim", notice);
        }
        catch (Exception ex) { HelpDialog.Alert(this, "Could not start", ex.Message); }
    }

    Control HmiTile()
    {
        var path = SuiteLaunch.FindHmi();
        const string shortName = "View";
        var title = "Studio 500 View";
        if (path is null)
        {
            return AppIcon("hmi", shortName, title, null,
                coming: false, available: false, statusText: "Not installed", module: SuiteModule.View,
                tip: HmiLaunch.NotInstalledTooltip(launcherDir: AppContext.BaseDirectory, repoRoot: null));
        }
        string tip = title + " opens the View Designer start screen (no project chosen first), like Logic without a file. With one emulator running on loopback the Designer gets its endpoint. Open a View project (.s5v) from Recent Projects, Open > Existing Project or Open > View Project.\n" + path;
        var ver = HmiLaunch.TryReadVersion(path);
        if (!string.IsNullOrWhiteSpace(ver))
            tip += "\nVersion " + ver;
        return AppIcon("hmi", shortName, title, () => _ = OpenViewDesigner(), tip: tip, module: SuiteModule.View);
    }

    /// <summary>Launcher 1.1.6: direct Machine Sim tile (the owner's retest step 47).</summary>
    internal const string MachineSimTileKey = "sim";
    internal const string MachineSimTileName = "Machine Sim";
    internal const string MachineSimTileTitle = "Studio 500 Machine Sim";
    internal const string MachineSimTileTip = "Studio 500 Machine Sim: choose a Logic project (.s5l) or a Machine Sim file (.s5s). Opens the station's sim beside the project, or a new one.";

    /// <summary>Machine Sim tile: pick a Logic project (.s5l) or a sim (.s5s / .sim.json) and open Machine Sim on it.</summary>
    async Task OpenMachineSim()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Machine Sim",
            AllowMultiple = false,
            SuggestedStartLocation = await ProjectsFolderUi.Start(StorageProvider),
            FileTypeFilter =
            [
                new FilePickerFileType("Logic project or Machine Sim") { Patterns = [.. LogicProjectArchive.FilterPatterns, "*.s5s", "*.S5S", "*.sim.json"] },
                new FilePickerFileType(LogicProjectArchive.FilterName) { Patterns = LogicProjectArchive.FilterPatterns },
                new FilePickerFileType("Machine Sim (.s5s)") { Patterns = ["*.s5s", "*.S5S", "*.sim.json"] },
            ]
        });
        if (files.Count == 0) return;
        try
        {
            var path = files[0].Path.LocalPath;
            if (SimStationFiles.IsSimPath(path)) { OpenPath(path, RecentKind.Sim); FillRecent(); return; }
            if (!LogicProjectArchive.IsProjectPath(path))
            {
                HelpDialog.Alert(this, "Machine Sim", "Machine Sim opens a Logic project (.s5l) or a Machine Sim file (.s5s).");
                return;
            }
            var (sim, slc, io, cat) = SuiteLaunch.MachineSimArgsForProgram(path);
            Run(() => SuiteLaunch.StartMachineSim(sim, slc, io, cat));
        }
        catch (Exception ex) { HelpDialog.Alert(this, "Open failed", ex.Message); }
    }

    /// <summary>Launcher 1.1.10: View tile, straight to the Designer start screen (SuiteLaunch.StartViewDesigner).</summary>
    async Task OpenViewDesigner()
    {
        await RunAfterDialog(() => SuiteLaunch.StartViewDesigner());
    }

    /// <summary>Open > View Project: the View project chooser (View/*.s5v, Create New...), then the Designer on that .s5v.</summary>
    async Task OpenView()
    {
        // Launcher 1.1.13: the Studio 500 Project Picker on View projects (.s5v Designer, .s5r runtime).
        // New View projects: New Project > View.
        var path = await ProjectPickerWindow.Pick(this, ViewPickerOptions);
        if (string.IsNullOrWhiteSpace(path)) return;
        RecentStore.Record(path, RecentKind.View);
        FillRecent();
        if (!ViewCanOpen(path)) return;
        await RunAfterDialog(() => SuiteLaunch.StartHmiProject(path));
    }

    /// <summary>Launcher 1.1.9: a .s5v (S5BIN v1) is only given to a View build that opens it (0.3.12 or later); an older
    /// View is not started and the user is told why. 1.1.10: a .s5r gets the same gate and runs in the panel (no --design);
    /// SuiteLaunch.StartHmiProject picks the arguments by extension (HmiLaunch.ViewArgumentsForFile contract).
    /// Legacy .hmi.json opens as before.</summary>
    bool ViewCanOpen(string path)
    {
        // Launcher 1.1.10: a .s5r runs in the View panel (no --design); .s5v opens in the Designer (--design). Both need
        // View 0.3.12 or later.
        if (!HmiLaunch.IsViewSource(path) && !HmiLaunch.IsViewRuntime(path)) return true;
        var hmi = SuiteLaunch.FindHmi();
        var ver = hmi is null ? null : HmiLaunch.TryReadVersion(hmi);
        if (HmiLaunch.ViewOpensS5v(ver)) return true;
        HelpDialog.Alert(this, "Studio 500 View", HmiLaunch.ViewNeedsS5vMessage(path, ver));
        return false;
    }

    async Task OpenSettings()
    {
        try
        {
            var d = new SettingsDialog();
            await d.ShowDialog(this);
        }
        catch (Exception ex) { _stationStatus.Text = "Settings could not open: " + ex.Message; Console.Error.WriteLine(ex); }
        FillStations();   // Launcher 1.1.14: groups may have changed in Settings
    }

    /// <summary>Launcher 1.1.9 (the owner's feedback): New Project asks for a Logic project or a View project first, then runs
    /// that kind's creation flow. The View tile's Create New... keeps working (ViewProjectDialog).</summary>
    async Task NewProject()
    {
        var k = new NewProjectKindDialog(viewInstalled: SuiteLaunch.FindHmi() is not null);
        await k.ShowDialog(this);
        if (k.Result == NewProjectKind.Logic) await NewLogicProject();
        else if (k.Result == NewProjectKind.View) await NewViewProject();
    }

    async Task NewLogicProject()
    {
        var d = new NewProjectDialog();
        await d.ShowDialog(this);
        if (d.Result is not { } s5l) return;
        RecentStore.Record(s5l, RecentKind.Logic);
        FillRecent();
        await RunAfterDialog(() => SuiteLaunch.StartLogic(s5l));
    }

    async Task NewViewProject()
    {
        var d = new NewViewProjectDialog();
        await d.ShowDialog(this);
        if (string.IsNullOrWhiteSpace(d.ResultPath)) return;
        RecentStore.Record(d.ResultPath, RecentKind.View);
        FillRecent();
        var path = d.ResultPath;
        if (!ViewCanOpen(path)) { RecentStore.Record(path, RecentKind.View); return; }
        await RunAfterDialog(() => SuiteLaunch.StartHmiProject(path));
    }

    async Task FromSampleProject()
    {
        var d = new SampleCopyDialog();
        await d.ShowDialog(this);
        if (string.IsNullOrWhiteSpace(d.ResultFolder)) return;
        try
        {
            var slc = SuiteLaunch.CopySampleTo(d.ResultFolder);
            FillRecent();
            await RunAfterDialog(() => SuiteLaunch.StartLogic(slc));
        }
        catch (Exception ex)
        {
            HelpDialog.Alert(this, "From Sample Project", ex.Message);
        }
    }

    void OpenSampleProject()
    {
        try
        {
            var folder = SuiteLaunch.DefaultSampleWorkingFolder();
            var slc = SuiteLaunch.CopySampleTo(folder);
            FillRecent();
            Run(() => SuiteLaunch.StartLogic(slc));
        }
        catch (Exception ex)
        {
            HelpDialog.Alert(this, "Sample Project", ex.Message);
        }
    }

    /// <summary>From Import (File menu standard, /): .SLC only, never .RSS. Logic imports it into a new
    /// project and asks Save As into the Projects folder. The .SLC is not put in Recent Projects (native files only).</summary>
    async Task FromImport()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "From Import: RSLogix 500 (.SLC)",
            AllowMultiple = false,
            SuggestedStartLocation = await ProjectsFolderUi.Start(StorageProvider),
            FileTypeFilter = [new FilePickerFileType("RSLogix 500 library (.SLC)") { Patterns = ["*.SLC", "*.slc"] }]
        });
        if (files.Count == 0) return;
        var path = files[0].Path.LocalPath;
        if (!path.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
        {
            HelpDialog.Alert(this, "From Import", "From Import takes an RSLogix 500 .SLC file.");
            return;
        }
        Run(() => SuiteLaunch.StartLogic(path));
    }

    /// <summary>Existing Project: native files only (.s5l, .s5s, .hmi.json, .s5proj.json), plus a Setup project.
    /// .SLC and upload folders are imported in Logic (File > Import), not opened here.</summary>
    async Task OpenExisting()
    {
        // Launcher 1.1.13: the Studio 500 Project Picker on .s5l, .s5s, .s5v and .s5r. Browse system... still
        // reaches .hmi.json, .s5proj.json and Setup .json.
        var path = await ProjectPickerWindow.Pick(this, ExistingPickerOptions);
        if (string.IsNullOrWhiteSpace(path)) return;
        OpenPath(path, kindHint: null);
        FillRecent();
    }

    internal static ProjectPickerOptions ExistingPickerOptions => new()
    {
        Extensions = new[] { ".s5l", ".s5s", ".s5v", ".s5r" },
        BrowsePatterns = new[] { "*.hmi.json", "*.s5proj.json", "*.json" },
    };

    internal static ProjectPickerOptions ViewPickerOptions => new() { Module = "View", Extensions = new[] { ".s5v", ".s5r" } };

    /// <summary>Recent Projects shows Studio 500 native project files only: .s5l, .s5s, .s5v.
    /// Never .SLC, .sim.json, .hmi.json or any imported or outside file; those entries are hidden, not deleted.</summary>
    internal static bool IsNativeRecent(RecentItem it) => RecentStore.IsNativeProject(it.Path);

    void OpenPath(string path, string? kindHint)
    {
        try
        {
            if (StudioProject.IsManifestPath(path) || string.Equals(kindHint, RecentKind.Project, StringComparison.OrdinalIgnoreCase))
            {
                var resolved = StudioProject.Resolve(path);
                RecentStore.Record(resolved.ManifestPath, RecentKind.Project);
                if (File.Exists(resolved.LogicPath))
                {
                    if (LogicProjectArchive.IsProjectPath(resolved.LogicPath)) RecentStore.Record(resolved.LogicPath, RecentKind.Logic);
                    Run(() => SuiteLaunch.StartLogic(resolved.LogicPath));
                }
                else Run(() => SuiteLaunch.StartAdmin(resolved.SetupPath));
                return;
            }
            if (LogicProjectArchive.IsProjectPath(path))
            {
                RecentStore.Record(path, RecentKind.Logic);
                Run(() => SuiteLaunch.StartLogic(path));
                return;
            }
            // Launcher 1.1.10: .s5v opens the Designer (--design), .s5r runs the View panel (no --design), both through
            // StartHmiProject, which builds the arguments by extension.
            if (path.EndsWith(".hmi.json", StringComparison.OrdinalIgnoreCase) || HmiLaunch.IsViewSource(path) || HmiLaunch.IsViewRuntime(path)
                || string.Equals(kindHint, RecentKind.View, StringComparison.OrdinalIgnoreCase))
            {
                RecentStore.Record(path, RecentKind.View);
                if (!ViewCanOpen(path)) return;
                // Launcher 1.1.9: same focus path as the View tile (off the UI thread, View keeps focus).
                _ = RunAfterDialog(() => SuiteLaunch.StartHmiProject(path));
                return;
            }

            if (path.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
            {
                // Import, not open (File menu standard); not recorded in Recent Projects.
                Run(() => SuiteLaunch.StartLogic(path));
                return;
            }
            if (string.Equals(kindHint, RecentKind.Sim, StringComparison.OrdinalIgnoreCase) ||
                SimStationFiles.IsSimPath(path))
            {
                if (SimStationFiles.IsNativeSim(path)) RecentStore.Record(path, RecentKind.Sim);
                string? slc = null;
                var dir = SimStationFiles.DirectoryOf(path);
                if (dir is not null)
                {
                    // Launcher 1.1.9: a sim in <Machine>/Sim/ uses the .s5l in <Machine>/Logic/ (spec 6). Otherwise prefer the
                    // native project beside the sim; fall back to an .SLC (older station folders).
                    var logicDir = ProjectLayout.SiblingFolder(path, ProjectLayout.Logic);
                    if (logicDir is not null && Directory.Exists(logicDir))
                        slc = Directory.GetFiles(logicDir).Where(LogicProjectArchive.IsProjectPath).OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault();
                    slc ??= Directory.GetFiles(dir).Where(LogicProjectArchive.IsProjectPath).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                        ?? Directory.GetFiles(dir, "*.SLC").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                }
                var io = SimStationFiles.IoConfigPath(slc ?? path);
                string? catalog = null;
                if (slc is not null)
                {
                    if (HmiLaunch.LooksLike1766(slc)) catalog = "1766-L32BWA";
                }
                string? slcArg = slc;
                string? ioArg = io;
                string? catArg = catalog;
                Run(() => SuiteLaunch.StartMachineSim(path, slcArg, ioArg, catArg));
                return;
            }
            if (string.Equals(kindHint, RecentKind.Setup, StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                RecentStore.Record(path, RecentKind.Setup);
                Run(() => SuiteLaunch.StartAdmin(path));
                return;
            }
            // Anything else (an upload folder from an older Recent entry) goes to Logic; only .s5l is recorded.
            Run(() => SuiteLaunch.StartLogic(path));
        }
        catch (Exception ex)
        {
            HelpDialog.Alert(this, "Open failed", ex.Message);
        }
    }
}
