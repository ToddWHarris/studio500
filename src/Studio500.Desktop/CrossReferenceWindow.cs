// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.6: Cross Reference popup for one address (right-click Cross Reference in the ladder or a data file table).
// Wording and columns: RSLogix 500 help 199661, 199684, 199662, 209037 and LG500-GR002J-EN-E p. 54 (see CrossReference.cs).
// RSLogix shows the result in a separate Cross Reference tab; Logic shows it in this window, one per address.
// Logic 1.7.7 (L3, v4 test): a click selects a row; a double-click (help 199662 tip), Go to Rung (button, right-click
// "Go to Rung f:r", help 209037) or Enter goes to that file and rung and folds this window into a docked
// "Cross Reference: ADDR (N)" tab in the Logic status bar. Clicking the tab brings the window back; Close removes both.
// Refresh re-runs the search after ladder edits (help 209037 Refresh).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

sealed class CrossReferenceWindow : Window
{
    readonly Func<LadderProgram> _program;
    readonly Action<XrefHit> _goTo;
    readonly StackPanel _rows = new() { Spacing = 0 };
    readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 8, 10, 4) };
    public string Address { get; private set; }
    public XrefResult Result { get; private set; }
    /// <summary>Every row in display order (exact first, then Related), for checks and keyboard use.</summary>
    public IReadOnlyList<XrefHit> RowHits => _hits;
    readonly List<XrefHit> _hits = new();
    readonly List<Border> _rowControls = new();
    int _selected = -1;
    readonly Button _goBtn;

    /// <summary>Raised after a double-click / Go to Rung jump: the owner hides this window and shows a docked tab.</summary>
    public event Action<CrossReferenceWindow>? CollapseRequested;
    /// <summary>True while the window is folded into the Logic status bar tab (hidden, not closed).</summary>
    public bool IsCollapsed { get; set; }
    public int SelectedIndex => _selected;
    /// <summary>Docked tab label: "Cross Reference: ADDR (N)".</summary>
    public string DockedTabText => CrossReference.DockedTabText(Address, Result.Error is null ? Result.Exact.Count : 0);

    static readonly GridLength[] Widths =
    {
        new(110), new(130), new(80), new(56), new(110), new(60),
    };

    public CrossReferenceWindow(Func<LadderProgram> program, string address, Action<XrefHit> goTo)
    {
        _program = program; _goTo = goTo;
        Address = address.Trim().ToUpperInvariant();
        Title = CrossReference.WindowTitle(Address);
        Width = 640; Height = 420; MinWidth = 480; MinHeight = 220;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        ShowInTaskbar = false;
        Result = CrossReference.Find(program(), Address);

        var refresh = new Button { Content = "Refresh", MinWidth = 90 };
        refresh.Click += (_, _) => Fill();
        var close = new Button { Content = "Close", MinWidth = 90 };
        close.Click += (_, _) => Close();
        _goBtn = new Button { Content = "Go to Rung", MinWidth = 90, IsEnabled = false };
        _goBtn.Click += (_, _) => { if (_selected >= 0) GoTo(_selected); };
        ToolTip.SetTip(_goBtn, "Go to the selected row's rung, then fold this window into the Cross Reference tab in the Logic status bar.");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 6, 10, 10), Children = { _goBtn, refresh, close } };
        var hint = new TextBlock
        {
            Text = CrossReference.WindowHint,
            FontSize = 11, Foreground = StudioUi.MutedBrush, Margin = new Thickness(10, 0, 10, 6), TextWrapping = TextWrapping.Wrap
        };
        var header = HeaderRow();
        var scroll = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var table = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        table.Children.Add(header);
        table.Children.Add(scroll);
        var tableBorder = new Border { BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1), Margin = new Thickness(10, 0, 10, 6), Child = table, Background = StudioUi.CardBrush };
        var root = new DockPanel();
        DockPanel.SetDock(_summary, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(_summary);
        root.Children.Add(buttons);
        root.Children.Add(hint);
        root.Children.Add(tableBorder);
        Content = root;
        KeyDown += OnKey;
        Fill();
    }

    /// <summary>Logic 1.7.9: Logic keeps ONE Cross Reference window. A new right-click Cross Reference
    /// (ladder or any data file) retargets this window to the new address and searches again.</summary>
    public void Retarget(string address)
    {
        Address = address.Trim().ToUpperInvariant();
        Title = CrossReference.WindowTitle(Address);
        Fill();
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        if (_hits.Count == 0) return;
        if (e.Key == Key.Down) { Select(Math.Min(_hits.Count - 1, _selected + 1)); e.Handled = true; }
        else if (e.Key == Key.Up) { Select(Math.Max(0, _selected - 1)); e.Handled = true; }
        else if (e.Key == Key.Enter && _selected >= 0) { GoTo(_selected); e.Handled = true; }
    }

    Control HeaderRow()
    {
        var g = RowGrid();
        for (int c = 0; c < CrossReference.Columns.Length; c++)
        {
            var t = new TextBlock { Text = CrossReference.Columns[c], FontWeight = FontWeight.SemiBold, FontSize = 12, Margin = new Thickness(6, 4) };
            Grid.SetColumn(t, c);
            g.Children.Add(t);
        }
        return new Border { Background = StudioUi.BoxHeaderBrush, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = g };
    }

    static Grid RowGrid()
    {
        var g = new Grid();
        foreach (var w in Widths) g.ColumnDefinitions.Add(new ColumnDefinition(w));
        return g;
    }

    /// <summary>Re-run the search (help 209037 Refresh) and rebuild the rows.</summary>
    public void Fill()
    {
        Result = CrossReference.Find(_program(), Address);
        _rows.Children.Clear();
        _hits.Clear();
        _rowControls.Clear();
        _selected = -1;
        if (_goBtn is not null) _goBtn.IsEnabled = false;
        var sym = string.IsNullOrWhiteSpace(Result.Symbol) ? "" : " (" + Result.Symbol + ")";
        if (Result.Error is not null)
        {
            _summary.Text = Address + ": " + Result.Error;
            _summary.Foreground = StudioUi.DangerBrush;
            return;
        }
        _summary.Foreground = StudioUi.TextBrush;
        _summary.Text = Address + sym + ": " + Result.Exact.Count + (Result.Exact.Count == 1 ? " occurrence" : " occurrences")
            + " in the ladder program files" + (Result.Related.Count > 0 ? "; " + Result.Related.Count + " related below" : "") + ".";
        if (Result.Exact.Count == 0)
            _rows.Children.Add(new TextBlock { Text = CrossReference.EmptyText(Address), Foreground = StudioUi.MutedBrush, Margin = new Thickness(8, 10), TextWrapping = TextWrapping.Wrap });
        foreach (var h in Result.Exact) AddRow(h);
        if (Result.Related.Count > 0)
        {
            _rows.Children.Add(new Border
            {
                Background = StudioUi.InfoBgBrush,
                BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(0, 1, 0, 1),
                Child = new TextBlock { Text = CrossReference.RelatedHeading, FontSize = 11, Foreground = StudioUi.InfoBrush, Margin = new Thickness(6, 4), TextWrapping = TextWrapping.Wrap }
            });
            foreach (var h in Result.Related) AddRow(h);
        }
    }

    void AddRow(XrefHit h)
    {
        int index = _hits.Count;
        _hits.Add(h);
        var g = RowGrid();
        var cells = CrossReference.Row(h);
        for (int c = 0; c < cells.Length; c++)
        {
            var t = new TextBlock { Text = cells[c], FontFamily = c is 0 or 2 or 3 or 5 ? StudioUi.Mono : StudioUi.Sans, FontSize = 12, Margin = new Thickness(6, 3), TextTrimming = TextTrimming.CharacterEllipsis };
            if (c == 0) t.Foreground = StudioUi.AddrBrush;
            Grid.SetColumn(t, c);
            g.Children.Add(t);
        }
        var row = new Border { Child = g, Background = Brushes.Transparent, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Cursor = new Cursor(StandardCursorType.Hand) };
        ToolTip.SetTip(row, h.GoToRungText + " (" + h.Mnemonic + " " + h.Address + ")");
        var go = new MenuItem { Header = h.GoToRungText };
        go.Click += (_, _) => GoTo(index);
        row.ContextMenu = new ContextMenu { ItemsSource = new object[] { go } };
        row.PointerPressed += (_, e) =>
        {
            var props = e.GetCurrentPoint(row).Properties;
            if (props.IsRightButtonPressed) { Select(index); return; }
            if (!props.IsLeftButtonPressed) return;
            Select(index);
        };
        row.DoubleTapped += (_, e) => { GoTo(index); e.Handled = true; };
        _rowControls.Add(row);
        _rows.Children.Add(row);
    }

    void Select(int index)
    {
        if (index < 0 || index >= _rowControls.Count) return;
        if (_selected >= 0 && _selected < _rowControls.Count) _rowControls[_selected].Background = Brushes.Transparent;
        _selected = index;
        _rowControls[index].Background = StudioUi.TreeSelBrush;
        _goBtn.IsEnabled = true;
    }

    /// <summary>Select a row (single click; checks).</summary>
    public void SelectRow(int index) => Select(index);

    /// <summary>Double-click / Go to Rung / Enter: go to the row's rung in the Logic editor, then fold into the docked tab.</summary>
    public void GoTo(int index)
    {
        if (index < 0 || index >= _hits.Count) return;
        Activate(index);
        CollapseRequested?.Invoke(this);
    }

    /// <summary>Go to the row's file and rung in the Logic editor without folding the window (GoTo folds it).</summary>
    public void Activate(int index)
    {
        if (index < 0 || index >= _hits.Count) return;
        Select(index);
        _goTo(_hits[index]);
    }
}
