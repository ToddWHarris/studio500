using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>
/// Tag Browser over the View project's PLC project file (.s5l), laid out like View Designer's Tag Browser:
/// folders on the left (the PLC project, then each data file, then elements that hold sub-elements or bits),
/// the selected folder's contents on the right (Address, Symbol, Description, Type), a search filter, and a
/// Selected Tag field at the bottom. OK binds the canonical SlcAddress text; a read binding also adds the row
/// to tags.json (writable false) so Validate passes. Addresses come only from the .s5l; nothing is invented.
/// See docs/address-browser.md.
/// </summary>
sealed class AddressBrowser : Window
{
    readonly EditableProject _project;
    readonly bool _forWrite;
    PlcProjectDb _db;
    readonly TextBox _search = new() { PlaceholderText = "Search address, symbol or description (all words must match)" };
    readonly CheckBox _documented = new() { Content = "Documented only", IsChecked = false };
    readonly TreeView _tree = new() { MinWidth = 220 };
    readonly ListBox _list = new();
    readonly TextBox _selected = new() { PlaceholderText = "Selected tag, or type an address (T4:38.PRE, B3:0/2, I:0/16)" };
    readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = DesignerUi.Muted };
    readonly TextBlock _err = new() { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _source = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    readonly TextBlock _count = new() { FontSize = 11, Foreground = DesignerUi.Muted };
    PlcAddressNode? _folder;
    bool _suppress;
    public const int MaxRows = 600;
    public string? SelectedAddress { get; private set; }

    public AddressBrowser(EditableProject project, PlcProjectDb db, string? current, bool forWrite)
    {
        DesignerUi.StyleWindow(this);
        _project = project; _db = db; _forWrite = forWrite;
        Title = "Tag Browser" + (forWrite ? " (write binding)" : "");
        Width = 1000; Height = 640; MinWidth = 760; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = DesignerUi.Surface;

        var refresh = DesignerUi.Btn("Refresh", (_, _) => Reload(), 90);
        var resync = DesignerUi.Btn("Re-sync...", async (_, _) => await ResyncDialog.Run(this, _project, _db), 110);
        var ok = DesignerUi.Btn("OK", (_, _) => TryAccept());
        var cancel = DesignerUi.Btn("Cancel", (_, _) => Close());

        var header = Row(new TextBlock { Text = "Address", FontWeight = FontWeight.SemiBold }, new TextBlock { Text = "Symbol", FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = "Description", FontWeight = FontWeight.SemiBold }, new TextBlock { Text = "Type", FontWeight = FontWeight.SemiBold });
        header.Margin = new Thickness(6, 0, 18, 2);

        var right = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top); right.Children.Add(header);
        DockPanel.SetDock(_count, Dock.Bottom); right.Children.Add(_count);
        right.Children.Add(new Border { BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1), Background = DesignerUi.Field, Child = _list });

        var left = new DockPanel { LastChildFill = true };
        var lh = new TextBlock { Text = "Folders", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 2) };
        DockPanel.SetDock(lh, Dock.Top); left.Children.Add(lh);
        left.Children.Add(new Border { BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1), Background = DesignerUi.Field, Child = _tree });

        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("260,6,*") };
        Grid.SetColumn(left, 0); split.Children.Add(left);
        var gs = new GridSplitter { Background = DesignerUi.Surface, ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(gs, 1); split.Children.Add(gs);
        Grid.SetColumn(right, 2); split.Children.Add(right);

        var searchRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 6) };
        _documented.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(_documented, Dock.Right); searchRow.Children.Add(_documented);
        searchRow.Children.Add(_search);

        var srcRow = new DockPanel { LastChildFill = true };
        var srcBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { refresh, resync } };
        DockPanel.SetDock(srcBtns, Dock.Right); srcRow.Children.Add(srcBtns);
        srcRow.Children.Add(_source);

        var selRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 6, 0, 0) };
        var selLbl = new TextBlock { Text = "Selected Tag:", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(selLbl, Dock.Left); selRow.Children.Add(selLbl);
        selRow.Children.Add(_selected);

        var bottom = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                selRow, _info, _err,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Children = { cancel, ok } }
            }
        };
        var root = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        DockPanel.SetDock(srcRow, Dock.Top); root.Children.Add(srcRow);
        DockPanel.SetDock(searchRow, Dock.Top); root.Children.Add(searchRow);
        DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        root.Children.Add(split);
        Content = root;

        _search.TextChanged += (_, _) => FillList();
        _documented.IsCheckedChanged += (_, _) => FillList();
        _tree.SelectionChanged += (_, _) =>
        {
            if (_suppress) return;
            if (_tree.SelectedItem is not TreeViewItem { Tag: PlcAddressNode n }) return;
            bool searching = (_search.Text ?? "").Trim().Length > 0;
            if (ReferenceEquals(n, _folder) && !searching) return;
            _folder = n;
            if (searching) _search.Text = "";   // clicking a folder leaves the search, like the View Designer folder pane
            else FillList();
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (_suppress || _list.SelectedItem is not ListBoxItem { Tag: PlcAddressNode n }) return;
            _suppress = true; _selected.Text = n.Address; _suppress = false;
            Describe(n);
        };
        _list.DoubleTapped += (_, _) =>
        {
            if (_list.SelectedItem is not ListBoxItem { Tag: PlcAddressNode n }) return;
            if (n.Children.Count > 0 && n.NotPickableReason is not null) { Reveal(n); return; }
            TryAccept();
        };
        _selected.TextChanged += (_, _) =>
        {
            if (_suppress) return;
            _err.Text = "";
            var n = _db.Find(_selected.Text ?? "");
            if (n is not null) Describe(n); else _info.Text = "";
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { TryAccept(); e.Handled = true; }
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };

        BuildTree();
        _selected.Text = current ?? "";
        if (!string.IsNullOrWhiteSpace(current) && _db.Find(current) is { } cur) Reveal(cur);
        else if (_tree.Items.Count > 0 && _tree.Items[0] is TreeViewItem top) { _tree.SelectedItem = top; _folder = (PlcAddressNode?)top.Tag; FillList(); }
    }

    internal PlcProjectDb Db => _db;
    internal TreeView Tree => _tree;
    internal ListBox List => _list;
    internal TextBox Search => _search;
    internal TextBox Selected => _selected;
    internal TextBlock Error => _err;

    static Grid Row(Control a, Control b, Control c, Control d)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("130,200,*,80") };
        Grid.SetColumn(a, 0); Grid.SetColumn(b, 1); Grid.SetColumn(c, 2); Grid.SetColumn(d, 3);
        foreach (var x in new[] { a, b, c, d }) { if (x is TextBlock t) { t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(0, 0, 8, 0); } g.Children.Add(x); }
        return g;
    }

    void SetSourceText()
    {
        var changed = PlcLink.ChangedSinceSync(_project, _db);
        _source.Text = $"PLC project: {Path.GetFileName(_db.Path)}  (Studio 500 Logic, sha256 {_db.Sha256[..12]})" +
            (string.IsNullOrEmpty(_project.Station.PlcProjectSynced) ? "  Not re-synced yet." : $"  Last re-sync {_project.Station.PlcProjectSynced}.") +
            (changed ? "  The PLC project changed since the last re-sync: click Re-sync." : "");
        _source.Foreground = changed ? DesignerUi.Danger : DesignerUi.Text;
    }

    void BuildTree()
    {
        SetSourceText();
        _tree.Items.Clear();
        var top = new TreeViewItem { Header = _db.ProjectName + " (offline, .s5l)", IsExpanded = true };
        foreach (var f in _db.Files.Where(f => f.Node.Browsable))
        {
            var fi = new TreeViewItem { Header = f.Title, Tag = f.Node };
            foreach (var c in f.Node.Children.Where(c => c.Children.Count > 0 && c.Browsable))
                fi.Items.Add(new TreeViewItem { Header = c.Address + (c.Symbol is { Length: > 0 } s ? "  " + s : c.Description is { Length: > 0 } d ? "  " + (d.Length > 30 ? d[..30] + "..." : d) : ""), Tag = c });
            top.Items.Add(fi);
        }
        if (PlcLinkOptions.ShowSpecialRows && _db.SpecialRows.Count > 0)
            top.Items.Add(new TreeViewItem { Header = $"Documentation only ({_db.SpecialRows.Count})", Tag = SpecialFolder() });
        _tree.Items.Add(top);
    }

    PlcAddressNode SpecialFolder()
    {
        var f = new PlcAddressNode { Address = "Documentation only", Kind = PlcNodeKind.File, FileKey = "-" };
        foreach (var r in _db.SpecialRows)
            f.Children.Add(new PlcAddressNode { Address = r.Address, Kind = PlcNodeKind.Special, FileKey = "-", Symbol = r.Symbol, Description = r.Description, InDataTable = false, Parent = f });
        return f;
    }

    /// <summary>Select the folder that holds n (and n in the list).</summary>
    internal void Reveal(PlcAddressNode n)
    {
        var folder = n.Children.Count > 0 ? n : n.Parent ?? n;
        foreach (var top in _tree.Items.OfType<TreeViewItem>())
            foreach (var fi in top.Items.OfType<TreeViewItem>())
            {
                if (ReferenceEquals(fi.Tag, folder)) { fi.IsExpanded = true; Select(fi, folder, n); return; }
                foreach (var ei in fi.Items.OfType<TreeViewItem>())
                    if (ReferenceEquals(ei.Tag, folder)) { fi.IsExpanded = true; Select(ei, folder, n); return; }
            }
    }

    void Select(TreeViewItem item, PlcAddressNode folder, PlcAddressNode n)
    {
        _suppress = true;
        _search.Text = "";
        _tree.SelectedItem = item;
        _suppress = false;
        _folder = folder;
        FillList();
        int idx = _list.Items.OfType<ListBoxItem>().ToList().FindIndex(li => ReferenceEquals(li.Tag, n));
        if (idx >= 0)
        {
            _list.SelectedIndex = idx;
            // The list may be re-laid out after the tree selection settles; select again then and scroll to it.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (idx < _list.ItemCount && _list.Items[idx] is ListBoxItem li && ReferenceEquals(li.Tag, n)) { _list.SelectedIndex = idx; _list.ScrollIntoView(idx); }
            }, Avalonia.Threading.DispatcherPriority.Background);
        }
        _suppress = true; _selected.Text = n.Address; _suppress = false;
        Describe(n);
    }

    internal void FillList()
    {
        var q = (_search.Text ?? "").Trim();
        bool docOnly = _documented.IsChecked == true;
        IEnumerable<PlcAddressNode> rows = q.Length > 0
            ? _db.Search(q, docOnly)
            : (_folder?.Children ?? []).Where(n => n.Browsable && (!docOnly || n.Documented || n.Children.Any(c => c.Documented && c.Browsable)));
        _list.Items.Clear();
        int total = 0;
        foreach (var n in rows)
        {
            total++;
            if (total > MaxRows) continue;
            _list.Items.Add(Item(n));
        }
        _count.Text = q.Length > 0
            ? (total > MaxRows ? $"{total} matches, first {MaxRows} shown. Refine the search." : $"{total} matches in {Path.GetFileName(_db.Path)}")
            : $"{Math.Min(total, MaxRows)} items in {_folder?.Address}" + (total > MaxRows ? $" (of {total})" : "");
    }

    ListBoxItem Item(PlcAddressNode n)
    {
        var why = _forWrite ? PlcLink.CheckPick(_project, n, true) : n.NotPickableReason;
        bool folder = n.Children.Count > 0 && n.NotPickableReason is not null;
        bool grey = why is not null && !folder;
        var addr = new TextBlock { Text = n.Address + (folder ? "  >" : ""), FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace") };
        var sym = new TextBlock { Text = n.Symbol ?? "" };
        var desc = new TextBlock { Text = n.DisplayDescription + (n.InDataTable ? "" : "  (documented only)"), FontStyle = n.DescriptionInherited ? FontStyle.Italic : FontStyle.Normal };
        var typ = new TextBlock { Text = n.DataType };
        var g = Row(addr, sym, desc, typ);
        foreach (var t in new[] { addr, sym, desc, typ }) t.Foreground = grey ? DesignerUi.Muted : DesignerUi.Text;
        if (grey) g.Opacity = 0.6;
        var li = new ListBoxItem { Content = g, Tag = n, Padding = new Thickness(6, 2) };
        ToolTip.SetTip(li, why ?? (n.EasAddress is { } ea && ea != n.Address ? ".EAS: " + ea : null));
        return li;
    }

    void Describe(PlcAddressNode n)
    {
        var why = PlcLink.CheckPick(_project, n, _forWrite);
        var lines = new List<string>();
        lines.Add($"{n.Address}  {n.DataType}" + (n.Symbol is { Length: > 0 } s ? "  " + s : "") + (n.EasAddress is { } ea && ea != n.Address ? $"  (.EAS {ea})" : ""));
        if (n.DisplayDescription.Length > 0) lines.Add(n.DisplayDescription + (n.DescriptionInherited ? "  (from " + n.Parent!.Address + ")" : ""));
        if (_project.Tags.FirstOrDefault(t => Same(t.Address, n.Address)) is { } td)
            lines.Add($"In tags.json: {td.Name}, writable {(td.Writable ? "yes" : "no")}, min role {td.MinRole}" + (td.PlcSync is { } ps ? ", re-sync: " + ps : ""));
        else if (why is null) lines.Add("Not in tags.json yet: OK adds it (read-only, role 1).");
        _info.Text = string.Join("\n", lines);
        _err.Text = why ?? "";
    }

    static bool Same(string a, string b) { try { return SlcAddress.Parse(a).Canonical == SlcAddress.Parse(b).Canonical; } catch { return false; } }

    void Reload()
    {
        try { _db = PlcLink.Load(_db.Path); }
        catch (Exception ex) { _err.Text = "Cannot read the PLC project file: " + ex.Message; return; }
        var keep = _folder?.Address;
        BuildTree();
        if (keep is not null && _db.Find(keep) is { } f) Reveal(f); else FillList();
    }

    internal bool TryAccept()
    {
        _err.Text = "";
        var typed = (_selected.Text ?? "").Trim();
        if (typed.Length == 0) { _err.Text = "Select a tag or type an address."; return false; }
        PlcAddressNode? n;
        try
        {
            var a = SlcAddress.Parse(typed);
            n = _db.Find(a.Canonical);
        }
        catch (Exception ex)
        {
            n = null;
            if (System.Text.RegularExpressions.Regex.IsMatch(typed, @"^[A-Za-z]+\d*:\d+\.\d+$") && !typed.StartsWith("I", StringComparison.OrdinalIgnoreCase) && !typed.StartsWith("O", StringComparison.OrdinalIgnoreCase))
            { _err.Text = "Bit addresses use a slash: B3:0/0 (word 0, bit 0)."; return false; }
            _err.Text = ex.Message; return false;
        }
        if (n is null) { _err.Text = $"{typed.ToUpperInvariant()} is not in the PLC project {Path.GetFileName(_db.Path)}. Addresses come only from the .s5l."; return false; }
        if (PlcLink.CheckPick(_project, n, _forWrite) is string why) { _err.Text = why; Describe(n); _err.Text = why; return false; }
        if (!_forWrite) PlcLink.EnsureTag(_project, _db, n);
        SelectedAddress = n.Address;
        Close();
        return true;
    }

    public static async Task<string?> Pick(Window owner, EditableProject project, PlcProjectDb db, string? current, bool forWrite)
    {
        var w = new AddressBrowser(project, db, current, forWrite);
        if (owner.IsVisible) await w.ShowDialog(owner); else w.Show();
        return w.SelectedAddress;
    }
}

/// <summary>Re-sync tags.json with the PLC project file and show what changed (missing rows are flagged, never deleted by default).</summary>
static class ResyncDialog
{
    public static async Task<PlcSyncReport?> Run(Window owner, EditableProject p, PlcProjectDb? db = null)
    {
        if (db is null)
        {
            db = PlcLink.TryLoad(p, out var err);
            if (db is null) { await DesignerUi.Alert(owner, "Re-sync", err ?? "Cannot read the PLC project file."); return null; }
        }
        var rep = PlcLink.Resync(p, db, PlcLinkOptions.ResyncDeletesMissing);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Path.GetFileName(db.Path) + ": " + rep.Summary);
        foreach (var m in rep.Missing)
            sb.AppendLine($"MISSING {m.Address}: {m.What}" + (m.BoundBy is { Count: > 0 } b ? "; bound by " + string.Join(", ", b.Take(4)) + (b.Count > 4 ? $" and {b.Count - 4} more" : "") : "; not bound"));
        foreach (var d in rep.Deleted) sb.AppendLine($"DELETED {d.Address}: {d.What} (not bound)");
        foreach (var u in rep.Updated) sb.AppendLine($"UPDATED {u.Address} {u.What}: \"{u.Old}\" -> \"{u.New}\"");
        if (rep.Missing.Count > 0) sb.AppendLine("Missing rows are kept and flagged (plcSync \"missing\") so bound objects still load. Fix or rebind them, then Re-sync again.");
        var w = CreateWindow(sb.ToString());
        if (owner.IsVisible) await w.ShowDialog(owner); else w.Show();
        return rep;
    }

    /// <summary>The Re-sync report window, styled with designer chrome so report text and Close meet WCAG AA 4.5:1.</summary>
    internal static Window CreateWindow(string reportText)
    {
        var w = new Window
        {
            Title = "Re-sync with PLC project", Width = 720, Height = 460, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        DesignerUi.StyleWindow(w);
        var close = DesignerUi.Btn("Close", (_, _) => w.Close());
        var body = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { close } };
        DockPanel.SetDock(btns, Dock.Bottom); body.Children.Add(btns);
        body.Children.Add(new TextBox
        {
            Text = reportText, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace"), FontSize = 12,
            Background = DesignerUi.Field, Foreground = DesignerUi.FieldText, BorderBrush = DesignerUi.Outline, CaretBrush = DesignerUi.Text
        });
        w.Content = body;
        return w;
    }
}
