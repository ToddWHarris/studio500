using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Globalization;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>Phase 3: Screen select and screen tags. Three tabs (0.3.12.7): PLC Screen Select, Screen Number Report,
/// and HMI Date and Time. Apply stores everything as one Undo step. Ticking Report Enable with an empty target
/// focuses and highlights the target field (inline warning); it does not trap the user on this page.</summary>
sealed class ScreenSelectPage : Grid
{
    // 0.3.12.8: this page used to be a ScrollViewer. Even with the bar disabled, a ScrollViewer
    // measures its child at infinite height, so the inner tab-body ScrollViewer never got a
    // bounded viewport and rows 22-29 (and Apply) were clipped by the Errors band. A Grid with
    // * / Auto rows keeps Apply docked and lets the tab body scroll.

    readonly EditableProject _p;
    readonly UndoStack _undo;
    readonly Action _dirty;
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Muted, FontSize = 12, Margin = new Thickness(0, 6) };
    readonly IBrush _targetWarnBorder = new SolidColorBrush(Color.Parse("#D97706"));
    int _tabIndex;
    Grid? _bodySlot;
    readonly List<ScrollViewer> _bodyScrolls = [];
    // Working copy, stored on Apply.
    public string Word = "";
    public bool Follow = true;
    public bool HasSelect;
    public List<(string Value, string Screen)> Rows = [];
    public Dictionary<string, string> Numbers = new(StringComparer.OrdinalIgnoreCase);
    public bool ScreenTagsWritable = true;
    public string ReportTo = "";
    public bool ReportEnabled;
    /// <summary>0.3.11 (#15): HMI date and time from the PLC clock (S:37-S:42), read every ClockSeconds; set role.</summary>
    public bool ClockFromPlc;
    public string ClockSeconds = "10";
    public string ClockRole = "3";
    public string LastMessage => _status.Text ?? "";
    internal TabControl Tabs { get; private set; } = null!;
    internal TextBox ReportTargetBox { get; private set; } = null!;
    internal TextBlock ReportTargetCallout { get; private set; } = null!;
    /// <summary>Weekend #20 check: the scroll viewer of the selected tab body (rows 22-29 live in tab 0's).</summary>
    internal ScrollViewer? SelectedBodyScroll => Tabs is null ? null : _bodyScrolls.ElementAtOrDefault(Math.Max(0, Tabs.SelectedIndex));
    /// <summary>Weekend #20 check: the Apply button (must stay below the scrolled rows, never under them).</summary>
    internal Control? ApplyButton { get; private set; }

    public ScreenSelectPage(EditableProject p, UndoStack undo, Action dirty)
    {
        _p = p; _undo = undo; _dirty = dirty;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto");
        Load();
    }

    public void Load()
    {
        var ps = _p.Station.PlcScreenSelect;
        HasSelect = ps is not null;
        Word = ps?.Word ?? "";
        Follow = ps?.Follow ?? true;
        Rows = ps is null ? [] : ps.Map.OrderBy(kv => int.TryParse(kv.Key, out var v) ? v : int.MaxValue).Select(kv => (kv.Key, kv.Value)).ToList();
        Numbers = _p.Screens.Where(s => !s.IsPopup).ToDictionary(s => s.Def.Id, s => s.Def.Number?.ToString(CultureInfo.InvariantCulture) ?? "", StringComparer.OrdinalIgnoreCase);
        ScreenTagsWritable = SystemTagCatalog.ScreenTagsWritable(_p.Station);
        (ReportEnabled, ReportTo) = _p.Station.ReportScreen();
        ClockFromPlc = string.Equals(_p.Station.ClockSource, HmiClock.SourcePlc, StringComparison.OrdinalIgnoreCase);
        ClockSeconds = (_p.Station.ClockPlcSeconds ?? HmiClock.DefaultPlcSeconds).ToString(CultureInfo.InvariantCulture);
        ClockRole = (_p.Station.ClockSetMinRole ?? HmiClock.DefaultSetRole).ToString(CultureInfo.InvariantCulture);
        Build();
    }

    static Control TabBody(params Control[] kids)
    {
        var p = new StackPanel { Spacing = 2, Margin = new Thickness(4, 8, 12, 16) };
        foreach (var c in kids) p.Children.Add(c);
        var sv = new ScrollViewer
        {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = p,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        sv.HorizontalAlignment = HorizontalAlignment.Stretch;
        sv.VerticalAlignment = VerticalAlignment.Stretch;
        var border = new Border
        {
            Background = Dc.Panel,
            BorderBrush = Dc.Outline,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = sv
        };
        border.Tag = sv;
        return border;
    }

    internal static void PaintTabHeader(TabItem item)
    {
        if (item.Header is not Border header || header.Child is not TextBlock tb) return;
        bool on = item.IsSelected;
        header.Background = on ? Dc.TabActive : Dc.TabInactive;
        header.BorderBrush = on ? Dc.TabAccent : Dc.Outline;
        header.BorderThickness = on ? new Thickness(1, 3, 1, 0) : new Thickness(1, 1, 1, 1);
        header.Cursor = new Cursor(StandardCursorType.Hand);
        tb.Foreground = on ? Dc.TabActiveText : Dc.TabInactiveText;
        tb.FontWeight = on ? FontWeight.Bold : FontWeight.SemiBold;
    }

    /// <summary>Tab header text, whether the header is a plain string or the 0.3.12.8 bordered Border/TextBlock.</summary>
    internal static string TabTitle(TabItem item) =>
        item.Header as string
        ?? (item.Header is Border b && b.Child is TextBlock tb ? tb.Text ?? "" : "");

    TabItem MakeTab(string title)
    {
        var header = new Border
        {
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 0, 4, 0),
            CornerRadius = new CornerRadius(4, 4, 0, 0),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new TextBlock { Text = title, FontSize = 13, TextWrapping = TextWrapping.NoWrap }
        };
        // Content stays empty: the selected tab body is hosted in a * row so the inner
        // ScrollViewer gets a real viewport. A TabControl that also holds the table would
        // measure that content at infinite height and clip rows 22-29 without scrolling.
        var item = new TabItem { Header = header, MinHeight = 32 };
        header.PointerEntered += (_, _) =>
        {
            if (!item.IsSelected) header.Background = Dc.TabHover;
        };
        header.PointerExited += (_, _) => PaintTabHeader(item);
        item.PropertyChanged += (_, e) =>
        {
            if (e.Property == TabItem.IsSelectedProperty) PaintTabHeader(item);
        };
        PaintTabHeader(item);
        return item;
    }

    void Build()
    {
        if (_status.Parent is Panel statusParent) statusParent.Children.Remove(_status);
        Children.Clear();
        var screens = ScreenNumbering.Sorted(_p.Screens.Where(s => !s.IsPopup), s => s.Def).Select(s => s.Def.Id).ToList();
        TextBlock T(string s, double w = double.NaN) => new() { Text = s, Width = w, Foreground = DesignerUi.Text, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, TextWrapping = TextWrapping.Wrap };

        var selectKids = new List<Control>
        {
            new TextBlock { Text = "PLC screen select", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text },
            DesignerUi.Hint("The PLC moves a number into a word and the HMI changes screen when the value changes (not while a popup is open or on LOGIN). View Designer does this with one project event per row; Studio 500 View keeps it as one table. A row's value is also that screen's number unless the screen has its own.")
        };
        if (!HasSelect)
        {
            selectKids.Add(DesignerUi.Btn("Add a PLC screen select word", (_, _) => { HasSelect = true; Word = ""; Build(); }, 220));
        }
        else
        {
            var word = new TextBox { Text = Word, Width = 120, PlaceholderText = "N7:10" };
            word.TextChanged += (_, _) => Word = word.Text ?? "";
            var follow = new CheckBox { Content = "Follow the word (change screen when its value changes)", IsChecked = Follow };
            follow.IsCheckedChanged += (_, _) => Follow = follow.IsChecked == true;
            selectKids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { T("Word", 60), word, follow } });
            selectKids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0), Children = { T("Value", 60), T("Screen", 180), T("Original window name", 220) } });
            var names = _p.Station.PlcScreenSelect?.Names ?? new();
            for (int i = 0; i < Rows.Count; i++)
            {
                int k = i;
                var v = new TextBox { Text = Rows[k].Value, Width = 60 };
                v.TextChanged += (_, _) => Rows[k] = (v.Text ?? "", Rows[k].Screen);
                var sc = new ComboBox { ItemsSource = screens, SelectedItem = screens.FirstOrDefault(x => x.Equals(Rows[k].Screen, StringComparison.OrdinalIgnoreCase)), Width = 180 };
                sc.SelectionChanged += (_, _) => Rows[k] = (Rows[k].Value, sc.SelectedItem as string ?? "");
                var rm = DesignerUi.Btn("Remove", (_, _) => { Rows.RemoveAt(k); Build(); }, 70);
                selectKids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { v, sc, T(names.GetValueOrDefault(Rows[k].Value) ?? "", 220), rm } });
            }
            selectKids.Add(DesignerUi.Btn("Add row", (_, _) => { Rows.Add(("", screens.FirstOrDefault() ?? "")); Build(); }, 90));
        }

        selectKids.Add(new TextBlock { Text = "Screen numbers", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text, Margin = new Thickness(0, 14, 0, 0) });
        selectKids.Add(DesignerUi.Hint("Every base screen has an integer number (1 to 32767) shown in the Project Explorer as \"N - Title\". CurrentScreenNumber and the PLC screen select word use that same number. The list below stays in sync with the Project Explorer (sorted by number)."));
        var eff = SystemTagCatalog.ScreenNumbers(_p.Screens.Where(s => !s.IsPopup).Select(s => s.Def), _p.Station.PlcScreenSelect);
        selectKids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { T("Screen", 180), T("Own number", 90), T("Number now", 90) } });
        foreach (var s in ScreenNumbering.Sorted(_p.Screens.Where(s => !s.IsPopup), x => x.Def))
        {
            var id = s.Def.Id;
            var n = new TextBox { Text = Numbers.GetValueOrDefault(id) ?? "", Width = 90, PlaceholderText = "blank" };
            n.TextChanged += (_, _) => Numbers[id] = n.Text ?? "";
            selectKids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { T(ScreenNumbering.Label(s.Def), 180), n, T(eff.TryGetValue(id, out var e) ? e.ToString(CultureInfo.InvariantCulture) : "0", 90) } });
        }

        var rw = new CheckBox { Content = "CurrentScreenId and CurrentScreenNumber can be written (writing one changes screen). Studio 500 View extension; on by default. CurrentScreenName stays read-only, as in View Designer.", IsChecked = ScreenTagsWritable };
        rw.IsCheckedChanged += (_, _) => ScreenTagsWritable = rw.IsChecked == true;
        selectKids.Add(new TextBlock { Text = "Current-screen system tags", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text, Margin = new Thickness(0, 14, 0, 0) });
        selectKids.Add(rw);

        var reportKids = new List<Control>
        {
            new TextBlock { Text = "Screen Number Report", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text }
        };
        var repOn = new CheckBox { Content = "Report the screen number to the PLC (Enable)", IsChecked = ReportEnabled, Margin = new Thickness(0, 6, 0, 0) };
        var rep = new TextBox { Text = ReportTo, Width = 220, PlaceholderText = "::PLC.N7:x or ::Tags.NAME" };
        ReportTargetBox = rep;
        var callout = new TextBlock
        {
            Text = "Enter a writable PLC/HMI tag or address",
            Foreground = _targetWarnBorder,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 4, 0, 0),
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };
        ReportTargetCallout = callout;
        void WarnReportTarget()
        {
            bool warn = ReportEnabled && string.IsNullOrWhiteSpace(ReportTo);
            callout.IsVisible = warn;
            rep.BorderBrush = warn ? _targetWarnBorder : null;
            rep.BorderThickness = new Thickness(warn ? 2 : 1);
        }
        repOn.IsCheckedChanged += (_, _) =>
        {
            ReportEnabled = repOn.IsChecked == true;
            WarnReportTarget();
            if (ReportEnabled && string.IsNullOrWhiteSpace(ReportTo))
            {
                Dispatcher.UIThread.Post(() =>
                {
                    Tabs.SelectedIndex = 1;
                    rep.Focus();
                    rep.CaretIndex = (rep.Text ?? "").Length;
                }, DispatcherPriority.Input);
            }
        };
        rep.TextChanged += (_, _) => { ReportTo = rep.Text ?? ""; WarnReportTarget(); };
        var pick = DesignerUi.Btn("Select tag...", async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return;
            var a = await BindingUi.SelectRef(owner, _p, write: true);
            if (a is not null) rep.Text = a;
        }, 110);
        reportKids.Add(repOn);
        reportKids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { T("Target (a writable N word)", 200), rep, pick } });
        reportKids.Add(callout);
        reportKids.Add(DesignerUi.Hint("Off by default. When Enable is on, every screen change writes the screen number to the target through the normal write check: it must be an N word with a writable tags.json row (direct ::PLC.N7:x or a ::Tags PLC tag), never B3:0/5 or an I, O, S, T, C or F address. A target can be kept with Enable off. No word is picked for you: choose a spare N word your ladder does not use. Ticking Enable with an empty target highlights the field; you can still change tabs or leave this page. Validate reports the missing target as an error until one is entered."));
        WarnReportTarget();

        var clockKids = new List<Control>
        {
            new TextBlock { Text = "HMI date and time", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text }
        };
        var plcClk = new CheckBox { Content = "Take the HMI date and time from the PLC clock (S:37-S:42, read only)", IsChecked = ClockFromPlc };
        plcClk.IsCheckedChanged += (_, _) => ClockFromPlc = plcClk.IsChecked == true;
        clockKids.Add(plcClk);
        var secs = new TextBox { Text = ClockSeconds, Width = 90 }; secs.TextChanged += (_, _) => ClockSeconds = secs.Text ?? "";
        clockKids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { T("PLC clock read every (s)", 200), secs } });
        var role = new TextBox { Text = ClockRole, Width = 90 }; role.TextChanged += (_, _) => ClockRole = role.Text ?? "";
        clockKids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { T("Set on the HMI needs role (0-3)", 200), role } });
        clockKids.Add(DesignerUi.Hint("Default: the PC clock plus an HMI offset. At run time tap the banner clock (or a button with action setClock) to set the HMI date and time; DateTime.DateConfig and TimeConfig can also be written. Only the HMI offset changes, never the Linux clock; the offset is kept per panel in ~/.local/share/studio500/view/clock-STATION.json. With the PLC clock on, the HMI set is refused and the HMI never writes S (set the PLC clock in RSLogix 500)."));

        var bodies = new Control[]
        {
            TabBody(selectKids.ToArray()),
            TabBody(reportKids.ToArray()),
            TabBody(clockKids.ToArray())
        };
        Tabs = new TabControl
        {
            Margin = new Thickness(8, 4, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Dc.Surface,
            Padding = new Thickness(0)
        };
        Tabs.Items.Add(MakeTab("PLC Screen Select"));
        Tabs.Items.Add(MakeTab("Screen Number Report"));
        Tabs.Items.Add(MakeTab("HMI Date & Time"));
        // Grid (not ContentControl): a ContentControl measures its child at infinite height, so the
        // inner ScrollViewer thought it was as tall as the table and later rows were clipped with
        // no scrollbar. A * row Grid passes a real viewport. All three bodies stay in the tree
        // (unselected ones IsVisible = false) so tab-page tests can still find their controls.
        var bodySlot = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(8, 0, 8, 0)
        };
        foreach (var b in bodies) bodySlot.Children.Add(b);
        _bodySlot = bodySlot;
        _bodyScrolls.Clear();
        foreach (var b in bodies)
            if (b is Border br && br.Tag is ScrollViewer sv) _bodyScrolls.Add(sv);
        LayoutUpdated -= OnPageLayoutUpdated;
        LayoutUpdated += OnPageLayoutUpdated;
        void ShowSelectedBody()
        {
            int i = Tabs.SelectedIndex;
            if (i < 0 || i >= bodies.Length) i = 0;
            for (int k = 0; k < bodies.Length; k++) bodies[k].IsVisible = k == i;
        }
        Tabs.SelectedIndex = Math.Clamp(_tabIndex, 0, 2);
        Tabs.SelectionChanged += (_, _) =>
        {
            if (Tabs.SelectedIndex >= 0) _tabIndex = Tabs.SelectedIndex;
            foreach (var it in Tabs.Items.OfType<TabItem>()) PaintTabHeader(it);
            ShowSelectedBody();
        };
        foreach (var it in Tabs.Items.OfType<TabItem>()) PaintTabHeader(it);
        ShowSelectedBody();

        var baseline = new Border { Height = 2, Background = Dc.Outline, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Bottom };
        var applyBtn = DesignerUi.Btn("Apply", (_, _) => ApplyNow(), 90);
        ApplyButton = applyBtn;
        var apply = new StackPanel
        {
            Margin = new Thickness(12, 8, 12, 8),
            Children = { applyBtn, _status }
        };
        Grid.SetRow(Tabs, 0);
        Grid.SetRow(baseline, 1);
        Grid.SetRow(bodySlot, 2);
        Grid.SetRow(apply, 3);
        Children.Add(Tabs);
        Children.Add(baseline);
        Children.Add(bodySlot);
        Children.Add(apply);
    }

    /// <summary>Replace an infinite height (ContentControl parents often measure that way) with the
    /// arranged parent height so the * row and inner tab-body ScrollViewer get a real viewport.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (double.IsInfinity(availableSize.Height))
        {
            var parent = this.GetVisualParent() as Control;
            var h = parent?.Bounds.Height ?? Bounds.Height;
            if (h > 1) availableSize = availableSize.WithHeight(h);
        }
        return base.MeasureOverride(availableSize);
    }

    void OnPageLayoutUpdated(object? sender, EventArgs e)
    {
        var h = _bodySlot?.Bounds.Height ?? 0;
        if (h < 8) return;
        // Weekend #20: the ScrollViewer sits inside a Border with a 1 px outline, so it gets the slot
        // height minus that outline. At the full slot height its last 2 px (row 29's lower edge at the
        // end of the scroll) were cut by the Border.
        var inner = Math.Max(8, h - 2);
        foreach (var sv in _bodyScrolls)
        {
            if (double.IsNaN(sv.Height) || Math.Abs(sv.Height - inner) > 0.5)
                sv.Height = inner;
        }
    }

    /// <summary>Check and store the page. Returns null or the reason nothing was stored.</summary>
    public string? ApplyNow()
    {
        string? bad = null;
        var map = new Dictionary<string, string>();
        string word = Word.Trim();
        if (HasSelect)
        {
            try { var a = SlcAddress.Parse(word, _p.ToStationProject().Io); if (a.IsBit || a.IsFloat) bad = $"the screen select word {word} must be a word (for example N7:10)"; else word = a.Canonical; }
            catch (Exception e) { bad = $"screen select word: {e.Message}"; }
            foreach (var (v, sc) in Rows)
            {
                if (bad is not null) break;
                if (!int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 0 || n > 32767) bad = $"value {v} must be 0 to 32767";
                else if (map.ContainsKey(n.ToString(CultureInfo.InvariantCulture))) bad = $"value {n} is in the table twice";
                else if (string.IsNullOrWhiteSpace(sc)) bad = $"value {n}: choose a screen";
                else map[n.ToString(CultureInfo.InvariantCulture)] = sc;
            }
        }
        var nums = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, t) in Numbers)
        {
            if (bad is not null) break;
            if (string.IsNullOrWhiteSpace(t)) { nums[id] = null; continue; }
            if (!int.TryParse(t.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 1 || n > 32767) bad = $"screen {id}: number {t} must be 1 to 32767";
            else if (nums.Any(x => x.Value == n)) bad = $"screen number {n} is used twice";
            else nums[id] = n;
        }
        var rep = ReportTo.Trim();
        if (bad is null && ReportEnabled && rep.Length == 0) bad = "report screen number: Enable is on; choose a target word";
        if (bad is null && rep.Length > 0)
        {
            var sp = _p.ToStationProject();
            if (SystemTagCatalog.CheckReportTarget(sp, new WritePolicy(sp), rep, out var canon, out _) is string why) bad = why;
            else if (Binding.LooksLikeAddress(rep)) rep = canon!;
        }
        int clkSecs = HmiClock.DefaultPlcSeconds, clkRole = HmiClock.DefaultSetRole;
        if (bad is null && (!int.TryParse(ClockSeconds.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out clkSecs) || clkSecs < 2 || clkSecs > 3600)) bad = $"PLC clock read every {ClockSeconds} s: must be 2 to 3600";
        if (bad is null && (!int.TryParse(ClockRole.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out clkRole) || clkRole < 0 || clkRole > 3)) bad = $"set role {ClockRole}: must be 0 to 3";
        if (bad is not null) { _status.Text = bad; _status.Foreground = DesignerUi.Danger; return bad; }

        var before = new ProjectSnapshot(_p);
        if (HasSelect)
        {
            var ps = _p.Station.PlcScreenSelect ??= new PlcScreenSelectDef { Map = new(), Names = new() };
            ps.Word = word; ps.Follow = Follow; ps.Map = map;
        }
        foreach (var s in ScreenNumbering.Sorted(_p.Screens.Where(s => !s.IsPopup), x => x.Def)) s.Def.Number = nums.GetValueOrDefault(s.Def.Id);
        _p.Station.ScreenTagsWritable = ScreenTagsWritable ? null : false;   // null = the default (on), so 0.3.x files stay as they were
        var (wasOn, wasTarget) = _p.Station.ReportScreen();
        if (wasOn != ReportEnabled || wasTarget != rep) _p.Station.SetReportScreen(ReportEnabled, rep);   // a 0.3.7 file keeps its old key until changed
        // null = the defaults, so a 0.3.10 station.json stays byte-identical until a clock setting is changed
        _p.Station.ClockSource = ClockFromPlc ? HmiClock.SourcePlc : null;
        _p.Station.ClockPlcSeconds = clkSecs == HmiClock.DefaultPlcSeconds ? null : clkSecs;
        _p.Station.ClockSetMinRole = clkRole == HmiClock.DefaultSetRole ? null : clkRole;
        var after = new ProjectSnapshot(_p);
        _undo.RecordAlreadyApplied("Screen select and screen tags", after.Restore, before.Restore);
        _p.Dirty = true; _dirty();
        _status.Foreground = DesignerUi.Muted;
        Load();
        _status.Text = "Saved." + (ClockFromPlc ? " HMI time from the PLC clock." : "") + (ReportEnabled ? $" Each screen change writes its number to {rep} (through the write check)." : " Screen number report is off" + (rep.Length > 0 ? $" (target {rep} kept)." : "."));
        return null;
    }
}
