// Copyright (c) Bartlow Enterprises. All rights reserved.
// Avalonia ports of the data file windows, Data File Properties, S2 STATUS
// and Force Files views. Offline values are editable in-cell (shared DataTableEdit).
// Online, the grid stays read-only; writes ask for confirmation (no login, Logic 1.7.8).
// No PCCC 0xAA or 0xAB is sent from this window.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

/// <summary>Bottom panel shared by data and force windows: Address, Symbol, Desc (docs edit with undo).</summary>
sealed class DocPanel : UserControl
{
    readonly LadderDocument _doc;
    readonly TextBlock _addr = new() { FontFamily = Ui.Mono, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox _sym = new() { Width = 220, MaxLength = AddressAssist.SymbolMax };
    readonly TextBox _desc = new() { Width = 220, Height = 80, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    readonly Button _apply = new() { Content = "Apply", Width = 80, VerticalAlignment = VerticalAlignment.Top };
    readonly TextBlock _msg = new() { TextWrapping = TextWrapping.Wrap, Width = 420, Foreground = StudioUi.MutedBrush };
    public string? Address { get; private set; }

    public DocPanel(LadderDocument doc)
    {
        _doc = doc;
        var grid = new Grid { Margin = new Thickness(8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition(70, GridUnitType.Pixel));
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        grid.RowDefinitions.Add(Auto);
        grid.RowDefinitions.Add(Auto);
        grid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
        static TextBlock Lab(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 4) };
        var a = Lab("Address"); Grid.SetRow(a, 0); grid.Children.Add(a);
        Grid.SetColumn(_addr, 1); grid.Children.Add(_addr);
        var s = Lab("Symbol"); Grid.SetRow(s, 1); grid.Children.Add(s);
        Grid.SetRow(_sym, 1); Grid.SetColumn(_sym, 1); grid.Children.Add(_sym);
        var d = Lab("Desc"); Grid.SetRow(d, 2); grid.Children.Add(d);
        Grid.SetRow(_desc, 2); Grid.SetColumn(_desc, 1); grid.Children.Add(_desc);
        var right = new StackPanel { Spacing = 8, Margin = new Thickness(12, 0, 0, 0) };
        right.Children.Add(_apply);
        right.Children.Add(_msg);
        Grid.SetRow(right, 0); Grid.SetRowSpan(right, 3); Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        // Symbol and Desc are display-only here (items 9 and 10). Edit them in the ladder window
        // (right-click an address > Edit Description). RSLogix lets you type them here (help 215220); noted as a difference.
        _sym.IsReadOnly = true; _desc.IsReadOnly = true; _apply.IsVisible = false;
        Content = grid;
        MinHeight = 140;
        Show(null);
    }

    static RowDefinition Auto => new(GridLength.Auto);

    public void Show(string? address)
    {
        Address = address;
        _addr.Text = address ?? "(select a cell)";
        bool on = address is not null;
        _sym.IsEnabled = _desc.IsEnabled = on;
        if (!on) { _sym.Text = _desc.Text = ""; _msg.Text = ""; return; }
        var (s, d) = AddressAssist.ExactDocs(_doc.Program, address!);
        _sym.MaxLength = DocFieldLimits.EditorMaxLength(AddressAssist.SymbolMax, s);
        _sym.Text = s;
        _desc.Text = string.Join("\n", d);
        _msg.Text = "Display only. To change the symbol or description, right-click the address in the ladder window and choose Edit Description.";
        _msg.Foreground = StudioUi.MutedBrush;
    }

    void Apply()
    {
        if (Address is not { } a) return;
        var lines = AddressAssist.DescriptionLinesOf(_desc.Text ?? "");
        var errs = AddressAssist.ValidateSymbol(_doc.Program, a, _sym.Text ?? "")
            .Concat(AddressAssist.ValidateDescription(lines))
            .Where(x => x.Severity == Severity.Error).Select(x => x.Message).ToList();
        if (errs.Count > 0) { _msg.Text = string.Join("\n", errs); _msg.Foreground = StudioUi.DangerBrush; return; }
        _doc.Edit($"Doc {a}", p => LadderDocument.SetAddressDoc(p, a, _sym.Text, lines));
        _msg.Text = $"{a}: saved in the document (shows on the rungs now).";
        _msg.Foreground = StudioUi.OkBrush;
    }
}

/// <summary>Compact cell grid with in-cell edit (text or a short combo). No extra NuGet DataGrid package.</summary>
sealed class ValueGrid : UserControl
{
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    readonly Grid _grid = new();
    string[] _headers = Array.Empty<string>();
    string[][] _rows = Array.Empty<string[]>();
    Func<int, int, string?>? _addressAt;
    Func<int, int, bool>? _canEdit;
    Func<int, int, IReadOnlyList<string>?>? _choices;
    Control? _selected;
    Control? _editor;
    int _editRow = -1, _editCol = -1;
    public event Action<string?>? CellEntered;
    public event Action<int, int, string>? CellCommitted;
    public event Action? EditBlocked;
    /// <summary>Right-click on a cell (row, col, the cell control): the window builds its context menu (Toggle Bit, help 210708).</summary>
    public event Action<int, int, Control>? CellContext;
    public int SelectedRow { get; private set; } = -1;
    /// <summary>True while a cell editor is open; live refreshes wait so they do not cancel the edit.</summary>
    public bool IsEditing => _editor is not null;
    public int SelectedCol { get; private set; } = -1;

    public ValueGrid()
    {
        _scroll.Content = _grid;
        Content = _scroll;
        FontFamily = Ui.Mono;
        Focusable = true;
        KeyDown += OnKeyDown;
    }

    public void Fill(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows, Func<int, int, string?> addressAt,
        Func<int, int, bool>? canEdit = null, Func<int, int, IReadOnlyList<string>?>? choices = null)
    {
        int keepR = SelectedRow, keepC = SelectedCol;
        EndEdit(commit: false);
        _headers = headers.ToArray();
        _rows = rows.Select(r => r.ToArray()).ToArray();
        _addressAt = addressAt;
        _canEdit = canEdit;
        _choices = choices;
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        _selected = null;
        SelectedRow = SelectedCol = -1;
        for (int c = 0; c < _headers.Length; c++)
        {
            bool wide = _headers[c] is "Offset" or "Value" or "DATA" or "PRE" or "ACC" or "LEN" or "POS" or "Base";
            _grid.ColumnDefinitions.Add(new ColumnDefinition(c == 0 ? 110 : (wide ? 80 : 36), GridUnitType.Auto));
        }
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int r = 0; r < _rows.Length; r++)
            _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int c = 0; c < _headers.Length; c++)
        {
            var h = Cell(_headers[c], header: true);
            ToolTip.SetTip(h, InstructionTips.ForColumn(_headers[c]));
            Grid.SetColumn(h, c);
            _grid.Children.Add(h);
        }
        for (int r = 0; r < _rows.Length; r++)
        {
            var row = _rows[r];
            for (int c = 0; c < _headers.Length; c++)
            {
                var text = c < row.Length ? row[c] : "";
                var cell = Cell(text, header: false, r, c);
                var addr = addressAt(r, c);
                var tip = addr is null ? InstructionTips.ForColumn(c < _headers.Length ? _headers[c] : "") : addr;
                if (c < _headers.Length) tip = InstructionTips.ForColumn(_headers[c]) + (addr is null ? "" : "\n" + addr);
                ToolTip.SetTip(cell, tip);
                Grid.SetRow(cell, r + 1);
                Grid.SetColumn(cell, c);
                _grid.Children.Add(cell);
            }
        }
        if (keepR >= 0 && keepR < _rows.Length && keepC >= 0 && keepC < _headers.Length)
            Select(keepR, keepC);
    }

    Border Cell(string text, bool header, int row = -1, int col = -1)
    {
        var tb = new TextBlock { Text = text, FontFamily = Ui.Mono, FontSize = 12, Margin = new Thickness(4, 2), FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal, Foreground = StudioUi.TextBrush };
        var b = new Border
        {
            Child = tb,
            BorderBrush = StudioUi.LineBrush,
            BorderThickness = new Thickness(0, 0, 1, 1),
            Background = header ? StudioUi.BoxHeaderBrush : StudioUi.CardBrush,
            Padding = new Thickness(1),
            MinHeight = 22,
            MinWidth = header ? 28 : 24
        };
        if (!header)
        {
            b.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(b).Properties.IsRightButtonPressed) { Select(row, col); CellContext?.Invoke(row, col, b); e.Handled = true; return; }
                if (e.ClickCount >= 2) { Select(row, col); BeginEdit(); e.Handled = true; return; }
                Select(row, col);
            };
        }
        return b;
    }

    /// <summary>Checks: the right mouse path for (row, col): select that cell and raise CellContext with its control.</summary>
    public bool RightClickForCheck(int row, int col)
    {
        Select(row, col);
        var cell = _grid.Children.OfType<Border>().FirstOrDefault(b => Grid.GetRow(b) == row + 1 && Grid.GetColumn(b) == col && TopLevel.GetTopLevel(b) is not null);
        if (cell is null) return false;
        CellContext?.Invoke(row, col, cell);
        return true;
    }

    /// <summary>Select the first cell whose address matches (Goto DataTable). False when no cell has that address.</summary>
    public bool SelectAddress(string addr)
    {
        string want = addr.Replace(" ", "").ToUpperInvariant();
        for (int r = 0; r < _rows.Length; r++)
            for (int c = 0; c < _rows[r].Length; c++)
                if ((_addressAt?.Invoke(r, c) ?? "").Replace(" ", "").ToUpperInvariant() == want)
                {
                    Select(r, c);
                    _selected?.BringIntoView();
                    return true;
                }
        return false;
    }

    /// <summary>Logic 1.7.6: select the first cell whose address passes <paramref name="match"/> (I:0/0 finds the I:0.0/0 cell).</summary>
    public bool SelectMatching(Func<string, bool> match)
    {
        for (int r = 0; r < _rows.Length; r++)
            for (int c = 0; c < _rows[r].Length; c++)
                if (_addressAt?.Invoke(r, c) is { } a && match(a))
                {
                    Select(r, c);
                    _selected?.BringIntoView();
                    return true;
                }
        return false;
    }

    void Select(int row, int col)
    {
        if (_selected is Border prev) prev.Background = StudioUi.CardBrush;
        SelectedRow = row; SelectedCol = col;
        foreach (var c in _grid.Children)
        {
            if (c is Border b && Grid.GetRow(b) == row + 1 && Grid.GetColumn(b) == col)
            {
                b.Background = StudioUi.TreeSelBrush;
                _selected = b;
                break;
            }
        }
        CellEntered?.Invoke(_addressAt?.Invoke(row, col));
    }

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (SelectedRow < 0) return;
        if (e.Key == Key.F2 || e.Key == Key.Return) { BeginEdit(); e.Handled = true; }
        else if (e.Key == Key.Escape) { EndEdit(false); e.Handled = true; }
        else if (!_editorIsOpen && e.Key is not Key.Tab and not Key.Left and not Key.Right and not Key.Up and not Key.Down
                 and not Key.LeftCtrl and not Key.RightCtrl and not Key.LeftShift and not Key.RightShift
                 && e.Key != Key.LeftAlt && e.Key != Key.RightAlt)
        {
            // Typing a character starts an edit and replaces the cell.
            BeginEdit(replace: true);
        }
    }

    bool _editorIsOpen => _editor is not null;

    /// <summary>Select the next editable cell to the right, wrapping to the next row (Tab after an edit, help 199543).</summary>
    public void MoveNext(int row, int col)
    {
        int r = row, c = col;
        for (int k = 0; k < _rows.Length * Math.Max(1, _headers.Length); k++)
        {
            c++;
            if (c >= _headers.Length) { c = 0; r++; }
            if (r >= _rows.Length) return;
            if (_canEdit?.Invoke(r, c) == true) { Dispatcher.UIThread.Post(() => { if (r < _rows.Length) { Select(r, c); Focus(); } }); return; }
        }
    }

    public void BeginEdit(bool replace = false)
    {
        if (SelectedRow < 0 || SelectedCol < 0 || _editor is not null) return;
        if (_canEdit is null || !_canEdit(SelectedRow, SelectedCol)) { EditBlocked?.Invoke(); return; }
        var host = _selected as Border;
        if (host is null) return;
        _editRow = SelectedRow; _editCol = SelectedCol;
        string cur = SelectedRow < _rows.Length && SelectedCol < _rows[SelectedRow].Length ? _rows[SelectedRow][SelectedCol] : "";
        var choices = _choices?.Invoke(SelectedRow, SelectedCol);
        Control editor;
        if (choices is { Count: > 0 })
        {
            var cb = new ComboBox { ItemsSource = choices, IsEditable = true, FontFamily = Ui.Mono, FontSize = 12, MinHeight = 22, HorizontalAlignment = HorizontalAlignment.Stretch };
            cb.SelectedItem = choices.Contains(cur) ? cur : choices[0];
            cb.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Return) { EndEdit(true); e.Handled = true; }
                if (e.Key == Key.Escape) { EndEdit(false); e.Handled = true; }
            };
            cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string s && s != cur) EndEdit(true); };
            editor = cb;
        }
        else
        {
            var tb = new TextBox { Text = replace ? "" : cur, FontFamily = Ui.Mono, FontSize = 12, MinHeight = 20, Padding = new Thickness(2, 0) };
            tb.LostFocus += (_, _) => EndEdit(true);
            tb.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Return) { EndEdit(true); e.Handled = true; }
                if (e.Key == Key.Escape) { EndEdit(false); e.Handled = true; }
                // RSLogix help 199543: "press Tab to accept the change and move to the next cell, or press Enter to accept the change."
                if (e.Key == Key.Tab) { int r0 = _editRow, c0 = _editCol; EndEdit(true); MoveNext(r0, c0); e.Handled = true; }
            };
            editor = tb;
        }
        _editor = editor;
        host.Child = editor;
        editor.Focus();
        if (editor is TextBox tbox) tbox.CaretIndex = tbox.Text?.Length ?? 0;
    }

    void EndEdit(bool commit)
    {
        if (_editor is null) return;
        var editor = _editor;
        int r = _editRow, c = _editCol;
        _editor = null; _editRow = _editCol = -1;
        string text = editor switch
        {
            TextBox tb => tb.Text ?? "",
            ComboBox cb => cb.SelectedItem as string ?? "",
            _ => ""
        };
        // Restore the cell text; Fill() after a successful commit will rebuild.
        if (_selected is Border host)
        {
            string shown = r >= 0 && r < _rows.Length && c >= 0 && c < _rows[r].Length ? _rows[r][c] : text;
            host.Child = new TextBlock { Text = shown, FontFamily = Ui.Mono, FontSize = 12, Margin = new Thickness(4, 2) };
        }
        if (commit && r >= 0) CellCommitted?.Invoke(r, c, text);
    }
}

/// <summary>RSLogix-style data file window (non-modal). Offline values are editable; online they stay read-only.</summary>
sealed class DataFileWindow : Window
{
    readonly LadderDocument _doc;
    readonly string _key;
    readonly ValueGrid _grid = new();
    readonly ComboBox _radix = new() { Width = 120 };
    readonly DocPanel _panel;
    readonly TextBlock _note = new() { Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
    DataColumn[] _cols = Array.Empty<DataColumn>();
    // Logic 1.16 work (5 Dec 2026): Columns (values per row) and Usage (DataMonitor.cs, LG500-GR002J "Define the selection
    // grid display" and "Show which addresses are used in your ladder logic"). _cols stays the one-value-per-row model;
    // ToModel maps a grid cell back to it, so edits, Toggle Bit, Cross Reference and writes are unchanged.
    readonly ComboBox _columns = new() { Width = 70, ItemsSource = DataColumnsLayout.Choices, SelectedIndex = 0 };
    readonly ToggleButton _usage = new() { Content = "Usage", Width = 80 };
    readonly TextBlock _usageLine = new() { Foreground = StudioUi.MutedBrush, Margin = new Thickness(8, 2), TextWrapping = TextWrapping.Wrap };
    int _perRow = 1;
    DataUsage? _usageMap;
    internal int PerRow => _perRow;
    internal bool UsageShown => _usage.IsChecked == true;
    internal string UsageLine => _usageLine.Text ?? "";
    internal void SetColumnsForCheck(int n) => _columns.SelectedItem = n;
    internal void SetUsageForCheck(bool on) { _usage.IsChecked = on; Fill(); }
    internal void SetRadixForCheck(DataRadix r) => _radix.SelectedIndex = (int)r;
    internal void CommitCellForCheck(int row, int col, string text) => OnCellCommitted(row, col, text);
    internal void EnterCellForCheck(int row, int col) { if (CellMenuAddress(row, col) is { } a) OnCellEntered(a); }
    internal IReadOnlyList<string[]> RowsForCheck => _lastRows ?? Array.Empty<string[]>();

    /// <summary>Grid cell to the one-per-row model (row, column index into _cols), or null for a blank or Used cell.</summary>
    (int Row, int Col)? ToModel(int row, int col)
    {
        if (_perRow <= 1) return col >= 0 && col < _cols.Length ? (row, col) : null;
        var f = File; if (f is null) return null;
        int valueCol = Array.FindIndex(_cols, c => c.Kind != DataColumnKind.Label);
        if (col == 0) return (Math.Max(0, DataColumnsLayout.Index(f, Radix, _perRow, row, 0)), 0);
        int i = DataColumnsLayout.Index(f, Radix, _perRow, row, col - 1);
        return i < 0 || valueCol < 0 ? null : (i, valueCol);
    }

    void OnCellEntered(string? a)
    {
        _panel.Show(a);
        _usageLine.Text = a is null ? "" : DataUsage.PaneText(_doc.Program, a);
    }
    public string Key => _key;
    /// <summary>Goto DataTable: select the element's cell; false when this view has no cell with that address.</summary>
    public bool GotoAddress(string addr) => _grid.SelectAddress(addr);
    /// <summary>When true (online monitor), the grid is read-only and writes ask for confirmation (no login, Logic 1.7.8).</summary>
    public bool Online { get; set; }
    public LiveTable? Live { get; set; }
    public Func<string, string, Task>? PlcWriteAsync { get; set; }

    public DataFileWindow(LadderDocument doc, string key)
    {
        _doc = doc; _key = key; _panel = new DocPanel(doc);
        Width = 860; Height = 560;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        _radix.ItemsSource = DataTableEdit.RadixNames;
        _radix.SelectedIndex = File is { TypeName: "B" or "I" or "O" } ? (int)DataRadix.Binary : (int)DataRadix.Decimal;
        _radix.SelectionChanged += (_, _) => Fill();
        var props = new Button { Content = "Properties", Width = 100 };
        props.Click += async (_, _) =>
        {
            var d = new DataFilePropertiesWindow(_doc, _key, Online);
            await d.ShowDialog(this);
        };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        tools.Children.Add(new TextBlock { Text = "Radix:", VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.TextBrush });
        tools.Children.Add(_radix);
        tools.Children.Add(props);
        tools.Children.Add(new TextBlock { Text = "Columns:", VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.TextBrush });
        tools.Children.Add(_columns);
        tools.Children.Add(_usage);
        ToolTip.SetTip(_columns, "Values per row for N, S, A, L, F (and B, I, O outside Binary). Binary bit grids are fixed at 16. RSLogix default count NOT VERIFIED; Logic starts at 1.");
        ToolTip.SetTip(_usage, "Show which addresses the ladder uses (Used column). The line under the grid shows the selected address's usage.");
        _columns.SelectionChanged += (_, _) => Fill();
        _usage.Click += (_, _) => Fill();
        var top = new DockPanel { Margin = new Thickness(8, 6) };
        DockPanel.SetDock(tools, Dock.Left);
        top.Children.Add(tools);
        top.Children.Add(_note);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_panel, Dock.Bottom);
        DockPanel.SetDock(_usageLine, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(_panel);
        root.Children.Add(_usageLine);
        root.Children.Add(_grid);
        Content = root;
        _grid.CellEntered += a => OnCellEntered(a);
        _grid.CellCommitted += OnCellCommitted;
        _grid.CellContext += OnCellContext;
        _grid.EditBlocked += () =>
        {
            if (PlcWriteAsync is not null) return;
            _ = Ui.Message(this, "Data File", "Online data writes " + DataTableEdit.OnlineWriteGate + ".");
        };
        doc.Changed += OnChanged;
        Closed += (_, _) => doc.Changed -= OnChanged;
        Fill();
    }

    void OnChanged() { _usageMap = null; if (IsVisible) { Fill(); OnCellEntered(_panel.Address); } }

    DataFile? File => _doc.Program.Data.TryGetValue(_key, out var f) ? f : null;
    DataRadix Radix => (DataRadix)Math.Clamp(_radix.SelectedIndex, 0, 4);

    /// <summary>Live refresh from the monitor poll. Skipped while a cell is being edited.</summary>
    public void Refresh()
    {
        if (_grid.IsEditing) return;
        Fill(liveTick: true);
    }

    string[][]? _lastRows;
    string? _lastHeaderKey;

    /// <summary>Right-click a bit in Binary radix: Toggle Bit (RSLogix help 210708). Changes only the data table, not the
    /// force table. Offline it edits the project; online it is the same PLC write as typing the value (0xAB, write switch,
    /// confirm, write log), and an I/O address first shows the help 210708 Important warning.</summary>
    void OnCellContext(int row, int col, Control cell)
    {
        if (ToModel(row, col) is not { } mc) return;
        row = mc.Row; col = mc.Col;
        var f = File; if (f is null || col < 0 || col >= _cols.Length) return;
        var c = _cols[col];
        var item = new MenuItem { Header = "Toggle Bit", IsEnabled = DataTableToggle.CanToggle(c, Radix) };
        if (!item.IsEnabled) ToolTip.SetTip(item, "Select the Binary radix and a bit cell (help 210708).");
        item.Click += async (_, _) =>
        {
            var view = LiveView.Compose(f, Online ? Live : null, out _, out _);
            var t = DataTableToggle.Toggled(view, row, c, Radix);
            if (t is null) return;
            // Logic 1.7.8 (Item 3): the real-I/O warning is skipped on the local loopback emulator (no real I/O there).
            if (Online && DataTableToggle.IsIo(f) && LocalEmulator?.Invoke() != true)
            {
                var go = await Ui.Ask(this, "Toggle Bit", "Important: " + DataTableToggle.IoWarning + "\n\n" + DataTableEdit.CellAddress(f, row, c, Radix) + " = " + t, "Toggle", "Cancel");
                if (go != "Toggle") return;
            }
            CommitModel(row, col, t);
        };
        // Logic 1.7.6: Cross Reference (help 199684 data table right mouse item), listed before Toggle Bit as in that topic.
        // Logic 1.7.9: the address is the right-clicked cell's own (row, column), never the previous selection.
        var menu = new ContextMenu { ItemsSource = new object[] { CrossReferenceItem(CellMenuAddress(row, col)), new Separator(), item } };
        LastCellMenu = menu;
        menu.Open(cell);
    }

    /// <summary>The address the right-click menu uses for the cell at (row, col).</summary>
    internal string? CellMenuAddress(int row, int col)
    {
        if (ToModel(row, col) is not { } mc) return null;
        row = mc.Row; col = mc.Col;
        var f = File; if (f is null || col < 0 || col >= _cols.Length || row < 0) return null;
        return DataTableEdit.CellAddress(f, row, _cols[col], Radix);
    }

    /// <summary>Checks: the last right-click cell menu.</summary>
    internal ContextMenu? LastCellMenu { get; private set; }

    /// <summary>Checks: right-click the cell at (row, col) the way the mouse does (select it, then build and open its menu).</summary>
    internal ContextMenu? RightClickCellForCheck(int row, int col) => _grid.RightClickForCheck(row, col) ? LastCellMenu : null;

    /// <summary>Checks: (row, column) of the first cell whose address is <paramref name="addr"/>, or null.</summary>
    internal (int Row, int Col)? CellOf(string addr) => _grid.SelectAddress(addr) ? (_grid.SelectedRow, _grid.SelectedCol) : null;

    /// <summary>Set by MainWindow: true when online to the local loopback emulator (ConfirmPolicy.IsLocalEmulator).</summary>
    public Func<bool>? LocalEmulator { get; set; }

    /// <summary>Set by MainWindow: open the Cross Reference window for an address (Logic 1.7.6).</summary>
    public Action<string>? CrossReferenceRequested { get; set; }

    internal MenuItem CrossReferenceItem(string? addr) => XrefMenu.Item(addr, CrossReferenceRequested);

    /// <summary>Checks: select the cell for <paramref name="addr"/> and return the right-click Cross Reference item built for
    /// that cell's address (null when this view has no such cell).</summary>
    internal MenuItem? CrossReferenceItemFor(string addr)
    {
        var f = File;
        if (f is null || !CrossReference.TryKey(addr, out var want, out _)) return null;
        bool Same(string a) => CrossReference.TryKey(a, out var k, out _) && k == want;
        if (!_grid.SelectAddress(addr) && !_grid.SelectMatching(Same)) return null;
        return CellMenuAddress(_grid.SelectedRow, _grid.SelectedCol) is { } ca ? CrossReferenceItem(ca) : null;
    }

    void OnCellCommitted(int row, int col, string text)
    {
        if (ToModel(row, col) is not { } mc) return;
        CommitModel(mc.Row, mc.Col, text);
    }

    void CommitModel(int row, int col, string text)
    {
        var f = File; if (f is null || col < 0 || col >= _cols.Length) return;
        var c = _cols[col];
        if (c.Kind == DataColumnKind.Label) return;
        if (Online)
        {
            if (PlcWriteAsync is { } write)
            {
                var addr = DataTableEdit.CellAddress(f, row, c, Radix);
                _ = write(addr, text.Trim());
                Fill();
                return;
            }
            _ = Ui.Message(this, "Data File", "Online data writes " + DataTableEdit.OnlineWriteGate + ".");
            Fill();
            return;
        }
        // No-op if the text did not change, so we do not dirty the project.
        if (DataTableEdit.FormatCell(f, row, c, Radix) == text.Trim()) return;
        var err = DataTableEdit.TryApply(_doc.Program.Clone(), f.Key, row, c.Id, text, Radix);
        if (err is not null) { _ = Ui.Message(this, "Data File " + f.Key, err); Fill(); return; }
        _doc.Edit($"{f.Key} {c.Id}", p =>
        {
            var e = DataTableEdit.TryApply(p, f.Key, row, c.Id, text, Radix);
            if (e is not null) throw new InvalidOperationException(e);
        });
    }

    void Fill() => Fill(liveTick: false);

    void Fill(bool liveTick)
    {
        var f = File;
        var cn = _doc.Program.Docs.DataFileComments.TryGetValue(f?.FileNumber ?? -1, out var c) ? c : "";
        string typeLabel = f is null ? _key : (f.TypeName is "O" or "I" or "S" ? $"{f.TypeName}{f.FileNumber}" : f.Key);
        Title = f is null
            ? $"Data File {_key} (not in the program)"
            : Online
                ? $"Data File {typeLabel} {cn} (online, read-only)"
                : $"Data File {typeLabel} {cn}".TrimEnd();
        if (f is null)
        {
            _cols = Array.Empty<DataColumn>();
            _lastRows = null;
            _grid.Fill(Array.Empty<string>(), Array.Empty<string[]>(), (_, _) => null);
            return;
        }
        // Online: live words from the monitor poll; offline: the file image (LiveView.Compose).
        var view = LiveView.Compose(f, Online ? Live : null, out int unread, out var source);
        _radix.IsEnabled = DataTableEdit.RadixApplies(f.TypeName);
        var radix = Radix;
        _cols = DataTableEdit.Columns(f.TypeName, radix).ToArray();
        var headers = _cols.Select(x => x.Header).ToList();
        int n = DataTableEdit.RowCount(view, radix);
        var rows = new List<IReadOnlyList<string>>();
        _columns.IsEnabled = DataColumnsLayout.Applies(f.TypeName, radix);
        _perRow = DataColumnsLayout.Normalize(f.TypeName, radix, _columns.SelectedItem is int sel ? sel : 1);
        bool usage = _usage.IsChecked == true;
        if (usage) _usageMap ??= DataUsage.Build(_doc.Program);
        if (_perRow > 1)
        {
            headers = DataColumnsLayout.Headers(view, radix, _perRow).ToList();
            n = DataColumnsLayout.Rows(view, radix, _perRow);
            for (int r = 0; r < n; r++)
            {
                var cells = new List<string> { DataColumnsLayout.RowLabel(view, radix, _perRow, r) };
                for (int k = 0; k < _perRow; k++) cells.Add(DataColumnsLayout.FormatCell(view, radix, _perRow, r, k));
                if (usage)
                {
                    var used = Enumerable.Range(0, _perRow).Where(k => DataColumnsLayout.Index(view, radix, _perRow, r, k) is int ix && ix >= 0
                        && _usageMap!.CellCount(view, radix, ix, _cols.First(c => c.Kind != DataColumnKind.Label)) > 0).ToList();
                    cells.Add(used.Count == 0 ? "" : string.Join(",", used));
                }
                rows.Add(cells);
            }
        }
        else
            for (int r = 0; r < n; r++)
            {
                var cells = _cols.Select(col => DataTableEdit.FormatCell(view, r, col, radix)).ToList();
                if (usage)
                {
                    if (DataTableEdit.BitGrid(f.TypeName, radix))
                    {
                        var bits = _cols.Where(c => c.Kind == DataColumnKind.Bit && _usageMap!.CellCount(view, radix, r, c) > 0).Select(c => c.Bit!.Value).OrderBy(b => b).ToList();
                        cells.Add(bits.Count == 0 ? "" : "bits " + string.Join(",", bits));
                    }
                    else
                    {
                        int cnt = _usageMap!.CellCount(view, radix, r, _cols.First(c => c.Kind != DataColumnKind.Label));
                        cells.Add(cnt == 0 ? "" : cnt.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
                rows.Add(cells);
            }
        if (usage) headers.Add("Used");
        _note.Text = Online && source != LiveSource.File
            ? LiveView.DataBanner(source, unread, f.Words.Count, Live) + " "
                + (PlcWriteAsync is not null
                    ? "Click a cell, type a value, Tab or Enter (help 199543): sends a PLC write after a confirm dialog (0xAB for bits, 0xAA for words). Right-click a bit in Binary radix for Toggle Bit (help 210708). Logged; only to a PLC on the PLC write allowlist or the loopback emulator."
                    : "Data writes " + DataTableEdit.OnlineWriteGate + ".")
            : (f.TypeName is "I" or "O" ? "Offline image of I/O data. Edits stay in the project; they are not written to a PLC." : "Click a cell and type a value; Tab accepts and moves on, Enter accepts (help 199543). Right-click a bit in Binary radix for Toggle Bit (help 210708). Save writes these values into the .SLC data table.");
        _note.Foreground = Online && source is LiveSource.Live or LiveSource.PartlyLive ? StudioUi.OkBrush : StudioUi.MutedBrush;
        // Same values as the last paint: keep the grid (and the user's selection) as it is.
        var rowArr = rows.Select(r => r.ToArray()).ToArray();
        string headerKey = Online + "|" + (int)radix + "|" + _perRow + "|" + usage + "|" + string.Join(",", headers);
        if (liveTick && _lastRows is not null && headerKey == _lastHeaderKey && _lastRows.Length == rowArr.Length
            && _lastRows.Zip(rowArr).All(z => z.First.SequenceEqual(z.Second)))
            return;
        _lastRows = rowArr; _lastHeaderKey = headerKey;
        _grid.Fill(headers, rows,
            (r, c) => CellMenuAddress(r, c),
            (r, c) => (!Online || PlcWriteAsync is not null) && ToModel(r, c) is { } m && m.Col < _cols.Length && _cols[m.Col].Kind != DataColumnKind.Label,
            (r, c) => !Online && ToModel(r, c) is { } m && m.Col < _cols.Length && _cols[m.Col].Kind == DataColumnKind.TimeBase ? FileTypes.TimeBases : null);
    }

}

/// <summary>Data File Properties (item 10). RSLogix help 209093 (fields), 199345 (offline only; resize; protection),
/// 199672 (default files always Global), 199671 (status file cannot be protected), 204425 (Properties button).
/// Offline it is editable; online it is read-only. Fields the project has never set show the RSLogix default and are
/// not written unless changed (DataFileProperties.Apply, NAME.fileprops.json).</summary>
sealed class DataFilePropertiesWindow : Window
{
    public DataFilePropertiesWindow(LadderDocument doc, string key, bool online = false)
    {
        var p = doc.Program;
        Title = $"Data File Properties: {key}";
        if (!p.Data.TryGetValue(key, out var f))
        {
            Content = new TextBlock { Text = $"{key} is not in this program.", Margin = new Thickness(16) };
            Width = 420; Height = 160;
            return;
        }
        Width = 560; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        var a = DataFileProperties.Get(p, f.FileNumber);
        var opt = DataFileProtectionOptions.For(p, f);
        bool edit = !online;
        bool fixedSize = f.TypeName is "I" or "O" or "S";
        var name = new TextBox { Text = p.Docs.DataFileComments.GetValueOrDefault(f.FileNumber, ""), Width = 160, MaxLength = DataFileProperties.NameMax, IsReadOnly = !edit };
        var desc = new TextBox { Text = a.Description ?? "", Width = 360, MaxLength = DataFileProperties.DescriptionMax, IsReadOnly = !edit };
        var elems = new TextBox { Text = f.ElementCount.ToString(), Width = 70, IsReadOnly = !edit || fixedSize };
        if (fixedSize) ToolTip.SetTip(elems, $"The {f.TypeName} file size comes from the processor and I/O configuration.");
        var debug = new CheckBox { Content = "Debug", IsChecked = a.Debug == true, IsEnabled = edit };
        ToolTip.SetTip(debug, "Help 209093: debug files simulate inputs for RSEmulate 500 and are filtered out when downloading to a real controller.");
        bool dflt = DataFileProperties.IsDefaultFile(f);
        var global = new RadioButton { Content = "Global", GroupName = "scope" + key, IsChecked = a.Local != true, IsEnabled = edit };
        var local = new RadioButton { Content = "Local", GroupName = "scope" + key, IsChecked = a.Local == true, IsEnabled = edit && !dflt };
        var toFile = new ComboBox { Width = 160, IsEnabled = edit && !dflt && a.Local == true,
            ItemsSource = p.Files.Where(x => x.Number >= 2).Select(x => $"{x.Number} {p.ProjectNames.GetValueOrDefault(x.Number, x.Name ?? "")}".Trim()).ToList() };
        if (a.LocalToFile is int tf) toFile.SelectedIndex = p.Files.Where(x => x.Number >= 2).Select(x => x.Number).ToList().IndexOf(tf);
        local.IsCheckedChanged += (_, _) => toFile.IsEnabled = edit && local.IsChecked == true;
        CheckBox Prot(string text, bool applies, bool? value, string why)
        {
            var c = new CheckBox { Content = text, IsChecked = value == true, IsEnabled = edit && applies };
            if (!applies) ToolTip.SetTip(c, why);
            return c;
        }
        string sw = f.TypeName == "S" ? "Data in the status file cannot be protected (help 199671)." : "Not offered for this processor (help 209093).";
        var memMod = Prot("Memory Module/Download", opt.MemoryModuleDownload, a.MemoryModuleDownload, sw);
        var stat = Prot("Static", opt.Static, a.Static, f.TypeName == "S" ? sw : "Static: MicroLogix 1100/1200/1500 Series B or later and 1400 (help 209093).");
        var web = Prot("Web View Disable", opt.WebViewDisable, a.WebViewDisable, sw);
        var lcd = Prot("LCD Edit Disable", opt.LcdEditDisable, a.LcdEditDisable, "MicroLogix 1400 only (help 209093).");
        var form = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        row1.Children.Add(Ui.LabeledRow("File:", new TextBox { Text = f.FileNumber.ToString(), Width = 60, IsReadOnly = true }, 50));
        row1.Children.Add(Ui.LabeledRow("Type:", new TextBox { Text = f.TypeName, Width = 50, IsReadOnly = true }, 50));
        row1.Children.Add(debug);
        form.Children.Add(row1);
        form.Children.Add(Ui.LabeledRow("Name:", name));
        form.Children.Add(Ui.LabeledRow("Desc:", desc));
        form.Children.Add(Ui.LabeledRow("Elements:", elems));
        string last = f.ElementCount == 0 ? "" : (f.FileType is 'O' or 'I' ? $"{f.FileType}:0.{f.Words.Count - 1}" : f.FileType == 'S' ? $"S:{f.Words.Count - 1}" : $"{f.Key}:{f.ElementCount - 1}");
        form.Children.Add(Ui.LabeledRow("Last:", new TextBlock { Text = last, VerticalAlignment = VerticalAlignment.Center }));
        var scope = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        scope.Children.Add(global); scope.Children.Add(local);
        scope.Children.Add(new TextBlock { Text = "To File:", VerticalAlignment = VerticalAlignment.Center }); scope.Children.Add(toFile);
        form.Children.Add(new TextBlock { Text = "Scope", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        form.Children.Add(scope);
        if (dflt) form.Children.Add(new TextBlock { Text = "Default data files are always global in scope (help 199672).", Foreground = StudioUi.MutedBrush });
        form.Children.Add(new TextBlock { Text = "Protection", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        var prot = new WrapPanel();
        foreach (var c in new[] { memMod, stat, web, lcd }) { c.Margin = new Thickness(0, 0, 12, 0); if (c == lcd && ControllerIdentityCheck.ProjectBulletin(p) != "1766") continue; prot.Children.Add(c); }
        form.Children.Add(prot);
        if (opt.ImportExportHtmlBmp || opt.ImportExportBinary)
        {
            var io = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var t in opt.ImportExportHtmlBmp ? new[] { "Import HTML/BMP", "Export HTML/BMP" } : new[] { "Import Binary File", "Export Binary File" })
                io.Children.Add(new Button { Content = t, IsEnabled = false });
            form.Children.Add(io);
            form.Children.Add(new TextBlock { Text = "Help 209093 lists these for this processor and file type; Logic does not build them yet.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        }
        form.Children.Add(new TextBlock
        {
            Text = online ? DataFileProperties.OnlineReadOnly
                : "Protection can only be changed offline (help 209093). Name goes in the .EAS; description, debug, scope and protection in NAME.fileprops.json (the .SLC has no place for them).",
            Foreground = online ? StudioUi.DangerBrush : StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        form.Children.Add(buttons);
        Content = form;
        cancel.Click += (_, _) => Close();
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = OK).
        UnsavedGuard.ForForm(this, ok, "the " + key + " file properties");
        ok.Click += async (_, _) =>
        {
            if (!edit) { Close(); return; }
            if (!int.TryParse((elems.Text ?? "").Trim(), out int n)) { await Ui.Message(this, Title!, "Elements: a whole number."); return; }
            var files = p.Files.Where(x => x.Number >= 2).Select(x => x.Number).ToList();
            int? to = local.IsChecked == true && toFile.SelectedIndex >= 0 ? files[toFile.SelectedIndex] : null;
            // Each control's "unchanged" state maps back to what the program had (null stays null).
            bool? Pick(CheckBox c, bool? had) => (c.IsChecked == true) == (had == true) ? had : c.IsChecked == true;
            var want = new DataFileAttributes(
                Description: (desc.Text ?? "") == (a.Description ?? "") ? a.Description : desc.Text ?? "",
                Debug: Pick(debug, a.Debug),
                Local: (local.IsChecked == true) == (a.Local == true) ? a.Local : local.IsChecked == true,
                LocalToFile: to ?? (local.IsChecked == true ? a.LocalToFile : null),
                MemoryModuleDownload: Pick(memMod, a.MemoryModuleDownload), Static: Pick(stat, a.Static),
                WebViewDisable: Pick(web, a.WebViewDisable), LcdEditDisable: Pick(lcd, a.LcdEditDisable));
            var nm = (name.Text ?? "").Trim();
            var trial = p.Clone();
            if (DataFileProperties.Apply(trial, key, nm, fixedSize ? f.ElementCount : n, want) is { } err) { await Ui.Message(this, Title!, err); return; }
            if (DataFileProperties.Changed(p, trial, key))
                doc.Edit($"Data File Properties {key}", q => { var e = DataFileProperties.Apply(q, key, nm, fixedSize ? f.ElementCount : n, want); if (e is not null) throw new InvalidOperationException(e); });
            Close();
        };
    }
}

/// <summary>Data File S2 STATUS window: the 10 RSLogix tabs plus Clock (S:37-S:42, S:53; Logic 1.7.4), read-only. Online, every value is decoded from the
/// live S2 read at the ladder poll rate; offline, from the loaded program or upload image (or documented defaults).
/// Clear Major Error stays disabled.</summary>
sealed class StatusFileWindow : Window
{
    readonly LadderDocument _doc;
    readonly TextBlock _banner = new() { Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.InfoBrush };
    readonly List<ValueGrid> _grids = new();
    string[][][]? _last;
    public bool Online { get; set; }
    public LiveTable? Live { get; set; }

    public StatusFileWindow(LadderDocument doc, LiveTable? live = null)
    {
        _doc = doc;
        Live = live;
        Online = live is { Online: true };
        Title = "Data File S2: STATUS";
        Width = 680; Height = 500;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        StatusFile.EnsureOfflineDefaults(doc.Program);
        var tabs = new TabControl();
        foreach (var name in StatusFile.AllTabNames)
        {
            var grid = new ValueGrid();
            _grids.Add(grid);
            var page = new DockPanel();
            if (name == "Errors")
            {
                var clear = new Button { Content = "Clear Major Error", IsEnabled = false, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left };
                ToolTip.SetTip(clear, "Clear Major Error " + DataTableEdit.OnlineWriteGate);
                var note = new TextBlock { Text = "Clear Major Error writes the S file: " + DataTableEdit.OnlineWriteGate + ".", Foreground = StudioUi.MutedBrush, Margin = new Thickness(8, 0, 8, 8), TextWrapping = TextWrapping.Wrap };
                DockPanel.SetDock(note, Dock.Bottom);
                DockPanel.SetDock(clear, Dock.Bottom);
                page.Children.Add(note);
                page.Children.Add(clear);
            }
            if (name == StatusFile.ClockTabName)
            {
                var note = new TextBlock { Text = StatusFile.ClockNote, Foreground = StudioUi.AmberTextBrush, Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap };
                DockPanel.SetDock(note, Dock.Bottom);
                page.Children.Add(note);
            }
            page.Children.Add(grid);
            int tabIndex = _grids.Count - 1;
            // Logic 1.7.6: right-click an S2 address for Cross Reference (help 199661: "the data file dialog box").
            grid.CellContext += (row, col, cell) =>
            {
                var a = AddressAt(tabIndex, row);
                new ContextMenu { ItemsSource = new object[] { XrefMenu.Item(a, CrossReferenceRequested) } }.Open(cell);
            };
            tabs.Items.Add(new TabItem { Header = name, Content = page, Foreground = StudioUi.TextBrush });
        }
        var root = new DockPanel();
        DockPanel.SetDock(_banner, Dock.Top);
        root.Children.Add(_banner);
        root.Children.Add(tabs);
        Content = root;
        Fill();
    }

    public void Refresh() => Fill();

    /// <summary>Set by MainWindow: open the Cross Reference window for an address (Logic 1.7.6).</summary>
    public Action<string>? CrossReferenceRequested { get; set; }

    string? AddressAt(int tab, int row) =>
        _last is not null && tab >= 0 && tab < _last.Length && row >= 0 && row < _last[tab].Length && _last[tab][row].Length > 1 ? _last[tab][row][1] : null;

    /// <summary>Checks: the right-click Cross Reference item for the first S2 row whose Address is <paramref name="addr"/>.</summary>
    internal MenuItem? CrossReferenceItemFor(string addr)
    {
        if (_last is null) return null;
        string want = addr.Replace(" ", "").ToUpperInvariant();
        for (int t = 0; t < _last.Length; t++)
            for (int r = 0; r < _last[t].Length; r++)
                if (string.Equals((AddressAt(t, r) ?? "").Replace(" ", "").ToUpperInvariant(), want, StringComparison.Ordinal))
                    return XrefMenu.Item(AddressAt(t, r), CrossReferenceRequested);
        return null;
    }

    void Fill()
    {
        bool live = Online && Live is { Online: true };
        List<StatusTab> decoded;
        if (live)
        {
            decoded = StatusFile.DecodeLive(Live!);
            _banner.Text = Live!.GetWord("S2", 1) is null
                ? "Online, but S2 has not been read from the PLC yet" + (string.IsNullOrWhiteSpace(Live.Error) ? "" : " (" + Live.Error + ")") + "."
                : "S2 is " + LiveView.Banner(Live).TrimEnd('.').Replace("Live from", "live from", StringComparison.Ordinal) + ".";
            _banner.Foreground = StudioUi.OkBrush;
        }
        else
        {
            StatusFile.EnsureOfflineDefaults(_doc.Program);
            _doc.Program.Data.TryGetValue("S2", out var s2);
            decoded = StatusFile.Decode(s2, _doc.Program.S2IsOfflineDefault);
            _banner.Text = _doc.Program.S2IsOfflineDefault
                ? "Offline. S2 values are documented power-up defaults from 1766-RM001J-EN-P (Appendix B and Table 209, words 0 to 65). They are labeled default (offline). An .SLC export does not carry a live S file."
                : "Offline. S2 is from the loaded program or upload image. Go Online to see the live status file.";
            _banner.Foreground = StudioUi.InfoBrush;
        }
        var all = decoded.Select(t => t.Items.Select(i => new[] { i.Label, i.Address, i.Value }).ToArray()).ToArray();
        if (_last is not null && _last.Length == all.Length
            && _last.Zip(all).All(t => t.First.Length == t.Second.Length && t.First.Zip(t.Second).All(r => r.First.SequenceEqual(r.Second))))
            return;
        _last = all;
        for (int k = 0; k < _grids.Count && k < all.Length; k++)
            _grids[k].Fill(new[] { "Item", "Address", "Value" }, all[k].Select(r => (IReadOnlyList<string>)r).ToList(), (_, _) => null);
    }
}

/// <summary>O0 OUTPUT / I1 INPUT Force Table (help 215220). Offline the cells are the project's force table; online
/// (Logic 1.9.0) they are the processor's slot 0 force table read over 0F A2. One short status line and the
/// RSLogix caution only (11/28: no capture or frame notes in the dialog).</summary>
sealed class ForceFileWindow : Window
{
    readonly TextBlock _note;
    readonly LadderDocument _doc;
    readonly char _type;
    readonly ValueGrid _grid = new();
    readonly List<(int Slot, int Word)> _rowMap = new();
    string _offlineNote = "";
    public bool Online { get; set; }
    public LiveTable? Live { get; set; }
    /// <summary>Set by MainWindow: true when an Engineer is logged in (online force apply gate).</summary>
    public Func<bool>? CanEngineer { get; set; }
    /// <summary>Set by MainWindow: the online refusal (EditorWrites.ForcesUnavailable).</summary>
    public Func<string, Task>? OnlineForceAction { get; set; }
    /// <summary>Logic 1.11.1: Disable Forces online (0F 41).</summary>
    public Func<Task<bool>>? OnlineDisable { get; set; }
    /// <summary>Set by MainWindow: online Force ON (EditorWrites.ForceOnline). True when sent.</summary>
    public Func<char, int, int, int, string, Task<bool>>? OnlineForce { get; set; }
    /// <summary>Set by MainWindow: online Remove All (EditorWrites.RemoveAllForcesOnline). True when sent.</summary>
    public Func<Task<bool>>? OnlineRemoveAll { get; set; }
    readonly Dictionary<string, Button> _buttons = new();
    /// <summary>Set by MainWindow while online: the PLC force tables as last read (null before the first read).</summary>
    public ForceSnapshot? PlcForceTable { get; set; }
    public string? PlcForcesError { get; set; }
    DateTime _filledFrom = DateTime.MinValue;
    bool _filledOnline;
    /// <summary>Checks: the status line text.</summary>
    internal string StatusText => _note.Text ?? "";
    internal ForceSnapshot? Shown => Online ? PlcForceTable : null;
    internal int RowCount => _rowMap.Count;

    /// <summary>S2:1 bit 5 when online and known. Null offline or before the first status read.</summary>
    bool? EnabledNow()
    {
        if (Online && Live is { Online: true } l) return l.ForcesEnabled;
        return null;
    }

    void UpdateButtons()
    {
        // Logic 1.12.1: Enable and Disable are greyed for MicroLogix 1100/1400 (offline, emulator, and real PLC), as in RSLogix.
        foreach (var (name, b) in _buttons)
        {
            if (name is "Enable" or "Disable")
            {
                b.IsEnabled = false;
                ToolTip.SetTip(b, ForceTable.EnableDisableUnavailable);
                ToolTip.SetShowOnDisabled(b, true);
            }
            else b.IsEnabled = true;
        }
    }

    /// <summary>One short status line: "Online. No Forces" when none are installed (S2:1 0x26);
    /// "Online. Forces Installed / Forces Enabled" when S2:1 is 0x66.</summary>
    public void Refresh()
    {
        bool online = Online && Live is { Online: true };
        if (online != _filledOnline || (online && PlcForceTable is { } t && t.ReadAt != _filledFrom)) Fill();
        bool installed = online && Live is { } lv ? (lv.ForcesInstalled ?? (PlcForceTable?.Any ?? false)) : ForceTable.AnyInstalled(_doc.Program);
        var (inst, en) = ForceTable.ChromeTexts(installed ? EnabledNow() : null, installed);
        string line = (online ? "Online. " : "Offline. ") + ForceTable.FormatReadout(inst, en);
        if (online && PlcForceTable is null) line += PlcForcesError is null ? ". Reading the PLC force table..." : ". Could not read the PLC force table.";
        else if (!online && _offlineNote.Length > 0) line += ". " + _offlineNote;
        _note.Text = line;
        _note.Foreground = StudioUi.MutedBrush;
        UpdateButtons();
    }

    public ForceFileWindow(LadderDocument doc, char type, LiveTable? live = null)
    {
        _doc = doc; _type = type;
        Live = live;
        Online = live is { Online: true };
        string key = type == 'O' ? "O0" : "I1";
        Title = $"{key} {(type == 'O' ? "OUTPUT" : "INPUT")} Force Table";
        Width = 760; Height = 480;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var panel = new DocPanel(doc);
        _grid.CellEntered += a => panel.Show(a);
        _grid.CellCommitted += OnCommit;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var t in new[] { "Enable", "Disable", "Remove All" })
        {
            var b = new Button { Content = t, Width = 100 };
            string name = t;
            b.Click += async (_, _) => await OnButton(name);
            _buttons[t] = b;
            ToolTip.SetTip(b, t == "Remove All" ? "Removes every force in the I and O force tables." : ForceTable.EnableDisableUnavailable);
            if (t is "Enable" or "Disable") { b.IsEnabled = false; ToolTip.SetShowOnDisabled(b, true); }
            tools.Children.Add(b);
        }
        _note = new TextBlock { Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var warn = new TextBlock { Text = "Important: " + ForceTable.HelpWarning, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.DangerBrush, Margin = new Thickness(8, 0, 8, 4) };
        var bar = new DockPanel { Margin = new Thickness(8, 6) };
        DockPanel.SetDock(tools, Dock.Left);
        bar.Children.Add(tools);
        bar.Children.Add(_note);
        var top = new StackPanel();
        top.Children.Add(bar);
        top.Children.Add(warn);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(panel, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(panel);
        root.Children.Add(_grid);
        Content = root;
        Action changed = () => { Fill(); Refresh(); };
        doc.Changed += changed;
        Closed += (_, _) => doc.Changed -= changed;
        Fill();
        Refresh();
    }

    /// <summary>Slots and word counts: slot 0 from the I1 / O0 file, expansion slots from the .SLC SLOT lines.</summary>
    List<(int Slot, int Words)> Slots()
    {
        var p = _doc.Program;
        var l = new List<(int, int)>();
        string key = _type == 'O' ? "O0" : "I1";
        int w0 = p.Data.TryGetValue(key, out var f) ? f.Words.Count : 0;
        // Logic 1.9.0: with no I1 / O0 data file in the project, slot 0 still has rows: the I/O configuration's
        // slot 0 words, or online the size of the PLC force table read.
        try { if (w0 == 0 && IoConfiguration.FromProgram(p).Slots.FirstOrDefault(x => x.Number == 0) is { } s0) w0 = _type == 'I' ? s0.InWords : s0.OutWords; }
        catch (InvalidDataException) { }
        if (Shown is { } snap && snap.Has(_type)) w0 = snap.Words(_type);   // online: the PLC force file size (ML1100 I 6, O 4)
        l.Add((0, w0));
        try
        {
            foreach (var s in IoConfiguration.FromProgram(p).Slots.Where(x => x.Number > 0))
            {
                int w = _type == 'I' ? s.InWords : s.OutWords;
                if (w > 0) l.Add((s.Number, w));
            }
        }
        catch (InvalidDataException) { }
        return l;
    }

    void Fill()
    {
        var p = _doc.Program;
        var headers = new List<string> { "Offset" };
        for (int b = 15; b >= 0; b--) headers.Add(b.ToString());
        var rows = new List<IReadOnlyList<string>>();
        _rowMap.Clear();
        var slots = Slots();
        foreach (var (slot, words) in slots)
            for (int w = 0; w < words; w++)
            {
                var row = new List<string> { $"{_type}:{slot}.{w}" };
                for (int b = 15; b >= 0; b--) row.Add(ForceTable.Cell(p, Shown, _type, slot, w, b).ToString());
                rows.Add(row);
                _rowMap.Add((slot, w));
            }
        _grid.Fill(headers, rows, (row, col) =>
        {
            if (row < 0 || col < 0 || row >= _rowMap.Count) return null;
            var (sl, w) = _rowMap[row];
            var a = $"{_type}:{sl}.{w}";
            string s = col == 0 ? a : $"{a}/{15 - (col - 1)}";
            try { return SlcFormat.ParseOperand(s).Text(); } catch (FormatException) { return s; }
        }, (row, col) => col > 0);
        _offlineNote = slots[0].Words == 0 ? $"{(_type == 'O' ? "O0" : "I1")} is not in this program" : "";
        _filledOnline = Online && Live is { Online: true };
        _filledFrom = PlcForceTable?.ReadAt ?? DateTime.MinValue;
    }

    async Task<bool> OnlineGate(string what)
    {
        if (!Online) return true;
        if (CanEngineer?.Invoke() != true) { await Ui.Message(this, what, what + " on the PLC " + DataTableEdit.OnlineWriteGate + "."); return false; }
        if (OnlineForceAction is { } a) await a(what); else await Ui.Message(this, what, ForceTable.OnlineNotBuilt);
        return false;
    }

    async void OnCommit(int row, int col, string text)
    {
        if (row < 0 || row >= _rowMap.Count || col <= 0) return;
        var (slot, word) = _rowMap[row];
        int bit = 15 - (col - 1);
        int words = Slots().FirstOrDefault(x => x.Slot == slot).Words;
        var err = ForceTable.Set(_doc.Program.Clone(), _type, slot, word, bit, text, words);
        if (err is not null) { await Ui.Message(this, Title ?? "Force Table", err); Fill(); return; }
        if (Online)
        {
            if (CanEngineer?.Invoke() != true) { await Ui.Message(this, "Install force", "Install force on the PLC " + DataTableEdit.OnlineWriteGate + "."); Fill(); return; }
            if (OnlineForce is not { } send || !await send(_type, slot, word, bit, text)) { Fill(); return; }
        }
        if (ForceTable.Cell(_doc.Program, _type, slot, word, bit).ToString() == text.Trim()) { Fill(); Refresh(); return; }
        _doc.Edit($"Force {_type}:{slot}.{word}/{bit} = {text.Trim()}", p => { var e = ForceTable.Set(p, _type, slot, word, bit, text, words); if (e is not null) throw new InvalidOperationException(e); });
    }

    async Task OnButton(string name)
    {
        if (name is "Enable" or "Disable")
        {
            // Greyed; nothing is sent (MicroLogix 1100/1400, as in RSLogix).
            return;
        }
        if (Online)
        {
            if (CanEngineer?.Invoke() != true) { await Ui.Message(this, name, name + " on the PLC " + DataTableEdit.OnlineWriteGate + "."); return; }
            if (OnlineRemoveAll is { } ra && await ra() && ForceTable.AnyInstalled(_doc.Program)) _doc.Edit("Remove All forces (online)", ForceTable.RemoveAll);
            return;
        }
        if (!ForceTable.AnyInstalled(_doc.Program)) { await Ui.Message(this, name, "There are no forces in the project's force tables."); return; }
        var go = await Ui.Ask(this, name, "Remove all forces from the project's I and O force tables?\n\nImportant: " + ForceTable.HelpWarning, "Remove All", "Cancel");
        if (go == "Remove All") _doc.Edit("Remove All forces", ForceTable.RemoveAll);
    }
}

/// <summary>Logic 1.7.6: the data table right mouse "Cross Reference" item (help 199684), shared by data file and S2 windows.</summary>
static class XrefMenu
{
    public static MenuItem Item(string? addr, Action<string>? open)
    {
        var item = new MenuItem { Header = CrossReference.DataTableMenuText };
        string? err = null;
        bool ok = addr is not null && open is not null && CrossReference.TryKey(addr, out _, out err);
        item.IsEnabled = ok;
        if (ok) { item.Click += (_, _) => open!(addr!); ToolTip.SetTip(item, CrossReference.TabName + " - " + addr); }
        else
        {
            ToolTip.SetTip(item, addr is null ? "Right-click an address cell." : open is null ? "Cross Reference opens from the Logic editor's data file windows." : (err ?? "Not a data table address."));
            ToolTip.SetShowOnDisabled(item, true);
        }
        return item;
    }
}
