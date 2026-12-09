// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline Avalonia ladder editor. One UI for Linux and Windows.
// Reuses Studio500.Ladder (model, layout, RungRules, AddressAssist, InstructionSets, Verify, RungEdit).
// No PLC contact and no Comms features in this build.
using Avalonia;
using Avalonia.Styling;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Text.RegularExpressions;
using Studio500.Ladder;
using Studio500.Core.Plc;
using Studio500.Core.Studio;
using Studio500.Core.Security;

namespace Studio500.Desktop;

public sealed partial class MainWindow : Window
{
    readonly LadderView _view = new();
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock _status = new() { Text = "No program open", TextWrapping = TextWrapping.NoWrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    readonly TextBlock _editStatus = new() { Text = "No Edits" };
    readonly EditorChrome _chrome;
    readonly LogicTitleBar _titleBar;
    readonly EditorStatusBar _statusBar;
    readonly MenuItem _zoomLevel = new() { IsEnabled = false, Header = "Zoom: 100%" };
    readonly string? _startupPath;

    LadderDocument? _doc;
    RungEditSession? _edit;
    int _file = 2;
    string _docsNote = "no program open";

    readonly OnlineMonitor _monitor = new();
    readonly EditorWrites _writes = new();
    bool RsLinxOnline => _monitor.ViaRsLinx && _monitor.IsOnline;
    OnlineEditSession? _online;
    readonly bool _goOnlineAtStart;
    readonly bool _uploadAtStart;
    MenuItem? _goOnlineItem;
    MenuItem? _goOfflineItem;
    readonly int? _startupZoom;

    public MainWindow(string? startupPath = null, bool demoWindows = false, bool showRungMenu = false, bool showDragDemo = false, bool demoDataEdit = false, bool goOnline = false, int? startupZoom = null, bool uploadAtStart = false)
    {
        s_logicWindows.Add(this);
        _startupPath = startupPath;
        _uploadAtStart = uploadAtStart;
        _demoWindows = demoWindows;
        _showRungMenu = showRungMenu;
        _showDragDemo = showDragDemo;
        _demoDataEdit = demoDataEdit;
        _goOnlineAtStart = goOnline;
        _startupZoom = startupZoom;
        Title = Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppLogic) + " (offline)";
        Width = 1280; Height = 800;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        StudioUi.Changed += () =>
        {
            Background = StudioUi.RegionBrush;
            if (_doc is not null) { BuildTree(); FillIssues(false); }
            RefreshStatusBar();
        };

        var menu = BuildMenu();
        _scroll.Content = _view;
        // (Logic 1.8.2): the editor area behind the ladder is ladder canvas, not grey chrome.
        _scroll.Background = StudioUi.CanvasBrush;
        StudioUi.Changed += () => _scroll.Background = StudioUi.CanvasBrush;
        _scroll.SizeChanged += (_, e) =>
        {
            _view.ViewportWidth = e.NewSize.Width;
            _view.Relayout();
        };
        _view.SelectionChanged += () =>
        {
            UpdateChrome();
            if (!string.IsNullOrEmpty(_view.SelectedAddress) && !_view.SelectedDescription) _status.Text = RsLogixMenus.EntryIsValid;
        };
        _view.RungNumberDoubleClicked += _ => StartRungEdit();
        _view.ElementDoubleClicked += OnElementDoubleClicked;
        WireRungMenu();
        WireDrag();
        WireBranches();
        // Logic 1.7.11: Up / Down step the selected rung and scroll it into view, only while the ladder has focus.
        AddHandler(KeyDownEvent, OnLadderArrowKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        var split = BuildShell(_scroll);

        _chrome = new EditorChrome(
            openSlc: () => _ = OpenProjectDialog(),
            save: () => _ = SaveNow(),
            openUpload: () => _ = UploadRead(),
            loadDocs: () => _ = LoadDocsDialog(),
            undo: () => UndoAny(),
            redo: () => UndoAny(redo: true),
            zoomIn: () => ZoomBy(LadderZoom.Step),
            zoomOut: () => ZoomBy(-LadderZoom.Step),
            zoom100: () => ZoomTo(1),
            verify: () => VerifyFile());
        _writes.GoOnlineAfterDownload = (h, p) => GoOnlineTo(h, p);
        _writes.SaveBeforeDownload = SaveProgramAsForDownload;
        _writes.StatusText = t => _status.Text = t;
        _writes.RsLinxActive = () => RsLinxOnline || (!_monitor.IsOnline && CommsTargets.Route.IsRsLinx);
        _writes.RefreshLive = () => { ApplyLive(); UpdateChrome(); };
        _writes.ForcesChanged = () => MaybeReadForces(now: true);
        _view.ForceState = ForceStateOf;
        _writes.GoOfflineNow = () => GoOffline();
        _writes.CloseProject = CloseProjectToEmpty;
        _writes.SaveProject = async () => _doc?.CurrentPath is null ? await SaveAsDialog() : await SaveNow();
        _chrome.Attach(new OnlineBarActions
        {
            IsOnline = () => _monitor.IsOnline,
            IsFaulted = () => IsFaulted(),
            CanEngineer = () => true,   // Logic 1.7.8: no editor login; the write switch still applies
            IsEmulatorTarget = () => OnlineToEmulator,
            GoOnline = () => GoOnline(),
            GoOffline = () => GoOffline(),
            Upload = () => UploadRead(),
            GotoError = () => GotoError(),
            Program = () => OnlineToEmulator
                ? SetEmulatorTestMode(EmulatorTestModeKind.Program, "Program")
                : _writes.ChangeMode(this, _monitor, PcccCommands.OperandProgram),
            Run = () => OnlineToEmulator
                ? SetEmulatorTestMode(EmulatorTestModeKind.Run, "Run")
                : _writes.ChangeMode(this, _monitor, PcccCommands.OperandRun),
            TestContinuous = () => SetEmulatorTestMode(EmulatorTestModeKind.TestContinuous, StepThroughAccess.MenuTestContinuous),
            TestSingleScan = () => SetEmulatorTestMode(EmulatorTestModeKind.TestSingleScan, StepThroughAccess.MenuTestSingleScan),
            Download = () => { FillIssues(true); OeBeforeDownload(); return _writes.DownloadNotAuto(this, _monitor, _doc); },
            EnableForces = () => _writes.ForcesUnavailable(this, "Enable Forces"),
            DisableForces = () => _writes.DisableForcesOnline(this, _monitor),
            RemoveForces = async () => { if (await _writes.RemoveAllForcesOnline(this, _monitor) && _doc is not null && ForceTable.AnyInstalled(_doc.Program)) _doc.Edit("Remove All forces (online)", ForceTable.RemoveAll); },
        });
        WireStepThrough();
        _chrome.Bar.InstructionPicked += mnemonic => InsertFromPalette(mnemonic);
        _chrome.Bar.ArmDrag += (ctrl, mnemonic) => ArmPaletteDrag(ctrl, mnemonic);
        _chrome.Bar.DisabledClick += (mnemonic, why) => _ = MessageBox(mnemonic, why);
        _chrome.Bar.BranchPicked += BranchFromIcon;
        // Logic 1.14.0: the person's own User tab (per-user setting, %APPDATA%\studio500\user-tab.json).
        if (UserTab.Load() is string utNote) _status.Text = utNote;
        _chrome.Bar.UserTabChanged += msg => _status.Text = msg + " (saved for this Windows user; Reset User tab goes back)";
        _chrome.Bar.CustomizeUserTabRequested += () => _ = CustomizeUserTab();
        _view.Zoomed += OnZoomed;
        _scroll.AddHandler(InputElement.PointerWheelChangedEvent, OnScrollWheel, RoutingStrategies.Tunnel);

        _titleBar = new LogicTitleBar(OpenPalette);
        _statusBar = new EditorStatusBar(_status);

        var root = new DockPanel();
        DockPanel.SetDock(_titleBar, Dock.Top);
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(_chrome.StandardToolbar, Dock.Top);
        DockPanel.SetDock(_chrome.Band, Dock.Top);
        DockPanel.SetDock(ReadOnlyBanner(), Dock.Top);
        DockPanel.SetDock(_statusBar, Dock.Bottom);
        root.Children.Add(_titleBar);
        root.Children.Add(menu);
        root.Children.Add(_chrome.StandardToolbar);
        root.Children.Add(_chrome.Band);
        root.Children.Add(ReadOnlyBanner());
        root.Children.Add(_statusBar);
        root.Children.Add(split);
        Content = root;

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new Relay(() => UndoAny()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new Relay(() => UndoAny(redo: true)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.OemPlus, KeyModifiers.Control), Command = new Relay(() => ZoomBy(LadderZoom.Step)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift), Command = new Relay(() => ZoomBy(LadderZoom.Step)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Add, KeyModifiers.Control), Command = new Relay(() => ZoomBy(LadderZoom.Step)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.OemMinus, KeyModifiers.Control), Command = new Relay(() => ZoomBy(-LadderZoom.Step)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Subtract, KeyModifiers.Control), Command = new Relay(() => ZoomBy(-LadderZoom.Step)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D0, KeyModifiers.Control), Command = new Relay(() => ZoomTo(1)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.K, KeyModifiers.Control), Command = new Relay(OpenPalette) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.NumPad0, KeyModifiers.Control), Command = new Relay(() => ZoomTo(1)) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control), Command = new Relay(() => _ = SaveNow()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift), Command = new Relay(() => _ = SaveAsDialog()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F1), Command = new Relay(() => HelpWindows.ShowInstructionHelp(this, (_view.SelectedElement as Studio500.Ladder.Instruction)?.Mnemonic)) });

        // the owner window X and File > Exit both land here. The first close is cancelled, the async Save / Don't Save /
        // Cancel prompt runs once (a second X while it is up is ignored), then allowClose lets the real close through.
        bool allowClose = false, closeAsking = false;
        Closing += (_, e) =>
        {
            if (allowClose) return;
            e.Cancel = true;
            if (closeAsking) return;
            closeAsking = true;
            _ = ConfirmClose(() => { allowClose = true; _monitor.Stop(); Close(); }).ContinueWith(_ => closeAsking = false, TaskScheduler.FromCurrentSynchronizationContext());
        };
        Closed += (_, _) => { _monitor.Stop(); CloseChildWindowsOnExit(); if (!AnyOtherLogicWindow(this)) StopLogicRunState(); };
        _monitor.Updated += OnLiveUpdated;

        Opened += async (_, _) =>
        {
            BuildPalette();
            StartAutoRecovery();
            if (_uploadAtStart)
                AfterShown(() => _ = UploadFromProcessor(promptSave: true));
            else if (!string.IsNullOrWhiteSpace(_startupPath) && _startupPath is not "--help" and not "-h" and not "--setup" and not "--demo-windows" and not "--show-rung-menu" and not "--demo-drag" and not "--demo-data-edit" and not "--go-online" and not "--zoom" and not "--upload")
            {
                OpenPath(_startupPath);
                // An .SLC from the Launcher (From Import, New Project, samples) is imported; ask Save As (.s5l) like
                // File > Import does. Not in screenshot or auto-online runs.
                bool quiet = _demoWindows || _showRungMenu || _showDragDemo || _demoDataEdit || _goOnlineAtStart || _startupZoom is not null || Environment.GetEnvironmentVariable(XrefCheckEnv) is { Length: > 0 } || Environment.GetEnvironmentVariable(StationCheckEnv) is { Length: > 0 } || Environment.GetEnvironmentVariable(GuardCheckEnv) is { Length: > 0 } || Environment.GetEnvironmentVariable(PickerCheckEnv) is { Length: > 0 } || Environment.GetEnvironmentVariable(ExitCheckEnv) is { Length: > 0 };
                if (!quiet && _doc is not null && _doc.CurrentPath is null && _doc.Project is not null && _startupPath.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
                    AfterShown(() => _ = SaveAsDialog());
            }
            if (_demoWindows) DemoOpenWindows();
            if (_showRungMenu) AfterShown(OpenRungMenuForShot);
            if (_showDragDemo) AfterShown(OpenDragDemo);
            if (_demoDataEdit) AfterShown(OpenDataEditShot);
            if (_goOnlineAtStart) AfterShown(() => _ = AutoGoOnline());
            if (_startupZoom is int zp) AfterShown(() => ZoomTo(zp / 100.0));
            // Screenshot aid (like --show-rung-menu): STUDIO500_SHOW_FILE_MENU=file|recent|import|export opens that menu.
            if (Environment.GetEnvironmentVariable("STUDIO500_SHOW_FILE_MENU") is { Length: > 0 } fm) AfterShown(() => ShowFileMenuForShot(fm));
            if (Environment.GetEnvironmentVariable(XrefCheckEnv) is { Length: > 0 } xc) AfterShown(() => RunXrefCheck(xc));
            if (Environment.GetEnvironmentVariable(StationCheckEnv) is { Length: > 0 } sc) AfterShown(() => RunStationCheck(sc));
            if (Environment.GetEnvironmentVariable(GuardCheckEnv) is { Length: > 0 } gc) AfterShown(() => RunGuardCheck(gc));
            if (Environment.GetEnvironmentVariable(PickerCheckEnv) is { Length: > 0 } pc) AfterShown(() => RunPickerCheck(pc));
            if (Environment.GetEnvironmentVariable(ExitCheckEnv) is { Length: > 0 } ec) AfterShown(() => RunExitCheckPrep(ec));
        };
    }

    MenuItem? _fileMenu, _recentMenu, _importMenu, _exportMenu;

    /// <summary>Logic 1.7.11: the rung Up / Down moves to. No rung selected: Down goes to the first rung, Up to the last.</summary>
    public static int NextRung(int current, int count, int delta)
    {
        if (count <= 0) return -1;
        if (current < 0) return delta > 0 ? 0 : count - 1;
        return Math.Clamp(current + delta, 0, count - 1);
    }

    /// <summary>True when the arrow keys belong to the ladder: focus is on the ladder view or its scroller (or nowhere in
    /// this window), never a text box, combo, list, tree, menu or an open dialog / search bar.</summary>
    internal bool LadderOwnsArrows()
    {
        var f = FocusManager?.GetFocusedElement();
        if (f is null) return true;
        if (ReferenceEquals(f, _view) || ReferenceEquals(f, _scroll) || ReferenceEquals(f, this)) return true;
        return false;
    }

    void OnLadderArrowKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down)) return;
        if (_doc is null || !LadderOwnsArrows()) return;
        int n = _view.RungCount;
        int next = NextRung(_view.SelectedRung, n, e.Key == Key.Down ? 1 : -1);
        if (next < 0) return;
        _view.Select(next, null);
        if (!RungInView(next)) ScrollToRung(next);
        _view.Focus();
        e.Handled = true;
    }

    // ---------------- Logic 1.7.9: run-state file logic-<pid>.json ----------------
    static RunStateWriter? s_logicRunState;
    static readonly List<MainWindow> s_logicWindows = new();
    /// <summary>This process's logic-&lt;pid&gt;.json writer (created on first use, deleted when the last Logic window closes).</summary>
    static RunStateWriter LogicRunState => s_logicRunState ??= new RunStateWriter(RunStateFiles.Logic, "offline");
    static bool AnyOtherLogicWindow(MainWindow me) { s_logicWindows.Remove(me); return s_logicWindows.Count > 0; }
    static void StopLogicRunState() { s_logicRunState?.Stop(); s_logicRunState = null; }

    /// <summary>the owner when Logic closes, close every child window it opened, including a Cross Reference window that
    /// is collapsed to its tab (hidden, so Avalonia does not close it with its owner) and any data file window.</summary>
    internal int CloseChildWindowsOnExit()
    {
        var kids = _children.ToList();
        _xrefTabs.Clear();
        foreach (var c in kids) { try { c.Close(); } catch { } }
        _children.Clear();
        return kids.Count;
    }

    void ShowFileMenuForShot(string which)
    {
        if (_fileMenu is null) return;
        _fileMenu.IsSubMenuOpen = true;
        var sub = which switch { "recent" => _recentMenu, "import" => _importMenu, "export" => _exportMenu, _ => null };
        if (sub is not null) AfterShown(() => { if (sub == _recentMenu) FillRecentFiles(sub); sub.IsSubMenuOpen = true; });
    }

    Menu BuildMenu()
    {
        var file = new MenuItem { Header = "_File" };
        _fileMenu = file;
        // Studio 500 File menu standard (-, docs/studio500-file-menu-standard.md): Open and Recent Files
        // show native projects (.s5l); outside formats are under Import and Export. An RSLogix .RSS also opens here,
        // read-only; it is never written.
        file.Items.Add(Item("_Open...", async () => await OpenProjectDialog(), Key.O, KeyModifiers.Control));
        var recent = new MenuItem { Header = "_Recent Files" };
        recent.Items.Add(new MenuItem { Header = RecentStore.NoRecentText, IsEnabled = false });
        recent.SubmenuOpened += (_, _) => FillRecentFiles(recent);
        _recentMenu = recent;
        file.Items.Add(recent);
        // the owner File > Close Project (disabled with no project open).
        _closeProjectItem = Item("_Close Project", async () => await CloseProjectAsync());
        file.SubmenuOpened += (_, _) => { if (_closeProjectItem is not null) _closeProjectItem.IsEnabled = _doc is not null; };
        file.Items.Add(_closeProjectItem);
        file.Items.Add(new Separator());
        file.Items.Add(Item("_Save", async () => await SaveNow(), Key.S, KeyModifiers.Control));
        file.Items.Add(Item("Save _As...", async () => await SaveAsDialog(), Key.S, KeyModifiers.Control | KeyModifiers.Shift));
        file.Items.Add(new Separator());
        var import = new MenuItem { Header = "_Import" };
        import.Items.Add(Item("RSLogix 500 (._SLC)...", async () => await ImportSlcDialog()));
        import.Items.Add(Item("PLC _upload folder...", async () => await OpenFolderDialog()));
        import.Items.Add(Item("_Documentation (.EAS, RUNGS.txt) into this project...", async () => await LoadDocsDialog()));
        file.Items.Add(import);
        _importMenu = import;
        var export = new MenuItem { Header = "_Export" };
        _exportMenu = export;
        export.Items.Add(Item("RSLogix 500 (._SLC)...", async () => await ExportSlcDialog()));
        file.Items.Add(export);
        AddReportMenus(file, import, export);   // Logic 1.19.0 (proposed): Print / Reports, documentation CSV and database import and export
        file.Items.Add(new Separator());
        file.Items.Add(Item("E_xit", () => Close(), Key.Q, KeyModifiers.Control));

        var edit = new MenuItem { Header = "_Edit" };
        edit.Items.Add(Item("Start _Rung Edits", () => StartRungEdit(), Key.E, KeyModifiers.Control | KeyModifiers.Shift));
        edit.Items.Add(Item("_Accept Rung", () => _ = AcceptEditAsync(), Key.Enter, KeyModifiers.Control));
        edit.Items.Add(Item("_Test Edits", () => _ = TestEditsAsync()));
        edit.Items.Add(Item("A_ssemble Edits", () => _ = AssembleEditsAsync()));
        edit.Items.Add(Item("_Untest Edits", () => _ = UntestEditsAsync()));
        edit.Items.Add(Item("Cancel _Edits", () => _ = CancelEditsAsync()));
        edit.Items.Add(Item("_Cancel Rung Edit", () => _ = CancelEditAsync(), Key.X, KeyModifiers.Control | KeyModifiers.Shift));
        edit.Items.Add(new Separator());
        edit.Items.Add(Item("Insert (rung below)", () => _ = InsertEmptyRung(true), Key.Insert, KeyModifiers.None));
        edit.Items.Add(Item("Insert rung _above", () => _ = InsertEmptyRung(false)));
        edit.Items.Add(Item("A_ppend (rung at the end)", () => _ = AppendRung()));
        edit.Items.Add(Item("_Delete rung", () => _ = DeleteRung(), Key.Delete, KeyModifiers.Control));
        edit.Items.Add(new Separator());
        edit.Items.Add(Item("_Undo", () => UndoAny(), Key.Z, KeyModifiers.Control));
        edit.Items.Add(Item("_Redo", () => UndoAny(redo: true), Key.Y, KeyModifiers.Control));
        edit.Items.Add(new Separator());
        edit.Items.Add(Item("Edit _instruction...", () => _ = EditInstruction()));
        edit.Items.Add(Item("Edit _Description...", () => _ = EditAddressDoc()));
        edit.Items.Add(Item("Edit rung _comment...", () => _ = EditRungComment()));
        edit.Items.Add(Item("_Delete instruction", () => DeleteInstruction(), Key.Delete, KeyModifiers.None));
        // Dec 2026: the pre-download checks live in Edit, like RSLogix 500. Verify File and Verify Project moved here from Tools.
        edit.Items.Add(new Separator());
        edit.Items.Add(Item(VerifyFileMenuText, () => VerifyFile(), Key.F7, KeyModifiers.None));
        edit.Items.Add(Item(VerifyProjectMenuText, () => VerifyProject(), Key.F7, KeyModifiers.Shift));

        var view = new MenuItem { Header = "_View" };
        view.Items.Add(Item("Zoom _In", () => ZoomBy(LadderZoom.Step), Key.OemPlus, KeyModifiers.Control));
        view.Items.Add(Item("Zoom _Out", () => ZoomBy(-LadderZoom.Step), Key.OemMinus, KeyModifiers.Control));
        view.Items.Add(Item("Zoom _100%", () => ZoomTo(1), Key.D0, KeyModifiers.Control));
        view.Items.Add(_zoomLevel);
        var showComments = new MenuItem
        {
            Header = "Show rung _comments",
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = true
        };
        showComments.Click += (_, _) =>
        {
            _view.ShowComments = showComments.IsChecked == true;
            _view.Relayout();
        };
        view.Items.Add(showComments);
        var showResults = new MenuItem { Header = "_Results", ToggleType = MenuItemToggleType.CheckBox, IsChecked = true };
        showResults.Click += (_, _) => SetResultsVisible(showResults.IsChecked == true);
        view.Items.Add(showResults);
        view.Items.Add(new Separator());
        var theme = new MenuItem { Header = "_Theme" };
        theme.Items.Add(Item("_Light", () => StudioUi.Set(ThemeVariant.Light)));
        theme.Items.Add(Item("_Dark", () => StudioUi.Set(ThemeVariant.Dark)));
        theme.Items.Add(Item("_System", () => StudioUi.Set(ThemeVariant.Default)));
        view.Items.Add(theme);
        view.Items.Add(Item("P_roperties...", () =>
        {
            var w = new AddressDisplayWindow();
            if (IsVisible) _ = w.ShowDialog(this); else w.Show();
            _view.Relayout();
        }));
        view.Items.Add(Item("Data File _Properties...", () => ShowDataProperties()));
        view.Items.Add(Item("S2 _STATUS", () => OpenDataWindow("S2", false)));
        var forces = new MenuItem { Header = "Force _Files" };
        forces.Items.Add(Item("O0 - OUTPUT", () => { if (_doc is not null) ShowChild(NewForceWindow('O')); }));
        forces.Items.Add(Item("I1 - INPUT", () => { if (_doc is not null) ShowChild(NewForceWindow('I')); }));
        forces.Items.Add(ForceListMenuItem());   // Logic 1.16 work: MainWindow.FindReplace.cs
        view.Items.Add(forces);
        view.Items.Add(new Separator());
        view.Items.Add(Item("_Sequence...", () => ShowSequenceView()));

        var tools = new MenuItem { Header = "_Tools" };
        // Logic 1.7.8: no Log in, Log out or user management in Logic. The editor has no login, like RSLogix 500;
        // logins live at the View runtime. Shop-floor accounts are kept in Setup > Tools > Users.
        // Item 14: no separate "Write data table" dialog. Values are changed in the data file window
        // (RSLogix help 199543: click a cell, type, Tab or Enter; 210708: Toggle Bit).
        tools.Items.Add(Item("Start S_tation", () => _ = StartStationFromLogic()));
        tools.Items.Add(Item("PLC write _log...", () => _ = _writes.ToggleWriteLog(this)));
        tools.Items.Add(new Separator());
        tools.Items.Add(BuildTrendMenu());
        tools.Items.Add(CompareMenuItem());   // Tools > Compare; MainWindow.Compare.cs
        tools.Items.Add(new Separator());
        tools.Items.Add(Item(MachineSimMenuHeader, () => _ = OpenMachineSim()));

        var comms = BuildCommsMenu();

        var help = new MenuItem { Header = "_Help" };
        help.Items.Add(Item("_Contents", () => HelpWindows.ShowContents(this, LogicRevision.Contents())));
        help.Items.Add(Item("_Reference manuals...", () => ShowReferences()));
        help.Items.Add(Item("_Instruction Help", () => HelpWindows.ShowInstructionHelp(this, (_view.SelectedElement as Studio500.Ladder.Instruction)?.Mnemonic), Key.F1));
        help.Items.Add(Item("_Keyboard Shortcuts", () => HelpWindows.ShowShortcuts(this, Studio500.Core.StudioProduct.Shortcuts(Studio500.Core.StudioProduct.AppLogic))));
        help.Items.Add(new Separator());
        help.Items.Add(Item("_About " + Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppLogic) + "...", () => HelpWindows.ShowAbout(this, Studio500.Core.StudioProduct.AppLogic, LogicRevision.AboutText())));

        var search = BuildSearchMenu();   // Logic 1.16 work: MainWindow.FindReplace.cs (Goto is added there)
        return new Menu { ItemsSource = new object[] { file, edit, search, view, tools, comms, help } };

    }

    static MenuItem Item(string header, Action act, Key? key = null, KeyModifiers mods = KeyModifiers.None)
    {
        var m = new MenuItem { Header = header };
        if (key is { } k)
        {
            m.InputGesture = new KeyGesture(k, mods);
            m.HotKey = new KeyGesture(k, mods);
        }
        m.Click += (_, _) => act();
        return m;
    }

    static MenuItem Item(string header, Func<Task> act, Key? key = null, KeyModifiers mods = KeyModifiers.None)
    {
        var m = new MenuItem { Header = header };
        if (key is { } k) m.InputGesture = new KeyGesture(k, mods);
        m.Click += async (_, _) =>
        {
            // Retest #41 (25 Nov 2026): an exception from a menu action is logged and shown; Logic stays open.
            try { await act(); }
            catch (Exception ex)
            {
                var path = CrashLog.Write("Menu " + header, ex);
                try { if (CrashLog.MainWindow is { IsVisible: true } w) await Ui.Message(w, "Studio 500 Logic", CrashLog.Message(ex, path)); } catch { }
            }
        };
        return m;
    }

    /// <summary>File &gt; Open: the configured Projects folder, native .s5l only .</summary>
    /// <summary>File &gt; Open, toolbar Open, Ctrl+O, palette (Logic 1.7.10): the Studio 500 Project Picker on
    /// .s5l projects, starting in the open project's folder. The open project cannot be renamed or deleted from it. After
    /// a pick, Save / Don't Save / Cancel runs before the open project is replaced.</summary>
    async Task OpenProjectDialog()
    {
        var current = _doc?.CurrentPath;
        var path = await ProjectPickerWindow.Pick(this, LogicPickerOptions(current));
        if (path is null) return;
        if (!await ConfirmSave("open another file")) return;
        OpenPath(path);
    }

    internal static ProjectPickerOptions LogicPickerOptions(string? current) => new()
    {
        Module = "Logic",
        Extensions = new[] { ".s5l", ".rss" },
        StartFolder = current is null ? null : Path.GetDirectoryName(current),
        OpenFiles = current is null ? Array.Empty<string>() : new[] { current },
    };

    /// <summary>File &gt; Recent Files: the last 5 native projects .</summary>
    void FillRecentFiles(MenuItem menu) =>
        RecentMenu.Fill(menu.Items, RecentKind.Logic, async path => { if (await ConfirmSave("open another file")) OpenPath(path); });

    public const int RecentFilesCount = 5;

    /// <summary>File &gt; Import &gt; RSLogix 500 (.SLC): creates a new native project and asks Save As into the
    /// Projects folder. The .SLC and its text files are only read. Never .RSS.</summary>
    async Task ImportSlcDialog()
    {
        if (!await ConfirmSave("import another program")) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import RSLogix 500 (.SLC)",
            AllowMultiple = false,
            SuggestedStartLocation = await ProjectsFolderUi.Start(StorageProvider),
            FileTypeFilter = new[] { new FilePickerFileType("RSLogix 500 library (.SLC)") { Patterns = new[] { "*.SLC", "*.slc" } } }
        });
        if (files.Count == 0) return;
        if (!ImportSlc(files[0].Path.LocalPath)) return;
        await SaveAsDialog();
    }

    bool ImportSlc(string slcPath)
    {
        try
        {
            GoOffline();
            CancelEdit();
            CloseChildWindows();
            var doc = LadderDocument.ImportSlc(slcPath, LogicRevision.Version);
            var (eas, rungs) = DocsLoader.FindSidecars(slcPath);
            var db = DocsLoader.FindDatabaseFiles(slcPath);
            _docsNote = $"imported: {(eas is null ? "no .EAS" : Path.GetFileName(eas))}, {(rungs is null ? "no RUNGS.txt" : Path.GetFileName(rungs))}"
                + (db.Count == 0 ? "" : ", " + string.Join(", ", db.Values.Select(v => Path.GetExtension(v).ToUpperInvariant())));
            AttachDocument(doc);
            _status.Text = $"Imported {Path.GetFileName(slcPath)} (not saved yet: File > Save As writes the .s5l project)  {_docsNote}";
            return true;
        }
        catch (Exception ex)
        {
            _ = MessageBox("Import failed", ex.Message);
            return false;
        }
    }

    /// <summary>File &gt; Export &gt; RSLogix 500 (.SLC): NAME.SLC plus its text files, into a new folder (never overwrites).</summary>
    async Task ExportSlcDialog()
    {
        if (_doc is null) { await MessageBox("Export", "Open or import a program first."); return; }
        if (_doc.ReadOnlyReason is { } roX) { await MessageBox("Export", _doc.RssSource is not null ? "This project was opened read-only from an .RSS. Use File > Save As first (it asks for the processor and writes a .s5l), then File > Export." : roX); return; }
        if (_edit is not null) { await MessageBox("Export", "Accept or cancel the rung edit first (Ctrl+Enter to accept, Ctrl+Shift+X to cancel)."); return; }
        if (_doc.Project is null) _doc.Project = LogicProject.FromProgram(_doc.Program, LadderApi.SafeProjectName(_doc.Program.Name) is { Length: > 0 } nm ? nm : "Program");
        var def = _doc.CurrentPath is string cur && LogicProjectArchive.IsProjectPath(cur)
            ? LogicProject.DefaultExportFolder(cur, DateTime.Now)
            : (ProjectLayout.MachineDirForSource(_doc.Program.Source ?? "", ProjectsFolder.Current()) is { } em
                ? Path.Combine(em, ProjectLayout.Exports, DateTime.Now.ToString("yyyyMMdd-HHmmss"))
                : Path.Combine(ProjectsFolder.Current(), ProjectLayout.DefaultCustomer, _doc.Project.BaseName, ProjectLayout.Exports, DateTime.Now.ToString("yyyyMMdd-HHmmss")));
        IStorageFolder? start = null;
        try { Directory.CreateDirectory(Path.GetDirectoryName(def)!); start = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(def)!); } catch { }
        var ans = await Ui.Ask(this, "Export RSLogix 500 (.SLC)",
            "Export " + _doc.Project.BaseName + ".SLC and its text files to\n" + def + "\n\nExport never overwrites a file. Choose Other folder to pick a different empty folder.",
            "Export", "Other folder...", "Cancel");
        string folder;
        if (ans == "Export") folder = def;
        else if (ans == "Other folder...")
        {
            var got = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Export to folder", SuggestedStartLocation = start ?? await ProjectsFolderUi.Start(StorageProvider) });
            if (got.Count == 0) return;
            folder = got[0].Path.LocalPath;
        }
        else return;
        try
        {
            var res = _doc.ExportSlc(folder);
            var lines = res.Select(r => Path.GetFileName(r.Path) + "  sha256 " + r.Sha256[..16] + "..."
                + (r.SourceSha256 is null ? "" : r.SourceSha256 == r.Sha256 ? "  (identical to the imported file)" : "  (changed from the imported file)"));
            _status.Text = "Exported " + string.Join(", ", res.Select(r => Path.GetFileName(r.Path))) + " to " + folder;
            var notes = _doc.Project?.LastExportNotes ?? [];
            await MessageBox("Export RSLogix 500 (.SLC)", "Wrote to " + folder + ":\n\n" + string.Join("\n", lines)
                + (notes.Count == 0 ? "" : "\n\n" + string.Join("\n", notes))
                + "\n\nOpen the .SLC in RSLogix 500 on Windows (File > Open, type .SLC). .RSS is never written.");
        }
        catch (Exception ex) { await MessageBox("Export failed", ex.Message); }
    }

    async Task OpenFolderDialog()
    {
        if (!await ConfirmSave("open another file")) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open upload folder",
            AllowMultiple = false
            , SuggestedStartLocation = await ProjectsFolderUi.Start(StorageProvider)
        });
        if (folders.Count > 0) OpenPath(folders[0].Path.LocalPath);
    }

    async Task LoadDocsDialog()
    {
        if (_doc is null)
        {
            await MessageBox("Load documentation", "Open a program first.");
            return;
        }
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load .EAS and/or RUNGS.txt (read only)",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Documentation") { Patterns = new[] { "*.EAS", "*.eas", "*_RUNGS.txt", "*_rungs.txt" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } }
            }
        });
        if (files.Count == 0) return;
        var names = files.Select(f => f.Path.LocalPath).ToList();
        string? eas = names.FirstOrDefault(f => f.EndsWith(".eas", StringComparison.OrdinalIgnoreCase));
        string? rt = names.FirstOrDefault(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
        if (eas is null && rt is null)
        {
            await MessageBox("Load documentation", "Pick a .EAS file and/or a *_RUNGS.txt file.");
            return;
        }
        var docs = DocsLoader.Load(eas, rt, _doc.Program.Docs);
        _doc.Edit("Load documentation", p => { p.Docs = docs; p.ApplyDocs(); });
        _docsNote = $"docs: {(eas is null ? "no new .EAS" : Path.GetFileName(eas))}, {(rt is null ? "no new RUNGS.txt" : Path.GetFileName(rt))}";
        _status.Text = (_status.Text ?? "").Split(new[] { "  docs:" }, StringSplitOptions.None)[0] + "  " + _docsNote;
        RefreshCanvas(true);
    }

    public void OpenPath(string path)
    {
        if (RecoveryGate(path)) return;   // crash recovery prompt (MainWindow.Recovery.cs); it calls OpenPath again after the choice
        try
        {
            GoOffline();
            CancelEdit();
            CloseChildWindows();
            LadderDocument doc;
            if (LogicProjectArchive.IsProjectPath(path))
            {
                if (_recoverNext is { } rec && string.Equals(rec.ProjectPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                {
                    _recoverNext = null;
                    doc = LadderDocument.OpenRecovered(rec);
                    _docsNote = "RECOVERED from the auto-save of " + rec.SavedLocal.ToString("h:mm:ss tt") + "; not saved yet (File > Save writes the project)";
                }
                else
                {
                    doc = LadderDocument.OpenProject(path);
                    _docsNote = "project";
                }
                if (doc.Project!.ReadOnlyNewerFormat) _docsNote += " (newer format: read-only, Save refused)";
                if (doc.Project.OpenedLegacyZip) _docsNote += ". " + LogicProjectArchive.LegacyOpenedStatus;
            }
            else if (Studio500.Ladder.Rss.RssImport.IsRssPath(path))
            {
                // RSLogix 500 .RSS: read in full = editable (Save writes a NEW .RSS or a .s5l); otherwise read-only.
                // The .RSS itself is only read.
                doc = LadderDocument.OpenRss(path);
                _docsNote = (doc.ReadOnlyReason is null ? ".RSS: " : "READ-ONLY .RSS: ") + Studio500.Ladder.Rss.RssImport.Summary(doc.RssSource!);
            }
            else if (!Directory.Exists(path) && path.EndsWith(".slc", StringComparison.OrdinalIgnoreCase))
            {
                // An .SLC given on the command line (Launcher tiles, samples) is imported, not opened: the result is a
                // new, unsaved project and File > Save asks Save As (.s5l). The .SLC is only read.
                ImportSlc(path);
                return;
            }
            else
            {
                var program = LadderApi.Load(path);
                program.UploadSourceFolder = Path.GetFullPath(path);
                _docsNote = "no documentation (File > Import > Documentation)";
                doc = new LadderDocument(program) { ReadOnlyReason = LadderApi.UploadReadOnlyReason(program) };   // ML1400 upload with undecoded rungs
            }
            AttachDocument(doc);
            var proc = InstructionSets.ProcessorOf(doc.Program);
            var src = InstructionSets.ProcessorSource(doc.Program);
            _status.Text = $"{Path.GetFileName(path)}  processor: {proc ?? "unknown"} ({src})  files: {doc.Program.Files.Count}  {_docsNote}";
            if (LogicProjectArchive.IsProjectPath(path)) RecentStore.Record(path, RecentKind.Logic);
        }
        catch (Studio500.Ladder.Rss.RssFormatException ex)
        {
            _ = MessageBox("Open .RSS failed", Path.GetFileName(path) + " could not be opened. Nothing was changed.\n\n" + ex.Message);
        }
        catch (Exception ex)
        {
            string title = ex.Message.Contains("is not an upload set", StringComparison.Ordinal) ? "Open upload folder" : "Open failed";
            _ = MessageBox(title, ex.Message);
        }
    }

    void AttachDocument(LadderDocument doc)
    {
        _doc = doc;
        _doc.Changed += () => { BuildTree(); RefreshCanvas(true); FillIssues(false); };
        var first = doc.Program.Files.FirstOrDefault(f => f.Rungs.Count > 0) ?? doc.Program.Files.FirstOrDefault();
        _file = first?.Number ?? 2;
        BuildTree();
        RefreshCanvas(false);
        FillIssues(false);
        UpdateTitle();
    }

    void ShowReferences()
    {
        ShowChild(new ReferencesWindow(_doc?.Program));
    }

        LadderProgram VisibleProgram => _oe is { } eo && (eo.HasLocalEdit || eo.Proc.HasEdits) ? eo.ViewProgram() : _online is not null ? _online.ViewProgram() : _edit is not null ? _edit.Work : _doc!.Program;

    void RefreshCanvas(bool keep)
    {
        if (_doc is null) { _view.SetProgram(null, _file); return; }
        var p = VisibleProgram;
        var unhealthy = RungHealth.Problems(p, _file);
        _view.Unhealthy = unhealthy;
        if (_oe is { } eo && (eo.HasLocalEdit || eo.Proc.HasEdits))
        {
            // processor zones (I/R/D) and the rung under edit (e/r/i/d), help 199378.
            _view.EditRung = eo.HasLocalEdit && eo.LocalFile == _file && eo.LocalKind != OnlineAcceptKind.Delete ? eo.LocalIndex : null;
            var mk = eo.Markers(_file);
            _view.RungMarkers = mk.Count > 0 ? mk : null;
        }
        else if (_online is { } oe && oe.File == _file && oe.Phase != OnlineEditPhase.Idle)
        {
            _view.EditRung = null;
            _view.RungMarkers = oe.Markers();
        }
        else
        {
            _view.RungMarkers = null;
            _view.EditRung = _edit is { File: var ef, Index: var ei } && ef == _file ? ei : null;
        }
        _view.SetProgram(p, _file, keep);
        UpdateChrome();
        BuildPalette();
    }

    async Task GoOnline()
    {
        if (_doc is null)
        {
            await MessageBox("Go Online", "Open a program first.");
            return;
        }
        if (RefuseReadOnly("Go Online")) return;
        if (RefuseRssDocument("Go Online")) return;
        if (_edit is not null)
        {
            await MessageBox("Go Online", "Accept or cancel the rung edit first.");
            return;
        }
        if (_monitor.IsOnline)
        {
            await MessageBox("Go Online", "Already online at " + _monitor.Live.PlcIp + ":" + _monitor.Live.Port + ".");
            return;
        }
        if (_monitor.IsConnecting)
        {
            await MessageBox("Go Online", "Go Online is still connecting to " + _monitor.ConnectingTo + ". Wait for it to finish or fail.");
            return;
        }
        string ip = CommsTargets.Ip;
        int port = CommsTargets.Port;
        int poll = OnlineMonitor.DefaultPollMs;
        var sel = CommsTargets.Selected();
        var ipBox = new TextBox { Text = ip, Width = 180 };
        var portBox = new TextBox { Text = port.ToString(), Width = 80 };
        var pollBox = new TextBox { Text = poll.ToString(), Width = 80 };
        var note = new TextBlock
        {
            Text = (sel is null ? "No saved target. " : "Default target: " + sel.Name + ". ") +
                "Monitor polls with PCCC 0xA2 (250-500 ms). Writes to a PLC on the PLC write allowlist need a confirm dialog and go to the write log. Other IPs stay protected.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        var form = new StackPanel { Spacing = 6 };
        form.Children.Add(note);
        form.Children.Add(Ui.LabeledRow("PLC IP:", ipBox));
        form.Children.Add(Ui.LabeledRow("Port:", portBox));
        form.Children.Add(Ui.LabeledRow("Poll ms:", pollBox));
        CommsPathPicker? pickRef = null;
        var pick = new CommsPathPicker(sel?.Comms, sel?.RsLinxTopic, () => { ipBox.IsEnabled = portBox.IsEnabled = !(pickRef?.IsRsLinx ?? false); });
        pickRef = pick;
        ipBox.IsEnabled = portBox.IsEnabled = !pick.IsRsLinx;
        foreach (var row in pick.Rows()) form.Children.Add(row);
        var ok = new Button { Content = "Go Online", MinWidth = 100 };
        var cancel = new Button { Content = "Cancel", MinWidth = 80 };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        bar.Children.Add(ok);
        bar.Children.Add(cancel);
        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(form);
        root.Children.Add(bar);
        var w = new Window
        {
            Title = "Go Online",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = root
        };
        bool accepted = false;
        ok.Click += (_, _) => { accepted = true; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        await w.ShowDialog(this);
        if (!accepted) return;
        if (pick.IsRsLinx)
        {
            if (pick.Problem() is string rslNo) { await MessageBox("Go Online", rslNo); return; }
            if (!int.TryParse((pollBox.Text ?? "").Trim(), out poll)) poll = OnlineMonitor.DefaultPollMs;
            var rroute = Studio500.Core.Plc.CommsRoute.RsLinx(pick.SelectedTopic!.Name);
            _status.Text = "Asking " + rroute.Text + "...";
            var rerr = await _monitor.StartAsync("", 0, _doc.Program, poll, route: rroute);
            if (rerr is not null)
            {
                _status.Text = "Offline. " + rerr;
                await MessageBox("Go Online failed", rerr);
                return;
            }
            ApplyLive();
            OeAfterGoOnline();
            _status.Text = "Online through " + rroute.Text + " at " + _monitor.Live.PlcIp + ". Monitor only (reads through RSLinx every " + _monitor.PollMs + " ms).";
            return;
        }
        var split = Studio500.Core.Plc.PlcConnectionStore.SplitHostPort(ipBox.Text);
        if (split.Error is string splitErr) { await MessageBox("Go Online", splitErr); return; }
        ip = split.Host;
        if (string.IsNullOrWhiteSpace(ip) || ip is "0.0.0.0" or "::" or "[::]")
        {
            await MessageBox("Go Online", "Enter a specific PLC address, not 0.0.0.0.");
            return;
        }
        if (split.Port is int typedPort) port = typedPort;
        else if (!int.TryParse((portBox.Text ?? "").Trim(), out port) || port is < 1 or > 65535)
            port = OnlineMonitor.DefaultPort;
        if (!int.TryParse((pollBox.Text ?? "").Trim(), out poll))
            poll = OnlineMonitor.DefaultPollMs;
        _status.Text = "Connecting to " + ip + ":" + port + "...";
        var err = await _monitor.StartAsync(ip, port, _doc.Program, poll);
        if (err is not null)
        {
            _status.Text = "Offline. " + err;
            await MessageBox("Go Online failed", err);
            return;
        }
        ApplyLive();
        OeAfterGoOnline();
        _status.Text = "Online at " + ip + ":" + port + ". Polling 0xA2 every " + Math.Clamp(poll, 250, 500) + " ms. Writes: confirm + write log, bench only.";
    }

    /// <summary>Go online to a known host:port without the Go Online form (used by the "Go online?" prompt after Download).</summary>
    internal async Task GoOnlineTo(string ip, int port)
    {
        if (_doc is null || _monitor.IsOnline) return;
        var err = await _monitor.StartAsync(ip, port, _doc.Program);
        if (err is not null)
        {
            await MessageBox("Go Online failed", err);
            return;
        }
        ApplyLive();
        OeAfterGoOnline();
        _status.Text = "Online at " + ip + ":" + port + " (" + TargetWord + "). Polling 0xA2 every " + _monitor.PollMs + " ms.";
    }

    /// <summary>"EMULATOR", "PLC", or "PLC (identity not read)" for the current or last target.</summary>
    string TargetWord => _monitor.Identity is { } id
        ? (id.IsEmulator ? "EMULATOR" : id.Kind == Studio500.Core.Plc.PlcTargetKind.RealPlc ? "PLC" : "PLC (identity not read)")
        : "PLC";

    bool? EmulatorFlag => _monitor.IsOnline && _monitor.Identity is { } id
        ? (id.IsEmulator ? true : id.Kind == Studio500.Core.Plc.PlcTargetKind.RealPlc ? false : null)
        : null;

    DispatcherTimer? _commsTimer;
    bool _commsFaultOpen;

    /// <summary>Every 250 ms while online: drop Offline and show the comms fault window when no good reply for 10 s.</summary>
    void StartCommsWatch()
    {
        if (_commsTimer is not null) return;
        _commsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _commsTimer.Tick += async (_, _) =>
        {
            if (_commsFaultOpen || !_monitor.IsOnline) return;
            if (!CommsIndicator.Lost(_monitor.IsOnline, _monitor.LastGoodUtc, DateTime.UtcNow)) return;
            _commsFaultOpen = true;
            bool emu = _monitor.Identity?.IsEmulator == true;
            string ipPort = _monitor.Live.PlcIp + ":" + _monitor.Live.Port;
            DateTime lastLocal = _monitor.LastGoodUtc.ToLocalTime();
            // Logic drops to Offline behind the window. Edits stay in the document; nothing is written.
            GoOffline();
            _status.Text = "Communication lost with the " + CommsIndicator.TargetWord(emu) + " at " + ipPort + ". Offline.";
            try { await Ui.Message(this, CommsIndicator.LostTitle(emu), CommsIndicator.LostMessage(emu, ipPort, lastLocal)); }
            finally { _commsFaultOpen = false; }
        };
        _commsTimer.Start();
    }

    async Task AutoGoOnline()
    {
        if (_doc is null) return;
        if (StartupOnline is { } at) { await GoOnlineQuiet(at.Host, at.Port, "Start Station:"); return; }
        var route = CommsTargets.Route;
        var err = await _monitor.StartAsync(CommsTargets.Ip, CommsTargets.Port, _doc.Program, route: route);
        if (err is not null)
        {
            await MessageBox("Go Online failed", err);
            return;
        }
        ApplyLive();
        OeAfterGoOnline();
        _status.Text = route.IsRsLinx
            ? "Online through " + route.Text + " at " + _monitor.Live.PlcIp + ". Monitor only (reads through RSLinx every " + _monitor.PollMs + " ms)."
            : "Online at " + CommsTargets.Ip + ":" + CommsTargets.Port
            + ". Polling 0xA2 every " + OnlineMonitor.DefaultPollMs + " ms. Writes: confirm + write log, bench only.";
    }


    /// <summary>Comms menu in RSLogix order and text (RSLogix capture 2026-11-24, RsLogixMenus.Comms).
    /// Not-built items are disabled with "Not yet supported". Logic's extra items follow a final separator.</summary>
    MenuItem BuildCommsMenu()
    {
        var comms = new MenuItem { Header = "_Comms" };
        foreach (var spec in RsLogixMenus.Comms)
        {
            if (spec.IsSeparator) { comms.Items.Add(new Separator()); continue; }
            if (spec.NotSupported) { comms.Items.Add(NotSupportedItem(spec)); continue; }
            MenuItem m = spec.Name switch
            {
                "System Comms..." => Item(spec.Text, () => _ = ShowSystemComms()),
                // Who Active Go Online: pick the target in Who Active, then go online to it (Logic's Who Active is a target list).
                "Who Active Go Online" => Item(spec.Text, async () => { await ShowWhoActive(); if (!_monitor.IsOnline) await GoOnline(); }),
                "Go Offline" => _goOfflineItem = Item(spec.Text, () => GoOffline()),
                "Upload..." => Item(spec.Text, async () => await UploadRead()),
                "Download..." => Item(spec.Text, async () => { FillIssues(true); OeBeforeDownload(); await _writes.DownloadNotAuto(this, _monitor, _doc); }),
                "Mode" => BuildModeSubmenu(spec),
                "Clear Fault" => _clearFaultItem = Item(spec.Text, async () => await _writes.ClearFault(this, _monitor, _doc)),
                "Clear Processor Memory" => _clearMemItem = Item(spec.Text, async () => await _writes.ClearMemory(this, _monitor, _doc)),
                _ => NotSupportedItem(spec)
            };
            if (spec.Write) ToolTip.SetTip(m, spec.Text + " " + RsLogixMenus.WriteGate);
            comms.Items.Add(m);
        }
        comms.Items.Add(new Separator());
        foreach (var spec in RsLogixMenus.CommsExtras)
        {
            MenuItem m = spec.Name switch
            {
                "Go Online" => _goOnlineItem = Item(spec.Text, async () => await GoOnline()),
                "Configure Drivers..." => Item(spec.Text, () => _ = ShowChannelConfig()),
                "PLC List..." => Item(spec.Text, () => ShowPlcList()),
                _ => NotSupportedItem(spec)
            };
            ToolTip.SetTip(m, "Logic only (not in the RSLogix 500 Comms menu)");
            comms.Items.Add(m);
        }
        var station = Item(StartStationText, () => _ = StartStationFromLogic());
        ToolTip.SetTip(station, StartStationTip + " Logic only (not in the RSLogix 500 Comms menu).");
        comms.Items.Add(station);
        comms.Items.Add(new Separator());
        _rungStepItem = Item(StepThroughAccess.ExtraRungStep, () => _ = RunExtra(StepThroughAccess.ExtraRungStep, () => _testApi.RungStep()));
        _runToItem = Item(StepThroughAccess.ExtraRunToBreakpoint, () => _ = RunExtra(StepThroughAccess.ExtraRunToBreakpoint, () => _testApi.RunToBreakpoint()));
        comms.Items.Add(_rungStepItem);
        comms.Items.Add(_runToItem);
        comms.SubmenuOpened += (_, _) => UpdateCommsEnabled();
        UpdateCommsEnabled();
        return comms;
    }

    static MenuItem NotSupportedItem(RsLogixMenus.Item spec)
    {
        // A submenu parent stays openable so its greyed items (e.g. EEPROM... > Store to / Load from EEPROM) can be seen.
        var m = new MenuItem { Header = spec.Text, IsEnabled = spec.Children is { Length: > 0 } };
        ToolTip.SetTip(m, RsLogixMenus.NotYetSupported);
        ToolTip.SetShowOnDisabled(m, true);
        if (spec.Children is { Length: > 0 } ch)
            foreach (var c in ch) m.Items.Add(NotSupportedItem(c));
        return m;
    }

    MenuItem? _clearFaultItem, _clearMemItem;

    void UpdateCommsEnabled()
    {
        // Clear Fault / Clear Processor Memory: online only (RSLogix shows them enabled online, capture 4:05 PM).
        if (_clearFaultItem is not null) _clearFaultItem.IsEnabled = _monitor.IsOnline;
        if (_clearMemItem is not null) _clearMemItem.IsEnabled = _monitor.IsOnline;
        if (_goOnlineItem is not null) _goOnlineItem.IsEnabled = !_monitor.IsOnline;
        if (_goOfflineItem is not null) _goOfflineItem.IsEnabled = _monitor.IsOnline;
        RefreshStepThroughUi();
    }

    /// <summary>Comms &gt; Mode: Program, Run, Test Single ..., Test Continuous (RSLogix capture 2026-11-24).
    /// "Test Single ..." sends Logic's Test Single Scan mode change; which mode RSLogix sends for it on an ML1100 is UNCONFIRMED.</summary>
    MenuItem BuildModeSubmenu(RsLogixMenus.Item spec)
    {
        var m = new MenuItem { Header = spec.Text };
        void Fill()
        {
        m.Items.Clear();
        foreach (var c in spec.Children ?? Array.Empty<RsLogixMenus.Item>())
        {
            byte? op = c.Name switch
            {
                "Program" => PcccCommands.OperandProgram,
                "Run" => PcccCommands.OperandRun,
                "Test Single ..." => PcccCommands.OperandTestSingleScan,
                "Test Continuous" => PcccCommands.OperandTestContinuous,
                _ => null
            };
            if (op is not byte o) { m.Items.Add(NotSupportedItem(c)); continue; }
            MenuItem mi;
            if (o is PcccCommands.OperandTestContinuous or PcccCommands.OperandTestSingleScan)
            {
                var kind = o == PcccCommands.OperandTestContinuous ? EmulatorTestModeKind.TestContinuous : EmulatorTestModeKind.TestSingleScan;
                mi = Item(c.Text, () => _ = SetEmulatorTestMode(kind, c.Text));
                bool testOn = StepThroughAccess.RsLogixTestModeEnabled(_monitor.IsOnline, _monitor.Identity);
                mi.IsEnabled = testOn;
                ToolTip.SetTip(mi, testOn
                    ? (c.Text + ". Sent through the emulator admin API, not PCCC.")
                    : StepThroughAccess.TestModeNoCaptureTooltip);
                ToolTip.SetShowOnDisabled(mi, true);
            }
            else if (StepThroughAccess.IdentityIsEmulator(_monitor.Identity) && _monitor.IsOnline)
            {
                var kind = o == PcccCommands.OperandProgram ? EmulatorTestModeKind.Program : EmulatorTestModeKind.Run;
                mi = Item(c.Text, () => _ = SetEmulatorTestMode(kind, c.Text));
                mi.IsEnabled = true;
                ToolTip.SetTip(mi, c.Text + ". Sent through the emulator admin API as Remote " + c.Text + ", not PCCC. Local emulator: no confirmation, status bar feedback.");
                ToolTip.SetShowOnDisabled(mi, true);
            }
            else
            {
                mi = Item(c.Text, () => _ = _writes.ChangeMode(this, _monitor, o));
                ToolTip.SetTip(mi, c.Text + " " + RsLogixMenus.WriteGate);
            }
            m.Items.Add(mi);
        }
        var go = Item(StepThroughAccess.MenuGoSingleScan, () => _ = GoSingleScan());
        bool goOn = StepThroughAccess.RsLogixTestModeEnabled(_monitor.IsOnline, _monitor.Identity);
        go.IsEnabled = goOn;
        ToolTip.SetTip(go, goOn
            ? (StepThroughAccess.MenuGoSingleScan + ". POST /debug/go-single-scan, mode 8 only. How RSLogix sends this over DF1 is UNKNOWN.")
            : StepThroughAccess.TestModeNoCaptureTooltip);
        ToolTip.SetShowOnDisabled(go, true);
        m.Items.Add(go);
        }
        Fill();
        m.SubmenuOpened += (_, _) => Fill();
        return m;
    }

    bool IsFaulted()
    {
        var ft = _monitor.Live.FaultText;
        return _monitor.IsOnline && !string.IsNullOrWhiteSpace(ft) && ft.StartsWith("Major", StringComparison.Ordinal);
    }

    string ConfiguredDriver()
    {
        var live = _monitor.Live;
        string ip = string.IsNullOrWhiteSpace(live.PlcIp) ? CommsTargets.Ip : live.PlcIp;
        int port = live.Port != 0 ? live.Port : CommsTargets.Port;
        var sel = CommsTargets.Selected();
        var name = sel is null ? "" : "  (" + sel.Name + ")";
        return "EtherNet/IP " + ip + ":" + port + name;
    }

    string CommsStatusText()
    {
        var live = _monitor.Live;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Driver:  " + ConfiguredDriver() + " (read-only)");
        sb.AppendLine("Host:    " + (string.IsNullOrWhiteSpace(live.PlcIp) ? CommsTargets.Ip : live.PlcIp));
        sb.AppendLine("Port:    " + (live.Port != 0 ? live.Port : CommsTargets.Port));
        sb.AppendLine("Node:    " + (string.IsNullOrWhiteSpace(live.NodeText) ? "-" : live.NodeText));
        sb.AppendLine("Status:  " + (_monitor.IsOnline
            ? ("Active, " + (string.IsNullOrWhiteSpace(live.ModeText) ? "online" : live.ModeText))
            : "Not connected (offline)"));
        if (!string.IsNullOrWhiteSpace(live.FaultText))
            sb.AppendLine("Fault:   " + live.FaultText);
        if (!string.IsNullOrWhiteSpace(live.Error))
            sb.AppendLine("Error:   " + live.Error);
        string program = _doc?.CurrentPath is string p ? System.IO.Path.GetFileName(p) : "(no program open)";
        sb.AppendLine("Program: " + program);
        return sb.ToString().TrimEnd();
    }

    async Task ShowSystemComms()
    {
        await MessageBox("System Comms (read-only)",
            "System Communications shows the driver and node used by Go Online, Who Active, and Upload.\n\n" +
            CommsStatusText() + "\n\n" +
            "These settings are read-only here. Changing them in a way that is downloaded to the processor " +
            RsLogixMenus.WriteGate + ". This editor never binds 0.0.0.0.");
    }

    async Task ShowWhoActive()
    {
        var w = new DeviceBrowserWindow(CommsTargets.ConnectionsPath, () => UpdateChrome());
        if (IsVisible) await w.ShowDialog(this); else w.Show();
        UpdateChrome();
    }

    async Task ShowChannelConfig()
    {
        var w = new ConfigureDriversWindow(CommsTargets.ConnectionsPath, () => UpdateChrome());
        if (IsVisible) await w.ShowDialog(this); else w.Show();
        UpdateChrome();
    }


    async Task UploadRead() => await UploadFromProcessor(promptSave: true);

    async Task UploadFromProcessor(bool promptSave)
    {
        // RSLinx Classic path: Studio 500 sends nothing to the PLC itself (the upload is our own PCCC read), so it is not offered here.
        if (RsLinxOnline || CommsTargets.Route.IsRsLinx) { await MessageBox("Upload", "The selected communications path is RSLinx Classic (OPC DA), which is monitor only in this build. Upload reads the program with Studio 500's own PCCC frames, so it is not sent on this path. Choose the " + CommsPath.StudioLabel + " path in Communications > Configure Drivers to upload."); return; }
        if (!await ConfirmSave("upload from the processor")) return;
        var host = _writes.TargetIp(_monitor);
        var port = _writes.TargetPort(_monitor);
        var body =
            "Upload reads the program, data files, S2 and channel config from the selected driver and node using the proven read-only 0xA2 path. " +
            "It does not download, change mode, or write to the PLC.\n\n" +
            "Target: " + host + ":" + port + "\n" +
            CommsStatusText() + "\n\n" +
            "The project is opened in memory. You will be asked to Save As under " + StudioProject.DefaultUploadParentFolder() + ".";
        var choice = await Ui.Ask(this, "Upload", body, "Upload", "Cancel");
        if (choice != "Upload") return;
        PlcBackupResult bak;
        using var cts = new CancellationTokenSource();
        var pw = new DownloadProgressWindow(DownloadProgressWindow.UploadTitle, cts);
        try
        {
            if (IsVisible) _ = pw.ShowDialog(this); else pw.Show();
            try { bak = await Task.Run(() => PlcImageBackup.Run(host, port, null, pw.SetPhase, pw.Report, cts.Token)); }
            finally { pw.Finish(); }
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Upload cancelled; nothing was changed on the processor.";
            return;
        }
        catch (Exception ex)
        {
            await MessageBox("Upload failed", ex.Message);
            return;
        }
        try
        {
            GoOffline();
            CancelEdit();
            CloseChildWindows();
            var program = LadderApi.LoadUpload(bak.Directory);
            var hint = InstructionSets.ProcessorOf(program);
            LadderApi.PrepareUploadedProgramForSave(program, hint);
            program.UploadSourceFolder = bak.Directory;
            _docsNote = "uploaded from " + host + " (raw files in " + bak.Directory + ")";
            _doc = new LadderDocument(program) { ReadOnlyReason = LadderApi.UploadReadOnlyReason(program) };   // ML1400 upload with undecoded rungs
            _doc.Changed += () => { BuildTree(); RefreshCanvas(true); FillIssues(false); };
            var first = program.Files.FirstOrDefault(f => f.Rungs.Count > 0) ?? program.Files.FirstOrDefault();
            _file = first?.Number ?? 2;
            BuildTree();
            RefreshCanvas(false);
            FillIssues(false);
            var proc = InstructionSets.ProcessorOf(program);
            var src = InstructionSets.ProcessorSource(program);
            UpdateTitle();
            _status.Text = "Uploaded from " + host + "  processor: " + (proc ?? "unknown") + " (" + src + ")  files: " + program.Files.Count + "  " + _docsNote;
            if (promptSave && _doc.ReadOnlyReason is null)
            {
                var saved = await SaveAsDialog();
                if (!saved)
                    _status.Text += "  (not saved yet: File > Save As)";
            }
        }
        catch (Exception ex)
        {
            await MessageBox("Upload failed", "The processor was read into " + bak.Directory + " but the project could not be opened.\n" + ex.Message);
        }
    }

    async Task GotoError()
    {
        var ft = _monitor.Live.FaultText;
        if (string.IsNullOrWhiteSpace(ft) || ft.StartsWith("No fault", StringComparison.Ordinal))
        {
            await MessageBox("Goto Error", "The processor is not reporting a major fault (S:6).");
            return;
        }
        await MessageBox("Goto Error",
            ft + "\n\nThis is a read of the status file (S:1 / S:6). Clear Fault is allowed on the bench by policy, but no captured PCCC frame is available, so the editor will not invent one.");
    }

    /// <summary>Clear Processor Memory step 5: close the project to an empty workspace (capture).</summary>
    void CloseProjectToEmpty()
    {
        CloseChildWindows();
        _doc = null;
        _edit = null;
        _view.SetProgram(null, 2);
        BuildTree();
        FillIssues(false);
        UpdateTitle();
        UpdateChrome();
    }

    MenuItem? _closeProjectItem;
    /// <summary>File &gt; Close Project (checks).</summary>
    internal MenuItem? CloseProjectItem => _closeProjectItem;

    /// <summary>the owner File &gt; Close Project. Child editors and the project ask Save / Don't Save / Cancel when they
    /// have edits; then go offline, drop any rung edit, close the child windows and clear to the empty workspace. The
    /// Logic window stays open. Returns true when the project was closed.</summary>
    internal async Task<bool> CloseProjectAsync()
    {
        if (_doc is null) return false;
        if (!await ConfirmSave("close the project")) return false;
        GoOffline();
        _online = null;
        _edit = null;
        CloseProjectToEmpty();
        _oe = null;
        _status.Text = "Project closed.";
        if (_closeProjectItem is not null) _closeProjectItem.IsEnabled = false;
        return true;
    }

    void GoOffline()
    {
        if (!_monitor.IsOnline && !_monitor.Live.Online)
        {
            _view.Live = null;
            _view.Energized = new HashSet<LadderElement>();
            return;
        }
        _monitor.Stop();
        if (_oe is { HasLocalEdit: true }) _edit = null;
        _oe = null;
        _view.Live = null;
        _plcForces = null; _plcForcesError = null;
        _view.Energized = new HashSet<LadderElement>();
        _view.Relayout();
        RefreshDataViews(null);
        UpdateChrome();
        _status.Text = "Offline.";
    }

    void OnLiveUpdated()
    {
        if (!IsVisible) return;
        ApplyLive();
    }

    LiveTable? LiveOrNull => _monitor.IsOnline && _monitor.Live.Online ? _monitor.Live : null;

    void ApplyLive()
    {
        if (_doc is null) return;
        var live = _monitor.Live;
        _view.Live = live.Online ? live : null;
        var hot = new HashSet<LadderElement>();
        if (live.Online)
        {
            var f = _doc.Program.FindFile(_file);
            if (f is not null)
            {
                foreach (var r in f.Rungs)
                    hot.UnionWith(PowerFlow.Energized(r.Elements, live));
            }
        }
        _view.Energized = hot;
        _view.Relayout();
        MaybeReadForces();
        RefreshDataViews(live.Online ? live : null);
        RefreshSequenceView();
        UpdateChrome();
    }

    /// <summary>Every open data-table and status view: live words while online, the file image offline.</summary>
    void RefreshDataViews(LiveTable? live)
    {
        bool on = live is { Online: true };
        foreach (var c in _children.ToList())
        {
            switch (c)
            {
                case DataFileWindow w: w.Online = on; w.Live = live; w.Refresh(); break;
                case StatusFileWindow w: w.Online = on; w.Live = live; w.Refresh(); break;
                case ForceFileWindow w: w.Online = on; w.Live = live; w.PlcForceTable = PlcForceTable; w.PlcForcesError = PlcForcesError; w.Refresh(); break;
            }
        }
    }

    Point ViewportCenter()
    {
        return new Point(_scroll.Offset.X + _scroll.Viewport.Width / 2, _scroll.Offset.Y + _scroll.Viewport.Height / 2);
    }

    void ZoomBy(double delta) => _view.SetZoom(_view.Zoom + delta, ViewportCenter());
    void ZoomTo(double zoom) => _view.SetZoom(zoom, ViewportCenter());

    void OnScrollWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        _view.SetZoom(_view.Zoom * Math.Pow(1.1, e.Delta.Y), e.GetPosition(_view));
        e.Handled = true;
    }

    void OnZoomed(double zoom, Point? origin, double oldZoom)
    {
        _zoomLevel.Header = "Zoom: " + LadderZoom.Percent(zoom) + "%";
        _chrome.SetZoomPercent(LadderZoom.Percent(zoom));
        if (oldZoom <= 0 || Math.Abs(zoom - oldZoom) < 1e-9) return;
        var o = origin ?? ViewportCenter();
        var (x, y) = LadderZoom.KeepPoint(_scroll.Offset.X, _scroll.Offset.Y, o.X, o.Y, oldZoom, zoom);
        void Apply() => _scroll.Offset = new Vector(x, y);
        Apply();
        Dispatcher.UIThread.Post(Apply, DispatcherPriority.Render);
    }

    void UpdateChrome()
    {
        if (_oe is { } eo && (eo.HasLocalEdit || eo.Proc.HasEdits))
            _editStatus.Text = eo.EditsText + (eo.HasLocalEdit ? $" | Rung Edit {eo.LocalIndex:0000} ({eo.LocalKind switch { OnlineAcceptKind.Insert => "i", OnlineAcceptKind.Delete => "d", _ => "e" }})" : "");
        else if (_online is not null && _online.Phase != OnlineEditPhase.Idle)
            _editStatus.Text = _online.StatusText;
        else if (_edit is null)
            _editStatus.Text = _doc?.Dirty == true ? "Edits (not saved)" : "No Edits";
        else
            _editStatus.Text = $"Rung Edit {_edit.Index:0000}{(_edit.Dirty ? " (changed)" : "")}";
        _chrome.SetStatus(_editStatus.Text, _doc?.Program, _monitor.IsOnline ? _monitor.Live : null);
        int? modeCode = _monitor.IsOnline ? _monitor.Live.ModeCode : null;
        _chrome.SetComms(_monitor.IsOnline, _monitor.LastPollOk, _monitor.Live.Polls, EmulatorFlag, modeCode);
        // Run-state file: running only online in RUN; the Launcher Logic tile reads it.
        LogicRunState.Set(RunningStatusIndicator.ForLogic(_monitor.IsOnline, _monitor.LastPollOk, modeCode) == RunState.Running,
            RunningStatusIndicator.LogicModeText(_monitor.IsOnline, _monitor.LastPollOk, modeCode));
        if (_monitor.IsOnline) StartCommsWatch();
        _chrome.SetZoomPercent(LadderZoom.Percent(_view.Zoom));
        RefreshStatusBar();
        UpdateCommsEnabled();
        RefreshStepThroughUi();
        UpdateTitle();
    }

    bool HasUnsaved => (_doc?.Dirty == true) || (_edit?.Dirty == true) || (_online is not null && _online.Phase != OnlineEditPhase.Idle) || (_oe?.HasLocalEdit == true);

    void UpdateTitle()
    {
        string name = _doc?.CurrentPath is string p ? Path.GetFileName(p)
            : (_doc?.Program.Source is string s && !string.IsNullOrWhiteSpace(s) ? Path.GetFileName(s.TrimEnd(Path.DirectorySeparatorChar)) : "untitled");
        string star = HasUnsaved ? "*" : "";
        string mode = _monitor.IsOnline ? (EmulatorFlag == true ? "online (emulator)" : "online") : "offline";
        if (_doc?.ReadOnlyReason is not null) name += " [read-only]";
        else if (_doc?.IsRssDocument == true) name += " [from .RSS]";
        Title = Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppLogic) + " (" + mode + ") - " + star + name;
        RefreshReadOnlyBanner();
        _titleBar.SetFile(star + name);
        _titleBar.SetOnline(_monitor.IsOnline, _monitor.IsOnline ? _monitor.Live.ModeText : null, EmulatorFlag == true);
    }


    void RefreshStatusBar()
    {
        string range = "";
        if (_doc?.Program.FindFile(_file) is { } f)
        {
            int n = f.Rungs.Count;
            string label = ProgramFileProperties.TreeLabel(f.Number, ProgramFileProperties.Name(_doc!.Program, f.Number));
            if (n == 0) range = label + "  -  no rungs";
            else range = label + "  -  rungs 0000 to " + (n - 1).ToString("0000") + " of " + n;
        }
        _statusBar.Set(
            live: _monitor.IsOnline ? _monitor.Live : null,
            online: _monitor.IsOnline,
            writeState: WriteStateLabel(),
            pollMs: _monitor.IsOnline ? _monitor.PollMs : null,
            fileRange: range,
            emulator: EmulatorFlag);
    }

    string WriteStateLabel()
    {
        // Logic 1.7.8: no user / role badge (no editor login). Online or Offline, plus a note when the write log is off.
        var s = _monitor.IsOnline ? "Online" : "Offline";
        return Studio500.Core.Plc.WriteCommandLog.Current.Enabled ? s : s + "  (write log off)";
    }

    void OpenPalette()
    {
        var items = new List<CommandPalette.Item>
        {
            new("Open project (.s5l, or RSLogix .RSS read-only)", "Ctrl+O", () => _ = OpenProjectDialog(), "File"),
            new("Import RSLogix 500 (.SLC)", "", () => _ = ImportSlcDialog(), "File"),
            new("Export RSLogix 500 (.SLC)", "", () => _ = ExportSlcDialog(), "File"),
            new("Save", "Ctrl+S", () => _ = SaveNow(), "File"),
            new("Save As", "Ctrl+Shift+S", () => _ = SaveAsDialog(), "File"),
            new("Open upload folder", null, () => _ = OpenFolderDialog(), "File"),
            new("Upload from processor", "Communications", () => _ = UploadFromProcessor(true), "Communications"),
            new("Load documentation", ".EAS / RUNGS.txt", () => _ = LoadDocsDialog(), "File"),
            new("Undo", "Ctrl+Z", () => UndoAny(), "Edit"),
            new("Redo", "Ctrl+Y", () => UndoAny(redo: true), "Edit"),
            new("Edit Description...", null, () => _ = EditAddressDoc(), "Edit"),
            new("Edit rung comment...", null, () => _ = EditRungComment(), "Edit"),
            new("Verify File", "F7", () => VerifyFile(), "Edit"),
            new("Verify Project", "Shift+F7", () => VerifyProject(), "Edit"),
            new("Go Online", "Communications", () => _ = GoOnline(), "Communications"),
            new("Go Offline", "Communications", () => GoOffline(), "Communications"),
            new("Configure Drivers", "Communications", () => _ = ShowChannelConfig(), "Communications"),
            new("Who Active", "Communications", () => _ = ShowWhoActive(), "Communications"),
            new("PLC List", "Communications", () => ShowPlcList(), "Communications"),
            new("Machine Sim", null, () => _ = OpenMachineSim(), "Tools"),
            new(StartStationText, null, () => _ = StartStationFromLogic(), "Tools"),
            new("Light theme", null, () => StudioUi.Set(Avalonia.Styling.ThemeVariant.Light), "View"),
            new("Dark theme", null, () => StudioUi.Set(Avalonia.Styling.ThemeVariant.Dark), "View"),
            new("System theme", null, () => StudioUi.Set(Avalonia.Styling.ThemeVariant.Default), "View"),
            new("Zoom 100%", "Ctrl+0", () => ZoomTo(1), "View"),
            new("Contents", "Help", () => HelpWindows.ShowContents(this, LogicRevision.Contents()), "Help"),
            new("Instruction Help", "F1", () => HelpWindows.ShowInstructionHelp(this, (_view.SelectedElement as Studio500.Ladder.Instruction)?.Mnemonic), "Help"),
            new("About Studio 500 Logic", null, () => HelpWindows.ShowAbout(this, Studio500.Core.StudioProduct.AppLogic, LogicRevision.AboutText()), "Help"),
        };
        _ = CommandPalette.Show(this, items, JumpToAddress);
    }

    void JumpToAddress(string text)
    {
        var taddr = text.Trim();
        var lad = Regex.Match(taddr, @"^LAD\s*(\d+)$", RegexOptions.IgnoreCase);
        if (lad.Success && int.TryParse(lad.Groups[1].Value, out int n))
        {
            _file = n;
            BuildTree();
            RefreshCanvas(true);
            FillIssues(false);
            return;
        }
        var m = Regex.Match(taddr, @"^([IOSBTNCFRN])(\d*)", RegexOptions.IgnoreCase);
        if (!m.Success) return;
        char letter = char.ToUpperInvariant(m.Groups[1].Value[0]);
        string num = m.Groups[2].Value;
        string key = letter switch
        {
            'S' => "S2",
            'I' => "I1",
            'O' => "O0",
            _ => letter + (num.Length > 0 ? num : letter switch { 'B' => "3", 'T' => "4", 'C' => "5", 'N' => "7", _ => "0" })
        };
        if (_doc is null) return;
        if (letter is 'I' or 'O') { OpenSelectedForce(letter); return; }
        OpenDataWindow(key, false);
    }

    void OpenSelectedForce(char io)
    {
        if (_doc is null) return;
        ShowChild(NewForceWindow(io));
    }


    async Task ConfirmClose(Action thenClose)
    {
        if (await ConfirmSave("exit")) thenClose();
    }

    /// <summary>True if it is OK to proceed (saved, not dirty, or user chose Don't Save). the owner first every open child
    /// editor of this project with unapplied edits (Channel Configuration, I/O Configuration, Controller Properties, ...)
    /// asks Save / Don't Save / Cancel for itself (Save applies it into the project), then the project asks. Cancel anywhere
    /// stops the exit or switch.</summary>
    async Task<bool> ConfirmSave(string action)
    {
        foreach (var g in UnsavedGuard.Open.Where(g => _children.Contains(g.Window)))
        {
            if (!g.IsDirty) continue;
            if (!await g.ConfirmAsync(action, closing: true)) return false;
            await Task.Delay(50);
            if (g.Window.IsVisible) g.CloseNow();
        }
        var outcome = await UnsavedChanges.Resolve(HasUnsaved,
            () => UnsavedGuard.AskAsync(this, UnsavedChanges.Question(UnsavedName, action)), SaveNow);
        // Don't Save is a decision to drop the edits, so their auto-recovery file goes too (a Save already removed it).
        if (outcome == UnsavedChanges.Outcome.Proceed && _doc is { Dirty: true, CurrentPath: string cp } && LogicProjectArchive.IsProjectPath(cp)) AutoRecovery.Discard(cp);
        return outcome == UnsavedChanges.Outcome.Proceed;
    }

    string UnsavedName => _doc?.CurrentPath is string p ? Path.GetFileName(p) : "this program";

    /// <summary>Checks: the same guard File &gt; Open, Recent, Import and Exit use.</summary>
    internal Task<bool> ConfirmSaveForCheck(string action) => ConfirmSave(action);
    internal bool HasUnsavedForCheck => HasUnsaved;

    async Task<bool> SaveNow()
    {
        if (_doc is null)
        {
            await MessageBox("Save", "Open a program first.");
            return false;
        }
        if (_edit is not null)
        {
            await MessageBox("Save", "Accept or cancel the rung edit first (Ctrl+Enter to accept, Ctrl+Shift+X to cancel).");
            return false;
        }
        if (string.IsNullOrEmpty(_doc.CurrentPath) || !_doc.IsProjectFile)
            return await SaveAsDialog();
        try
        {
            var bak = _doc.SaveProject(null, LogicRevision.Version);
            UpdateChrome();
            _status.Text = ProjectSaveStatus("Saved", _doc.CurrentPath!, bak);
            RecentStore.Record(_doc.CurrentPath!, RecentKind.Logic);
            return true;
        }
        catch (Exception ex)
        {
            await MessageBox("Save failed", ex.Message);
            return false;
        }
    }

    async Task<bool> SaveAsDialog()
    {
        if (_doc is null)
        {
            await MessageBox("Save As", "Open a program first.");
            return false;
        }
        if (_edit is not null)
        {
            await MessageBox("Save As", "Accept or cancel the rung edit first (Ctrl+Enter to accept, Ctrl+Shift+X to cancel).");
            return false;
        }
        if (_doc.IsRssDocument) return await SaveRssAsDialog();
        if (_doc.ReadOnlyReason is { } roS) { await MessageBox("Save As", roS); return false; }   // ML1400 upload with undecoded rungs: a copy would lose them (rc-20261205b)
        string baseName = _doc.Project?.BaseName
            ?? (_doc.CurrentPath is string cp ? Path.GetFileNameWithoutExtension(cp) : null)
            ?? (LadderApi.SafeProjectName(_doc.Program.Name) is { Length: > 0 } nm ? nm : "Program");
        // Logic 1.7.6 (spec 6): new projects go to <Projects>/<Customer>/<Machine>/Logic/; a program imported from a machine's
        // original/ (or the retired work/) saves into that machine's Logic/.
        string suggestedPath = _doc.IsProjectFile ? _doc.CurrentPath! : LogicProject.DefaultProjectPath(ProjectsFolder.Current(), baseName, _doc.Program.Source);
        IStorageFolder? start = null;
        try { Directory.CreateDirectory(Path.GetDirectoryName(suggestedPath)!); start = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(suggestedPath)!); } catch { }
        start ??= await ProjectsFolderUi.Start(StorageProvider);
        var files = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save As",
            SuggestedFileName = Path.GetFileName(suggestedPath),
            SuggestedStartLocation = start,
            DefaultExtension = "s5l",
            FileTypeChoices = new[] { new FilePickerFileType(LogicProjectArchive.FilterName) { Patterns = LogicProjectArchive.FilterPatterns } }
        });
        if (files is null) return false;
        string path = files.Path.LocalPath;
        if (!LogicProjectArchive.IsProjectPath(path)) path += LogicProjectArchive.Extension;
        return await SaveProjectTo(path, "Saved As");
    }

    async Task<bool> SaveProjectTo(string path, string verb)
    {
        try
        {
            var bak = _doc!.SaveProject(path, LogicRevision.Version);
            UpdateChrome();
            path = _doc.CurrentPath ?? path;   // .s5l written lowercase
            _status.Text = ProjectSaveStatus(verb, path, bak);
            RecentStore.Record(path, RecentKind.Logic);
            return true;
        }
        catch (Exception ex)
        {
            await MessageBox(verb.Replace("Saved", "Save") + " failed", ex.Message);
            return false;
        }
    }

    static string ProjectSaveStatus(string verb, string path, string? bak)
        => verb + " " + Path.GetFileName(path) + (bak is null ? "" : " (backup " + Path.GetFileName(bak) + ")");

    /// <summary>Download of an unsaved or changed project: "Save Program As..." (RSLogix capture 2026-11-24).
    /// False when cancelled or the save fails, which stops the download.</summary>
    async Task<bool> SaveProgramAsForDownload()
    {
        if (_doc is null) return false;
        if (_edit is not null)
        {
            await MessageBox("Download", "Accept or cancel the rung edit first (Ctrl+Enter to accept, Ctrl+Shift+X to cancel).");
            return false;
        }
        var r = await new SaveProgramAsWindow(_doc).ShowFor(this);
        if (r is null) return false;
        if (r.ProcessorName != (_doc.Program.Name ?? "") || r.RevisionNote != _doc.Program.RevisionNote || r.Version != (_doc.Program.RevisionVersion ?? 0))
            _doc.Edit("Save Program As", p => { p.Name = r.ProcessorName; p.RevisionNote = r.RevisionNote; p.RevisionVersion = r.Version; });
        return await SaveProjectTo(r.Path, "Saved As");
    }

    static string SaveStatus(string verb, string slc, string? bak, string side, string? eas)
    {
        var bits = new List<string> { Path.GetFileName(slc) };
        if (eas is not null) bits.Add(Path.GetFileName(eas));
        if (!string.IsNullOrEmpty(side)) bits.Add(Path.GetFileName(side));
        var text = verb + " " + string.Join(", ", bits);
        if (bak is not null) text += " (backup " + Path.GetFileName(bak) + ")";
        return text;
    }

    void OnElementDoubleClicked(int rung, LadderElement? el)
    {
        if (el is Instruction)
        {
            if (_view.SelectedDescription && AddressToEdit() is not null)
                _ = EditAddressDoc();
            else
                _ = EditInstruction();
            return;
        }
        if (el is null)
            _ = EditRungComment();
    }

    bool BeginRungEdit(out Rung? rung)
    {
        rung = null;
        if (_monitor.IsOnline)
            return EmulatorEdits ? BeginEmulatorRungEdit(out rung) : BeginOnlineRungEdit(out rung);
        if (_doc is null) return false;
        if (RefuseReadOnly("Rung edit")) return false;
        int idx = _view.SelectedRung;
        var file = VisibleProgram.FindFile(_file);
        if (file is null) return false;
        if (idx < 0 || idx >= file.Rungs.Count)
        {
            _ = MessageBox("Rung edit", "Select a rung first (click it, or double-click the rung number).");
            return false;
        }
        if (_edit is not null && _edit.File == _file && _edit.Index == idx)
        {
            rung = _edit.Work.File(_file).Rungs[idx];
            return true;
        }
        if (_edit is not null)
        {
            _ = MessageBox("Rung edit", "Accept or Cancel the current rung edit first.");
            return false;
        }
        _edit = RungEditSession.Start(_doc, _file, idx);
        rung = _edit.Work.File(_file).Rungs[idx];
        RefreshCanvas(true);
        return true;
    }

    void StartRungEdit()
    {
        if (BeginRungEdit(out _)) RefreshCanvas(true);
    }

    void AcceptEdit() => _ = AcceptEditAsync();

    async Task AcceptEditAsync()
    {
        if (_oe is { HasLocalEdit: true }) { await EmulatorAcceptAsync(); return; }
        if (_online is not null)
        {
            var host = _writes.TargetIp(_monitor);
            var why = RealPlcOnlineEditRefusal("Accept Rung") ?? _writes.Refuse(host, PlcWriteKind.OnlineEdit, null, _monitor.Identity);
            if (why is not null) { await MessageBox("Accept Rung", why); return; }
            if (!await _writes.Confirm(this, "Accept Rung", host + ":" + _writes.TargetPort(_monitor),
                "Accept Rung (3x PCCC 0xA9 to type 0x65). A read-only backup is taken first if this is the first send in the session."))
                return;
            try
            {
                AttachOnlineTarget();
                _online.Accept(_doc?.BinaryMap);
                if (_online.Phase == OnlineEditPhase.Idle) { _online = null; _edit = null; }
                RefreshCanvas(true);
                await MessageBox("Accept Rung", _online?.StatusText ?? "Accepted.");
            }
            catch (Exception ex) { await MessageBox("Accept refused", ex.Message); }
            return;
        }
        if (_edit is null) return;
        try
        {
            _edit.Accept();
            _edit = null;
            RefreshCanvas(true);
        }
        catch (Exception ex)
        {
            await MessageBox("Accept refused", ex.Message);
        }
    }

    async Task TestEditsAsync()
    {
        if (EmulatorEdits) { await EmulatorCommandAsync("Test Edits"); return; }
        if (_online is null) { await MessageBox("Test Edits", "Accept Rung first (online edits)."); return; }
        var host = _writes.TargetIp(_monitor);
        var why = RealPlcOnlineEditRefusal("Test Edits") ?? _writes.Refuse(host, PlcWriteKind.OnlineEdit, null, _monitor.Identity);
        if (why is not null) { await MessageBox("Test Edits", why); return; }
        if (!await _writes.Confirm(this, "Test Edits", host + ":" + _writes.TargetPort(_monitor), "Test Edits (3x PCCC 0xA9)."))
            return;
        try
        {
            AttachOnlineTarget();
            _online.TestEdits();
            RefreshCanvas(true);
            await MessageBox("Test Edits", _online.StatusText);
        }
        catch (Exception ex) { await MessageBox("Test Edits failed", ex.Message); }
    }

    async Task AssembleEditsAsync()
    {
        if (EmulatorEdits) { await EmulatorCommandAsync("Assemble Edits"); return; }
        if (_online is null) { await MessageBox("Assemble Edits", "Accept Rung first (online edits)."); return; }
        var host = _writes.TargetIp(_monitor);
        var why = RealPlcOnlineEditRefusal("Assemble Edits") ?? _writes.Refuse(host, PlcWriteKind.OnlineEdit, null, _monitor.Identity);
        if (why is not null) { await MessageBox("Assemble Edits", why); return; }
        if (!await _writes.Confirm(this, "Assemble Edits", host + ":" + _writes.TargetPort(_monitor),
            "Assemble Edits (3x PCCC 0xA9). This keeps the accepted rungs in the processor image."))
            return;
        try
        {
            AttachOnlineTarget();
            _online.AssembleEdits();
            _online = null;
            _edit = null;
            RefreshCanvas(true);
            await MessageBox("Assemble Edits", "Assemble sent (or built if not sent). Markers cleared.");
        }
        catch (Exception ex) { await MessageBox("Assemble Edits failed", ex.Message); }
    }

    void CancelEdit() => _ = CancelEditAsync();

    /// <summary>Untest Edits (help 199381). Emulator only; the bench has no captured Untest frame .</summary>
    async Task UntestEditsAsync()
    {
        if (EmulatorEdits) { await EmulatorCommandAsync("Untest Edits"); return; }
        await MessageBox("Untest Edits", "Untest Edits is available on the Studio 500 Emulator. No captured PCCC frame exists for the bench MicroLogix 1100; nothing was sent.");
    }

    /// <summary>Cancel Edits (help 199373): removes the I rungs, keeps R and D. Emulator; bench keeps the old local cancel.</summary>
    async Task CancelEditsAsync()
    {
        if (EmulatorEdits) { await EmulatorCommandAsync("Cancel Edits"); return; }
        await CancelEditAsync();
    }

    async Task CancelEditAsync()
    {
        if (_oe is { HasLocalEdit: true }) { EmulatorCancelRungEdits(); return; }
        if (_online is not null)
        {
            if (_online.Phase is OnlineEditPhase.Accepted or OnlineEditPhase.Tested)
            {
                await MessageBox("Cancel Edits",
                    "Cancel Edits after Accept would write to the PLC, but no captured 0xA9 payload exists in traces g/g2. Nothing will be sent. Local markers will be dropped so the display matches the unchanged processor. The emulator is not being extended for this.");
            }
            _online.CancelEdits();
            _online = null;
            _edit = null;
            RefreshCanvas(true);
            return;
        }
        if (_edit is null) return;
        _edit = null;
        RefreshCanvas(true);
    }

    bool BeginOnlineRungEdit(out Rung? rung)
    {
        rung = null;
        if (_doc is null) return false;
        if (!(_online is not null && _online.Phase != OnlineEditPhase.Idle) && RealPlcOnlineEditRefusal("Start Rung Edits") is string realNo)
        {
            _ = MessageBox("Start Rung Edits", realNo);
            return false;
        }
        int idx = _view.SelectedRung;
        var file = VisibleProgram.FindFile(_file);
        if (file is null) return false;
        if (idx < 0 || idx >= file.Rungs.Count)
        {
            _ = MessageBox("Rung edit", "Select a rung first (click it, or double-click the rung number).");
            return false;
        }
        if (_online is not null && _online.Phase != OnlineEditPhase.Idle)
        {
            if (_online.File == _file && _online.OriginalIndex == idx)
            {
                rung = _online.Local.Work.File(_file).Rungs[_online.Local.Index];
                return true;
            }
            _ = MessageBox("Rung edit", "Accept, Test, Assemble, or Cancel the current online edit first.");
            return false;
        }
        if (_edit is not null)
        {
            _ = MessageBox("Rung edit", "Accept or Cancel the current rung edit first.");
            return false;
        }
        _online = OnlineEditSession.StartRungEdits(_doc, _file, idx);
        AttachOnlineTarget();
        _edit = _online.Local;
        rung = _edit.Work.File(_file).Rungs[_edit.Index];
        RefreshCanvas(true);
        return true;
    }

    void AttachOnlineTarget()
    {
        if (_online is null) return;
        _online.Host = _writes.TargetIp(_monitor);
        _online.Port = _writes.TargetPort(_monitor);
        _online.Roles = _writes.Login.Roles;
        _online.Commands = _writes.Commands;
    }



    void UndoAny(bool redo = false)
    {
        if (_edit is not null)
        {
            if (redo) _edit.Redo(); else _edit.Undo();
            RefreshCanvas(true);
            return;
        }
        if (_doc is null) return;
        if (redo) _doc.Redo(); else if (_doc.CanUndo) _doc.Undo();
        RefreshCanvas(true);
    }

    void BuildPalette()
    {
        _chrome.Rebuild(_doc?.Program);
    }

    void InsertFromPalette(string mnemonic)
    {
        if (_doc is null || !InstructionTable.All.TryGetValue(mnemonic, out var spec)) return;
        if (!InstructionSets.Supports(_doc.Program, mnemonic, out var why))
        {
            _ = MessageBox(mnemonic, why);
            return;
        }
        if (!BeginRungEdit(out _)) return;
        _ = PlaceFromDialog(spec, existing: null);
    }

    async Task PlaceFromDialog(InstructionSpec spec, Instruction? existing, (List<LadderElement> Owner, int Index)? target = null)
    {
        if (_edit is null) return;
        var dlg = new InstructionEditWindow(_edit.Work, spec, existing);
        var ok = await dlg.ShowDialog<bool?>(this);
        if (ok != true || dlg.Result is null) return;
        var ins = dlg.Result;
        var anchor = _view.SelectedElement;
        var leg = _view.SelectedLeg;
        int rungIdx = _view.SelectedRung;
        try
        {
            _edit.Change(existing is null ? $"Insert {spec.Mnemonic}" : $"Edit {spec.Mnemonic}", (p, r) =>
            {
                if (dlg.ExtendData)
                {
                    var sizes = p.Data.ToDictionary(k => k.Key, k => k.Value.Words.Count);
                    foreach (var o in ins.Operands) LadderDocument.EnsureElement(p, o);
                    // 1766-UM001P ch. 7 "Online editing cannot change the size of existing data tables nor can new ones be created."
                    if (_oe is { HasLocalEdit: true } && (p.Data.Count != sizes.Count || p.Data.Any(k => !sizes.TryGetValue(k.Key, out var n) || n != k.Value.Words.Count)))
                        throw new InvalidOperationException(OnlineEditZones.DataTableResize);
                }
                if (spec.IsTimer || spec.IsCounter)
                {
                    if (!p.Data.TryGetValue(ins.Operands[0].DataKey, out var df) || ins.Operands[0].Element >= df.ElementCount)
                        throw new InvalidOperationException($"{ins.Operands[0].Text()} does not exist; tick Extend the data file");
                    LadderDocument.SetPresetAccum(p, ins.Operands[0], dlg.Preset, dlg.Accum);
                    if (spec.IsTimer) LadderDocument.SetTimerCtlTimeBase(p, ins.Operands[0], ins.TimeBase);
                }
                if (existing is null)
                {
                    if (target is { } t) LadderDocument.PlaceAt(r, t.Owner, t.Index, ins);
                    else LadderDocument.PlaceInstruction(r, anchor, leg, ins);
                }
                else LadderDocument.ReplaceElement(r, existing, ins);
            });
            RefreshCanvas(true);
            _view.Select(rungIdx, ins);
        }
        catch (Exception ex)
        {
            _ = MessageBox("Instruction not placed", ex.Message);
        }
    }

    async Task EditInstruction()
    {
        if (!BeginRungEdit(out _)) return;
        if (_view.SelectedElement is not Instruction cur)
        {
            _ = MessageBox("Edit instruction", "Select an instruction first.");
            return;
        }
        await PlaceFromDialog(InstructionTable.For(cur), cur);   // one-operand OSR edits as the SLC 500 form
    }

    void DeleteInstruction()
    {
        if (_view.SelectedElement is Branch) { DeleteBranchSelection(); return; }
        if (!BeginRungEdit(out _)) return;
        if (_view.SelectedElement is not Instruction cur)
        {
            _ = MessageBox("Delete instruction", "Select an instruction first.");
            return;
        }
        int idx = _view.SelectedRung;
        _edit!.Change($"Delete {cur.Mnemonic}", (_, r) => LadderDocument.DeleteElement(r, cur));
        RefreshCanvas(true);
        _view.Select(idx, null);
    }

    public const string VerifyFileMenuText = "Verify _File";
    public const string VerifyProjectMenuText = "Verify _Project";

    /// <summary>Edit > Verify Project: checks every program file before a download, shows the Verify Results tab and says in a
    /// dialog whether the project is clear to download. Reads the program only; no PLC contact.</summary>
    void VerifyProject()
    {
        if (_doc is null) { _ = MessageBox("Verify Project", "Open a project first."); return; }
        var list = ProgramVerifier.Verify(VisibleProgram, _doc.BinaryMap);
        int err = list.Count(i => i.Severity == Severity.Error);
        int warn = list.Count(i => i.Severity == Severity.Warning);
        FillIssues(true);
        SetResultsVisible(true);
        string text = err == 0
            ? "Verify Project: no errors, " + warn + " warning(s). The project is clear to download." + (warn > 0 ? " Warnings are listed in Verify Results." : "")
            : "Verify Project: " + err + " error(s), " + warn + " warning(s). Fix the errors listed in Verify Results before you download:\n\n"
              + string.Join("\n", list.Where(i => i.Severity == Severity.Error).Take(6).Select(i => "LAD " + (i.File?.ToString() ?? "?") + (i.Rung is int r ? " rung " + r.ToString("0000") : "") + ": " + i.Message))
              + (err > 6 ? "\n... and " + (err - 6) + " more." : "");
        _ = MessageBox("Verify Project", text);
    }

    void VerifyFile()
    {
        if (_doc is null) return;
        var p = VisibleProgram;
        var items = LadderApi.Verify(p).Where(i => i.File is null || i.File == _file).ToList();
        // LadderApi.Verify may return all files; show counts for this file when possible
        int err = items.Count(i => i.Severity == Severity.Error);
        int warn = items.Count(i => i.Severity == Severity.Warning);
        _status.Text = $"Verify File LAD {_file}: {err} error(s), {warn} warning(s)";
        FillIssues(false);
        var unhealthy = RungHealth.Problems(p, _file);
        _view.Unhealthy = unhealthy;
        _view.InvalidateVisual();
        if (err + warn > 0)
        {
            var text = string.Join("\n", items.Take(20).Select(i => $"{i.Severity} LAD {i.File} rung {i.Rung?.ToString("0000") ?? "-"}: {i.Message}"));
            _ = MessageBox("Verify", text);
        }
    }

    async Task MessageBox(string title, string text)
    {
        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right };
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(ok, Dock.Bottom);
        panel.Children.Add(ok);
        panel.Children.Add(body);
        var w = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = panel
        };
        ok.Click += (_, _) => w.Close();
        Ui.Track(w, title, text);   // visible to checks and the automation port
        await w.ShowDialog(this);
    }

    sealed class Relay : System.Windows.Input.ICommand
    {
        readonly Action _act;
        public Relay(Action act) => _act = act;
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => _act();
        void Raise() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
