// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLinx Classic-style Communications > Configure Drivers, plus the EtherNet/IP
// driver Configuration dialog (station/IP list). Names follow LINX-GR002B-EN-P
// (Communications > Configure Drivers, Available Driver Types, Add New, Configure,
// Configured Drivers). Stations are entered by IP; this window does not invent devices.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Plc;

namespace Studio500.Desktop;

public sealed class ConfigureDriversWindow : Window
{
    readonly string _path;
    readonly PlcConnectionFile _file;
    readonly ListBox _available = new() { MinHeight = 80 };
    readonly ListBox _configured = new() { MinHeight = 120 };
    readonly Action? _changed;

    public ConfigureDriversWindow(string? path = null, Action? changed = null)
    {
        _path = path ?? PlcConnectionStore.ResolvePath();
        _file = PlcConnectionStore.LoadOrSeed(_path);
        _changed = changed;
        Title = "Configure Drivers";
        Width = 640;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = Build();
        Reload();
    }

    Control Build()
    {
        var intro = new TextBlock
        {
            Text = "Add, edit, or delete drivers. Two driver types, as in RSLinx Classic: EtherNet/IP Driver browses one chosen interface and subnet by List Identity (no interface is chosen by default, so it does not browse until you pick one). Ethernet devices lists hosts by IP (station mapping, Host Name) and reaches each one directly, across routers. Addresses on the Exclude List are never contacted.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        var availLabel = new TextBlock { Text = "Available Driver Types:", FontWeight = FontWeight.SemiBold };
        _available.ItemsSource = PlcDriver.Types;
        _available.SelectedIndex = 0;
        var add = new Button { Content = "Add New", MinWidth = 100 };
        add.Click += async (_, _) => await AddNew();
        var availRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(add, Dock.Right);
        add.Margin = new Thickness(8, 0, 0, 0);
        availRow.Children.Add(add);
        availRow.Children.Add(_available);

        var confLabel = new TextBlock { Text = "Configured Drivers:", FontWeight = FontWeight.SemiBold };
        var configure = new Button { Content = "Configure...", MinWidth = 100 };
        var delete = new Button { Content = "Delete", MinWidth = 100 };
        var exclude = new Button { Content = "Exclude List...", MinWidth = 100 };
        configure.Click += async (_, _) => await ConfigureSelected();
        delete.Click += async (_, _) => await DeleteSelected();
        exclude.Click += async (_, _) => { await ExcludeListWindow.Show(this, _file); Persist(); };
        var confBtns = new StackPanel { Orientation = Orientation.Vertical, Spacing = 6, Margin = new Thickness(8, 0, 0, 0) };
        confBtns.Children.Add(configure);
        confBtns.Children.Add(delete);
        confBtns.Children.Add(exclude);
        var confRow = new DockPanel();
        DockPanel.SetDock(confBtns, Dock.Right);
        confRow.Children.Add(confBtns);
        confRow.Children.Add(_configured);

        var close = new Button { Content = "Close", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true };
        close.Click += (_, _) => Close();

        var stack = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
        stack.Children.Add(intro);
        stack.Children.Add(availLabel);
        stack.Children.Add(availRow);
        stack.Children.Add(confLabel);
        stack.Children.Add(confRow);
        stack.Children.Add(new TextBlock
        {
            Text = "Store: " + _path + "  (local JSON, not OneDrive)",
            Foreground = StudioUi.MutedBrush,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 8)
        });
        stack.Children.Add(close);
        _configured.DoubleTapped += async (_, _) => await ConfigureSelected();
        return stack;
    }

    void Reload()
    {
        _configured.ItemsSource = _file.Drivers.Select(DriverLine).ToList();
        if (_file.Drivers.Count > 0 && _configured.SelectedIndex < 0) _configured.SelectedIndex = 0;
    }

    /// <summary>One Configured Drivers line: name, type and a short state.</summary>
    public static string DriverLine(PlcDriver d) =>
        d.Name + "   [" + d.Type + ", " + d.Stations.Count + (d.Type == PlcDriver.EthernetDevices ? " host(s)" : " station(s)")
        + (d.Type == PlcDriver.EtherNetIp
            ? (d.Browse is { InterfaceAddress: { Length: > 0 } a } b ? ", browse " + (b.LoopbackTest ? "loopback test 127.0.0.1:" + b.Port : a + "/" + b.PrefixLength) : ", browse off")
            : "")
        + "]";

    PlcDriver? SelectedDriver()
    {
        int i = _configured.SelectedIndex;
        return i >= 0 && i < _file.Drivers.Count ? _file.Drivers[i] : null;
    }

    async Task AddNew()
    {
        var type = _available.SelectedItem as string ?? PlcDriver.EtherNetIp;
        if (!PlcDriver.Types.Contains(type))
        {
            await Ui.Message(this, "Add New RSLinx Classic Driver", "Only the EtherNet/IP Driver and Ethernet devices are implemented. Other RSLinx driver types are not invented here.");
            return;
        }
        var box = new TextBox { Text = NetworkBrowse.NextDriverName(_file, type), Width = 240, MaxLength = PlcDriver.MaxNameLength };
        var note = new TextBlock { Text = "Enter a name for the selected driver (15 characters at maximum).", TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        bar.Children.Add(ok); bar.Children.Add(cancel);
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(note); body.Children.Add(Ui.LabeledRow("Name", box));
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(bar, Dock.Bottom);
        panel.Children.Add(bar); panel.Children.Add(body);
        var w = new Window
        {
            Title = "Add New RSLinx Classic Driver",
            Width = 420, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false, Content = panel
        };
        bool go = false;
        cancel.Click += (_, _) => w.Close();
        ok.Click += (_, _) =>
        {
            var why = PlcConnectionStore.ValidateDriverName(box.Text);
            if (why is null && _file.Drivers.Any(x => string.Equals(x.Name, box.Text!.Trim(), StringComparison.OrdinalIgnoreCase)))
                why = "A driver with that name already exists.";
            if (why is not null) { _ = Ui.Message(w, "Add New", why); return; }
            go = true; w.Close();
        };
        await w.ShowDialog(this);
        if (!go) return;
        var d = new PlcDriver { Id = PlcConnectionStore.NewDriverId(), Name = box.Text!.Trim(), Type = type };
        _file.Drivers.Add(d);
        Persist();
        Reload();
        _configured.SelectedIndex = _file.Drivers.Count - 1;
        await ConfigureSelected();
    }

    async Task ConfigureSelected()
    {
        var d = SelectedDriver();
        if (d is null) { await Ui.Message(this, "Configure Drivers", "Select a driver in the Configured Drivers list."); return; }
        var cfg = new EtherNetIpDriverConfigWindow(_file, d, _path);
        if (IsVisible) await cfg.ShowDialog(this); else cfg.Show();
        Persist();
        Reload();
        _changed?.Invoke();
    }

    async Task DeleteSelected()
    {
        var d = SelectedDriver();
        if (d is null) return;
        var choice = await Ui.Ask(this, "Delete driver",
            "Delete driver '" + d.Name + "' and its " + d.Stations.Count + " station(s)? This does not write to any PLC.",
            "Delete", "Cancel");
        if (choice != "Delete") return;
        var ids = d.Stations.Select(s => s.Id).ToHashSet();
        _file.Drivers.Remove(d);
        if (_file.SelectedId is string sel && ids.Contains(sel))
            _file.SelectedId = PlcConnectionStore.FirstStation(_file)?.Id;
        Persist();
        Reload();
        _changed?.Invoke();
    }

    void Persist()
    {
        try { PlcConnectionStore.Save(_file, _path); }
        catch (Exception ex) { _ = Ui.Message(this, "Save failed", ex.Message); }
    }
}

/// <summary>Configuration dialog for an EtherNet/IP driver: the station/IP list (LINX-GR002B-EN-P driver configuration step).</summary>
public sealed class EtherNetIpDriverConfigWindow : Window
{
    readonly PlcConnectionFile _file;
    readonly PlcDriver _driver;
    readonly string _path;
    readonly ListBox _list = new() { MinHeight = 220 };
    readonly TextBlock _detail = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    readonly bool _hosts;
    readonly ComboBox _iface = new() { MinWidth = 420 };
    readonly TextBlock _subnet = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 44818, Width = 140, FormatString = "0" };
    readonly CheckBox _loop = new() { Content = "Loopback test mode (emulator)" };
    readonly TextBlock _browseNote = new() { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush };
    List<LocalInterface> _ifaces = new();

    /// <summary>Interface picker first entry. Selected by default: browse stays off until an interface is chosen.</summary>
    public const string NoInterface = "(none selected: browse is off)";

    public EtherNetIpDriverConfigWindow(PlcConnectionFile file, PlcDriver driver, string path)
    {
        _file = file;
        _driver = driver;
        _path = path;
        _hosts = driver.Type == PlcDriver.EthernetDevices;
        Title = (_hosts ? "Ethernet devices Configuration - " : "EtherNet/IP Driver Configuration - ") + driver.Name;
        Width = 760;
        Height = _hosts ? 520 : 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = Build();
        Reload();
    }

    Control Build()
    {
        var intro = new TextBlock
        {
            Text = _hosts
                ? "Station mapping for this Ethernet devices driver. Add each device by Host Name (an IP address; port 44818 by default). Device Browser reaches each listed host directly by a unicast List Identity (TCP), then Register Session, so it works across routers. Hosts on the Exclude List are never contacted. New stations are read-only; bench write approval applies only to addresses on the PLC write allowlist (plc-access.json)."
                : "Browse: choose the interface this driver browses. Device Browser sends one EtherNet/IP List Identity to that interface's subnet only, listening on the interface address (never 0.0.0.0). No interface is chosen by default. Loopback test mode browses the emulator on 127.0.0.1 only. Stations: saved targets by IP (Test Connection is a read-only PCCC 0xA2 of S2:1). New stations are read-only; bench write approval applies only to addresses on the PLC write allowlist (plc-access.json).",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        var add = new Button { Content = _hosts ? "Add Host..." : "Add Station...", MinWidth = 110 };
        var edit = new Button { Content = "Edit...", MinWidth = 80 };
        var dup = new Button { Content = "Duplicate", MinWidth = 90 };
        var del = new Button { Content = "Delete", MinWidth = 80 };
        var test = new Button { Content = "Test Connection", MinWidth = 120 };
        var use = new Button { Content = "Use as target", MinWidth = 110 };
        add.Click += async (_, _) => await Add();
        edit.Click += async (_, _) => await Edit();
        dup.Click += (_, _) => Dup();
        del.Click += async (_, _) => await Del();
        test.Click += async (_, _) => await Test();
        use.Click += (_, _) => UseTarget();
        var btns = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var b in new[] { add, edit, dup, del, test, use }) { b.Margin = new Thickness(0, 0, 8, 4); btns.Children.Add(b); }
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true };
        ok.Click += async (_, _) =>
        {
            if (!_hosts && SaveBrowse() is string why) { await Ui.Message(this, "Browse", why); return; }
            Persist(); Close();
        };
        // the owner window X with changed browse fields or station rows asks Save / Don't Save / Cancel (Save = OK).
        string fileAtOpen = System.Text.Json.JsonSerializer.Serialize(_file, Studio500.Core.Config.ConfigStore.JsonOptions);
        UnsavedGuard.ForForm(this, ok, _hosts ? "the Host Name stations" : "the EtherNet/IP driver settings",
            () => System.Text.Json.JsonSerializer.Serialize(_file, Studio500.Core.Config.ConfigStore.JsonOptions) != fileAtOpen);
        _list.SelectionChanged += (_, _) => ShowDetail();
        _list.DoubleTapped += async (_, _) => await Edit();
        var stack = new StackPanel { Margin = new Thickness(16), Spacing = 4 };
        stack.Children.Add(intro);
        if (!_hosts) stack.Children.Add(BuildBrowsePanel());
        stack.Children.Add(new TextBlock { Text = _hosts ? "Station mapping (Host Name):" : "Stations:", FontWeight = FontWeight.SemiBold });
        stack.Children.Add(_list);
        stack.Children.Add(btns);
        stack.Children.Add(_detail);
        stack.Children.Add(ok);
        return stack;
    }

    Control BuildBrowsePanel()
    {
        _ifaces = NetworkBrowse.LocalIPv4Interfaces();
        var items = new List<string> { NoInterface };
        items.AddRange(_ifaces.Select(i => i.Display));
        _iface.ItemsSource = items;
        var b = _driver.Browse;
        int sel = 0;
        if (b?.InterfaceAddress is string a && a.Length > 0)
        {
            int i = _ifaces.FindIndex(x => x.Address == a);
            if (i >= 0) sel = i + 1;
            else _browseNote.Text = "Saved interface " + a + " is not on this computer now. Browse is off until you choose one.";
        }
        _iface.SelectedIndex = sel;
        _port.Value = b?.Port is int p and > 0 ? p : 44818;
        _loop.IsChecked = b?.LoopbackTest == true;
        _iface.SelectionChanged += (_, _) => ShowSubnet();
        _loop.IsCheckedChanged += (_, _) => ShowSubnet();
        ShowSubnet();
        var exclude = new Button { Content = "Exclude List...", MinWidth = 110 };
        exclude.Click += async (_, _) => await ExcludeListWindow.Show(this, _file);
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(new TextBlock { Text = "Browse", FontWeight = FontWeight.SemiBold });
        panel.Children.Add(Ui.LabeledRow("Interface", _iface));
        panel.Children.Add(Ui.LabeledRow("Subnet", _subnet));
        panel.Children.Add(Ui.LabeledRow("Port", _port));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        row.Children.Add(_loop); row.Children.Add(exclude);
        panel.Children.Add(row);
        panel.Children.Add(_browseNote);
        return panel;
    }

    LocalInterface? ChosenInterface() =>
        _iface.SelectedIndex > 0 && _iface.SelectedIndex - 1 < _ifaces.Count ? _ifaces[_iface.SelectedIndex - 1] : null;

    void ShowSubnet()
    {
        var c = ChosenInterface();
        if (c is null) { _subnet.Text = "(browse off)"; return; }
        _subnet.Text = c.IsLoopback ? "127.0.0.1 only (Loopback test mode)" : c.Subnet + ", sent to " + NetworkBrowse.DirectedBroadcast(System.Net.IPAddress.Parse(c.Address), c.PrefixLength) + " (this subnet only)";
        if (c.IsLoopback && _loop.IsChecked != true) _browseNote.Text = "The loopback interface is for Loopback test mode only. Tick Loopback test mode to browse the emulator.";
        else if (!c.IsLoopback && _loop.IsChecked == true) _browseNote.Text = "Loopback test mode needs the loopback interface (127.0.0.1).";
        else _browseNote.Text = "Excluded: " + string.Join(", ", _file.BrowseExclude ?? new()) + " (never contacted, replies dropped).";
    }

    /// <summary>Validate and store the browse choice. Returns an error, or null when saved (or browse is off).</summary>
    string? SaveBrowse()
    {
        var c = ChosenInterface();
        if (c is null) { _driver.Browse = null; return null; }
        var draft = new BrowseSettings
        {
            InterfaceAddress = c.Address,
            PrefixLength = c.PrefixLength,
            Port = (int)(_port.Value ?? 44818),
            LoopbackTest = _loop.IsChecked == true,
            TimeoutMs = _driver.Browse?.TimeoutMs ?? 1500,
        };
        var probe = new PlcDriver { Name = _driver.Name, Type = _driver.Type, Browse = draft };
        if (NetworkBrowse.PlanAutoBrowse(probe, _ifaces, out var why) is null) return why;
        _driver.Browse = draft;
        return null;
    }

    void Reload()
    {
        int keep = _list.SelectedIndex;
        _list.ItemsSource = _driver.Stations.Select(Format).ToList();
        if (_driver.Stations.Count == 0) { _detail.Text = ""; return; }
        _list.SelectedIndex = Math.Clamp(keep, 0, _driver.Stations.Count - 1);
        ShowDetail();
    }

    string Format(PlcStation s)
    {
        var mark = _file.SelectedId == s.Id ? "  (current target)" : "";
        var ro = PlcConnectionStore.IsBenchWriteTarget(s) ? "" : "  [read-only]";
        if (s.IsRsLinx) return s.Name + "    RSLinx Classic [" + s.RsLinxTopic + "] " + s.Ip + "    " + s.ProcessorType + "  [read-only]" + mark;
        return s.Name + "    " + s.Ip + ":" + s.Port + "    " + s.ProcessorType + ro + mark;
    }

    PlcStation? Selected()
    {
        int i = _list.SelectedIndex;
        return i >= 0 && i < _driver.Stations.Count ? _driver.Stations[i] : null;
    }

    void ShowDetail()
    {
        var s = Selected();
        if (s is null) { _detail.Text = ""; return; }
        _detail.Text = PlcConnectionStore.WritePolicyText(s)
            + (string.IsNullOrWhiteSpace(s.Notes) ? "" : "\n" + s.Notes)
            + (string.IsNullOrWhiteSpace(s.TagMapFile) ? "\nNo tag map file (OPC server will not start for this station until one is set)." : "\nTag map: " + s.TagMapFile);
    }

    async Task Add()
    {
        var s = await StationEditDialog.Show(this, null, _driver.Stations, _hosts ? "Host Name" : "IP address");
        if (s is null) return;
        _driver.Stations.Add(s);
        Persist(); Reload();
        _list.SelectedIndex = _driver.Stations.Count - 1;
    }

    async Task Edit()
    {
        var s = Selected();
        if (s is null) return;
        var n = await StationEditDialog.Show(this, s, _driver.Stations, _hosts ? "Host Name" : "IP address");
        if (n is null) return;
        var i = _driver.Stations.IndexOf(s);
        _driver.Stations[i] = n;
        Persist(); Reload();
        _list.SelectedIndex = i;
    }

    void Dup()
    {
        var s = Selected();
        if (s is null) return;
        var c = PlcConnectionStore.Duplicate(s);
        _driver.Stations.Add(c);
        Persist(); Reload();
        _list.SelectedIndex = _driver.Stations.Count - 1;
    }

    async Task Del()
    {
        var s = Selected();
        if (s is null) return;
        var choice = await Ui.Ask(this, "Delete station",
            "Delete '" + s.Name + "' (" + s.Ip + ":" + s.Port + ")? This only removes the saved entry. It does not write to the PLC.",
            "Delete", "Cancel");
        if (choice != "Delete") return;
        _driver.Stations.Remove(s);
        if (_file.SelectedId == s.Id) _file.SelectedId = PlcConnectionStore.FirstStation(_file)?.Id;
        Persist(); Reload();
    }

    async Task Test()
    {
        var s = Selected();
        if (s is null) return;
        if (NetworkBrowse.IsExcluded(_file, s.Ip)) { await Ui.Message(this, "Test Connection", s.Name + "\n\n" + PlcContactGuard.RefusalText(s.Ip.Trim())); return; }
        _detail.Text = s.IsRsLinx ? "Asking RSLinx Classic about topic [" + s.RsLinxTopic + "] (no PLC item is read)..." : "Testing (read-only 0xA2 S2:1) " + s.Ip + ":" + s.Port + "...";
        StationStatus r;
        try { r = await Task.Run(() => PlcConnectionStore.TestConnection(s)); }
        catch (Exception ex) { r = new StationStatus(s.Id, false, ex.Message); }
        await Ui.Message(this, "Test Connection", s.Name + "\n" + s.Ip + ":" + s.Port + "\n\n" + r.Text);
        ShowDetail();
    }

    async void UseTarget()
    {
        var s = Selected();
        if (s is null) return;
        if (NetworkBrowse.IsExcluded(_file, s.Ip)) { await Ui.Message(this, "Use as target", s.Name + "\n\n" + PlcContactGuard.RefusalText(s.Ip.Trim())); return; }
        PlcConnectionStore.Select(_file, s.Id);
        Persist(); Reload();
    }

    void Persist()
    {
        try { PlcConnectionStore.Save(_file, _path); }
        catch (Exception ex) { _ = Ui.Message(this, "Save failed", ex.Message); }
    }
}
