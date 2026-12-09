// Copyright (c) Bartlow Enterprises. All rights reserved.
// Controller > Channel Configuration. Documented fields only (1763-UM001G, 1766-UM001P).
// Theme resources throughout. A changed Channel 1 IP is never sent to the bench PLC.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class ChannelConfigurationWindow : Window
{
    readonly LadderDocument _doc;
    readonly bool _ml1400;
    ComboBox _driver = null!;
    ComboBox _baud = null!;
    ComboBox _parity = null!;
    NumericUpDown _sourceId = null!;
    ComboBox _control = null!;
    ComboBox _error = null!;
    ComboBox _embed = null!;
    CheckBox _dupDetect = null!;
    NumericUpDown _ack = null!, _nak = null!, _enq = null!, _stop = null!, _dataBits = null!;
    TextBox _ip = null!, _mask = null!, _gw = null!, _domain = null!, _dns1 = null!, _dns2 = null!;
    TextBlock _mac = null!;
    CheckBox _bootp = null!, _dhcp = null!, _snmp = null!, _smtp = null!, _autoNeg = null!;
    ComboBox _port = null!;
    NumericUpDown _msgConn = null!, _msgReply = null!, _inact = null!;
    NumericUpDown? _linkId, _startFile, _pages;
    CheckBox? _dnp3, _modbus, _disableEnip, _disableDupIp;

    readonly ChannelConfig _display;

    public ChannelConfigurationWindow(LadderDocument doc, ChannelConfig? display = null)
    {
        _doc = doc;
        var family = InstructionSets.ProcessorOf(doc.Program) ?? display?.Family ?? doc.Program.ChannelConfig?.Family ?? "ML1100";
        _ml1400 = family.Contains("1400", StringComparison.OrdinalIgnoreCase);
        // Opening the window must not stamp project defaults onto the document.
        _display = display ?? doc.Program.ChannelConfig
            ?? ChannelConfigImage.TryFromUploadFolder(doc.Program.UploadSourceFolder ?? (doc.Program.SourceKind == ProgramSourceKind.BinaryUpload ? doc.Program.Source : null), family)
            ?? ChannelConfig.OfflineDefaults(_ml1400 ? "ML1400" : "ML1100");
        var cfg = _display;
        Title = "Channel Configuration";
        Width = 780; Height = 780; MinWidth = 640; MinHeight = 520;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        FontFamily = StudioUi.Sans;
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Channel 1 Ethernet", Content = BuildChannel1(cfg), Foreground = StudioUi.TextBrush });
        tabs.Items.Add(new TabItem { Header = "Channel 0 Serial", Content = BuildChannel0(cfg), Foreground = StudioUi.TextBrush });
        var source = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(cfg.SourceHeader) ? ChannelConfigImage.Header(cfg.Source, "", cfg.SourceTime, cfg) : cfg.SourceHeader,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8, 12, 0), Foreground = StudioUi.TextBrush, FontWeight = FontWeight.SemiBold, FontSize = 13,
        };
        var info = new TextBlock
        {
            Text = cfg.SourceNote + " Only documented fields are shown. Changed Channel 1 / Channel 0 bytes are saved in the project. A full download still rewrites the proven 0x47 and 0x49 image from the processor backup unless a later capture proves a changed write. Never change the bench Channel 1 IP.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 4, 12, 8), Foreground = StudioUi.MutedBrush, FontSize = 11,
        };
        var top = new StackPanel();
        top.Children.Add(source);
        top.Children.Add(info);
        var apply = new Button { Content = "Apply", MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
        apply.Click += (_, _) => { Apply(); Close(); };
        var close = new Button { Content = "Close", MinWidth = 88 };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 8) };
        buttons.Children.Add(apply);
        buttons.Children.Add(close);
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = Apply).
        UnsavedGuard.ForForm(this, apply, "Channel Configuration");
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(tabs);
        Content = root;
    }

    Control BuildChannel0(ChannelConfig cfg)
    {
        var c0 = cfg.Channel0;
        var grid = NewGrid();
        int r = 0;
        _driver = Combo(ChannelConfig.Channel0Drivers(cfg.Family), c0.Driver);
        Add(grid, r++, "Driver", _driver);
        _baud = Combo(new[] { "300", "600", "1200", "2400", "4800", "9600", "19.2 Kbps", "38.4 Kbps" }, c0.BaudRate);
        Add(grid, r++, "Baud Rate", _baud);
        _parity = Combo(new[] { "None", "Even", "Odd" }, c0.Parity);
        Add(grid, r++, "Parity", _parity);
        _sourceId = Num(c0.SourceId, 0, 255);
        Add(grid, r++, "Source ID", _sourceId);
        _control = Combo(new[] { "No handshaking", "Full-duplex modem", "Half-duplex modem" }, c0.ControlLine);
        Add(grid, r++, "Control Line", _control);
        _error = Combo(new[] { "CRC", "BCC" }, c0.ErrorDetection);
        Add(grid, r++, "Error Detection", _error);
        _embed = Combo(new[] { "Auto detect", "Enabled", "Disabled" }, c0.EmbeddedResponses);
        Add(grid, r++, "Embedded Responses", _embed);
        _dupDetect = Check("Duplicate Packet Detect", c0.DuplicatePacketDetect);
        Add(grid, r++, "", _dupDetect);
        _ack = Num(c0.AckTimeoutCounts, 1, 255);
        Add(grid, r++, "ACK Timeout (counts)", _ack);
        _nak = Num(c0.NakRetries, 0, 255);
        Add(grid, r++, "NAK Retries", _nak);
        _enq = Num(c0.EnqRetries, 0, 255);
        Add(grid, r++, "ENQ Retries", _enq);
        _stop = Num(c0.StopBits, 1, 2);
        Add(grid, r++, "Stop Bits", _stop);
        _dataBits = Num(c0.DataBits, 7, 8);
        Add(grid, r++, "Data Bits", _dataBits);
        var note = "Channel 0 DF1 Full-duplex first-power-up / DCOMM / OS-upgrade defaults are listed in the user manual tables cited above.";
        if (_display.ImageIpv4Decoded)
        {
            foreach (var c in new Control[] { _driver, _baud, _parity, _sourceId, _control, _error, _embed, _dupDetect, _ack, _nak, _enq, _stop, _dataBits })
                c.IsEnabled = false;
            if (_dupDetect is not null)
            {
                _dupDetect.IsThreeState = true;
                _dupDetect.IsChecked = null;
            }
            note = "Channel 0 serial settings are not decoded from the 0x47 image (no captured layout) and are not shown as processor values.";
        }
        return Wrap(grid, note);
    }

    Control BuildChannel1(ChannelConfig cfg)
    {
        var c1 = cfg.Channel1;
        var grid = NewGrid();
        int r = 0;
        var decoded = _display.ImageIpv4Decoded;
        _mac = new TextBlock { Text = decoded ? "(not decoded from the 0x49 image)" : (string.IsNullOrWhiteSpace(c1.HardwareAddress) ? "(read-only; unknown until uploaded from the processor)" : c1.HardwareAddress), Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center };
        Add(grid, r++, "Hardware Address", _mac);
        _ip = Box(c1.IpAddress);
        Add(grid, r++, decoded ? "IP Address" : "IP Address (default 0 = undefined)", _ip);
        _mask = Box(c1.SubnetMask);
        Add(grid, r++, decoded ? "Subnet Mask" : "Subnet Mask (default 0 = undefined)", _mask);
        _gw = Box(c1.GatewayAddress);
        Add(grid, r++, decoded ? "Gateway Address" : "Gateway Address (default 0 = undefined)", _gw);
        _domain = Box(c1.DefaultDomainName); _domain.MaxLength = 63;
        Add(grid, r++, "Default Domain Name (NULL, max 63)", _domain);
        _dns1 = Box(c1.PrimaryNameServer);
        Add(grid, r++, "Primary Name Server", _dns1);
        _dns2 = Box(c1.SecondaryNameServer);
        Add(grid, r++, "Secondary Name Server", _dns2);
        _bootp = Check("BOOTP Enable (default 1, enabled)", c1.BootpEnable);
        Add(grid, r++, "", _bootp);
        _dhcp = Check("DHCP Enable (default 0, disabled)", c1.DhcpEnable);
        Add(grid, r++, "", _dhcp);
        _snmp = Check(_ml1400 ? "SNMP Server Enable (default 1 on ML1400)" : "SNMP Server Enable (default 0; not applicable on ML1100)", c1.SnmpServerEnable);
        Add(grid, r++, "", _snmp);
        if (_ml1400 || true) // SMTP Client is ML1100 Series B and ML1400
        {
            _smtp = Check("SMTP Client Enable (default 0; ML1100 Series B)", c1.SmtpClientEnable);
            Add(grid, r++, "", _smtp);
        }
        _autoNeg = Check("Auto Negotiate (enabled by default)", c1.AutoNegotiate);
        Add(grid, r++, "", _autoNeg);
        _port = Combo(new[] { "10/100 Mbps Full-duplex/Half-duplex", "10 Mbps Full-duplex", "10 Mbps Half-duplex", "100 Mbps Full-duplex", "100 Mbps Half-duplex" }, c1.PortSetting);
        Add(grid, r++, "Port Setting", _port);
        _msgConn = Num(c1.MsgConnectionTimeoutMs, 1, 65535);
        Add(grid, r++, "MSG Connection Timeout (ms, default 15000)", _msgConn);
        _msgReply = Num(c1.MsgReplyTimeoutMs, 1, 65535);
        Add(grid, r++, "MSG Reply Timeout (ms, default 3000)", _msgReply);
        _inact = Num(c1.InactivityTimeoutMinutes, 0, 65535);
        Add(grid, r++, "Inactivity Timeout (minutes, default 30; ML1100 Series B)", _inact);
        if (_ml1400)
        {
            _linkId = Num(c1.NetworkLinkId, 0, 199);
            Add(grid, r++, "Network Link ID (0 to 199, default 0)", _linkId);
            _startFile = Num(c1.StartingDataFileNumber, 0, 255);
            Add(grid, r++, "Starting Data File Number (default 0)", _startFile);
            _pages = Num(c1.NumberOfPages, 1, 8);
            Add(grid, r++, "Number of Pages (1 to 8, default 1)", _pages);
            _dnp3 = Check("DNP3 over IP Enable (default 0)", c1.Dnp3OverIpEnable);
            Add(grid, r++, "", _dnp3);
            _modbus = Check("Modbus TCP Enable (default 0)", c1.ModbusTcpEnable);
            Add(grid, r++, "", _modbus);
            _disableEnip = Check("Disable EtherNet/IP Incoming Connections (default 0)", c1.DisableEtherNetIpIncoming);
            Add(grid, r++, "", _disableEnip);
            _disableDupIp = Check("Disable Duplicate IP Detection (default 0)", c1.DisableDuplicateIpDetection);
            Add(grid, r++, "", _disableDupIp);
        }
        var note = "0.0.0.0 means undefined, as the manuals state. ML1400 notes that an all-zero subnet is treated as 255.255.255.0 and an all-zero gateway as aaa.bbb.ccc.001; those are processor rules, not invented values here. Contact and Location are read-only on the processor and are not editable.";
        if (decoded)
        {
            _domain.IsEnabled = false;
            _port.IsEnabled = false;
            _msgConn.IsEnabled = false;
            _msgReply.IsEnabled = false;
            _inact.IsEnabled = false;
            if (_linkId is not null) _linkId.IsEnabled = false;
            if (_startFile is not null) _startFile.IsEnabled = false;
            if (_pages is not null) _pages.IsEnabled = false;
            Undecoded(_bootp, "BOOTP Enable (not decoded from the 0x49 image)");
            Undecoded(_dhcp, "DHCP Enable (not decoded from the 0x49 image)");
            Undecoded(_snmp, "SNMP Server Enable (not decoded from the 0x49 image)");
            if (_smtp is not null) Undecoded(_smtp, "SMTP Client Enable (not decoded from the 0x49 image)");
            Undecoded(_autoNeg, "Auto Negotiate (not decoded from the 0x49 image)");
            if (_dnp3 is not null) Undecoded(_dnp3, "DNP3 over IP Enable (not decoded from the 0x49 image)");
            if (_modbus is not null) Undecoded(_modbus, "Modbus TCP Enable (not decoded from the 0x49 image)");
            if (_disableEnip is not null) Undecoded(_disableEnip, "Disable EtherNet/IP Incoming Connections (not decoded from the 0x49 image)");
            if (_disableDupIp is not null) Undecoded(_disableDupIp, "Disable Duplicate IP Detection (not decoded from the 0x49 image)");
            note = "Channel 1 IP, subnet, gateway and name servers are decoded from type 0x49. BOOTP, DHCP, MAC, port, timeouts and the other flags are not decoded (no captured layout) and are not shown as processor values. 0.0.0.0 means undefined, as the manuals state.";
        }
        return Wrap(grid, note);
    }

    static void Undecoded(CheckBox box, string label)
    {
        box.IsThreeState = true;
        box.IsChecked = null;
        box.IsEnabled = false;
        box.Content = label;
    }

    void Apply()
    {
        var cfg = _display.Clone();
        cfg.Family = _ml1400 ? "ML1400" : "ML1100";
        if (_display.ImageIpv4Decoded)
        {
            cfg.Channel1.IpAddress = _ip.Text?.Trim() ?? "0.0.0.0";
            cfg.Channel1.SubnetMask = _mask.Text?.Trim() ?? "0.0.0.0";
            cfg.Channel1.GatewayAddress = _gw.Text?.Trim() ?? "0.0.0.0";
            cfg.Channel1.PrimaryNameServer = _dns1.Text?.Trim() ?? "0.0.0.0";
            cfg.Channel1.SecondaryNameServer = _dns2.Text?.Trim() ?? "0.0.0.0";
            _doc.Edit("Channel Configuration", p => p.ChannelConfig = cfg);
            return;
        }
        cfg.Channel0.Driver = TextOf(_driver);
        cfg.Channel0.BaudRate = TextOf(_baud);
        cfg.Channel0.Parity = TextOf(_parity);
        cfg.Channel0.SourceId = (int)(_sourceId.Value ?? 1);
        cfg.Channel0.ControlLine = TextOf(_control);
        cfg.Channel0.ErrorDetection = TextOf(_error);
        cfg.Channel0.EmbeddedResponses = TextOf(_embed);
        cfg.Channel0.DuplicatePacketDetect = _dupDetect.IsChecked == true;
        cfg.Channel0.AckTimeoutCounts = (int)(_ack.Value ?? 50);
        cfg.Channel0.NakRetries = (int)(_nak.Value ?? 3);
        cfg.Channel0.EnqRetries = (int)(_enq.Value ?? 3);
        cfg.Channel0.StopBits = (int)(_stop.Value ?? 1);
        cfg.Channel0.DataBits = (int)(_dataBits.Value ?? 8);
        cfg.Channel1.IpAddress = _ip.Text?.Trim() ?? "0.0.0.0";
        cfg.Channel1.SubnetMask = _mask.Text?.Trim() ?? "0.0.0.0";
        cfg.Channel1.GatewayAddress = _gw.Text?.Trim() ?? "0.0.0.0";
        cfg.Channel1.DefaultDomainName = _domain.Text ?? "";
        cfg.Channel1.PrimaryNameServer = _dns1.Text?.Trim() ?? "0.0.0.0";
        cfg.Channel1.SecondaryNameServer = _dns2.Text?.Trim() ?? "0.0.0.0";
        cfg.Channel1.BootpEnable = _bootp.IsChecked == true;
        cfg.Channel1.DhcpEnable = _dhcp.IsChecked == true;
        cfg.Channel1.SnmpServerEnable = _snmp.IsChecked == true;
        if (_smtp is not null) cfg.Channel1.SmtpClientEnable = _smtp.IsChecked == true;
        cfg.Channel1.AutoNegotiate = _autoNeg.IsChecked == true;
        cfg.Channel1.PortSetting = TextOf(_port);
        cfg.Channel1.MsgConnectionTimeoutMs = (int)(_msgConn.Value ?? 15000);
        cfg.Channel1.MsgReplyTimeoutMs = (int)(_msgReply.Value ?? 3000);
        cfg.Channel1.InactivityTimeoutMinutes = (int)(_inact.Value ?? 30);
        if (_linkId is not null) cfg.Channel1.NetworkLinkId = (int)(_linkId.Value ?? 0);
        if (_startFile is not null) cfg.Channel1.StartingDataFileNumber = (int)(_startFile.Value ?? 0);
        if (_pages is not null) cfg.Channel1.NumberOfPages = (int)(_pages.Value ?? 1);
        if (_dnp3 is not null) cfg.Channel1.Dnp3OverIpEnable = _dnp3.IsChecked == true;
        if (_modbus is not null) cfg.Channel1.ModbusTcpEnable = _modbus.IsChecked == true;
        if (_disableEnip is not null) cfg.Channel1.DisableEtherNetIpIncoming = _disableEnip.IsChecked == true;
        if (_disableDupIp is not null) cfg.Channel1.DisableDuplicateIpDetection = _disableDupIp.IsChecked == true;
        _doc.Edit("Channel Configuration", p => p.ChannelConfig = cfg);
    }

    static Grid NewGrid()
    {
        var g = new Grid { Margin = new Thickness(12) };
        g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(300)));
        g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        return g;
    }

    static void Add(Grid g, int row, string label, Control field)
    {
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        if (!string.IsNullOrEmpty(label))
        {
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4), Foreground = StudioUi.TextBrush, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(l, row); Grid.SetColumn(l, 0);
            g.Children.Add(l);
        }
        field.Margin = new Thickness(0, 3);
        Grid.SetRow(field, row); Grid.SetColumn(field, 1);
        g.Children.Add(field);
    }

    static TextBox Box(string text) => new() { Text = text, FontFamily = Ui.Mono, Foreground = StudioUi.TextBrush, Background = StudioUi.BoxBgBrush, CaretBrush = StudioUi.TextBrush };
    static CheckBox Check(string text, bool on) => new() { Content = text, IsChecked = on, Foreground = StudioUi.TextBrush, VerticalAlignment = VerticalAlignment.Center };
    static NumericUpDown Num(int v, int min, int max) => new()
    {
        Minimum = min, Maximum = max, Value = v, Increment = 1, FormatString = "0",
        FontFamily = Ui.Mono, Foreground = StudioUi.TextBrush, Background = StudioUi.BoxBgBrush,
    };
    static ComboBox Combo(IEnumerable<string> items, string current)
    {
        var c = new ComboBox { ItemsSource = items.ToList(), SelectedItem = current, Foreground = StudioUi.TextBrush, Background = StudioUi.BoxBgBrush, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (c.SelectedItem is null && c.Items.Count > 0) c.SelectedIndex = 0;
        return c;
    }
    static string TextOf(ComboBox c) => c.SelectedItem as string ?? c.SelectionBoxItem?.ToString() ?? "";
    static Control Wrap(Grid grid, string note)
    {
        var n = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8), Foreground = StudioUi.MutedBrush, FontSize = 11 };
        var body = new StackPanel();
        body.Children.Add(grid);
        body.Children.Add(n);
        return new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
    }
}
