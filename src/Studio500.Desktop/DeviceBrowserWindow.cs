// Copyright (c) Bartlow Enterprises. All rights reserved.
// Device Browser (network browse) (LINX-GR002B-EN-P Ch. 3: control bar with Autobrowse and Refresh, tree control left, list
// control right, red X for a device recognized before that does not answer now, Remove to clear it).
// Two driver types (NetworkBrowse): an EtherNet/IP Driver browses its chosen interface and subnet by List Identity
// (UDP), and probes its saved stations by unicast List Identity (TCP); an Ethernet devices driver probes each listed
// Host Name by unicast List Identity (TCP), then Register Session. Excluded addresses are never contacted.
// Autobrowse is off by default here (RSLinx defaults it on); Refresh runs one discovery cycle.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core.Plc;

namespace Studio500.Desktop;

public sealed class DeviceBrowserWindow : Window
{
    readonly string _path;
    readonly PlcConnectionFile _file;
    readonly TreeView _tree = new();
    readonly ListBox _list = new() { MinHeight = 200, FontFamily = Ui.Mono };
    readonly CheckBox _auto = new() { Content = "Autobrowse", IsChecked = false };
    readonly Button _refresh = new() { Content = "Refresh", MinWidth = 90 };
    readonly TextBlock _status = new() { Text = "Ready. Click Refresh to browse once.", TextWrapping = TextWrapping.Wrap };
    // Retest #36-#40 (25 Nov 2026): say what Autobrowse does and which driver the list shows.
    readonly TextBlock _autoNote = new() { Text = AutobrowseOffText, VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.MutedBrush };
    readonly TextBlock _listTitle = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
    string? _selectedDriverId;
    readonly Dictionary<string, List<BrowseRow>> _rows = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly Action? _changed;
    List<BrowseRow> _listRows = new();
    bool _busy;

    public const string WindowTitle = "Device Browser";
    public const string AutobrowseOffText = "Autobrowse is off: Refresh browses once.";
    public const string AutobrowseOnText = "Autobrowse is on: browses every 5 s (Refresh is greyed out).";
    public static string ListTitleText(PlcDriver d) => "Devices on " + d.Name + " (" + d.Type + ")";
    public const string RemoveText = "Remove";
    public const string UseText = "Use as target";

    public DeviceBrowserWindow(string? path = null, Action? changed = null)
    {
        _path = path ?? PlcConnectionStore.ResolvePath();
        _file = PlcConnectionStore.LoadOrSeed(_path);
        _changed = changed;
        Title = WindowTitle;
        Width = 1400;
        Height = 600;
        MinWidth = 900;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = Build();
        Closed += (_, _) => _timer.Stop();
        // Start on the driver that holds the current target (for station A that is AB_ETH-1), so its devices show on the right.
        _selectedDriverId = _file.Drivers.FirstOrDefault(d => d.Stations.Any(st => st.Id == _file.SelectedId))?.Id;
        _timer.Tick += async (_, _) => await RefreshAll(auto: true);
        FillTree();
        FillList(SelectedDriver());
    }

    Control Build()
    {
        var intro = new TextBlock
        {
            Text = "Device Browser shows each configured driver on the left. Click a driver to list its devices on the right. EtherNet/IP Driver: its saved stations are asked directly, and a subnet browse runs only when an interface is chosen (Configure Drivers..., select the driver, Configure..., Interface). Ethernet devices: each listed Host Name is asked directly. Excluded addresses are never contacted. Browsing only reads identity; it never writes.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6)
        };
        _refresh.Click += async (_, _) => await RefreshAll(auto: false);
        _auto.IsCheckedChanged += async (_, _) =>
        {
            bool on = _auto.IsChecked == true;
            _refresh.IsEnabled = !on;
            _autoNote.Text = on ? AutobrowseOnText : AutobrowseOffText;
            if (on) { _timer.Start(); await RefreshAll(auto: true); } else _timer.Stop();
        };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 0, 0, 8) };
        bar.Children.Add(_auto);
        bar.Children.Add(_refresh);
        ToolTip.SetTip(_auto, "Checked: browse every 5 seconds. Unchecked: Refresh browses once. Off each time this window opens.");
        var cfg = new Button { Content = "Configure Drivers...", MinWidth = 140 };
        cfg.Click += async (_, _) =>
        {
            var w = new ConfigureDriversWindow(_path, () => { ReloadFile(); FillTree(); FillList(SelectedDriver()); _changed?.Invoke(); });
            if (IsVisible) await w.ShowDialog(this); else w.Show();
            ReloadFile(); FillTree(); FillList(SelectedDriver());
        };
        bar.Children.Add(cfg);
        bar.Children.Add(_autoNote);

        var listHead = new TextBlock
        {
            Text = string.Join("  ", NetworkBrowse.Head.Select(h => h.Text.PadRight(h.Width))),
            FontFamily = Ui.Mono, Margin = new Thickness(0, 0, 0, 2)
        };
        _tree.MinWidth = 300;
        _tree.SelectionChanged += (_, _) =>
        {
            if (_filling) return;
            var d = SelectedDriver();
            _selectedDriverId = d?.Id;
            FillList(d);
        };
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("420,8,*"), MinHeight = 280 };
        split.Children.Add(_tree);
        var splitter = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Background = StudioUi.LineBrush };
        Grid.SetColumn(splitter, 1);
        var right = new DockPanel();
        DockPanel.SetDock(_listTitle, Dock.Top);
        right.Children.Add(_listTitle);
        DockPanel.SetDock(listHead, Dock.Top);
        right.Children.Add(listHead);
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = _list };
        right.Children.Add(scroll);
        Grid.SetColumn(right, 2);
        split.Children.Add(splitter);
        split.Children.Add(right);

        var menu = new ContextMenu();
        var miRemove = new MenuItem { Header = RemoveText };
        miRemove.Click += (_, _) => RemoveSelected();
        menu.Items.Add(miRemove);
        _list.ContextMenu = menu;

        var use = new Button { Content = UseText, MinWidth = 110 };
        var test = new Button { Content = "Test Connection", MinWidth = 120 };
        var remove = new Button { Content = RemoveText, MinWidth = 80 };
        var close = new Button { Content = "Close", MinWidth = 80, IsCancel = true };
        use.Click += async (_, _) => await UseSelected();
        test.Click += async (_, _) => await TestSelected();
        remove.Click += (_, _) => RemoveSelected();
        close.Click += (_, _) => Close();
        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        btns.Children.Add(use); btns.Children.Add(test); btns.Children.Add(remove); btns.Children.Add(close);
        DockPanel.SetDock(btns, Dock.Right);
        bottom.Children.Add(btns);
        bottom.Children.Add(_status);

        var stack = new DockPanel { Margin = new Thickness(16) };
        var top = new StackPanel();
        top.Children.Add(intro);
        top.Children.Add(bar);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        stack.Children.Add(top);
        stack.Children.Add(bottom);
        stack.Children.Add(split);
        return stack;
    }

    void ReloadFile()
    {
        var fresh = PlcConnectionStore.LoadOrSeed(_path);
        _file.Drivers = fresh.Drivers;
        _file.SelectedId = fresh.SelectedId;
        _file.BrowseExclude = fresh.BrowseExclude;
    }

    /// <summary>Rows shown under a driver: browse results, plus saved stations not browsed yet.</summary>
    List<BrowseRow> RowsOf(PlcDriver d)
    {
        var shown = _rows.TryGetValue(d.Id, out var r) ? r.ToList() : new List<BrowseRow>();
        foreach (var s in d.Stations)
        {
            int port = s.Port <= 0 ? EnipPcccClient.DefaultPort : s.Port;
            if (shown.Any(x => x.Address == s.Ip && x.Port == port)) continue;
            shown.Add(NetworkBrowse.IsExcluded(_file, s.Ip)
                ? new BrowseRow(d.Name, s.Ip, port, BrowseState.Excluded, "", null, null, null, null, null, null, null, "On the Exclude List.")
                : new BrowseRow(d.Name, s.Ip, port, BrowseState.NotBrowsed, "", null, null, null, null, null, null, null, NetworkBrowse.NotBrowsedText));
        }
        return shown;
    }

    bool _filling;

    void FillTree()
    {
        _filling = true;
        var root = new List<TreeViewItem>();
        foreach (var d in _file.Drivers)
        {
            var label = d.Name + ", " + d.Type;
            if (d.Type == PlcDriver.EtherNetIp && d.Browse?.InterfaceAddress is not { Length: > 0 }) label += " (browse off)";
            var node = new TreeViewItem { Header = TreeLabel(label), Tag = d, IsExpanded = true };
            foreach (var r in RowsOf(d))
                node.Items.Add(new TreeViewItem { Header = TreeLabel(RowHeader(r)), Tag = r });
            root.Add(node);
        }
        _tree.ItemsSource = root;
        // Keep the driver the user picked (or the one holding the target) selected across Refresh and Use as target.
        var keep = root.FirstOrDefault(n => n.Tag is PlcDriver d && d.Id == _selectedDriverId) ?? root.FirstOrDefault();
        if (keep is not null) _tree.SelectedItem = keep;
        _selectedDriverId = (keep?.Tag as PlcDriver)?.Id;
        _filling = false;
    }

    static Control TreeLabel(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.NoWrap, Foreground = StudioUi.TextBrush };

    string RowHeader(BrowseRow r)
    {
        var st = PlcConnectionStore.AllStations(_file).FirstOrDefault(s => s.Ip == r.Address && (s.Port <= 0 ? 44818 : s.Port) == r.Port);
        var mark = r.RedX ? "X  " : "";
        var name = r.ProductName ?? st?.Name ?? (r.State == BrowseState.Excluded ? "Excluded" : r.State == BrowseState.Responding ? "EtherNet/IP device (identity not reported)" : "");
        var tgt = st is not null && _file.SelectedId == st.Id ? "  *" : "";
        return mark + r.Address + (r.Port == 44818 ? "" : ":" + r.Port) + (name.Length > 0 ? ", " + name : "") + tgt;
    }

    PlcDriver? SelectedDriver()
    {
        if (_tree.SelectedItem is TreeViewItem { Tag: PlcDriver d }) return d;
        if (_tree.SelectedItem is TreeViewItem { Tag: BrowseRow r }) return _file.Drivers.FirstOrDefault(d => d.Name == r.DriverName);
        return _file.Drivers.FirstOrDefault(d => d.Id == _selectedDriverId) ?? _file.Drivers.FirstOrDefault();
    }

    BrowseRow? SelectedRow()
    {
        if (_tree.SelectedItem is TreeViewItem { Tag: BrowseRow r }) return r;
        int i = _list.SelectedIndex;
        return i >= 0 && i < _listRows.Count ? _listRows[i] : null;
    }

    void FillList(PlcDriver? driver)
    {
        _listRows = driver is null ? new() : RowsOf(driver);
        _listTitle.Text = driver is null ? "" : ListTitleText(driver);
        _list.ItemsSource = _listRows.Select(r => string.Join("  ", NetworkBrowse.Cells(r).Select((c, i) => c.PadRight(NetworkBrowse.Head[i].Width)))).ToList();
    }

    async Task RefreshAll(bool auto)
    {
        if (_busy) return;
        _busy = true;
        _status.Text = (auto ? "Autobrowse" : "Refresh") + ": browsing...";
        var notes = new List<string>();
        try
        {
            var ex = NetworkBrowse.ExcludeFilter(_file.BrowseExclude);
            var ifaces = NetworkBrowse.LocalIPv4Interfaces();
            foreach (var d in _file.Drivers.ToList())
            {
                var cycle = new List<BrowseRow>();
                if (d.Type == PlcDriver.EtherNetIp)
                {
                    var plan = NetworkBrowse.PlanAutoBrowse(d, ifaces, out var why);
                    if (plan is null) notes.Add(d.Name + ": " + why);
                    else
                    {
                        var res = await NetworkBrowse.AutoBrowseAsync(d.Name, plan, ex);
                        cycle.AddRange(res.Rows);
                        notes.Add(d.Name + ": List Identity on " + plan.Subnet + ", " + res.Rows.Count + " found" + (res.Dropped > 0 ? ", " + res.Dropped + " excluded reply(s) dropped" : "") + (res.Error is null ? "" : " (" + res.Error + ")"));
                    }
                }
                var hosts = await NetworkBrowse.BrowseHostListAsync(d, ex);
                foreach (var h in hosts) if (!cycle.Any(c => c.Key == h.Key)) cycle.Add(h);
                if (d.Type == PlcDriver.EthernetDevices) notes.Add(d.Name + ": " + hosts.Count(h => h.State == BrowseState.Responding) + " of " + hosts.Count + " host(s) responding");
                _rows[d.Id] = NetworkBrowse.MergeCycle(_rows.TryGetValue(d.Id, out var old) ? old : new(), cycle);
            }
        }
        finally { _busy = false; }
        FillTree();
        FillList(SelectedDriver());
        _status.Text = string.Join("   ", notes);
    }

    void RemoveSelected()
    {
        var r = SelectedRow();
        if (r is null) return;
        var d = _file.Drivers.FirstOrDefault(x => x.Name == r.DriverName);
        if (d is null || !_rows.TryGetValue(d.Id, out var list)) return;
        list.RemoveAll(x => x.Key == r.Key);
        FillTree(); FillList(d);
        _status.Text = "Removed " + r.Address + " from the Device Browser display. Saved stations stay in Configure Drivers.";
    }

    async Task TestSelected()
    {
        var r = SelectedRow();
        var s = r is null ? null : PlcConnectionStore.AllStations(_file).FirstOrDefault(x => x.Ip == r.Address);
        if (s is null) { await Ui.Message(this, "Test Connection", "Select a saved station first (Use as target saves a found device)."); return; }
        if (NetworkBrowse.IsExcluded(_file, s.Ip)) { await Ui.Message(this, "Test Connection", s.Name + "\n\n" + PlcContactGuard.RefusalText(s.Ip.Trim())); return; }
        _status.Text = "Testing " + s.Ip + ":" + s.Port + " (read-only 0xA2 S2:1)...";
        var t = await Task.Run(() => PlcConnectionStore.TestConnection(s));
        await Ui.Message(this, "Test Connection", s.Name + "\n" + s.Ip + ":" + s.Port + "\n\n" + t.Text);
    }

    async Task UseSelected()
    {
        var r = SelectedRow();
        if (r is null) return;
        if (r.State == BrowseState.Excluded || NetworkBrowse.IsExcluded(_file, r.Address)) { await Ui.Message(this, UseText, PlcContactGuard.RefusalText(r.Address)); return; }
        var d = _file.Drivers.FirstOrDefault(x => x.Name == r.DriverName) ?? _file.Drivers.First();
        var s = PlcConnectionStore.AllStations(_file).FirstOrDefault(x => x.Ip == r.Address && (x.Port <= 0 ? 44818 : x.Port) == r.Port);
        if (s is null)
        {
            var choice = await Ui.Ask(this, UseText,
                "Save " + r.Address + (r.ProductName is null ? "" : " (" + r.ProductName + ")") + " as a station on " + d.Name + " and make it the target? New stations are read-only.",
                "Save", "Cancel");
            if (choice != "Save") return;
            var cat = NetworkBrowse.CatalogFor(r.Vendor, r.DeviceType, r.ProductCode) ?? PlcIdentityProbe.ParseProductName(r.ProductName).Catalog;
            s = new PlcStation
            {
                Id = PlcConnectionStore.NewStationId(),
                Name = (r.ProductName ?? "EtherNet/IP device") + " " + r.Address,
                Ip = r.Address,
                Port = r.Port,
                ProcessorType = cat is not null && cat.StartsWith("1766", StringComparison.Ordinal) ? "ML1400" : "ML1100",
                Notes = "Saved from Device Browser (" + r.Source + "). No tag map yet.",
            };
            d.Stations.Add(s);
        }
        PlcConnectionStore.Select(_file, s.Id);
        try { PlcConnectionStore.Save(_file, _path); } catch { }
        FillTree(); FillList(d);
        _status.Text = "Current target: " + s.Name + "  (" + s.Ip + ":" + s.Port + "). " + PlcConnectionStore.WritePolicyText(s);
        _changed?.Invoke();
    }
}
