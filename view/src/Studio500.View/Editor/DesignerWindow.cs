using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Platform.Storage;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

sealed partial class DesignerWindow : Window
{
    EditableProject? _project;
    readonly UndoStack _undo = new();
    readonly TreeView _tree = new();
    readonly ContentControl _center = new();
    readonly ScreenCanvas _canvas;
    readonly PropertyPane _props = new();
    readonly ListBox _errors = new() { Height = 120 };
    readonly TextBlock _status = new() { Foreground = DesignerUi.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    readonly Viewbox _canvasBox;
    readonly Border _canvasHost;
    string _page = "welcome";
    // 0.3.12.4: Toolbox placement cue (accent button, crosshair, banner) and the place-mode banner above the canvas.
    readonly List<(string Type, string Label, Button Btn)> _toolbox = [];
    Control _toolboxHost = null!;
    Button _toolboxHeader = null!;
    StackPanel _toolboxBody = null!;
    bool _toolboxPinnedOpen;
    readonly Border _placeBanner = new() { IsVisible = false, Background = Dc.Accent, Padding = new Thickness(10, 4) };
    readonly TextBlock _placeBannerText = new() { Foreground = Dc.Surface, FontWeight = FontWeight.SemiBold, FontSize = 13, TextWrapping = TextWrapping.Wrap };
    // 0.3.12.2: status-bar validation pill, Errors panel toggle, Logic/ link banner.
    readonly Border _pill = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 1), VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand) };
    readonly TextBlock _pillText = new() { FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
    Control? _errBlock;
    readonly Border _linkBanner = new() { IsVisible = false, Background = Dc.Banner, BorderBrush = Dc.BannerBorder, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 4) };
    readonly TextBlock _linkBannerText = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Foreground = Dc.BannerText, TextWrapping = TextWrapping.Wrap };
    /// <summary>The last validation pill shown (tests).</summary>
    public ValidationPill Pill { get; private set; } = ValidationPill.From(0, 0, false);
    public bool ErrorsOpen => _errBlock?.IsVisible == true;
    public bool LinkBannerShown => _linkBanner.IsVisible;
    public string LinkBannerText => _linkBannerText.Text ?? "";
    public AutoLinkResult? LastAutoLink { get; private set; }
    public EndpointChoice? LastEndpointChoice { get; private set; }
    /// <summary>Test hook: replaces the 127.0.0.1 TCP probe (--render-test-ux never opens a socket).</summary>
    internal Func<int, Task<bool>>? EndpointProbeForTest;
    /// <summary>Test hook: Test Run starts its window with the poller off.</summary>
    internal bool TestRunNoPollerForTest;
    public string Page => _page;
    public ListBox ErrorsList => _errors;

    public DesignerWindow(string? projectPath = null)
    {
        Title = "Studio 500 HMI Designer";
        Icon = AppIcon.Icon;   // 0.3.11.2 (the App style also sets it on every dialog)
        Width = 1480; Height = 900;
        MinWidth = 1100; MinHeight = 700;
        DesignerUi.StyleWindow(this);
        WindowPlacement.CenterOnScreen(this);
        _canvas = new ScreenCanvas(_undo);
        _canvas.ChromeProvider = () => _project is null ? null : new ScreenCanvas.ChromeInfo(_project.Station.Title, _canvas.Screen?.Title ?? "",
            _project.Station.NavBar.Select(id => (id, _project.Screens.FirstOrDefault(s => string.Equals(s.Def.Id, id, StringComparison.OrdinalIgnoreCase))?.Def.Title ?? id.ToUpperInvariant())).ToList());
        _canvasBox = new Viewbox { Stretch = Stretch.Uniform, Child = _canvas };
        // 0.4.0: slate-blue TIA workspace shows around the WYSIWYG HMI canvas (canvas itself stays Hc).
        _canvasHost = new Border { Background = DesignerUi.Workspace, Padding = new Thickness(16), Child = _canvasBox };
        _canvas.SelectionChanged += o =>
        {
            _props.Show(o, _canvas.Screen);
            SyncToolbox();
        };
        _canvas.Edited += MarkDirty;
        _props.Edited += () => _canvas.NotifyPropertyEdit();
        _props.PreviewChanged += () => _canvas.Redraw();
        _canvas.PlaceModeChanged += () =>
        {
            var lab = _toolbox.FirstOrDefault(x => x.Type == _canvas.PlaceType).Label;
            UpdatePlaceUi(_canvas.IsPlacing ? (string.IsNullOrEmpty(lab) ? _canvas.PlaceType : lab) : null);
        };
        _canvas.ObjectPlaced += async obj =>
        {
            if (_project is null || (string?)obj["type"] != "image") return;
            var n = await SelectImageDialog.Pick(this, _project, (string?)obj["imageName"]);
            if (n is null)
            {
                // Do not leave an Image with an empty ImageName (there should never be a missing image).
                _undo.Undo();
                return;
            }
            obj["imageName"] = n;
            ImageLibrary.ApplyDefaultSize(obj, _project.SourceFolder);
            _canvas.NotifyPropertyEdit();
            _props.Show(obj);
        };
        _undo.Changed += () => UpdateStatus();
        Closing += OnClosing;   // 0.3.12.3: Save / Don't Save / Cancel on X, Alt+F4 and File > Exit
        BuildUi();
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control), Command = new Relay(() => _ = Save(false)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift), Command = new Relay(() => _ = Save(true)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.N, KeyModifiers.Control), Command = new Relay(() => _ = NewProject()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.O, KeyModifiers.Control), Command = new Relay(() => _ = OpenProject()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new Relay(() => UndoRedo(true)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new Relay(() => UndoRedo(false)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F5), Command = new Relay(() => _ = TestRun()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F1), Command = new Relay(() => OpenHelp()) });   // 0.4.16
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _canvas.IsPlacing) { CancelPlace(); e.Handled = true; return; }
            if (e.Key == Key.Delete && _page == "canvas" && !_canvas.IsPlacing) { _canvas.DeleteSelected(); e.Handled = true; }
        };
        if (!string.IsNullOrWhiteSpace(projectPath) && (File.Exists(projectPath) || Directory.Exists(projectPath)))
            OpenPath(projectPath);
        else
            ShowWelcome();
        if (_project is null) { CloseProjectItem!.IsEnabled = false; _pill.IsVisible = false; }   // 0.3.12.3: start page
    }

    void BuildUi()
    {
        var menu = BuildMenu();
        var bar = BuildToolbar();
        var explorerInner = new DockPanel { Background = DesignerUi.Panel };
        var explTitle = new TextBlock { Text = "Project Explorer", FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 8, 8, 4), Foreground = DesignerUi.Text };
        DockPanel.SetDock(explTitle, Dock.Top);
        _tree.SelectionChanged += (_, _) => OnTree();
        explorerInner.Children.Add(explTitle);
        explorerInner.Children.Add(_tree);
        var explorer = new Border
        {
            Width = 260, Background = DesignerUi.Panel, BorderBrush = DesignerUi.Outline,
            BorderThickness = new Thickness(0, 0, 1, 0), Child = explorerInner
        };

        var right = new Border
        {
            BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1, 0, 0, 0),
            Background = DesignerUi.Panel, Child = _rightPanel
        };
        var tools = BuildToolbox();
        DockPanel.SetDock(tools, Dock.Top);
        _rightPanel.Children.Add(tools);
        // 0.4.16 Help for the selected element (or the screen) at the top of the Properties pane.
        var propsHelp = DesignerUi.Btn("Help on this element (F1)", (_, _) => OpenHelp(), 200);
        propsHelp.Name = "propsHelp"; propsHelp.Margin = new Thickness(8, 4, 8, 2); propsHelp.HorizontalAlignment = HorizontalAlignment.Left;
        DockPanel.SetDock(propsHelp, Dock.Top);
        _rightPanel.Children.Add(propsHelp);
        _rightPanel.Children.Add(_props);

        var errTitle = new TextBlock { Text = "Errors (click a row to go to it)", FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 4), Foreground = DesignerUi.Text };
        var errInner = new DockPanel { Background = DesignerUi.Panel, ClipToBounds = true };
        var errBlock = new Border
        {
            Background = DesignerUi.Panel, BorderBrush = DesignerUi.Outline,
            BorderThickness = new Thickness(0, 1, 0, 0), Child = errInner
        };
        _errBlock = errBlock;
        // 0.3.12.2: every row jumps to its screen and object (or the Tags / Alarms / Station page).
        _errors.SelectionChanged += (_, _) => { if (_errors.SelectedItem is string row) JumpTo(row); };
        _errors.Tapped += (_, _) => { if (_errors.SelectedItem is string row) JumpTo(row); };
        DockPanel.SetDock(errTitle, Dock.Top);
        errInner.Children.Add(errTitle);
        errInner.Children.Add(_errors);

        var statusBar = new Border
        {
            Background = DesignerUi.Bar, Height = 28, Padding = new Thickness(10, 0),
            BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(0, 1, 0, 0)
        };
        _pill.Child = _pillText;
        ToolTip.SetTip(_pill, "Validation result. Click to show or hide the Errors list.");
        _pill.PointerPressed += (_, _) => ToggleErrors();
        var sb = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_pill, Dock.Right);
        sb.Children.Add(_pill);
        sb.Children.Add(_status);
        statusBar.Child = sb;
        ApplyPill(Pill);
        DockPanel.SetDock(statusBar, Dock.Bottom);

        // Middle column: editors on top, Errors in a reserved band at the bottom.
        // A 3-column grid plus a DockPanel keeps list editors from painting over Errors.
        _center.ClipToBounds = true;
        _center.Background = DesignerUi.Workspace;
        errBlock.MinHeight = 148;
        errBlock.MaxHeight = 148;
        DockPanel.SetDock(errBlock, Dock.Bottom);
        var mid = new DockPanel { ClipToBounds = true, LastChildFill = true, Background = DesignerUi.Workspace };
        _placeBanner.Child = _placeBannerText;
        DockPanel.SetDock(_placeBanner, Dock.Top);
        mid.Children.Add(errBlock);
        mid.Children.Add(_placeBanner);
        mid.Children.Add(_center);
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("260,*,Auto"),
            ClipToBounds = true
        };
        Grid.SetColumn(explorer, 0);
        Grid.SetColumn(mid, 1);
        Grid.SetColumn(right, 2);
        body.Children.Add(explorer);
        body.Children.Add(mid);
        body.Children.Add(right);

        var root = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(menu);
        root.Children.Add(bar);
        var linkBtn = DesignerUi.Btn("Link PLC project...", (_, _) => _ = LinkPlcFromLogic(), 140);
        var lb = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(linkBtn, Dock.Right);
        lb.Children.Add(linkBtn);
        lb.Children.Add(_linkBannerText);
        _linkBanner.Child = lb;
        DockPanel.SetDock(_linkBanner, Dock.Top);
        root.Children.Add(_linkBanner);
        root.Children.Add(statusBar);
        root.Children.Add(body);
        Content = root;
    }

    // 0.3.12.3: File > Recent. One list per user (view-recent.json); the render tests and captures keep it in memory
    // unless STUDIO500_VIEW_RECENT names a file.
    static RecentProjects? _recent;
    internal static RecentProjects Recent
    {
        get => _recent ??= new RecentProjects(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RecentProjects.PathEnv)) || !Program.Harness ? RecentProjects.DefaultPath() : null);
        set => _recent = value;
    }
    MenuItem? _recentMenu;
    /// <summary>File > Recent (tests).</summary>
    internal MenuItem RecentMenu => _recentMenu!;
    /// <summary>The last File > Recent click's work (tests await it).</summary>
    internal Task? LastRecentTask { get; private set; }

    MenuItem BuildRecentMenu()
    {
        _recentMenu = new MenuItem { Header = "Recent" };
        RebuildRecentMenu();
        Action changed = () => Avalonia.Threading.Dispatcher.UIThread.Post(RebuildRecentMenu);
        Recent.Changed += changed;
        Closed += (_, _) => Recent.Changed -= changed;
        return _recentMenu;
    }

    internal void RebuildRecentMenu()
    {
        if (_recentMenu is null) return;
        _recentMenu.Items.Clear();
        if (Recent.Items.Count == 0)
        {
            _recentMenu.Items.Add(new MenuItem { Header = "(No recent projects)", IsEnabled = false });
            return;
        }
        foreach (var path in Recent.Items)
        {
            // TextBlock header: file names with "_" (for example ..._261110) are not turned into access keys.
            var m = new MenuItem { Header = new TextBlock { Text = RecentProjects.Label(path) }, Tag = path };
            ToolTip.SetTip(m, path);
            m.Click += (_, _) => LastRecentTask = OpenRecent(path);
            _recentMenu.Items.Add(m);
        }
        _recentMenu.Items.Add(new Separator());
        var clear = new MenuItem { Header = "Clear Recent", Tag = "clear" };
        clear.Click += (_, _) => Recent.Clear();
        _recentMenu.Items.Add(clear);
    }

    /// <summary>File > Recent item: a missing file offers to drop the entry; otherwise Save / Don't Save / Cancel
    /// (when there are edits), then open it.</summary>
    internal async Task OpenRecent(string path)
    {
        if (!File.Exists(path))
        {
            if (await DesignerUi.Confirm(this, "Project not found", "This project is no longer there:\n\n" + path + "\n\nRemove it from the Recent list?", "Remove"))
                Recent.Remove(path);
            return;
        }
        if (!await MaybeSave()) return;
        OpenPath(path);
    }

    // ---------------------------------------------------------------- 0.4.16 offline Help

    /// <summary>The Help topic for what is in front of the user: the selected element (its own topic), else the page.</summary>
    public string ContextHelpTopicId()
    {
        string? vd = null, type = null, screenId = null; bool popup = false;
        if (_page == "canvas")
        {
            var sel = _canvas.Selected;
            if (sel is not null)
            {
                vd = VdObjects.Of(sel)?.VdType;
                type = (string?)sel["type"];
            }
            screenId = _canvas.Screen?.Id;
            popup = string.Equals(_canvas.Screen?.Kind, "popup", StringComparison.OrdinalIgnoreCase);
        }
        return HelpLibrary.TopicFor(_page, vd, type, screenId, popup);
    }

    /// <summary>Open the Help window (one window, reused) at a topic, or at the contextual topic when none is given.</summary>
    public HelpWindow OpenHelp(string? topicId = null)
    {
        topicId ??= ContextHelpTopicId();
        if (HelpWindow.Open is { } w && w.IsVisible) { w.Navigate(topicId); w.Activate(); return w; }
        var hw = new HelpWindow();
        hw.Navigate(topicId);
        hw.Show(this);
        HelpWindow.SetOpen(hw);
        return hw;
    }

    Menu BuildMenu()
    {
        MenuItem Item(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += (_, _) => a(); return m; }
        var file = new MenuItem { Header = "_File", Items = { Item("New Project...", () => _ = NewProject()), Item("Open Project...", () => _ = OpenProject()), BuildRecentMenu(), (CloseProjectItem = Item("Close Project", () => _ = CloseProjectCommand())), new Separator(), Item("Copy Project...", () => _ = ManageProject(ProjectManageDialog.Mode.Copy)), Item("Rename Project...", () => _ = ManageProject(ProjectManageDialog.Mode.Rename)), Item("Delete Project...", () => _ = ManageProject(ProjectManageDialog.Mode.Delete)), new Separator(), Item("Save", () => _ = Save(false)), Item("Save As...", () => _ = Save(true)), Item("Compile Runtime", () => _ = Compile()), Item("Compile Runtime As...", () => _ = Compile(pickPath: true)), Item("Restore from Runtime...", () => _ = RestoreRuntime()), new Separator(), (ExitItem = Item("Exit", Close)) } };
        var edit = new MenuItem { Header = "_Edit", Items = { Item("Undo", () => UndoRedo(true)), Item("Redo", () => UndoRedo(false)), new Separator(), Item("New Screen...", () => _ = NewScreen()), Item("New Popup...", () => _ = NewPopup()), Item("Rename / Renumber...", () => _ = RenameSelectedScreen()), Item("Screen Properties...", () => ShowScreenProperties()), Item("Duplicate Screen...", () => _ = DuplicateSelectedScreen()), Item("Delete Screen...", () => _ = DeleteSelectedScreen()), new Separator(), Item("Delete", () => _canvas.DeleteSelected()), Item("Align Left", () => _canvas.Align("left")), Item("Align Center", () => _canvas.Align("center")), Item("Align Right", () => _canvas.Align("right")), Item("Align Top", () => _canvas.Align("top")), Item("Align Middle", () => _canvas.Align("middle")), Item("Align Bottom", () => _canvas.Align("bottom")) } };
        var test = new MenuItem { Header = "_Test", Items = { Item("Test Run", () => _ = TestRun()), Item("Stop Test Run", TestRunHost.Stop) } };
        var tools = new MenuItem { Header = "T_ools", Items = { Item("Validate", () => _ = ExplicitValidate()), Item("Project Properties (Screen size)...", () => { if (_project is not null) ShowPage("station", ListEditors.Station(this, _project, MarkDirty)); }) } };
        // 0.4.16 offline Help (F1 opens the topic for the page or element in use), the five topic areas, and About.
        var help = new MenuItem { Header = "_Help" };
        help.Items.Add(new MenuItem { Header = "Help Topics", InputGesture = new KeyGesture(Key.F1), Name = "helpMenuContext" });
        ((MenuItem)help.Items[0]!).Click += (_, _) => OpenHelp();
        help.Items.Add(new Separator());
        foreach (var (label, id) in new[] { ("Getting started", "gs-overview"), ("Tag browser", "tb-overview"), ("Pop-ups", "pu-overview"), ("Security and roles", "sec-roles"), ("Animations", "an-overview"), ("Graphic elements", "el-Button") })
        {
            var tid = id;
            var m = Item(label, () => OpenHelp(tid)); m.Name = "helpMenu_" + id;
            help.Items.Add(m);
        }
        help.Items.Add(new Separator());
        help.Items.Add(Item("About Designer...", () => _ = DesignerUi.Alert(this, "Studio 500 HMI Designer", "Authoring tool for Studio 500 View projects. Workflow is modeled on Studio 5000 View Designer (create, bind, Test Run, then Compile Runtime). No Rockwell text or artwork is used. " + Studio500.View.Comms.BuildInfo.AboutLine(Program.Version))));
        return new Menu { Background = DesignerUi.Bar, Foreground = DesignerUi.Text, Items = { file, edit, test, tools, help } };
    }

    readonly RunningStatusIndicator _runInd = new();
    /// <summary>The toolbar running-status indicator (tests).</summary>
    public RunningStatusIndicator RunIndicator => _runInd;
    void OnTestRunChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(UpdateRunIndicator);
    void UpdateRunIndicator()
    {
        var st = TestRunHost.IsRunning ? Studio500.View.Comms.RunIndicatorState.Running : Studio500.View.Comms.RunIndicatorState.Stopped;
        _runInd.SetState(st, Studio500.View.Comms.RunIndicatorModel.DesignerTip(st));
        RunStateHost.Set(Studio500.View.Comms.RunStateModes.ForDesigner(TestRunHost.IsRunning));   // 0.3.12.3: edit / test_run
    }

    Control BuildToolbar()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 4) };
        void Add(string label, Action a) => row.Children.Add(DesignerUi.Btn(label, (_, _) => a(), 80));
        Add("New", () => _ = NewProject());
        Add("Open", () => _ = OpenProject());
        Add("Save", () => _ = Save(false));
        Add("Compile", () => _ = Compile());   // 0.3.12.2: one click: save if needed, validate, <Machine>/Runtime/NAME.s5r
        row.Children.Add(new Border { Width = 1, Height = 18, Background = DesignerUi.Outline, Margin = new Thickness(6, 3) });
        Add("Undo", () => UndoRedo(true));
        Add("Redo", () => UndoRedo(false));
        row.Children.Add(new Border { Width = 1, Height = 18, Background = DesignerUi.Outline, Margin = new Thickness(6, 3) });
        var kinds = new CheckBox { Content = "Show binding kinds", IsChecked = _canvas.ShowBindingKinds, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(kinds, "Badge each object with PLC / TAG / SYS / fx / PROP and draw a dashed outline on objects that use a direct PLC address");
        kinds.IsCheckedChanged += (_, _) => { _canvas.ShowBindingKinds = kinds.IsChecked == true; _canvas.Redraw(); };
        row.Children.Add(kinds);
        row.Children.Add(new Border { Width = 1, Height = 18, Background = DesignerUi.Outline, Margin = new Thickness(6, 3) });
        Add("Validate", () => _ = ExplicitValidate());   // 0.3.12.3: OK popup with the result
        Add("Test Run", () => _ = TestRun());
        Add("Stop", TestRunHost.Stop);
        // 0.3.12.1: Studio 500 Logic's 2x2 running-status indicator beside Test Run / Stop. Running while a Test Run
        // window is open, Stopped otherwise; TestRunHost.StateChanged updates it on Start, Stop and window close.
        _runInd.Margin = new Thickness(6, 0, 0, 0); _runInd.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(_runInd);
        row.Children.Add(new Border { Width = 1, Height = 18, Background = DesignerUi.Outline, Margin = new Thickness(6, 3) });
        var helpBtn = DesignerUi.Btn("Help", (_, _) => OpenHelp(), 70);   // 0.4.16 works on every page (the right panel is hidden on some)
        helpBtn.Name = "toolbarHelp";
        ToolTip.SetTip(helpBtn, "Help for what you are working on (F1)");
        row.Children.Add(helpBtn);
        UpdateRunIndicator();
        TestRunHost.StateChanged += OnTestRunChanged;
        Closed += (_, _) => { TestRunHost.StateChanged -= OnTestRunChanged; DisposePreview(); if (HelpWindow.Open is { } hw) hw.Close(); };
        return new Border { Background = DesignerUi.Bar, BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(0, 0, 1, 0), Child = row };
    }

    /// <summary>Toolbox type ids of the View Designer CommonControls ("vd:NumericDisplay" ...).</summary>
    internal const string VdToolboxPrefix = "vd:";

    Control BuildToolbox()
    {
        _toolboxBody = new StackPanel { Margin = new Thickness(8, 0, 8, 8), Spacing = 4 };
        _toolboxBody.Children.Add(DesignerUi.Hint("Click a type, then click the canvas to place it. Double-click places it in the centre. Esc cancels."));
        _toolbox.Clear();
        foreach (var (id, label) in new[] { ("button", "Button"), ("toggleSwitch", "Toggle Switch"), ("indicator", "Bit lamp"), ("numeric", "Numeric"), ("numericInput", "Numeric Input"), ("text", "Text"), ("state", "Word lamp / state text"), ("panel", "Panel"), ("image", "Image") })
        {
            var typ = id; var lab = label;
            var b = DesignerUi.Btn(label, (_, _) => StartPlace(typ, lab), 200);
            b.Tag = typ;
            b.DoubleTapped += (_, e) => { StartPlace(typ, lab); PlaceAtCenter(); e.Handled = true; };
            ToolTip.SetTip(b, "Click, then click the canvas to place a " + label + ". Double-click places it in the centre of the screen.");
            _toolbox.Add((typ, lab, b));
            _toolboxBody.Children.Add(b);
        }
        // 0.4.6 View Designer's CommonControls, placed with View Designer's default look and Properties.
        var cc = new TextBlock { Text = "CommonControls (View Designer)", FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text, Margin = new Thickness(0, 8, 0, 0) };
        _toolboxBody.Children.Add(cc);
        foreach (var def in VdObjects.All)
        {
            var typ = VdToolboxPrefix + def.VdType; var lab = def.ToolboxLabel;
            var b = DesignerUi.Btn(lab, (_, _) => StartPlace(typ, lab), 200);
            b.Tag = typ;
            b.DoubleTapped += (_, e) => { StartPlace(typ, lab); PlaceAtCenter(); e.Handled = true; };
            ToolTip.SetTip(b, "View Designer " + lab + ": click, then click the canvas to place it. Double-click places it in the centre of the screen.");
            _toolbox.Add((typ, lab, b));
            _toolboxBody.Children.Add(b);
        }
        _toolboxBody.Children.Add(DesignerUi.Hint("Nav bar is edited under Station."));
        _toolboxHeader = new Button
        {
            Content = "▼ Toolbox",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 6),
            Margin = new Thickness(4, 4, 4, 0),
            Background = Brushes.Transparent,
            Foreground = DesignerUi.Text,
            BorderBrush = DesignerUi.Outline,
            BorderThickness = new Thickness(1)
        };
        _toolboxHeader.Click += (_, _) =>
        {
            bool open = !_toolboxBody.IsVisible;
            _toolboxPinnedOpen = open && _canvas.Selected is not null;
            _toolboxBody.IsVisible = open;
            SyncToolbox(fromClick: true);
        };
        ToolTip.SetTip(_toolboxHeader, "Click to expand or collapse the Toolbox.");
        _toolboxHost = new StackPanel { Children = { _toolboxHeader, _toolboxBody } };
        return _toolboxHost;
    }

    /// <summary>Toolbox is only on the Screen / Popup canvas. It auto-collapses to a one-line header when an object
    /// is selected (Properties is open), auto-expands when nothing is selected, and can be toggled any time.</summary>
    void SyncToolbox(bool fromClick = false)
    {
        if (_toolboxHost is null || _toolboxBody is null || _toolboxHeader is null) return;
        bool onCanvas = _page == "canvas";
        _toolboxHost.IsVisible = onCanvas;
        if (!onCanvas) return;
        if (!fromClick)
        {
            if (_canvas.Selected is null)
            {
                _toolboxPinnedOpen = false;
                _toolboxBody.IsVisible = true;
            }
            else if (!_toolboxPinnedOpen)
                _toolboxBody.IsVisible = false;
        }
        _toolboxHeader.Content = _toolboxBody.IsVisible ? "▼ Toolbox (click to collapse)" : "▶ Toolbox (click to expand)";
    }

    internal bool ToolboxVisible => _toolboxHost?.IsVisible == true;
    internal bool ToolboxExpanded => _toolboxBody?.IsVisible == true;

    void ShowWelcome()
    {
        _page = "welcome";
        _center.Content = new StackPanel
        {
            Margin = new Thickness(40), Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "Studio 500 HMI Designer", FontSize = 28, FontWeight = FontWeight.Bold },
                DesignerUi.Hint("Create or open an HMI project. Test Run (F5) tries unsaved edits against the emulator. A View project is one .s5v file; Compile Runtime writes the .s5r the panel runs; Restore from Runtime turns a .s5r back into a .s5v. The 10 in panel stays Run only."),
                DesignerUi.Btn("New Project...", (_, _) => _ = NewProject(), 180),
                DesignerUi.Btn("Open Project...", (_, _) => _ = OpenProject(), 180),
                DesignerUi.Hint("Manage View projects without opening them:"),
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children =
                    {
                        DesignerUi.Btn("Copy Project...", (_, _) => _ = ManageProject(ProjectManageDialog.Mode.Copy), 140),
                        DesignerUi.Btn("Rename Project...", (_, _) => _ = ManageProject(ProjectManageDialog.Mode.Rename), 140),
                        DesignerUi.Btn("Delete Project...", (_, _) => _ = ManageProject(ProjectManageDialog.Mode.Delete), 140),
                        DesignerUi.Btn("Restore from Runtime...", (_, _) => _ = RestoreRuntime(), 170)
                    }
                }
            }
        };
        _rightPanel.IsVisible = false;
        SyncToolbox();
        UpdateStatus();
    }

    async Task NewProject()
    {
        if (!await MaybeSave()) return;
        var w = new NewProjectWizard();
        await w.ShowDialog(this);
        if (w.Result is not null) LoadProject(w.Result);
    }

    /// <summary>0.3.11.3: Copy / Rename / Delete View project. Defaults to the open project; works with none open.</summary>
    async Task ManageProject(ProjectManageDialog.Mode mode)
    {
        var initial = _project?.S5vPath ?? _project?.ManifestPath ?? _project?.SourceFolder;
        bool wasOpen = false;
        var d = new ProjectManageDialog(mode, initial)
        {
            BeforeChange = async loc =>
            {
                if (_project is null || !IsOpen(loc)) return true;
                wasOpen = true;
                TestRunHost.Stop();
                if (mode == ProjectManageDialog.Mode.Rename)
                {
                    if (!_project.Dirty) return true;
                    // 0.3.12.3: Save / Don't Save / Cancel (Don't Save renames the saved file and drops the edits).
                    return await DesignerUi.SaveChanges(this, ProjectName, "renaming it") switch
                    {
                        SaveChangesChoice.Save => await Save(false),
                        SaveChangesChoice.DontSave => true,
                        _ => false,
                    };
                }
                var msg = "Close " + _project.Manifest.Station + " and delete it?" + (_project.Dirty ? " Its unsaved changes are lost." : "");
                if (!await DesignerUi.Confirm(this, "Delete the open project", msg, "Close and delete")) return false;
                CloseProject();
                return true;
            }
        };
        await d.ShowDialog(this);
        if (d.ResultPath is null) return;
        switch (mode)
        {
            case ProjectManageDialog.Mode.Copy:
                if (await DesignerUi.Confirm(this, "Copy made", "Copied to " + d.ResultPath + ".\n\nOpen the copy now?", "Open copy") && await MaybeSave())
                    OpenPath(d.ResultPath);
                break;
            case ProjectManageDialog.Mode.Rename:
                Recent.Rename(d.Before?.ManifestPath, d.ResultPath);   // 0.3.12.3: the entry keeps its place
                if (wasOpen) OpenPath(d.ResultPath);
                else await DesignerUi.Alert(this, "Renamed", "Renamed to " + d.ResultPath + ".");
                _status.Text = "Renamed to " + d.ResultPath;
                break;
            default:
                Recent.Remove(d.Before?.ManifestPath); Recent.Remove(d.ResultPath);   // 0.3.12.3: deleted projects leave File > Recent
                if (!wasOpen) UpdateStatus();
                _status.Text = "Deleted " + d.Before?.Name + " (" + d.ResultPath + ")";
                break;
        }
    }

    bool IsOpen(ProjectLocation loc) =>
        loc.IsS5v ? _project?.S5vPath is string v && Path.GetFullPath(v) == Path.GetFullPath(loc.ManifestPath!)
        : _project?.S5vPath is null && _project?.SourceFolder is string sf && Path.GetFullPath(sf).TrimEnd('/') == Path.GetFullPath(loc.Folder).TrimEnd('/');

    /// <summary>Back to the Start page with no project open (Delete of the open project).</summary>
    internal void CloseProjectForTest() => CloseProject();
    /// <summary>0.4.5 automation: Validate with the pill and Errors list but no popup (the toolbar Validate shows one).</summary>
    internal ValidateReport? ValidateQuiet() => ValidateNow();
    /// <summary>0.4.5 automation: show a screen or popup on the canvas, as clicking it in the Project Explorer does.</summary>
    internal bool ShowScreenById(string id)
    {
        ShowCanvas(id);
        return _page == "canvas" && string.Equals(_canvas.Screen?.Id, id, StringComparison.OrdinalIgnoreCase);
    }
    internal bool HasProject => _project is not null;
    internal bool PillVisible => _pill.IsVisible;
    internal string StatusText => _status.Text ?? "";

    /// <summary>File > Close Project (tests click it); disabled with no project open.</summary>
    internal MenuItem? CloseProjectItem { get; private set; }

    /// <summary>0.3.12.3 File > Close Project: Save / Don't Save / Cancel when there are edits, then back to the start
    /// page (the Designer stays open). Cancel or a failed save stays on the project.</summary>
    internal async Task<bool> CloseProjectCommand()
    {
        if (_project is null) return false;
        if (!await MaybeSave()) return false;
        CloseProject();
        return true;
    }

    void CloseProject()
    {
        TestRunHost.Stop();
        DisposePreview();
        if (_project is not null) _project.DirtyChanged -= OnProjectDirtyChanged;
        _project = null;
        _canvas.ProjectFolder = null;
        _undo.Clear();
        _props.ResetGroupMemory();
        _props.Show(null);
        _tree.Items.Clear();
        _errors.Items.Clear();
        ShowWelcome();
        UpdateTitle();
        // 0.3.12.3: reset the status bar, pill and Errors list for the start page.
        if (_errBlock is not null) _errBlock.IsVisible = false;
        _pill.IsVisible = false;
        _status.Text = "No project open.";
        _status.Foreground = DesignerUi.Muted;
    }

    async Task OpenProject()
    {
        if (!await MaybeSave()) return;
        var path = await ProjectPickerWindow.Pick(this, new ProjectPickerOptions
        {
            Module = "View",
            Extensions = [".s5v", ".s5r", ".hmi.json"],
            Root = ProjectWriter.BrowseRoot(),
            StartFolder = ProjectWriter.BrowseRoot(),
            OpenFiles = _project?.S5vPath is string open ? [open] : [],
            BrowsePatterns = ["*.s5v", "*.S5V", "*.hmi.json", "*.s5r", "*.S5R"],
            Recent = Recent,
        });
        if (!string.IsNullOrWhiteSpace(path)) OpenPath(path);
    }

    /// <summary>0.3.12.4: Browse system... fallback used by tests and as a documented native-picker path.</summary>
    internal async Task<string?> BrowseSystemProject()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open View project",
            AllowMultiple = false,
            SuggestedStartLocation = await DesignerUi.StartFolder(this, ProjectWriter.BrowseRoot()),
            FileTypeFilter = [new FilePickerFileType("Studio 500 View project (.s5v)") { Patterns = ["*.s5v", "*.S5V"] },
                              new FilePickerFileType("Legacy HMI project, import (.hmi.json)") { Patterns = ["*.hmi.json"] },
                              new FilePickerFileType("All View files") { Patterns = ["*.s5v", "*.S5V", "*.hmi.json", "*.s5r", "*.S5R"] }]
        });
        return files.Count == 0 ? null : files[0].Path.LocalPath;
    }

    public void OpenPath(string path)
    {
        try
        {
            if (ViewFile.IsS5r(path))
            {
                _ = DesignerUi.Alert(this, "Compiled runtime", Path.GetFileName(path) + " is a compiled runtime (.s5r), not an editable project. Use File > Restore from Runtime... to restore it into an editable .s5v, then open that.");
                return;
            }
            var p = EditableProject.Load(path);
            LoadProject(p);
            if (p.Legacy) { _status.Text = ViewFile.LegacyOpenedNote; _status.Foreground = DesignerUi.Muted; }
        }
        catch (Exception ex) { _ = DesignerUi.Alert(this, "Open failed", ex.Message); }
    }

    // 0.4.4: offline Runtime (never connected, seeded values) that the canvas uses to draw objects with the runtime renderer.
    Runtime? _preview;
    string? _previewRoot;

    void DisposePreview()
    {
        _canvas.Preview = null;
        try { _preview?.Dispose(); } catch { /* ignore */ }
        _preview = null;
        try
        {
            if (_previewRoot is not null && Directory.Exists(_previewRoot) && Path.GetFileName(_previewRoot).StartsWith("studio500-view-testrun-", StringComparison.Ordinal))
                Directory.Delete(_previewRoot, recursive: true);
        }
        catch { /* temp cleanup is best-effort */ }
        _previewRoot = null;
    }

    /// <summary>Rebuild the preview runtime from the open project (tags, station, screens). A project that cannot be
    /// written yet (mid-edit) leaves the plain preview on.</summary>
    void RefreshPreview()
    {
        DisposePreview();
        if (_project is null) return;
        try
        {
            var saved = ProjectWriter.WriteTestRunCopy(_project);
            _previewRoot = Path.GetDirectoryName(saved.Folder);
            var sp = StationProject.Open(saved.ManifestPath);
            var rt = new Runtime(sp, null);
            rt.Poller.SeedForTest(PreviewSeed.Values(sp), Quality.Good);
            _preview = rt;
            _canvas.Preview = rt;
            _previewSig = PreviewSignature();
            PreviewRefreshCount++;
        }
        catch { DisposePreview(); }
    }

    /// <summary>Screen size changed (Station > Screen size): the canvas frame, chrome and content area follow the project.</summary>
    internal void ApplyDisplaySize()
    {
        if (_project is null) return;
        var (w, h, _) = Studio500.View.Comms.DisplaySettings.Resolve(_project.Station);
        _canvas.NavTouch = Studio500.View.Comms.DisplaySettings.NavTouch(_project.Station);
        _canvas.SetDisplaySize(w, h);
        _canvas.Bind(_canvas.Screen, preservePlace: true);
    }

    void LoadProject(EditableProject p)
    {
        Hc.ApplyTheme(Studio500.View.Comms.RuntimeTheme.Parse(p.Station.Theme)); // 0.4.3: the canvas chrome shows the project's runtime theme
        TestRunHost.Stop();
        if (_project is not null) _project.DirtyChanged -= OnProjectDirtyChanged;
        _project = p;
        RefreshPreview();
        _canvas.ProjectFolder = p.SourceFolder;
        _canvas.PlcRef = BindingUi.PlcRef(p);
        { var (dw, dh, _) = Studio500.View.Comms.DisplaySettings.Resolve(p.Station); _canvas.NavTouch = Studio500.View.Comms.DisplaySettings.NavTouch(p.Station); _canvas.SetDisplaySize(dw, dh); }
        _undo.Clear();
        _props.Attach(this, p, _undo);
        LastEndpointChoice = null;
        // 0.3.12.2: a .s5v in <Machine>/View/ with no usable .s5l link picks up the one .s5l in <Machine>/Logic/.
        LastAutoLink = p.S5vPath is not null ? PlcAutoLink.Apply(p) : null;
        if (LastAutoLink?.Kind == AutoLinkKind.Linked) _canvas.PlcRef = BindingUi.PlcRef(p);
        p.DirtyChanged += OnProjectDirtyChanged;
        Recent.Add(p.S5vPath);   // 0.3.12.3: File > Recent (opened, new, copy, restored, renamed)
        RebuildTree();
        var home = p.Screens.FirstOrDefault(s => s.Def.Id == p.Station.HomeScreen) ?? p.Screens.FirstOrDefault();
        if (home is not null) ShowCanvas(home.Def.Id);
        else ShowWelcome();
        ValidateNow();
        UpdateTitle();
        UpdateStatus();
        ShowAutoLink();
    }

    void ShowAutoLink()
    {
        var r = LastAutoLink;
        _linkBanner.IsVisible = r?.Kind == AutoLinkKind.Multiple;
        if (r is null) return;
        if (r.Kind == AutoLinkKind.Multiple)
            _linkBannerText.Text = $"Found {r.Files.Count} PLC projects in Logic/ ({string.Join(", ", r.Files.Select(Path.GetFileName))}). This project has no PLC project linked.";
        if (r.Note is string n) Quiet(n, r.Kind == AutoLinkKind.Linked);
    }

    /// <summary>The banner's Link PLC project... button: pick a .s5l, starting in &lt;Machine&gt;/Logic/. Linked relative
    /// (../Logic/NAME.s5l) when it is in that folder. Read only.</summary>
    async Task LinkPlcFromLogic()
    {
        if (_project is null) return;
        var start = PlcAutoLink.LogicFolder(_project) ?? ViewFile.LogicBrowseFolder(_project) ?? ProjectWriter.BrowseRoot();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Link PLC project (.s5l)",
            AllowMultiple = false,
            SuggestedStartLocation = await DesignerUi.StartFolder(this, start),
            FileTypeFilter = [new FilePickerFileType("Studio 500 Logic project (.s5l)") { Patterns = ["*.s5l", "*.S5L"] }]
        });
        if (files.Count == 0) return;
        LinkPlc(files[0].Path.LocalPath);
    }

    /// <summary>Link a picked .s5l (also the test path for the banner). Returns the error, or null.</summary>
    internal string? LinkPlc(string path)
    {
        if (_project is null) return "no project";
        if (PlcLink.SetPlcProjectFile(_project, path) is string err) { _ = DesignerUi.Alert(this, "Link PLC project", err); return err; }
        if (_project.LinkBase is string lb)
            _project.Station.PlcProjectFile = Path.GetRelativePath(Path.GetFullPath(lb), Path.GetFullPath(path)).Replace('\\', '/');
        _canvas.PlcRef = BindingUi.PlcRef(_project);
        _linkBanner.IsVisible = false;
        MarkDirty();
        Quiet("Linked PLC project: " + _project.Station.PlcProjectFile, true);
        return null;
    }

    /// <summary>A quiet status-bar message (green when ok), no dialog.</summary>
    void Quiet(string text, bool ok)
    {
        _status.Text = text;
        _status.Foreground = ok ? new SolidColorBrush(Color.FromRgb(0x8E, 0xE6, 0xA8)) : DesignerUi.Muted;
    }

    void ApplyPill(ValidationPill pill)
    {
        Pill = pill;
        _pill.IsVisible = true;
        _pillText.Text = pill.Text;
        _pill.Background = new SolidColorBrush(Color.FromArgb(pill.Color.A, pill.Color.R, pill.Color.G, pill.Color.B));
    }

    internal void ToggleErrors() { if (_errBlock is not null) _errBlock.IsVisible = !_errBlock.IsVisible; }

    void OpenErrors()
    {
        if (_errBlock is null) return;
        _errBlock.IsVisible = true;
        var first = _errors.Items.OfType<string>().FirstOrDefault(i => i.StartsWith("ERROR", StringComparison.Ordinal))
                    ?? _errors.Items.OfType<string>().FirstOrDefault(i => i.StartsWith("WARNING", StringComparison.Ordinal));
        _errors.Focus();
        if (first is not null) _errors.ScrollIntoView(first);
    }

    /// <summary>0.3.12.2 click-to-jump: the row's screen (object selected), or its project page.</summary>
    internal DiagnosticTarget JumpTo(string row)
    {
        if (_project is null) return new DiagnosticTarget(Page: null);
        var t = DiagnosticTarget.Parse(row, _project.Screens.Select(x => x.Def.Id));
        switch (t.Page)
        {
            case "screen":
                ShowCanvas(t.Screen!);
                if (t.Object is not null) _canvas.Select(t.Object);
                break;
            case "tagdb": ShowTagDatabase(); break;
            case "events": ShowProjectEvents(); break;
            case "screenselect": ShowScreenSelect(); break;
            case null: break;
            default: ShowNode(t.Page); break;
        }
        return t;
    }

    void RebuildTree()
    {
        _tree.Items.Clear();
        if (_project is null) return;
        TreeViewItem Node(string title, object tag, IEnumerable<TreeViewItem>? kids = null)
        {
            var n = new TreeViewItem { Header = title, Tag = tag, IsExpanded = true };
            if (kids is not null) foreach (var k in kids) n.Items.Add(k);
            return n;
        }
        var screens = ScreenNumbering.Sorted(_project.Screens.Where(s => !s.IsPopup), s => s.Def)
            .Select(s => ScreenNode(Node(ScreenNumbering.Label(s.Def), ("screen", s.Def.Id)), s)).ToList();
        var popups = _project.Screens.Where(s => s.IsPopup)
            .Select(s => ScreenNode(Node(s.Def.Title + "  (" + s.Def.Id + ")", ("popup", s.Def.Id)), s)).ToList();
        _tree.Items.Add(Node("Station", "station"));
        var screensRoot = Node("Screens", "screens-root", screens);
        screensRoot.ContextMenu = RootMenu(popup: false);
        _tree.Items.Add(screensRoot);
        var popupsRoot = Node("Popups", "popups-root", popups);
        popupsRoot.ContextMenu = RootMenu(popup: true);
        _tree.Items.Add(popupsRoot);
        var projectImageKids = new List<TreeViewItem>();
        foreach (var f in ImageLibrary.CustomFolders(_project.SourceFolder))
            projectImageKids.Add(Node(f, ("images-folder", ImageLibrary.ProjectPrefix + f)));
        var projectImagesNode = Node("Project Images", ("images-folder", ImageLibrary.ProjectImagesKey), projectImageKids);
        var imageKids = new List<TreeViewItem>
        {
            projectImagesNode,
            Node("Built-in", ("images-folder", ImageLibrary.BuiltinPrefix.TrimEnd('/')))
        };
        var imagesNode = Node("Images", "images", imageKids);
        var assetsNode = Node("Assets", "assets-root", new[] { imagesNode });
        var importMenu = new ContextMenu();
        var importItem = new MenuItem { Header = "Import Image..." };
        importItem.Click += (_, _) => _ = ImportProjectImage();
        importMenu.Items.Add(importItem);
        imagesNode.ContextMenu = importMenu;
        assetsNode.ContextMenu = importMenu;
        _tree.Items.Add(assetsNode);
        _tree.Items.Add(Node("Tag Database", "tagdb"));
        _tree.Items.Add(Node("PLC addresses (tags.json)", "tags"));
        _tree.Items.Add(Node("Project Events", "events"));
        _tree.Items.Add(Node("Screen select and screen tags", "screenselect"));
        _tree.Items.Add(Node("Alarms", "alarms"));
        _tree.Items.Add(Node("Users", "users"));
        _tree.Items.Add(Node("Write whitelist", "whitelist"));
    }

    void OnTree()
    {
        if (_project is null) return;
        ShowNode((_tree.SelectedItem as TreeViewItem)?.Tag);
    }

    void ShowNode(object? tag)
    {
        if (_project is null) return;
        switch (tag)
        {
            case ("screen", string id): ShowCanvas(id); break;
            case ("popup", string id): ShowCanvas(id); break;
            case "station": ShowPage("station", ListEditors.Station(this, _project, MarkDirty)); break;
            case "tags": ShowPage("tags", ListEditors.Tags(this, _project, MarkDirty)); break;
            case "tagdb": ShowTagDatabase(); break;
            case "events": ShowProjectEvents(); break;
            case "screenselect": ShowScreenSelect(); break;
            case "alarms": ShowPage("alarms", ListEditors.Alarms(this, _project, MarkDirty)); break;
            case "states": ShowPage("states", ListEditors.States(_project, MarkDirty)); break;
            case "users": ShowPage("users", ListEditors.Users(this, _project, MarkDirty)); break;
            case "help": ShowPage("help", ListEditors.HelpEditor(_project, MarkDirty)); break;
            case "whitelist": ShowPage("whitelist", ListEditors.Whitelist(this, _project, MarkDirty)); break;
            case "images": ShowPage("images", ListEditors.Images(this, _project, MarkDirty, RebuildTree)); break;
            case "assets-root": ShowPage("images", ListEditors.Images(this, _project, MarkDirty, RebuildTree)); break;
            case ("images-folder", string folder): ShowPage("images", ListEditors.Images(this, _project, MarkDirty, RebuildTree, folder)); break;
        }
    }

    void ShowCanvas(string id, bool preservePlace = false)
    {
        if (_project is null) return;
        var s = _project.Screens.FirstOrDefault(x => x.Def.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (s is null) return;
        _page = "canvas";
        // 0.3.12.4: do not Bind (which used to clear _placeType) when the Toolbox just asked to show this screen.
        _props.SetScreenScope(s.Def.Id);
        if (!string.Equals(_canvas.Screen?.Id, s.Def.Id, StringComparison.OrdinalIgnoreCase)) RefreshPreview();   // pick up tag / station edits
        _canvas.Bind(s.Def, preservePlace);
        _props.Attach(this, _project, _undo);
        if (!preservePlace) _props.Show(null, s.Def);
        _rightPanel.IsVisible = true;
        _center.Content = _canvasHost;
        SyncToolbox();
        UpdateStatus();
    }

    /// <summary>Undo or Redo, then refresh the canvas and the property pane (Convert to tag and other project-wide steps
    /// change objects the pane is showing).</summary>
    public TagDatabasePage? TagDbPage { get; private set; }
    // Toolbox and property pane; hidden on the Tag Database, Project Events and Screen select pages, which have their own forms.
    readonly DockPanel _rightPanel = new() { Width = 300, Background = DesignerUi.Panel };

    public ProjectEventsPage? EventsPage { get; private set; }
    public ScreenSelectPage? ScreenSelect { get; private set; }

    public void ShowProjectEvents()
    {
        if (_project is null) return;
        EventsPage = new ProjectEventsPage(this, _project, _undo, MarkDirty);
        ShowPage("events", EventsPage);
    }

    public void ShowScreenSelect()
    {
        if (_project is null) return;
        ScreenSelect = new ScreenSelectPage(_project, _undo, MarkDirty);
        ShowPage("screenselect", ScreenSelect);
    }

    public void ShowTagDatabase()
    {
        if (_project is null) return;
        TagDbPage = new TagDatabasePage(this, _project, _undo, MarkDirty);
        ShowPage("tagdb", TagDbPage);
    }

    void UndoRedo(bool undo)
    {
        if (undo) _undo.Undo(); else _undo.Redo();
        _canvas.Redraw();
        if (_page == "canvas") _props.Show(_canvas.Selected);
        if (_page == "tagdb" && TagDbPage is not null) { var sel = TagDbPage.Selected?.Name; TagDbPage.Refresh(); if (sel is not null) TagDbPage.Select(sel); }
        if (_page == "events" && EventsPage is not null) EventsPage.Refresh();
        if (_page == "screenselect" && ScreenSelect is not null) ScreenSelect.Load();
        if (_project is not null) RebuildTree();
        MarkDirty();
    }

    void ShowPage(string page, Control c)
    {
        _page = page;
        _rightPanel.IsVisible = page == "canvas";
        SyncToolbox();
        _center.Content = c;
    }

    internal void MarkDirty()
    {
        if (_project is null) return;
        _project.Dirty = true;
        UpdateTitle();
        UpdateStatus();
        SchedulePreviewRefresh();
    }

    // Weekend V13: live preview refresh on edit. Object edits already redraw from the live JSON; tag, Tag Database, alarm,
    // user and station edits used to reach the canvas preview only on project open or a screen switch. After an edit the
    // preview runtime is rebuilt (debounced) when that model changed, and the canvas is redrawn if it is showing.
    Avalonia.Threading.DispatcherTimer? _previewTimer;
    string? _previewSig;
    internal int PreviewRefreshCount { get; private set; }

    string PreviewSignature()
    {
        if (_project is null) return "";
        try
        {
            var o = new System.Text.Json.JsonSerializerOptions { WriteIndented = false };
            return string.Join("|",
                System.Text.Json.JsonSerializer.Serialize(_project.Station, o),
                System.Text.Json.JsonSerializer.Serialize(_project.Tags, o),
                System.Text.Json.JsonSerializer.Serialize(_project.TagDb, o),
                System.Text.Json.JsonSerializer.Serialize(_project.Alarms, o),
                System.Text.Json.JsonSerializer.Serialize(_project.Users, o));
        }
        catch { return Guid.NewGuid().ToString(); }
    }

    void SchedulePreviewRefresh()
    {
        if (_project is null) return;
        if (_previewTimer is null)
        {
            _previewTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(PreviewRefreshDelayMs) };
            _previewTimer.Tick += (_, _) => { _previewTimer!.Stop(); RefreshPreviewIfModelChanged(); };
        }
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    internal const int PreviewRefreshDelayMs = 600;

    /// <summary>Rebuild the preview runtime only when tags / Tag Database / alarms / users / station changed since the last build.</summary>
    internal bool RefreshPreviewIfModelChanged()
    {
        if (_project is null) return false;
        var sig = PreviewSignature();
        if (sig == _previewSig) return false;
        RefreshPreview();
        if (_page == "canvas") _canvas.Redraw();
        return true;
    }

    void UpdateTitle()
    {
        if (CloseProjectItem is not null) CloseProjectItem.IsEnabled = _project is not null;
        var name = _project?.Manifest.Station ?? "HMI Designer";
        Title = "Studio 500 HMI Designer - " + name + (_project?.Dirty == true ? " *" : "");
    }

    void UpdateStatus()
    {
        var bits = new List<string>();
        if (_project is null) bits.Add("No project open");
        else
        {
            bits.Add(_project.Manifest.Station);
            if (_project.Dirty) bits.Add("unsaved");
            if (_project.LoadNotes.Count > 0) bits.Add(_project.LoadNotes.Count == 1 && _project.LoadNotes[0].StartsWith("station.json") ? "station.json missing: defaults in use, Save writes it" : _project.LoadNotes.Count + " load notes (see Errors)");
            bits.Add(_project.Tags.Count + " tags, " + _project.Screens.Count + " screens");
        }
        if (_undo.CanUndo) bits.Add("Undo: " + _undo.UndoName);
        _status.Text = string.Join("   |   ", bits);
        _status.Foreground = DesignerUi.Muted;
    }

    /// <summary>Fill the Errors list and set the status pill. Errors (or warnings on an explicit Validate) open the
    /// Errors list; a clean result only shows the green "0 errors" pill (0.3.12.2: no dialog).</summary>
    ValidateReport? ValidateNow(bool explicitValidate = false)
    {
        _errors.Items.Clear();
        if (_project is null) return null;
        var r = _project.Validate();
        if (_project.Legacy) _errors.Items.Add("NOTE  " + ViewFile.LegacyOpenedNote);
        foreach (var n in _project.LoadNotes) _errors.Items.Add("NOTE  " + n);
        foreach (var e in r.Errors) _errors.Items.Add("ERROR  " + e);
        foreach (var w in r.Warnings) _errors.Items.Add("WARNING  " + w);
        if (r.Errors.Count == 0 && r.Warnings.Count == 0) _errors.Items.Add("No errors or warnings.");
        _status.Text = $"Validate: {r.Errors.Count} error(s), {r.Warnings.Count} warning(s)";
        _status.Foreground = DesignerUi.Muted;
        var pill = ValidationPill.From(r.Errors.Count, r.Warnings.Count, explicitValidate);
        ApplyPill(pill);
        if (pill.OpensErrors) OpenErrors();
        return r;
    }

    /// <summary>0.3.12.3: toolbar / Tools > Validate. The pill and Errors list as before, plus an
    /// OK popup with the result; with errors or warnings the Errors list is opened and focused after OK.</summary>
    internal async Task<ValidateReport?> ExplicitValidate()
    {
        if (_project is null) { await DesignerUi.Alert(this, "Validate", "Open or create a project first."); return null; }
        var r = ValidateNow(explicitValidate: true)!;
        await DesignerUi.Alert(this, ExplicitFeedback.ValidateTitle(r.Errors.Count), ExplicitFeedback.Validate(r.Errors.Count, r.Warnings.Count, _project!.Tags.Count, _project.Screens.Count, _project.Alarms.Count));
        if (r.Errors.Count > 0 || r.Warnings.Count > 0) OpenErrors();
        return r;
    }

    /// <summary>0.3.12.3: before New, Open, Restore, Open copy and other switches. Save (stops if the save fails or Save
    /// As is cancelled), Don't Save (continue, edits dropped), Cancel (stay on this project).</summary>
    internal async Task<bool> MaybeSave()
    {
        if (_project is null || !_project.Dirty) return true;
        switch (await DesignerUi.SaveChanges(this, ProjectName, "continuing"))
        {
            case SaveChangesChoice.Save: return await Save(false);
            case SaveChangesChoice.DontSave: return true;
            default: return false;
        }
    }

    string ProjectName => _project is null ? "" : _project.S5vPath is string v ? Path.GetFileNameWithoutExtension(v) : _project.Manifest.Station;

    bool _allowClose, _closingPromptOpen;
    /// <summary>True while the close prompt is open (tests).</summary>
    internal bool ClosingPromptOpen => _closingPromptOpen;
    internal void ShowPageForTest(object tag) => ShowNode(tag);
    internal Control? CenterContent => _center.Content as Control;
    /// <summary>The File > Exit menu item (tests click it).</summary>
    internal MenuItem? ExitItem { get; private set; }

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // A forced shutdown from the test harnesses (life.Shutdown) closes without asking.
        bool harness = e.CloseReason == WindowCloseReason.ApplicationShutdown && e.IsProgrammatic;
        if (_allowClose || harness || _project is not { Dirty: true })
        {
            TestRunHost.Stop();
            return;
        }
        e.Cancel = true;
        if (_closingPromptOpen) return;
        _ = PromptClose();
    }

    async Task PromptClose()
    {
        _closingPromptOpen = true;
        try
        {
            var c = await DesignerUi.SaveChanges(this, ProjectName, "closing");
            if (c == SaveChangesChoice.Cancel) return;
            if (c == SaveChangesChoice.Save && !await Save(false)) return;   // save failed or Save As cancelled: stay open
            _allowClose = true;
            TestRunHost.Stop();
        }
        finally { _closingPromptOpen = false; }
        Close();
    }

    void OnProjectDirtyChanged()
    {
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) { Avalonia.Threading.Dispatcher.UIThread.Post(OnProjectDirtyChanged); return; }
        UpdateTitle();
        if (_project?.Dirty == true) UpdateStatus();
    }

    internal async Task<bool> Save(bool saveAs)
    {
        if (_project is null) { await DesignerUi.Alert(this, "Save", "Open or create a project first."); return false; }
        var report = ValidateNow()!;
        if (report.HasErrors)
        {
            // 0.3.12.2: no dialog; the red pill and the Errors list (opened by ValidateNow) say why.
            _status.Text = $"Not saved: {report.Errors.Count} error(s). Click a row in Errors to go to it.";
            return false;
        }
        // 0.3.12: Save writes the .s5v file of record (S5BIN kind 3). A legacy project, or Save As, picks the .s5v.
        string? dest = _project.S5vPath;
        if (saveAs || string.IsNullOrWhiteSpace(dest))
        {
            var start = ViewFile.SaveFolder(_project) ?? ProjectWriter.BrowseRoot();
            var name = _project.S5vPath is string cur ? Path.GetFileNameWithoutExtension(cur)
                : string.IsNullOrWhiteSpace(_project.Manifest.Station) ? "project" : _project.Manifest.Station;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save View project (.s5v)",
                SuggestedFileName = name + ".s5v",
                DefaultExtension = "s5v",
                ShowOverwritePrompt = true,
                SuggestedStartLocation = await DesignerUi.StartFolder(this, start),
                FileTypeChoices = [new FilePickerFileType("Studio 500 View project (.s5v)") { Patterns = ["*.s5v"] }]
            });
            if (file is null) return false;
            dest = file.Path.LocalPath;
            if (!dest.EndsWith(".s5v", StringComparison.OrdinalIgnoreCase)) dest += ".s5v";
        }
        try
        {
            var bak = ViewFile.SaveS5v(_project, dest);
            Recent.Add(_project.S5vPath);   // 0.3.12.3: File > Recent
            UpdateTitle(); UpdateStatus();
            ValidateNow();
            Quiet("Saved " + _project.S5vPath + (bak is null ? "" : "   (previous copy: " + Path.GetFileName(bak) + ")"), true);
            return true;
        }
        catch (Exception ex) { await DesignerUi.Alert(this, "Save failed", ex.Message); return false; }
    }

    /// <summary>0.3.12: File > Restore from Runtime. Pick a .s5r (for example copied off a panel), choose where the
    /// editable .s5v goes (default ~/Bartlow/Projects), write it (never overwrites) and offer to open it.</summary>
    async Task RestoreRuntime(string? s5rPath = null)
    {
        if (!await MaybeSave()) return;
        if (s5rPath is null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Restore from Runtime: choose the compiled runtime (.s5r)",
                AllowMultiple = false,
                SuggestedStartLocation = await DesignerUi.StartFolder(this, ProjectWriter.BrowseRoot()),
                FileTypeFilter = [new FilePickerFileType("Studio 500 View runtime (.s5r)") { Patterns = ["*.s5r", "*.S5R"] }]
            });
            if (files.Count == 0) return;
            s5rPath = files[0].Path.LocalPath;
        }
        var def = ViewFile.DefaultRestorePath(s5rPath);
        var startDir = Directory.Exists(Path.GetDirectoryName(def)) ? Path.GetDirectoryName(def)! : ProjectWriter.BrowseRoot();
        var dest = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Restore from Runtime: save the editable View project (.s5v)",
            SuggestedFileName = Path.GetFileNameWithoutExtension(s5rPath) + ".s5v",
            DefaultExtension = "s5v",
            ShowOverwritePrompt = false,
            SuggestedStartLocation = await DesignerUi.StartFolder(this, startDir),
            FileTypeChoices = [new FilePickerFileType("Studio 500 View project (.s5v)") { Patterns = ["*.s5v"] }]
        });
        if (dest is null) return;
        var path = dest.Path.LocalPath;
        if (!path.EndsWith(".s5v", StringComparison.OrdinalIgnoreCase)) path += ".s5v";
        try
        {
            var r = ViewFile.Restore(s5rPath, path);
            _status.Text = "Restored " + r.Path;
            if (await DesignerUi.Confirm(this, "Restore from Runtime", $"Restored {Path.GetFileName(s5rPath)} to\n{r.Path}\n(built {r.BuiltUtc} from {r.SourceName}" + (r.PayMatchesSource ? "; matches its source exactly" : "") + ").\n\nOpen it now?", "Open"))
                OpenPath(r.Path);
        }
        catch (Exception ex) { await DesignerUi.Alert(this, "Restore refused", ex.Message); }
    }

    /// <summary>0.3.12.2 one-click Compile (toolbar and File > Compile Runtime): save first if there are unsaved edits
    /// (Save As when the project has no .s5v yet), validate, and write &lt;Machine&gt;/Runtime/NAME.s5r (folder created) with
    /// a quiet status message. Errors: nothing is written, the red pill and the Errors list show them. pickPath (File >
    /// Compile Runtime As...) asks for the .s5r path.</summary>
    internal async Task<ViewFile.CompileResult?> Compile(bool pickPath = false)
    {
        if (_project is null) { await DesignerUi.Alert(this, "Compile Runtime", "Open or create a project first."); return null; }
        var report = ValidateNow()!;
        if (report.HasErrors)
        {
            _status.Text = $"Compile refused: {report.Errors.Count} error(s). Nothing was written. Click a row in Errors to go to it.";
            await DesignerUi.Alert(this, "Compile stopped", ExplicitFeedback.CompileBlocked(report.Errors.Count, report.Warnings.Count));   // 0.3.12.3
            OpenErrors();
            return null;
        }
        switch (OneClickCompile.SaveStep(_project.Dirty, _project.S5vPath))
        {
            case "saveas": if (!await Save(true)) return null; break;
            case "save": if (!await Save(false)) return null; break;
        }
        string? outPath = null;
        if (pickPath)
        {
            var def = OneClickCompile.Destination(_project.S5vPath!);
            var dir = Path.GetDirectoryName(def)!;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Compile Runtime As (.s5r)",
                SuggestedFileName = Path.GetFileName(def),
                DefaultExtension = "s5r",
                ShowOverwritePrompt = true,
                SuggestedStartLocation = await DesignerUi.StartFolder(this, Directory.Exists(dir) ? dir : Path.GetDirectoryName(dir)!),
                FileTypeChoices = [new FilePickerFileType("Studio 500 View runtime (.s5r)") { Patterns = ["*.s5r"] }]
            });
            if (file is null) return null;
            outPath = file.Path.LocalPath;
            if (!outPath.EndsWith(".s5r", StringComparison.OrdinalIgnoreCase)) outPath += ".s5r";
        }
        try
        {
            var r = ViewFile.Compile(_project.S5vPath!, outPath, Program.Version);
            ApplyPill(ValidationPill.From(0, r.Warnings.Count, false));
            Quiet(OneClickCompile.Banner(r), true);
            await DesignerUi.Alert(this, "Compile Runtime", ExplicitFeedback.Compiled(r.Path, _project.S5vPath, r.Warnings.Count));   // 0.3.12.3
            return r;
        }
        catch (Exception ex) { await DesignerUi.Alert(this, "Compile refused", ex.Message); return null; }
    }

    internal async Task TestRun()
    {
        if (_project is null) { await DesignerUi.Alert(this, "Test Run", "Open or create a project first."); return; }
        ValidateNow();
        // 0.3.12.2: an explicit --endpoint / STUDIO500_HMI_ENDPOINT wins; else a local emulator listening on 127.0.0.1
        // (the project's port first, then the standard ports; never 44819 / 17632, never a host blocked in plc-access.json).
        var choice = await LocalEndpointProbe.Choose(_project.Station, Program.EndpointKey, EndpointProbeForTest);
        LastEndpointChoice = choice;
        Quiet("Test Run: " + choice.Reason, true);
        await TestRunHost.Start(this, _project, choice.Endpoint, startPoller: !TestRunNoPollerForTest);
    }

    public EditableProject? Project => _project;
    public ScreenCanvas Canvas => _canvas;
    public PropertyPane Properties => _props;
    public UndoStack Undo => _undo;
    public void UndoForTest() => UndoRedo(true);
    public void ShowAlarmsPage() { if (_project is not null) ShowPage("alarms", ListEditors.Alarms(this, _project, MarkDirty)); }
    public void ShowTagBrowserForDemo() { if (_project is not null) _ = TagBrowser.Pick(this, _project, null); }

    sealed class Relay(Action act) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? p) => true;
        public void Execute(object? p) => act();
    }
}
