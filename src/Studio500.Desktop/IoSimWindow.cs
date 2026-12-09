// Copyright (c) Bartlow Enterprises. All rights reserved.
// I/O sim panel (Avalonia). Everything goes through the running Studio500.Server over
// OPC UA. Connect is allowed only on a loopback endpoint. Writes stay on the
// server's whitelist (SIM_Inputs B10:0 and SIM_MODE B11:0/0) and require an
// Operator login. This panel never writes I, O, S, B3, B12, N7, T4, C5 or B11:0/1.
//
// RETIRING: replaced by the Machine Sim (Studio500.Sim + MachineSimWindow, spec
// docs/machine-sim-interface-v2-agreed.md). The emulator no longer defaults B11:0/1 SIM_PERMIT, so
// SIM_SHIM (B10:0 to B12:0) is inactive on the emulator and this panel has no effect there. Kept, not
// deleted, until the Setup retirement removes its menu entry. Replacement map:
//   SIM_Inputs bit boxes -> Machine Sim pushbutton / selector / generic devices on real I: points
//   SIM_MODE on/off      -> not needed: the Machine Sim writes the field image, never the program
//   value spinner        -> analog device (constant / sensor) on I:0.4 / I:0.5
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Ua;
using Opc.Ua;

namespace Studio500.Desktop;

public sealed class IoSimWindow : Window
{
    readonly ProjectConfig _config;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    UaReadClient? _ua;
    string? _user;
    bool _busy;

    readonly ComboBox _machine = new() { Width = 200 };
    readonly TextBox _endpoint = new() { Width = 300 };
    readonly CheckBox _trust = new() { Content = "Trust server cert (local test)" };
    readonly Button _connect = new() { Content = "Connect (read-only)" };
    readonly Button _login = new() { Content = "Log in as Operator..." };
    readonly TextBlock _session = new() { Text = "Not connected", Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _plcState = new() { Text = "PLC connection: (not connected)", Margin = new Thickness(8, 2) };
    readonly TextBlock _missing = new() { Foreground = StudioUi.MutedBrush, Margin = new Thickness(8, 0, 8, 4), TextWrapping = TextWrapping.Wrap };

    readonly Grid _grid = new();
    readonly List<Row> _rows = new();

    readonly CheckBox[] _simBits = new CheckBox[16];
    readonly NumericUpDown _simValue = new() { Minimum = 0, Maximum = 1023, Width = 90, FormatString = "0" };
    readonly Button _writeSim = new() { Content = "Write SIM_Inputs" };
    readonly Button _modeOn = new() { Content = "SIM_MODE = 1" };
    readonly Button _modeOff = new() { Content = "SIM_MODE = 0" };
    readonly TextBlock _forceState = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBox _log = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = Ui.Mono, Height = 140 };
    bool _syncingBits;

    sealed class Row
    {
        public required TagConfig Tag { get; init; }
        public required string Group { get; init; }
        public TextBlock Value { get; } = new() { Margin = new Thickness(4) };
        public TextBlock Bits { get; } = new() { Margin = new Thickness(4), FontFamily = Ui.Mono };
        public TextBlock Status { get; } = new() { Margin = new Thickness(4) };
        public string Access => WritePolicy.CheckServerWritable(Tag) is null ? "sim write" : "read-only";
    }

    public IoSimWindow(ProjectConfig config, string endpoint, bool trust, string? machineName)
    {
        _config = config;
        Title = Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppEmulator) + " - I/O Sim Panel";
        Width = 1100; Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _endpoint.Text = endpoint;
        _trust.IsChecked = trust;
        _machine.ItemsSource = config.Machines.Select(m => m.Name).ToList();
        if (machineName is not null && config.Machines.Any(m => m.Name == machineName))
            _machine.SelectedItem = machineName;
        else if (config.Machines.Count > 0)
            _machine.SelectedIndex = 0;
        _machine.SelectionChanged += (_, _) => RebuildRows();

        _connect.Click += async (_, _) => await ToggleConnectAsync(null);
        _login.Click += async (_, _) => await LoginAsync();
        _writeSim.Click += async (_, _) => await WriteSimAsync();
        _modeOn.Click += async (_, _) => await WriteModeAsync(true);
        _modeOff.Click += async (_, _) => await WriteModeAsync(false);
        _simValue.ValueChanged += (_, _) =>
        {
            if (_syncingBits) return;
            int v = (int)(_simValue.Value ?? 0);
            _syncingBits = true;
            for (int i = 0; i < 16; i++) _simBits[i].IsChecked = ((v >> i) & 1) == 1;
            _syncingBits = false;
        };

        var top = new WrapPanel { Margin = new Thickness(8) };
        top.Children.Add(Ui.LabeledRow("Machine:", _machine, 70));
        top.Children.Add(Ui.LabeledRow("Endpoint:", _endpoint, 80));
        top.Children.Add(_trust);
        top.Children.Add(_connect);
        top.Children.Add(_login);
        top.Children.Add(_session);

        var gridScroll = new ScrollViewer { Content = _grid };
        var force = BuildForce();
        var mid = new DockPanel();
        DockPanel.SetDock(force, Dock.Bottom);
        mid.Children.Add(force);
        mid.Children.Add(gridScroll);

        var logHead = new TextBlock { Text = "Log", FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 4, 8, 0) };
        var bottom = new DockPanel { Height = 180 };
        DockPanel.SetDock(logHead, Dock.Top);
        bottom.Children.Add(logHead);
        bottom.Children.Add(_log);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_plcState, Dock.Top);
        DockPanel.SetDock(_missing, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        var retiring = new TextBlock
        {
            Text = "Replaced by Machine Sim. SIM_SHIM is inactive on the emulator (B11:0/1 is no longer set for you), so this panel does nothing there. Use the Machine Sim window instead.",
            Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 4, 8, 2),
        };
        DockPanel.SetDock(retiring, Dock.Top);
        root.Children.Add(retiring);
        root.Children.Add(top);
        root.Children.Add(_plcState);
        root.Children.Add(_missing);
        root.Children.Add(bottom);
        root.Children.Add(mid);
        Content = root;

        RebuildRows();
        UpdateForceEnabled();
        _timer.Tick += async (_, _) => await RefreshAsync();
        Closed += (_, _) => { _timer.Stop(); _ = DisposeUa(); };
    }

    Control BuildForce()
    {
        var box = new StackPanel { Margin = new Thickness(8), Spacing = 6 };
        box.Children.Add(new TextBlock { Text = "Force (writes SIM_Inputs / SIM_MODE only, through the server)", FontWeight = FontWeight.SemiBold });
        var bits = new WrapPanel();
        for (int i = 0; i < 16; i++)
        {
            int bit = i;
            var cb = new CheckBox { Content = "I:" + i, Margin = new Thickness(0, 0, 8, 0) };
            cb.IsCheckedChanged += (_, _) =>
            {
                if (_syncingBits) return;
                int v = 0;
                for (int b = 0; b < 16; b++) if (_simBits[b].IsChecked == true) v |= 1 << b;
                _syncingBits = true;
                _simValue.Value = v;
                _syncingBits = false;
            };
            _simBits[i] = cb;
            bits.Children.Add(cb);
        }
        box.Children.Add(bits);
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = "SIM_Inputs word:", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(_simValue);
        row.Children.Add(_writeSim);
        row.Children.Add(_modeOn);
        row.Children.Add(_modeOff);
        box.Children.Add(row);
        box.Children.Add(_forceState);
        box.Children.Add(new TextBlock
        {
            Text = "Writes require an Operator login, server.writesEnabled, the tag whitelist, and B11:0/1 = 1. Connect is loopback only.",
            Foreground = StudioUi.MutedBrush,
            TextWrapping = TextWrapping.Wrap
        });
        return box;
    }

    MachineConfig? Machine => _config.Machines.FirstOrDefault(m => m.Name == _machine.SelectedItem as string);

    TagConfig? Whitelisted(string address, TagDataType type)
        => Machine?.Tags.FirstOrDefault(t => t.Address == address && t.DataType == type && WritePolicy.CheckServerWritable(t) is null);

    TagConfig? SimInputsTag => Whitelisted(WritePolicy.HardWhitelist[0].Address, WritePolicy.HardWhitelist[0].Type);
    TagConfig? SimModeTag => Whitelisted(WritePolicy.HardWhitelist[1].Address, WritePolicy.HardWhitelist[1].Type);

    string ResolvedEndpoint => (_endpoint.Text ?? "").Trim().Replace("{hostname}", System.Net.Dns.GetHostName(), StringComparison.OrdinalIgnoreCase);

    void RebuildRows()
    {
        _rows.Clear();
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        string[] headers = { "Group", "Name", "Address", "Type", "Access", "Value", "Bits", "Status" };
        int[] widths = { 90, 140, 110, 70, 90, 120, 180, 160 };
        for (int c = 0; c < headers.Length; c++)
            _grid.ColumnDefinitions.Add(new ColumnDefinition(widths[c], GridUnitType.Pixel));
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int c = 0; c < headers.Length; c++)
        {
            var h = new TextBlock { Text = headers[c], FontWeight = FontWeight.SemiBold, Margin = new Thickness(4) };
            Grid.SetColumn(h, c);
            _grid.Children.Add(h);
        }
        var m = Machine;
        if (m is null)
        {
            _missing.Text = "No machine selected.";
            return;
        }
        int r = 0;
        foreach (var t in m.Tags.Where(t => ConfigStore.IsSafeName(t.BrowseName)))
        {
            var row = new Row { Tag = t, Group = GroupOf(t) };
            _rows.Add(row);
            _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            r++;
            void Add(Control c, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); _grid.Children.Add(c); }
            Add(new TextBlock { Text = row.Group, Margin = new Thickness(4) }, 0);
            Add(new TextBlock { Text = t.BrowseName, Margin = new Thickness(4) }, 1);
            Add(new TextBlock { Text = t.Address, Margin = new Thickness(4), FontFamily = Ui.Mono }, 2);
            Add(new TextBlock { Text = t.DataType.ToString(), Margin = new Thickness(4) }, 3);
            Add(new TextBlock { Text = row.Access, Margin = new Thickness(4) }, 4);
            Add(row.Value, 5);
            Add(row.Bits, 6);
            Add(row.Status, 7);
        }
        var missing = new List<string>();
        if (SimInputsTag is null) missing.Add("SIM_Inputs (B10:0 INT16, writable)");
        if (SimModeTag is null) missing.Add("SIM_MODE (B11:0/0 BOOL, writable)");
        _missing.Text = missing.Count == 0 ? "" : "Missing whitelist tags in this machine: " + string.Join(", ", missing);
        UpdateForceEnabled();
    }

    static string GroupOf(TagConfig t)
    {
        if (WritePolicy.CheckServerWritable(t) is null) return "sim write";
        if (t.Address.StartsWith("I:", StringComparison.OrdinalIgnoreCase)) return "inputs";
        if (t.Address.StartsWith("O:", StringComparison.OrdinalIgnoreCase)) return "outputs";
        return "status";
    }

    void UpdateForceEnabled()
    {
        bool can = _ua is not null && _user is not null && SimInputsTag is not null && SimModeTag is not null;
        _writeSim.IsEnabled = can;
        _modeOn.IsEnabled = can;
        _modeOff.IsEnabled = can;
        _forceState.Text = _ua is null ? "Not connected."
            : _user is null ? "Connected anonymously (read-only). Use \"Log in as Operator...\" to write."
            : can ? $"Logged in as {_user}. Write SIM_Inputs and SIM_MODE through the server."
            : "Logged in, but this machine is missing the whitelist tags.";
    }

    async Task ToggleConnectAsync(IUserIdentity? identity)
    {
        if (_ua is not null && identity is null)
        {
            await DisposeUa();
            _session.Text = "Not connected";
            _session.Foreground = StudioUi.MutedBrush;
            _connect.Content = "Connect (read-only)";
            _user = null;
            _timer.Stop();
            UpdateForceEnabled();
            Log("Disconnected.");
            return;
        }
        var ep = ResolvedEndpoint;
        if (!ListenBind.IsLoopbackUrl(ep))
        {
            await Ui.Message(this, "Connect refused",
                "The I/O sim panel will only connect to a loopback OPC UA endpoint (127.0.0.1, ::1, or localhost). Current endpoint: " + ep);
            return;
        }
        try
        {
            await DisposeUa();
            _session.Text = "Connecting...";
            string pki = Path.Combine(Path.GetTempPath(), "studio500-desktop-pki-client");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            _ua = await UaReadClient.ConnectAsync(ep, _trust.IsChecked == true, pki, cts.Token, identity: identity);
            _user = identity?.DisplayName;
            _session.Text = _user is null ? "Connected, anonymous (read-only)" : $"Connected as {_user}";
            _session.Foreground = StudioUi.OkBrush;
            _connect.Content = "Disconnect";
            _timer.Start();
            UpdateForceEnabled();
            Log($"Connected to {ep} as {_user ?? "anonymous"}.");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            _session.Text = "Connect failed";
            _session.Foreground = StudioUi.DangerBrush;
            Log("Connect failed: " + ex.Message);
            await DisposeUa();
            UpdateForceEnabled();
        }
    }

    async Task LoginAsync()
    {
        var user = new TextBox { Width = 220 };
        var pw = new TextBox { Width = 220, PasswordChar = '\u2022' };
        var ok = new Button { Content = "Log in", Width = 80 };
        var cancel = new Button { Content = "Cancel", Width = 80 };
        var form = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        form.Children.Add(new TextBlock { Text = "Operator login is sent to the loopback server only. The password is not stored." });
        form.Children.Add(Ui.LabeledRow("User:", user, 80));
        form.Children.Add(Ui.LabeledRow("Password:", pw, 80));
        var btns = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        btns.Children.Add(ok); btns.Children.Add(cancel);
        form.Children.Add(btns);
        var w = new Window { Title = "Log in as Operator", Width = 420, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = form, CanResize = false };
        var committed = false;
        ok.Click += (_, _) => { committed = true; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        await w.ShowDialog(this);
        if (!committed || string.IsNullOrWhiteSpace(user.Text)) return;
        var identity = new UserIdentity(user.Text.Trim(), System.Text.Encoding.UTF8.GetBytes(pw.Text ?? ""));
        await ToggleConnectAsync(identity);
    }

    async Task RefreshAsync()
    {
        if (_ua is null || _busy || Machine is null) return;
        _busy = true;
        try
        {
            var m = Machine;
            foreach (var row in _rows)
            {
                var id = _ua.StudioNodeId($"{_config.ProjectName}/{m.Name}/{row.Tag.BrowseName}");
                var v = await _ua.ReadAsync(id, CancellationToken.None);
                row.Value.Text = v.WrappedValue.ToString() ?? "";
                row.Status.Text = v.StatusCode.ToString();
                row.Bits.Text = BitsText(v.WrappedValue.ToString());
            }
            _plcState.Text = "PLC connection: (see live tag status; values come from the server)";
        }
        catch (Exception ex)
        {
            _plcState.Text = "Refresh error: " + ex.Message;
        }
        finally { _busy = false; }
    }

    async Task WriteSimAsync()
    {
        if (SimInputsTag is not { } t) return;
        int v = (int)(_simValue.Value ?? 0);
        await WriteAsync(t, new Variant((short)v), v.ToString());
    }

    async Task WriteModeAsync(bool on)
    {
        if (SimModeTag is not { } t) return;
        await WriteAsync(t, new Variant(on), on ? "1" : "0");
    }

    async Task WriteAsync(TagConfig t, Variant value, string text)
    {
        if (_ua is null || Machine is not { } m) return;
        if (!ListenBind.IsLoopbackUrl(ResolvedEndpoint))
        {
            await Ui.Message(this, "Write refused", "Writes are allowed only to a loopback server.");
            return;
        }
        try
        {
            NodeId node = _ua.StudioNodeId($"{_config.ProjectName}/{m.Name}/{t.BrowseName}");
            StatusCode sc = await _ua.WriteAsync(node, value, CancellationToken.None);
            Log($"Write {t.BrowseName} ({t.Address}) = {text} on {m.Name}: {sc}{(StatusCode.IsGood(sc) ? "" : " (refused by the server; see its audit log)")}");
        }
        catch (Exception ex)
        {
            Log($"Write {t.BrowseName} failed: {ex.Message}");
        }
    }

    async Task DisposeUa()
    {
        if (_ua is not null)
        {
            try { await _ua.DisposeAsync(); } catch { /* ignore */ }
            _ua = null;
        }
    }

    static string BitsText(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        if (bool.TryParse(s, out bool b)) return b ? "1" : "0";
        if (short.TryParse(s, out short sh)) return Convert.ToString((ushort)sh, 2).PadLeft(16, '0');
        if (int.TryParse(s, out int n)) return Convert.ToString(n, 2);
        return "";
    }

    void Log(string line)
    {
        var now = DateTime.Now.ToString("HH:mm:ss");
        _log.Text = string.IsNullOrEmpty(_log.Text) ? now + "  " + line : _log.Text + "\n" + now + "  " + line;
    }
}
