// Copyright (c) Bartlow Enterprises. All rights reserved.
// Compact RSLogix-style chrome for the Avalonia editor (Linux and Windows, same code):
// a small standard toolbar, the offline status box, and the tabbed instruction bar with
// our own 24 px glyphs (not Rockwell bitmaps). Drag/drop and per-PLC greying stay on the buttons.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;
using Studio500.Core.Plc;

namespace Studio500.Desktop;

public sealed class EditorChrome
{
    static IBrush ChromeBg => StudioUi.ToolbarBgBrush;
    static IBrush ChromeBorder => StudioUi.LineBrush;
    static IBrush TabBg => StudioUi.ToolbarBgBrush;
    static IBrush TabSel => StudioUi.CardBrush;
    static IBrush Yellow => StudioUi.AmberBgBrush;

    readonly InstructionBar _bar = new();
    readonly TextBlock _mode = ComboText("OFFLINE");
    readonly TextBlock _forces = ComboText("No Forces");
    readonly TextBlock _edits = ComboText("No Edits");
    readonly TextBlock _forcesEn = ComboText("Forces Disabled");
    readonly TextBlock _driver = new() { Text = "Driver: none (offline)", FontSize = 11, Margin = new Thickness(2, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _node = new() { Text = "Node: -", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _fault = new() { Text = "", FontSize = 11, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly Border _forcesEnBox;
    OnlineBarActions? _barActions;
    readonly RunningStatusBadge _badge;
    static readonly IBrush EmulatorBrush = new SolidColorBrush(Color.Parse("#7C3AED"));
    readonly TextBlock _target = new() { Text = "", FontSize = 10, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _targetBox;
    readonly TextBlock _zoomChip = new() { Text = "100%", FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.TextBrush };
    readonly Border _toolbarBorder;
    readonly Border _bandBorder;
    Border _statusBox = null!;
    Border _zoomChipBorder = null!;
    Border? _modeFrame, _forcesFrame, _editsFrame;
    Button? _rungStepBtn, _runToBpBtn;
    StackPanel? _toolbarRow;

    public Control StandardToolbar { get; }
    public Control Band { get; }
    public InstructionBar Bar => _bar;

    public EditorChrome(Action openSlc, Action save, Action openUpload, Action loadDocs, Action undo, Action redo, Action zoomIn, Action zoomOut, Action zoom100, Action verify)
    {
        StandardToolbar = _toolbarBorder = (Border)BuildStandard(openSlc, save, openUpload, loadDocs, undo, redo, zoomIn, zoomOut, zoom100, verify);
        _forcesEnBox = new Border
        {
            Child = _forcesEn,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 1, 6, 1),
            MinWidth = 110,
            MinHeight = 22,
            Height = 22,
            Background = StudioUi.CanvasBrush
        };
        _badge = OfflineBadge();
        _targetBox = new Border { Child = _target, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Background = EmulatorBrush, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        Band = _bandBorder = (Border)BuildBand();
        StudioUi.Changed += Recolor;
    }

    public void SetZoomPercent(int percent)
    {
        _zoomChip.Text = percent + "%";
    }

    void Recolor()
    {
        if (_toolbarBorder is not null)
        {
            _toolbarBorder.Background = StudioUi.ToolbarBgBrush;
            _toolbarBorder.BorderBrush = StudioUi.LineBrush;
        }
        if (_bandBorder is not null)
        {
            _bandBorder.Background = StudioUi.MenuBgBrush;
            _bandBorder.BorderBrush = StudioUi.LineBrush;
        }
        if (_statusBox is not null)
        {
            _statusBox.Background = StudioUi.CardBrush;
            _statusBox.BorderBrush = StudioUi.LineBrush;
        }
        if (_zoomChipBorder is not null)
        {
            _zoomChipBorder.Background = StudioUi.CardBrush;
            _zoomChipBorder.BorderBrush = StudioUi.LineBrush;
            _zoomChip.Foreground = StudioUi.TextBrush;
        }
        _mode.Foreground = StudioUi.TextBrush;
        _forces.Foreground = StudioUi.TextBrush;
        _edits.Foreground = StudioUi.TextBrush;
        _forcesEn.Foreground = StudioUi.TextBrush;
        StyleFrames();
        _bar.Recolor();
        RecolorButtons(_toolbarBorder);
    }

    static void RecolorButtons(Control? c)
    {
        switch (c)
        {
            case Button b:
            {
                bool verify = b.Content is string s && s == "Verify";
                b.Foreground = verify ? StudioUi.OkBrush : StudioUi.TextBrush;
                b.Background = verify ? StudioUi.OkBgBrush : Brushes.Transparent;
                break;
            }
            case Panel p:
                foreach (var ch in p.Children) RecolorButtons(ch);
                break;
            case Decorator d:
                RecolorButtons(d.Child);
                break;
            case ContentControl cc when cc.Content is Control inner:
                RecolorButtons(inner);
                break;
        }
    }

    public void Attach(OnlineBarActions actions) => _barActions = actions;

    public void Rebuild(LadderProgram? program) => _bar.Rebuild(program);

    /// <summary>Comms icon and target tag. emulator: true EMULATOR, false PLC, null identity not read.</summary>
    public void SetComms(bool online, bool lastPollOk, long polls, bool? emulator, int? modeCode = null)
    {
        // Shared 2x2 running-status indicator (RunningStatusBadge). Logic 1.7.9: it steps one square per poll
        // ONLY online in RUN (Remote Run / Run); offline, PROG and REM PROG are the dim checkerboard; no reply is gray.
        _badge.Show(Studio500.Core.Studio.RunningStatusIndicator.ForLogic(online, lastPollOk, modeCode), polls);
        _targetBox.IsVisible = online && emulator is not null;
        _target.Text = emulator == true ? "EMULATOR" : emulator == false ? "PLC" : "";
        _targetBox.Background = emulator == true ? EmulatorBrush : new SolidColorBrush(StudioUi.Emerald);
        ToolTip.SetTip(_targetBox, emulator == true
            ? "Connected to the emulator (List Identity serial \"EMU1\" or loopback + emulator /health), not a real PLC."
            : "Connected to a real PLC (List Identity).");
    }

    public void SetStatus(string edits, LadderProgram? program, LiveTable? live = null)
    {
        _edits.Text = string.IsNullOrWhiteSpace(edits) ? "No Edits" : edits;
        if (live is { Online: true })
        {
            // Item 8 (RSLogix capture 2026-11-24): REMOTE PROG cyan, REMOTE RUN green; other modes UNCONFIRMED.
            var ro = OnlineBar.For(live.ModeCode);
            _modeColor = ro.Color;
            _mode.Text = live.ModeCode is null && !string.IsNullOrWhiteSpace(live.ModeText) ? live.ModeText : ro.Text;
            ToolTip.SetTip(_modeFrame, ro.Confirmed ? "Processor mode (" + RsLogixMenus.Cite + ")." : "Processor mode. Readout text for this mode is UNCONFIRMED (not captured from RSLogix yet).");
            // RSLogix shows the RSLinx driver name ("Driver: AB_ETHIP-4"); Logic shows its own connection.
            _driver.Text = OnlineBar.DriverText(string.IsNullOrWhiteSpace(live.DriverText) ? "EtherNet/IP (read-only)" : live.DriverText);
            _node.Text = live.Node is int nd ? OnlineBar.NodeText(nd) : "Node : -";
            _fault.Text = live.FaultText ?? "";
            _fault.Foreground = (live.FaultText is string ft && ft.StartsWith("Major", StringComparison.Ordinal)) ? StudioUi.DangerBrush : StudioUi.MutedBrush;
            if (!string.IsNullOrEmpty(live.Error))
                _driver.Text += "  (" + live.Error + ")";
            // S2:1 0x26 = none installed; 0x66 = installed and enabled (frames.md).
            // Show Enabled/Disabled only when bit 6 is set, and then from bit 5 (live.ForcesEnabled).
            ApplyForceChrome(live.ForcesInstalled == true, live.ForcesEnabled);
            ToolTip.SetTip(_badge, "Online (read-only monitor, PCCC 0xA2). Writes " + RsLogixMenus.WriteGate + ".");
            StyleFrames();
            return;
        }
        _mode.Text = "OFFLINE";
        _modeColor = OnlineBar.BoxColor.Default;
        ToolTip.SetTip(_badge, "Offline. Comms > Go Online starts a read-only 0xA2 monitor. Writes " + RsLogixMenus.WriteGate + ".");
        _driver.Text = "Driver: none (offline)";
        _node.Text = "Node : -";
        _fault.Text = "";
        DataFile? s2 = null;
        if (program is not null && program.S2IsOfflineDefault)
        {
            // Offline default S2 has no captured S2:1. Show Installed from the project table only;
            // do not invent Enabled/Disabled (and never "Forces Disabled" when none are installed).
            ApplyForceChrome(ForceTable.AnyInstalled(program), null);
            StyleFrames();
            return;
        }
        if (program is null || !program.Data.TryGetValue("S2", out s2) || s2 is null || s2.Words.Count <= 1)
        {
            ApplyForceChrome(false, null);
            StyleFrames();
            return;
        }
        int w1 = s2.Words[1];
        var flags = PlcForces.Flags(w1);
        bool installed = flags.Installed || ForceTable.AnyInstalled(program);
        ApplyForceChrome(installed, installed ? flags.Enabled : null);
        StyleFrames();
    }

    /// <summary>Apply the force chrome labels. enabled is S2:1 bit 5 when known; omitted when no forces are installed
    /// (captured S2:1 0x26 / 0x66).</summary>
    void ApplyForceChrome(bool installed, bool? enabled)
    {
        var (inst, en) = ForceTable.ChromeTexts(enabled, installed);
        _forces.Text = inst;
        _forcesEn.Text = en ?? "";
        _forcesEnabledNow = en == "Forces Enabled";
        if (_forcesEnBox is not null) _forcesEnBox.IsVisible = en is not null;
    }

    OnlineBar.BoxColor _modeColor = OnlineBar.BoxColor.Default;
    static readonly IBrush CyanBox = new SolidColorBrush(Color.Parse("#00FFFF"));
    static readonly IBrush GreenBox = new SolidColorBrush(Color.Parse("#00C000"));

    void StyleFrames()
    {
        bool run = _modeColor == OnlineBar.BoxColor.Green
            || (_modeColor == OnlineBar.BoxColor.Default && _mode.Text.Contains("Run", StringComparison.OrdinalIgnoreCase) && !_mode.Text.Contains("OFFLINE", StringComparison.OrdinalIgnoreCase));
        StyleDrop(_modeFrame, _mode, run && _modeColor != OnlineBar.BoxColor.Green, amber: false);
        if (_modeFrame is not null && _modeColor != OnlineBar.BoxColor.Default)
        {
            // the owner RSLogix capture 2026-11-24: REMOTE PROG in a cyan box, REMOTE RUN in a green box, black caps text.
            _modeFrame.Background = _modeColor == OnlineBar.BoxColor.Cyan ? CyanBox : GreenBox;
            _modeFrame.BorderBrush = Brushes.Black;
            _mode.Foreground = Brushes.Black;
            _mode.FontWeight = FontWeight.Bold;
        }
        // RSLogix capture notes: "Forces Installed" and "Forces Enabled" are green when forces are present.
        bool inst = _forces.Text == "Forces Installed";
        bool enOn = _forcesEn.Text == "Forces Enabled";
        StyleDrop(_forcesFrame, _forces, run: false, amber: false);
        if (_forcesFrame is not null && inst)
        {
            _forcesFrame.Background = GreenBox;
            _forcesFrame.BorderBrush = Brushes.Black;
            _forces.Foreground = Brushes.Black;
            _forces.FontWeight = FontWeight.Bold;
        }
        StyleDrop(_editsFrame, _edits, run: false, amber: false);
        if (_forcesEnBox is not null)
        {
            _forcesEnBox.CornerRadius = new CornerRadius(6);
            _forcesEnBox.BorderThickness = new Thickness(1);
            if (enOn)
            {
                _forcesEnBox.Background = GreenBox;
                _forcesEnBox.BorderBrush = Brushes.Black;
                _forcesEn.Foreground = Brushes.Black;
                _forcesEn.FontWeight = FontWeight.Bold;
            }
            else
            {
                _forcesEnBox.BorderBrush = StudioUi.LineBrush;
                _forcesEnBox.Background = StudioUi.CanvasBrush;
                _forcesEn.Foreground = StudioUi.TextBrush;
                _forcesEn.FontWeight = FontWeight.Medium;
            }
        }
    }

    static void StyleDrop(Border? box, TextBlock label, bool run, bool amber)
    {
        if (box is null) return;
        box.CornerRadius = new CornerRadius(6);
        if (run)
        {
            box.Background = StudioUi.OkBgBrush;
            box.BorderBrush = new SolidColorBrush(Color.FromArgb(115, 31, 138, 76));
            label.Foreground = StudioUi.OkBrush;
            label.FontWeight = FontWeight.SemiBold;
        }
        else if (amber)
        {
            box.Background = StudioUi.AmberBgBrush;
            box.BorderBrush = Brushes.Transparent;
            label.Foreground = StudioUi.AmberTextBrush;
            label.FontWeight = FontWeight.Bold;
        }
        else
        {
            box.Background = StudioUi.CanvasBrush;
            box.BorderBrush = StudioUi.LineBrush;
            label.Foreground = StudioUi.TextBrush;
            label.FontWeight = FontWeight.Medium;
        }
    }

    Control BuildStandard(Action openSlc, Action save, Action openUpload, Action loadDocs, Action undo, Action redo, Action zoomIn, Action zoomOut, Action zoom100, Action verify)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(10, 6) };
        Button Add(string label, string tip, Action act, bool verifyBtn = false)
        {
            var b = new Button
            {
                Content = label,
                Padding = new Thickness(7, 0),
                MinHeight = 28,
                Height = 28,
                FontSize = 12,
                FontWeight = verifyBtn ? FontWeight.SemiBold : FontWeight.Medium,
                CornerRadius = new CornerRadius(7),
                Background = verifyBtn ? StudioUi.OkBgBrush : Brushes.Transparent,
                Foreground = verifyBtn ? StudioUi.OkBrush : StudioUi.TextBrush,
                BorderThickness = new Thickness(0)
            };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => act();
            row.Children.Add(b);
            return b;
        }
        void Sep()
        {
            row.Children.Add(new Border { Width = 1, Height = 18, Background = StudioUi.LineStrongBrush, Margin = new Thickness(6, 3) });
        }
        Add("Open", "Open a Logic project (.s5l) (Ctrl+O)", openSlc);
        Add("Save", "Save (Ctrl+S). The first save of an original source file writes a timestamped .bak beside it.", save);
        Add("Upload", "Open an upload folder", openUpload);
        Add("Docs", "Load documentation (.EAS, RUNGS.txt)", loadDocs);
        Sep();
        Add("Undo", "Undo (Ctrl+Z)", undo);
        Add("Redo", "Redo (Ctrl+Y)", redo);
        Sep();
        Add("Zoom+", "Zoom in", zoomIn);
        Add("Zoom-", "Zoom out", zoomOut);
        _zoomChipBorder = new Border
        {
            Height = 26,
            Padding = new Thickness(8, 0),
            CornerRadius = new CornerRadius(7),
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            Background = StudioUi.CardBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _zoomChip,
            Cursor = new Avalonia.Input.Cursor(StandardCursorType.Hand)
        };
        _zoomChipBorder.PointerPressed += (_, e) => { zoom100(); e.Handled = true; };
        ToolTip.SetTip(_zoomChipBorder, "Zoom 100%");
        row.Children.Add(_zoomChipBorder);
        Sep();
        Add("Verify", "Verify this program file", verify, verifyBtn: true);
        _toolbarRow = row;
        return new Border
        {
            Background = ChromeBg,
            BorderBrush = ChromeBorder,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = row
        };
    }

    public void AddStepThroughButtons(Action rungStep, Action runTo)
    {
        if (_toolbarRow is null) return;
        _toolbarRow.Children.Add(new Border { Width = 1, Height = 18, Background = StudioUi.LineStrongBrush, Margin = new Thickness(6, 3) });
        Button Extra(string label, Action act)
        {
            var b = new Button
            {
                Content = label,
                Padding = new Thickness(7, 0),
                MinHeight = 28,
                Height = 28,
                FontSize = 12,
                FontWeight = FontWeight.Medium,
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Foreground = StudioUi.TextBrush,
                BorderThickness = new Thickness(0),
            };
            ToolTip.SetShowOnDisabled(b, true);
            b.Click += (_, _) => act();
            _toolbarRow.Children.Add(b);
            return b;
        }
        _rungStepBtn = Extra(StepThroughAccess.ExtraRungStep, rungStep);
        _runToBpBtn = Extra(StepThroughAccess.ExtraRunToBreakpoint, runTo);
        SetStepThrough(false, null);
    }

    public void SetStepThrough(bool online, PlcIdentityInfo? id)
    {
        bool on = StepThroughAccess.ExtrasEnabled(online, id);
        string? tip = StepThroughAccess.ExtrasDisabledTooltip(online, id);
        foreach (var b in new[] { _rungStepBtn, _runToBpBtn })
        {
            if (b is null) continue;
            b.IsEnabled = on;
            ToolTip.SetTip(b, tip ?? (StepThroughAccess.ExtraLabel + ": " + (b.Content as string ?? "")));
            ToolTip.SetShowOnDisabled(b, true);
        }
    }

    Control BuildBand()
    {
        var status = BuildStatusBox();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        Grid.SetColumn(status, 0);
        Grid.SetColumn(_bar, 1);
        grid.Children.Add(status);
        grid.Children.Add(_bar);
        return new Border
        {
            Background = StudioUi.MenuBgBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 10, 6),
            Child = grid
        };
    }

    Control BuildStatusBox()
    {
        _modeFrame = (Border)ComboButton(_mode, 160, BuildModeDrop);
        _forcesFrame = (Border)ComboButton(_forces, 120, BuildForcesDrop);
        _editsFrame = (Border)Framed(_edits, 120);
        var r1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        r1.Children.Add(_modeFrame);
        r1.Children.Add(_forcesFrame);
        r1.Children.Add(_badge);
        r1.Children.Add(_targetBox);
        var r2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        r2.Children.Add(_editsFrame);
        r2.Children.Add(_forcesEnBox);
        var col = new StackPanel { Spacing = 3 };
        col.Children.Add(r1);
        col.Children.Add(r2);
        ToolTip.SetTip(_modeFrame, "Operational mode. Click to Go Online or Go Offline, or to Upload. Download, Program, Run, and Test " + RsLogixMenus.WriteGate + ".");
        ToolTip.SetTip(_forcesFrame, "Forces. Enable, Disable, and Remove All Forces " + RsLogixMenus.WriteGate + ".");
        AttachForcesEnFlyout();
        _statusBox = new Border
        {
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            Background = StudioUi.CardBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 10, 0),
            MinWidth = 368,
            Child = col
        };
        StyleFrames();
        return _statusBox;
    }

    void AttachForcesEnFlyout()
    {
        _forcesEnBox.PointerPressed += (_, e) =>
        {
            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var it in BuildForcesDrop()) flyout.Items.Add(it);
            flyout.ShowAt(_forcesEnBox);
            e.Handled = true;
        };
    }

    Control ComboButton(TextBlock t, double minWidth, Func<IEnumerable<object>> items)
    {
        var tick = new TextBlock { Text = "v", FontSize = 8, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.MutedBrush };
        var dock = new DockPanel();
        DockPanel.SetDock(tick, Dock.Right);
        dock.Children.Add(tick);
        dock.Children.Add(t);
        var box = new Border
        {
            Child = dock,
            Padding = new Thickness(8, 1, 6, 1),
            MinWidth = minWidth,
            MinHeight = 22,
            Height = 22,
            Background = StudioUi.CanvasBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Avalonia.Input.Cursor(StandardCursorType.Hand)
        };
        box.PointerPressed += (_, e) =>
        {
            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var it in items()) flyout.Items.Add(it);
            flyout.ShowAt(box);
            e.Handled = true;
        };
        return box;
    }

    static void FillFlyout(MenuFlyout flyout, IEnumerable<object> items)
    {
        flyout.Items.Clear();
        foreach (var it in items) flyout.Items.Add(it);
    }

    IEnumerable<object> BuildModeDrop()
    {
        var a = _barActions;
        bool online = a?.IsOnline() == true;
        bool faulted = a?.IsFaulted() == true;
        // REMOTE PROG list is captured (OnlineBar.RemoteProgDrop); other modes keep the older list (UNCONFIRMED).
        foreach (var spec in OnlineBar.DropFor(a?.ModeCode()))
        {
            if (spec.Name == "Goto Error" && !faulted) continue;
            bool eng = _barActions?.CanEngineer() == true;
            bool emu = _barActions?.IsEmulatorTarget() == true;
            bool testOn = StepThroughAccess.IsRsLogixTestModeItem(spec.Name) && online && emu && eng;
            bool writeOn = spec.Name switch
            {
                "Go Online" => !online,
                "Go Offline" => online,
                "Goto Error" => faulted,
                "Upload" => true,
                "Download" or "Download..." or "Program" or "Run" => eng,
                "Test Continuous" or "Test Single Scan" or "Test Single..." => testOn,
                "Upload..." => true,
                _ => !spec.Write
            };
            var item = BarItem(spec, writeOn, () => RunBar(spec.Name), allowWrite: writeOn && spec.Write);
            if (StepThroughAccess.IsRsLogixTestModeItem(spec.Name) && !testOn)
            {
                ToolTip.SetTip(item, (online && emu && !eng)
                    ? (spec.Name + " asks for confirmation first.")
                    : StepThroughAccess.TestModeNoCaptureTooltip);
                ToolTip.SetShowOnDisabled(item, true);
            }
            yield return item;
        }
    }

    bool _forcesEnabledNow;
    /// <summary>Checks and the automation port: the online bar Forces readout.</summary>
    internal string ForcesReadout => ForceTable.FormatReadout(_forces.Text, string.IsNullOrEmpty(_forcesEn.Text) ? null : _forcesEn.Text);
    internal IEnumerable<object> ForcesDropForCheck() => BuildForcesDrop();

    IEnumerable<object> BuildForcesDrop()
    {
        bool eng = _barActions?.CanEngineer() == true;
        foreach (var spec in RsLogixMenus.ForcesDrop)
        {
            // Logic 1.12.1: Enable and Disable Forces are greyed on the MicroLogix 1100 and 1400 (offline, emulator, and
            // real PLC), as in RSLogix. 0F 41 is never sent. Remove All stays available when the Engineer is logged in.
            bool ed = spec.Name is "Enable Forces" or "Disable Forces";
            bool on = eng && !ed;
            var mi = BarItem(spec, enabled: on, act: () => RunBar(spec.Name), allowWrite: on);
            if (ed)
            {
                ToolTip.SetTip(mi, ForceTable.EnableDisableUnavailable);
                ToolTip.SetShowOnDisabled(mi, true);
            }
            yield return mi;
        }
    }

    void RunBar(string name)
    {
        var a = _barActions;
        if (a is null) return;
        switch (name)
        {
            case "Go Online": _ = a.GoOnline(); break;
            case "Go Offline": a.GoOffline(); break;
            case "Upload": _ = a.Upload(); break;
            case "Goto Error": _ = a.GotoError(); break;
            case "Program": _ = a.Program(); break;
            case "Run": _ = a.Run(); break;
            case "Test Continuous": _ = a.TestContinuous(); break;
            case "Test Single Scan": _ = a.TestSingleScan(); break;
            case "Download": case "Download...": _ = a.Download(); break;
            case "Upload...": _ = a.Upload(); break;
            case "Test Single...": _ = a.TestSingleScan(); break;   // UNCONFIRMED: what RSLogix opens for "Test Single..." on ML1100
            case "Enable Forces": _ = a.EnableForces(); break;
            case "Disable Forces": _ = a.DisableForces(); break;
            case "Remove All Forces": _ = a.RemoveForces(); break;
        }
    }

    static MenuItem BarItem(RsLogixMenus.Item spec, bool enabled, Action? act, bool allowWrite = false)
    {
        // Exact RSLogix text; the confirmation gate (Logic's addition) is in the disabled state and tooltip.
        var header = spec.Text;
        var m = new MenuItem { Header = header, IsEnabled = enabled && (!spec.Write || allowWrite) };
        if (spec.Write && !allowWrite)
            ToolTip.SetTip(m, spec.Name + " asks for confirmation first.");
        else if (act is not null)
            m.Click += (_, _) => act();
        return m;
    }

    static TextBlock ComboText(string t) => new()
    {
        Text = t,
        FontSize = 11,
        VerticalAlignment = VerticalAlignment.Center
    };

    Control Framed(TextBlock t, double minWidth)
    {
        var tick = new TextBlock { Text = "v", FontSize = 8, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.MutedBrush };
        var dock = new DockPanel();
        DockPanel.SetDock(tick, Dock.Right);
        dock.Children.Add(tick);
        dock.Children.Add(t);
        return new Border
        {
            Child = dock,
            Padding = new Thickness(8, 1, 6, 1),
            MinWidth = minWidth,
            MinHeight = 22,
            Height = 22,
            Background = StudioUi.CanvasBrush,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Left
        };
    }

    RunningStatusBadge OfflineBadge()
    {
        // Four-block online glyph (emerald tiles). Not a Rockwell bitmap. Logic 1.7.7: the shared RunningStatusBadge
        // (28x28, margin 1.5, corner radius 3), the same widget Machine Sim, Emulator, Launcher and Server use.
        var badge = new RunningStatusBadge(Studio500.Core.Studio.RunningStatusIndicator.Default) { Margin = new Thickness(4, 0, 0, 0) };
        badge.Show(Studio500.Core.Studio.RunState.Stopped, 0);
        ToolTip.SetTip(badge, "Offline. Comms > Go Online starts a read-only 0xA2 monitor.");
        return badge;
    }

}

/// <summary>Actions the online-bar drop-downs call. Write items run when CanEngineer is true; each action still confirms in the host.</summary>
public sealed class OnlineBarActions
{
    public Func<bool> IsOnline { get; init; } = () => false;
    public Func<bool> IsFaulted { get; init; } = () => false;
    /// <summary>S:1 mode code from the last poll (null offline or not read), picks the captured drop-down list.</summary>
    public Func<int?> ModeCode { get; init; } = () => null;
    public Func<bool> CanEngineer { get; init; } = () => false;
    /// <summary>True when Go Online identity is the Studio 500 emulator (serial EMU1 or EMU product name, not IP).</summary>
    public Func<bool> IsEmulatorTarget { get; init; } = () => false;
    public Func<Task> GoOnline { get; init; } = () => Task.CompletedTask;
    public Action GoOffline { get; init; } = () => { };
    public Func<Task> Upload { get; init; } = () => Task.CompletedTask;
    public Func<Task> GotoError { get; init; } = () => Task.CompletedTask;
    public Func<Task> Program { get; init; } = () => Task.CompletedTask;
    public Func<Task> Run { get; init; } = () => Task.CompletedTask;
    public Func<Task> TestContinuous { get; init; } = () => Task.CompletedTask;
    public Func<Task> TestSingleScan { get; init; } = () => Task.CompletedTask;
    public Func<Task> Download { get; init; } = () => Task.CompletedTask;
    public Func<Task> EnableForces { get; init; } = () => Task.CompletedTask;
    public Func<Task> DisableForces { get; init; } = () => Task.CompletedTask;
    public Func<Task> RemoveForces { get; init; } = () => Task.CompletedTask;
}

/// <summary>Compact tabbed instruction bar: 24 px glyphs on top, category tabs underneath.</summary>
public sealed class InstructionBar : UserControl
{
    readonly ScrollViewer _glyphs = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Height = InstructionGlyph.Height + 4
    };
    readonly ScrollViewer _tabs = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Height = 20
    };
    readonly StackPanel _glyphRow = new() { Orientation = Orientation.Horizontal, Spacing = 1 };
    readonly StackPanel _tabRow = new() { Orientation = Orientation.Horizontal, Spacing = 1 };
    int _tab;
    LadderProgram? _program;

    public event Action<string>? InstructionPicked;
    public event Action<Control, string>? ArmDrag;
    public event Action<string, string>? DisabledClick;
    /// <summary>the Branch icon on the User tab was clicked.</summary>
    public event Action? BranchPicked;
    /// <summary>Logic 1.14.0: the User tab was changed (Add / Remove / Move / Reset); the text is for the status line.</summary>
    public event Action<string>? UserTabChanged;
    /// <summary>Logic 1.14.0: "Customize User tab..." was picked (the window shows the dialog).</summary>
    public event Action? CustomizeUserTabRequested;

    public InstructionBar()
    {
        _glyphs.Content = _glyphRow;
        _tabs.Content = _tabRow;
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        body.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var glyphBand = WithArrows(_glyphs, () => Nudge(_glyphs, -80), () => Nudge(_glyphs, 80));
        var tabBand = WithArrows(_tabs, () => Nudge(_tabs, -80), () => Nudge(_tabs, 80));
        Grid.SetRow(glyphBand, 0);
        Grid.SetRow(tabBand, 1);
        body.Children.Add(glyphBand);
        body.Children.Add(tabBand);
        Content = _frame = new Border
        {
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(1),
            Background = StudioUi.CardBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(2, 2, 2, 0),
            ClipToBounds = true,
            Child = body
        };
    }

    Border? _frame;

    public void Recolor()
    {
        if (_frame is not null)
        {
            _frame.BorderBrush = StudioUi.LineBrush;
            _frame.Background = StudioUi.CardBrush;
        }
        BuildTabs();
        BuildGlyphs();
    }

    public void Rebuild(LadderProgram? program)
    {
        _program = program;
        if (_tab < 0 || _tab >= InstructionSets.Tabs.Length) _tab = 0;
        BuildTabs();
        BuildGlyphs();
    }

    void BuildTabs()
    {
        _tabRow.Children.Clear();
        for (int i = 0; i < InstructionSets.Tabs.Length; i++)
        {
            int idx = i;
            var tab = InstructionSets.Tabs[i];
            bool on = i == _tab;
            var b = new Button
            {
                Content = tab.Name,
                FontSize = 11,
                Padding = new Thickness(10, 0, 10, 2),
                Height = 22,
                MinHeight = 22,
                CornerRadius = new CornerRadius(0),
                BorderThickness = new Thickness(0, 0, 0, 2),
                BorderBrush = on ? new SolidColorBrush(StudioUi.Emerald) : Brushes.Transparent,
                Background = Brushes.Transparent,
                Foreground = on ? StudioUi.TextBrush : StudioUi.MutedBrush,
                FontWeight = on ? FontWeight.SemiBold : FontWeight.Medium
            };
            b.Click += (_, _) => { _tab = idx; BuildTabs(); BuildGlyphs(); };
            if (idx == 0) b.ContextMenu = UserTabHeaderMenu();
            _tabRow.Children.Add(b);
        }
    }

    void BuildGlyphs()
    {
        _glyphRow.Children.Clear();
        var tab = InstructionSets.Tabs[_tab];
        if (tab.Name == "User")
        {
            // (help 199367): the Branch icon places an empty branch to the right of the highlighted instruction.
            // Its place at the front of the User tab is UNCONFIRMED against the RSLogix toolbar.
            bool on = _program is not null;
            var br = new GlyphButton(BranchEdit.BranchIcon, on) { Margin = new Thickness(1, 1) };
            ToolTip.SetTip(br, on ? "Branch: an empty branch to the right of the selected instruction. On a branch leg: a nested branch." : "Open a program first.");
            br.PointerReleased += (_, e) => { if (on && e.InitialPressMouseButton == MouseButton.Left) BranchPicked?.Invoke(); };
            Avalonia.Automation.AutomationProperties.SetName(br, BranchEdit.BranchIcon);
            _glyphRow.Children.Add(br);
        }
        foreach (var m in tab.Mnemonics)
        {
            InstructionTable.All.TryGetValue(m, out var spec);
            string? why = null;
            if (_program is null) why = "Open a program first.";
            else if (!InstructionSets.Supports(_program, m, out var w)) why = w;
            else if (spec is not null && !spec.InPalette) why = $"{m}: the drawing layout is not verified yet, so it is not offered for insert.";
            var btn = new GlyphButton(m, why is null) { Margin = new Thickness(1, 1) };
            var tip = InstructionTips.For(m)
                      + (spec is not null && spec.HasBinaryEncoding ? "" : "\n* no observed processor opcode: binary export refuses it");
            if (why is not null) tip = tip + "\n" + why;
            ToolTip.SetTip(btn, tip + (_tab == 0 ? "\nRight-click: remove from or move on the User tab" : "\nRight-click: Add to User tab"));
            btn.ContextMenu = GlyphMenu(m);
            Avalonia.Automation.AutomationProperties.SetName(btn, m);
            if (why is null)
            {
                Point down = default;
                btn.PointerPressed += (_, e) => down = e.GetPosition(null);
                btn.PointerReleased += (_, e) =>
                {
                    if (e.InitialPressMouseButton != MouseButton.Left) return;
                    var p = e.GetPosition(null);
                    if (Math.Abs(p.X - down.X) < 4 && Math.Abs(p.Y - down.Y) < 4)
                        InstructionPicked?.Invoke(m);
                };
                ArmDrag?.Invoke(btn, m);
            }
            else
                btn.PointerReleased += (_, e) =>
                {
                    if (e.InitialPressMouseButton == MouseButton.Left) DisabledClick?.Invoke(m, why);
                };
            _glyphRow.Children.Add(btn);
        }
    }

    // ---- Logic 1.14.0: User tab editing (UserTab). RSLogix 500's own gestures for this are not verified. ----

    static MenuItem Mi(string header, Action act, bool enabled = true, string? tip = null)
    {
        var m = new MenuItem { Header = header, IsEnabled = enabled };
        if (tip is not null) { ToolTip.SetTip(m, tip); ToolTip.SetShowOnDisabled(m, true); }
        if (enabled) m.Click += (_, _) => act();
        return m;
    }

    ContextMenu GlyphMenu(string m)
    {
        var menu = new ContextMenu();
        var list = UserTab.Current;
        if (_tab == 0)
        {
            int i = list.ToList().IndexOf(m);
            menu.Items.Add(Mi("Remove " + m + " from User tab", () => ChangeUserTab(UserTab.Remove(list, m), m + " removed from the User tab."), list.Count > 1, list.Count > 1 ? null : "The User tab keeps at least one instruction"));
            menu.Items.Add(Mi("Move left", () => ChangeUserTab(UserTab.Move(list, m, -1), m + " moved left."), i > 0));
            menu.Items.Add(Mi("Move right", () => ChangeUserTab(UserTab.Move(list, m, +1), m + " moved right."), i >= 0 && i < list.Count - 1));
            menu.Items.Add(new Separator());
            menu.Items.Add(Mi("Customize User tab...", () => CustomizeUserTabRequested?.Invoke()));
            menu.Items.Add(Mi("Reset User tab", () => ResetUserTab(), !UserTab.IsDefault, UserTab.IsDefault ? "Already the shipped list" : "Back to " + string.Join(" ", InstructionSets.DefaultUser)));
        }
        else
        {
            var why = UserTab.CannotAdd(list, m);
            menu.Items.Add(Mi("Add " + m + " to User tab", () => ChangeUserTab(UserTab.Add(list, m), m + " added to the User tab."), why is null, why));
            menu.Items.Add(Mi("Customize User tab...", () => CustomizeUserTabRequested?.Invoke()));
        }
        return menu;
    }

    ContextMenu UserTabHeaderMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Mi("Customize User tab...", () => CustomizeUserTabRequested?.Invoke()));
        menu.Items.Add(Mi("Reset User tab", () => ResetUserTab(), !UserTab.IsDefault, UserTab.IsDefault ? "Already the shipped list" : null));
        return menu;
    }

    void ResetUserTab()
    {
        UserTab.Reset();
        try { UserTab.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { UserTabChanged?.Invoke("User tab reset, but not saved: " + ex.Message); BuildTabs(); BuildGlyphs(); return; }
        BuildTabs(); BuildGlyphs();
        UserTabChanged?.Invoke("User tab reset to " + string.Join(" ", InstructionSets.DefaultUser) + ".");
    }

    /// <summary>Apply, save and redraw. Also used by the Customize dialog and the checks.</summary>
    public void ChangeUserTab(IReadOnlyList<string> list, string message)
    {
        try { UserTab.Set(list); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { UserTab.Apply(list); message += " (not saved: " + ex.Message + ")"; }
        BuildTabs(); BuildGlyphs();
        UserTabChanged?.Invoke(message);
    }

    /// <summary>Checks: mnemonics shown on the current tab, and select a tab.</summary>
    internal IReadOnlyList<string> GlyphNamesForCheck => _glyphRow.Children.OfType<Control>().Select(c => Avalonia.Automation.AutomationProperties.GetName(c) ?? "").ToList();
    internal void SelectTabForCheck(int i) { _tab = i; BuildTabs(); BuildGlyphs(); }
    internal ContextMenu GlyphMenuForCheck(string m) => GlyphMenu(m);

    static Control WithArrows(Control mid, Action left, Action right)
    {
        var row = new DockPanel();
        var l = Arrow("<", left);
        var r = Arrow(">", right);
        DockPanel.SetDock(l, Dock.Left);
        DockPanel.SetDock(r, Dock.Right);
        row.Children.Add(l);
        row.Children.Add(r);
        row.Children.Add(mid);
        return row;
    }

    static Button Arrow(string t, Action act)
    {
        var b = new Button
        {
            Content = t,
            Width = 16,
            Height = 18,
            Padding = new Thickness(0),
            FontSize = 10,
            CornerRadius = new CornerRadius(0),
            Background = StudioUi.BoxHeaderBrush, Foreground = StudioUi.TextBrush
        };
        b.Click += (_, _) => act();
        return b;
    }

    static void Nudge(ScrollViewer s, double dx)
        => s.Offset = new Vector(Math.Max(0, s.Offset.X + dx), 0);
}

sealed class GlyphButton : Control
{
    readonly string _mnemonic;
    readonly bool _enabled;
    readonly double _gw;

    public GlyphButton(string mnemonic, bool enabled)
    {
        _mnemonic = mnemonic;
        _enabled = enabled;
        _gw = InstructionGlyph.WidthFor(mnemonic);
        Width = _gw + 6;
        Height = InstructionGlyph.Height + 2;
        MinWidth = Width;
        MinHeight = Height;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        PointerEntered += (_, _) => InvalidateVisual();
        PointerExited += (_, _) => InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        IBrush bg = IsPointerOver ? StudioUi.BtnHoverBrush : Brushes.Transparent;
        ctx.DrawRectangle(bg, null, new RoundedRect(new Rect(0, 0, Bounds.Width, Bounds.Height), 6));
        IBrush color = _enabled ? StudioUi.TextBrush : StudioUi.LineStrongBrush;
        var d = InstructionGlyph.For(_mnemonic, _gw, InstructionGlyph.Height);
        double ox = (Bounds.Width - _gw) / 2, oy = (Bounds.Height - InstructionGlyph.Height) / 2;
        foreach (var r in d.Rects)
            ctx.DrawRectangle(null, new Pen(color, r.Stroke), new Rect(ox + r.X, oy + r.Y, r.W, r.H));
        foreach (var ln in d.Lines)
            ctx.DrawLine(new Pen(color, ln.W, lineCap: PenLineCap.Round), new Point(ox + ln.X1, oy + ln.Y1), new Point(ox + ln.X2, oy + ln.Y2));
        foreach (var a in d.Arcs)
            ctx.DrawEllipse(null, new Pen(color, a.W), new Point(ox + a.Cx, oy + a.Cy), a.R, a.R);
        foreach (var t in d.Texts)
        {
            var ft = new FormattedText(t.Value, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Arial", FontStyle.Normal, t.Bold ? FontWeight.Bold : FontWeight.Normal), t.Size, color);
            ctx.DrawText(ft, new Point(ox + t.X - ft.Width / 2, oy + t.Y - ft.Height / 2));
        }
    }
}
