// Copyright (c) Bartlow Enterprises. All rights reserved.
// I/O sim panel (emulator plan phase 2, 2026-11-23).
//
// Everything goes through the running Studio500.Server over OPC UA. There is no
// separate admin channel, so every write passes the
// server's write policy: server.writesEnabled, the tag's writable flag, the hard
// whitelist in Studio500.Core/Plc/WritePolicy.cs (B10:0 INT16 and B11:0/0 BOOL only),
// an Operator login, and the PLC permissive B11:0/1 = 1 read right before the
// write. B11:0/0 is written by the server with the masked bit write (PCCC 0xAB).
// The server also writes every attempt to its audit log.
//
// v1 force path is the same as the bench SIM_SHIM: write SIM_Inputs (B10:0) and
// SIM_MODE (B11:0/0) only. This panel never offers writes to I, O, S, B3, B12,
// N7, T4, C5 or the permissive bit B11:0/1, and it finds the two writable tags by
// address from WritePolicy.HardWhitelist, not by browse name.
//
// It works against whichever machine and server the Setup app points at: the
// emulator (config\emulator-test.json, port 4841) or, later, the bench.
//
// the team's emulator input-force API: NOT HOOKED UP. When the team publishes it, add
// it as a separate, clearly labelled path here (see HookPointForEmulatorForceApi).
// Do not guess its shape.

using System.ComponentModel;
using Studio500.Core.Compare;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Ua;
using Opc.Ua;
using Studio500.Core;

namespace Studio500.Config;

public sealed class IoSimForm : Form
{
    private readonly ProjectConfig _config;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private UaReadClient? _ua;
    private string? _user;
    private bool _busy;

    private readonly ComboBox _machine = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly TextBox _endpoint = new() { Width = 300 };
    private readonly CheckBox _trust = new() { Text = "Trust server cert (local test)", AutoSize = true };
    private readonly Button _connect = new() { Text = "Connect (read-only)", AutoSize = true };
    private readonly Button _login = new() { Text = "Log in as Operator...", AutoSize = true };
    private readonly Label _session = new() { Text = "Not connected", AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(0, 6, 0, 0) };
    private readonly Label _target = new() { AutoSize = true, Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold), Padding = new Padding(6, 4, 6, 4) };
    private readonly Label _plcState = new() { AutoSize = true, Padding = new Padding(6, 2, 6, 2), Text = "PLC connection: (not connected)" };
    private readonly Label _missing = new() { AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(6, 0, 6, 4) };

    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
    };
    private readonly BindingList<Row> _rows = new();

    // Force panel
    private readonly CheckBox[] _simBits = new CheckBox[16];
    private readonly NumericUpDown _simValue = new() { Minimum = 0, Maximum = 1023, Width = 80 };
    private readonly Button _writeSim = new() { Text = "Write SIM_Inputs", AutoSize = true };
    private readonly Button _modeOn = new() { Text = "SIM_MODE = 1", AutoSize = true };
    private readonly Button _modeOff = new() { Text = "SIM_MODE = 0", AutoSize = true };
    private readonly Label _forceState = new() { AutoSize = true, MaximumSize = new Size(900, 0), Padding = new Padding(0, 6, 0, 0) };
    private readonly TextBox _log = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font(FontFamily.GenericMonospace, 9) };
    private bool _syncingBits;

    private sealed class Row
    {
        public required TagConfig Tag { get; init; }
        public required string Group { get; init; }
        public int Order { get; init; }
        public string Name => Tag.BrowseName;
        public string Address => Tag.Address;
        public string Type => Tag.DataType.ToString();
        public string Value { get; set; } = "";
        public string Bits { get; set; } = "";
        public string Status { get; set; } = "";
        public string Access => WritePolicy.CheckServerWritable(Tag) is null ? "sim write" : "read-only";
        public object? Raw { get; set; }
    }

    public IoSimForm(ProjectConfig config, string endpoint, bool trust, string? machineName)
    {
        _config = config;
        Text = Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppSetup) + " - I/O sim panel (OPC UA)";
        Width = 1150;
        Height = 820;
        StartPosition = FormStartPosition.CenterParent;
        _endpoint.Text = endpoint;
        _trust.Checked = trust;
        foreach (MachineConfig m in config.Machines) _machine.Items.Add(m.Name);
        int idx = machineName is null ? -1 : config.Machines.FindIndex(m => m.Name == machineName);
        if (_machine.Items.Count > 0) _machine.SelectedIndex = idx >= 0 ? idx : 0;
        BuildLayout();
        _machine.SelectedIndexChanged += (_, _) => LoadRows();
        _timer.Tick += async (_, _) => await RefreshAsync();
        FormClosing += async (_, _) => await DisconnectAsync();
        LoadRows();
    }

    private MachineConfig? Machine => _machine.SelectedIndex < 0 ? null : _config.Machines[_machine.SelectedIndex];

    private void BuildLayout()
    {
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(6), WrapContents = false };
        top.Controls.AddRange(new Control[] { Lbl("Machine:"), _machine, Lbl("  Server endpoint:"), _endpoint, _trust, _connect, _login, _session });
        _connect.Click += async (_, _) => await ToggleConnectAsync(null);
        _login.Click += async (_, _) => await LoginAsync();

        var info = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 54, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        info.Controls.AddRange(new Control[] { _target, _plcState });

        _grid.Columns.Add(Col(nameof(Row.Group), "Group", 90));
        _grid.Columns.Add(Col(nameof(Row.Name), "Browse name", 150));
        _grid.Columns.Add(Col(nameof(Row.Address), "Address", 90));
        _grid.Columns.Add(Col(nameof(Row.Type), "Type", 70));
        _grid.Columns.Add(Col(nameof(Row.Value), "Value", 90));
        var bits = Col(nameof(Row.Bits), "Bits 15..0", 170);
        bits.DefaultCellStyle.Font = new Font(FontFamily.GenericMonospace, 9);
        _grid.Columns.Add(bits);
        _grid.Columns.Add(Col(nameof(Row.Access), "Panel", 75));
        var status = Col(nameof(Row.Status), "Status", 150);
        status.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        _grid.Columns.Add(status);
        _grid.DataSource = _rows;

        var force = new GroupBox { Text = "Sim force (v1: SIM_Inputs B10:0 and SIM_MODE B11:0/0 only, through the OPC UA server write policy)", Dock = DockStyle.Bottom, Height = 150 };
        var bitsRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };
        bitsRow.Controls.Add(Lbl("SIM_Inputs bits:"));
        for (int b = 9; b >= 0; b--)
        {
            var cb = new CheckBox { Text = b.ToString(System.Globalization.CultureInfo.InvariantCulture), AutoSize = true, Tag = b };
            cb.CheckedChanged += (_, _) => BitsToValue();
            _simBits[b] = cb;
            bitsRow.Controls.Add(cb);
        }
        bitsRow.Controls.AddRange(new Control[] { Lbl("  = value"), _simValue, _writeSim });
        _simValue.ValueChanged += (_, _) => ValueToBits();
        _writeSim.Click += async (_, _) => await WriteSimInputsAsync();
        var modeRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, WrapContents = false };
        modeRow.Controls.AddRange(new Control[] { Lbl("SIM_MODE:"), _modeOn, _modeOff,
            Lbl(" Emulator input force API: not hooked up yet. I:0, S, O and B11:0/1 are never written from here.") });
        _modeOn.Click += async (_, _) => await WriteSimModeAsync(true);
        _modeOff.Click += async (_, _) => await WriteSimModeAsync(false);
        var stateRow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        stateRow.Controls.Add(_forceState);
        force.Controls.Add(stateRow);
        force.Controls.Add(modeRow);
        force.Controls.Add(bitsRow);

        var logPanel = new Panel { Dock = DockStyle.Bottom, Height = 120, Padding = new Padding(4) };
        logPanel.Controls.Add(_log);

        Controls.Add(_grid);
        Controls.Add(_missing);
        _missing.Dock = DockStyle.Top;
        Controls.Add(force);
        Controls.Add(logPanel);
        Controls.Add(info);
        Controls.Add(top);
        UpdateForceControls();
    }

    private static DataGridViewTextBoxColumn Col(string prop, string header, int width) =>
        new() { DataPropertyName = prop, HeaderText = header, Width = width, SortMode = DataGridViewColumnSortMode.NotSortable };

    private static Label Lbl(string t) => new() { Text = t, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

    // ---------- rows ----------

    private static (string Group, int Order) GroupOf(TagConfig t)
    {
        if (!PcccAddress.TryParse(t.Address, out PcccAddress? a, out _)) return ("Other", 9);
        return a!.FileType switch
        {
            "I" => ("Inputs I", 0),
            "O" => ("Outputs O", 1),
            "B" when a.FileNumber == 10 => ("B10 sim", 2),
            "B" when a.FileNumber == 11 => ("B11 sim", 3),
            "B" when a.FileNumber == 12 => ("B12 eff", 4),
            "T" => ("T timers", 5),
            "C" => ("C counters", 6),
            _ => ("Other " + a.FileType + a.FileNumber, 7),
        };
    }

    private void LoadRows()
    {
        _rows.Clear();
        MachineConfig? m = Machine;
        if (m == null) { _target.Text = "No machines in this config."; return; }
        bool loop = MachineCompare.IsLoopback(m.PlcIp);
        _target.Text = loop
            ? $"Target: {m.Name} at {m.PlcIp}:{m.Port} (loopback, emulator on this PC)"
            : $"Target: {m.Name} at {m.PlcIp}:{m.Port} (NOT loopback: this may be a REAL PLC)";
        _target.ForeColor = loop ? Color.DarkGreen : Color.DarkRed;
        foreach (TagConfig t in m.Tags.Where(t => ConfigStore.IsSafeName(t.BrowseName))
                     .Select(t => (t, g: GroupOf(t))).OrderBy(x => x.g.Order).ThenBy(x => x.t.Address, StringComparer.Ordinal).Select(x => x.t))
        {
            (string g, int o) = GroupOf(t);
            _rows.Add(new Row { Tag = t, Group = g, Order = o });
        }
        var want = new List<string>();
        bool Has(Func<PcccAddress, bool> f) => m.Tags.Any(t => PcccAddress.TryParse(t.Address, out PcccAddress? a, out _) && f(a!));
        if (!Has(a => a.FileType == "I")) want.Add("I words");
        if (!Has(a => a.FileType == "O")) want.Add("O words");
        if (!Has(a => a.FileType == "T" && a.SubElement == "ACC")) want.Add("T4 ACC");
        if (!Has(a => a.FileType == "T" && a.IsSubElementBit)) want.Add("T4 EN/TT/DN");
        if (!Has(a => a.FileType == "C" && a.SubElement == "ACC")) want.Add("C5 ACC");
        _missing.Text = want.Count == 0 ? "" :
            "Not in this machine's tag map, so not shown: " + string.Join(", ", want) +
            ". The panel shows only what the server publishes; add tags in the config (read-only) to see them.";
        UpdateForceControls();
    }

    private TagConfig? Whitelisted(string address, TagDataType type)
    {
        PcccAddress.TryParse(address, out PcccAddress? want, out _);
        return Machine?.Tags.FirstOrDefault(t => t.DataType == type && PcccAddress.TryParse(t.Address, out PcccAddress? a, out _) && a == want
                                                 && WritePolicy.CheckServerWritable(t) is null);
    }

    private TagConfig? SimInputsTag => Whitelisted(WritePolicy.HardWhitelist[0].Address, WritePolicy.HardWhitelist[0].Type);
    private TagConfig? SimModeTag => Whitelisted(WritePolicy.HardWhitelist[1].Address, WritePolicy.HardWhitelist[1].Type);
    private Row? PermissiveRow => _rows.FirstOrDefault(r => r.Tag.DataType == TagDataType.BOOL
        && PcccAddress.TryParse(r.Tag.Address, out PcccAddress? a, out _) && PcccAddress.TryParse(WritePolicy.PermissiveAddress, out PcccAddress? p, out _) && a == p);

    // ---------- connection ----------

    private string ResolvedEndpoint => _endpoint.Text.Trim().Replace("{hostname}", System.Net.Dns.GetHostName(), StringComparison.OrdinalIgnoreCase);

    private async Task ToggleConnectAsync(IUserIdentity? identity)
    {
        if (_ua != null && identity == null) { await DisconnectAsync(); return; }
        await DisconnectAsync();
        _connect.Enabled = _login.Enabled = false;
        try
        {
            string pki = Path.Combine(AppContext.BaseDirectory, "pki-config-app");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            _session.Text = "Connecting...";
            _ua = await UaReadClient.ConnectAsync(ResolvedEndpoint, _trust.Checked, pki, cts.Token, identity: identity);
            _user = identity?.DisplayName;
            _session.Text = _user == null ? "Connected, anonymous (read-only)" : $"Connected as {_user}";
            _session.ForeColor = Color.DarkGreen;
            _connect.Text = "Disconnect";
            Log($"Connected to {ResolvedEndpoint} as {_user ?? "anonymous"}.");
            _timer.Start();
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            _ua = null; _user = null;
            _session.Text = "Connect failed";
            _session.ForeColor = Color.DarkRed;
            Log("Connect failed: " + ex.Message);
        }
        finally
        {
            _connect.Enabled = _login.Enabled = true;
            UpdateForceControls();
        }
    }

    private async Task DisconnectAsync()
    {
        _timer.Stop();
        UaReadClient? ua = _ua;
        _ua = null; _user = null;
        if (ua != null) { try { await ua.DisposeAsync(); } catch { } Log("Disconnected."); }
        if (IsDisposed) return;
        _connect.Text = "Connect (read-only)";
        _session.Text = "Not connected";
        _session.ForeColor = Color.DimGray;
        _plcState.Text = "PLC connection: (not connected)";
        foreach (Row r in _rows) { r.Value = r.Bits = r.Status = ""; r.Raw = null; }
        _grid.Invalidate();
        UpdateForceControls();
    }

    private async Task LoginAsync()
    {
        using var dlg = new LoginDialog();
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        // The identity keeps the password bytes for session reconnects; they are not stored anywhere else.
        await ToggleConnectAsync(new UserIdentity(dlg.UserName, dlg.TakePassword()));
    }

    // ---------- live values ----------

    private async Task RefreshAsync()
    {
        if (_ua == null || _busy || Machine is not MachineConfig m) return;
        _busy = true;
        try
        {
            string prefix = $"{_config.ProjectName}/{m.Name}/";
            var ids = new List<NodeId>
            {
                _ua.StudioNodeId(prefix + "Diagnostics/State"),
                _ua.StudioNodeId(prefix + "Diagnostics/LastError"),
                _ua.StudioNodeId(prefix + "Diagnostics/PlcEndpoint"),
            };
            ids.AddRange(_rows.Select(r => _ua.StudioNodeId(prefix + r.Tag.BrowseName)));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            List<DataValue> v = await _ua.ReadManyAsync(ids, cts.Token);
            if (!ReferenceEquals(m, Machine)) return;
            string state = StatusCode.IsGood(v[0].StatusCode) ? v[0].WrappedValue.ToString() ?? "" : "not published (" + v[0].StatusCode + ")";
            string err = StatusCode.IsGood(v[1].StatusCode) ? v[1].WrappedValue.ToString() ?? "" : "";
            string ep = StatusCode.IsGood(v[2].StatusCode) ? v[2].WrappedValue.ToString() ?? "" : "";
            _plcState.Text = $"PLC connection: {state}{(ep.Length > 0 ? "  endpoint " + ep : "")}{(err.Length > 0 ? "  last error: " + err : "")}";
            _plcState.ForeColor = state == "Connected" ? Color.DarkGreen : Color.DarkRed;
            for (int i = 0; i < _rows.Count; i++)
            {
                Row r = _rows[i];
                DataValue d = v[i + 3];
                r.Status = d.StatusCode.ToString() ?? "";
                if (StatusCode.IsBad(d.StatusCode) || d.WrappedValue.IsNull) { r.Value = r.Bits = ""; r.Raw = null; continue; }
                object? raw = d.WrappedValue.AsBoxedObject();
                r.Raw = raw;
                r.Value = raw switch { bool b => b ? "1" : "0", _ => Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture) ?? "" };
                r.Bits = raw is short s && r.Tag.DataType == TagDataType.INT16 ? BitString(s) : "";
            }
            _grid.Invalidate();
        }
        catch (Exception ex)
        {
            _plcState.Text = "PLC connection: read failed: " + ex.Message;
            _plcState.ForeColor = Color.DarkRed;
        }
        finally
        {
            _busy = false;
            UpdateForceControls();
        }
    }

    private static string BitString(short s)
    {
        string b = Convert.ToString((ushort)s, 2).PadLeft(16, '0');
        return $"{b[..4]} {b[4..8]} {b[8..12]} {b[12..]}";
    }

    // ---------- force ----------

    private void BitsToValue()
    {
        if (_syncingBits) return;
        int v = 0;
        for (int b = 0; b <= 9; b++) if (_simBits[b].Checked) v |= 1 << b;
        _syncingBits = true;
        _simValue.Value = Math.Clamp(v, (int)_simValue.Minimum, (int)_simValue.Maximum);
        _syncingBits = false;
    }

    private void ValueToBits()
    {
        if (_syncingBits) return;
        _syncingBits = true;
        int v = (int)_simValue.Value;
        for (int b = 0; b <= 9; b++) _simBits[b].Checked = ((v >> b) & 1) == 1;
        _syncingBits = false;
    }

    /// <summary>Why writes are not possible right now, or null when the panel may try (the server still decides).</summary>
    private string? ForceBlocker()
    {
        if (!_config.Server.WritesEnabled) return "server.writesEnabled is false in this config, so the server refuses every write.";
        if (_ua == null) return "Not connected to the server.";
        if (_user == null) return "Connected anonymously (read-only). Use \"Log in as Operator...\" to write.";
        if (SimInputsTag == null && SimModeTag == null) return "This machine has no writable B10:0 (INT16) or B11:0/0 (BOOL) tag in its tag map.";
        Row? p = PermissiveRow;
        if (p == null) return "The permissive B11:0/1 is not in this machine's tag map, so the panel cannot show it (the server still reads it before each write).";
        if (p.Raw is not bool ok) return "Permissive B11:0/1 has not been read yet.";
        if (!ok) return "Permissive B11:0/1 is 0. The PLC does not allow sim writes now (set it in the PLC program, not from here).";
        return null;
    }

    private void UpdateForceControls()
    {
        if (IsDisposed) return;
        string? why = ForceBlocker();
        bool can = why == null;
        _writeSim.Enabled = can && SimInputsTag != null;
        _modeOn.Enabled = _modeOff.Enabled = can && SimModeTag != null;
        foreach (CheckBox? cb in _simBits) if (cb != null) cb.Enabled = SimInputsTag != null;
        _simValue.Enabled = SimInputsTag != null;
        if (SimInputsTag is TagConfig t)
        {
            _simValue.Minimum = Math.Max(0, t.MinValue ?? 0);
            _simValue.Maximum = Math.Min(1023, t.MaxValue ?? 1023);
        }
        _forceState.Text = can
            ? $"Ready. Writes go through the server as {_user}; it re-reads B11:0/1 before each write and logs every attempt."
            : "Writes off: " + why;
        _forceState.ForeColor = can ? Color.DarkGreen : Color.DarkRed;
    }

    private bool ConfirmRealPlc(string what)
    {
        MachineConfig m = Machine!;
        if (MachineCompare.IsLoopback(m.PlcIp)) return true;
        return MessageBox.Show(this, $"{m.Name} is at {m.PlcIp}:{m.Port}, which is not loopback and may be the real PLC.\r\n\r\nWrite {what}?",
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private async Task WriteSimInputsAsync()
    {
        if (SimInputsTag is not TagConfig t) return;
        short value = (short)_simValue.Value;
        // B10:0 is the whitelisted INT16 sim word: the panel sends the whole word value
        // the operator set, as the bench SIM_SHIM does. Only this panel writes B10:0.
        if (!ConfirmRealPlc($"{t.BrowseName} ({t.Address}) = {value}")) return;
        await WriteAsync(t, Variant.From(value), value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private async Task WriteSimModeAsync(bool on)
    {
        if (SimModeTag is not TagConfig t) return;
        if (!ConfirmRealPlc($"{t.BrowseName} ({t.Address}) = {(on ? 1 : 0)}")) return;
        await WriteAsync(t, Variant.From(on), on ? "1" : "0");
    }

    private async Task WriteAsync(TagConfig t, Variant value, string text)
    {
        if (_ua == null || Machine is not MachineConfig m) return;
        if (ForceBlocker() is string why) { Log("Not written: " + why); return; }
        _writeSim.Enabled = _modeOn.Enabled = _modeOff.Enabled = false;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            NodeId node = _ua.StudioNodeId($"{_config.ProjectName}/{m.Name}/{t.BrowseName}");
            StatusCode sc = await _ua.WriteAsync(node, value, cts.Token);
            Log($"Write {t.BrowseName} ({t.Address}) = {text} on {m.Name}: {sc}{(StatusCode.IsGood(sc) ? "" : " (refused by the server; see its audit log)")}");
            await Task.Delay(300);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Log($"Write {t.BrowseName} failed: {ex.Message}");
        }
        finally
        {
            UpdateForceControls();
        }
    }

    // HookPointForEmulatorForceApi: the team's emulator will have an input-force API
    // (plan phase 2). Its transport and calls are not published yet. When they are,
    // add a separate "Emulator force" group here that is enabled only for a
    // loopback machine, and keep it out of the OPC UA write path above.

    private void Log(string line)
    {
        if (IsDisposed) return;
        _log.AppendText($"{DateTime.Now:HH:mm:ss} {line}\r\n");
    }
}

/// <summary>User name and password for an OPC UA login. The password is cleared after use.</summary>
internal sealed class LoginDialog : Form
{
    private readonly TextBox _name = new() { Width = 200 };
    private readonly TextBox _pw = new() { Width = 200, UseSystemPasswordChar = true };

    public string UserName => _name.Text.Trim();

    public LoginDialog()
    {
        Text = "Log in as Operator";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(10), Dock = DockStyle.Fill };
        void Row(string label, Control c) { t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) }); t.Controls.Add(c); }
        Row("User name", _name);
        Row("Password", _pw);
        t.Controls.Add(new Label());
        t.Controls.Add(new Label { Text = "An Operator user from the Users window. Sent only to the OPC UA server (encrypted session).", AutoSize = true, MaximumSize = new Size(300, 0) });
        var ok = new Button { Text = "Log in", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) =>
        {
            if (UserName.Length == 0 || _pw.TextLength == 0) MessageBox.Show(this, "Enter a user name and password.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else DialogResult = DialogResult.OK;
        };
        var b = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        b.Controls.AddRange(new Control[] { cancel, ok });
        t.Controls.Add(new Label());
        t.Controls.Add(b);
        Controls.Add(t);
        AcceptButton = ok;
        CancelButton = cancel;
        FormClosed += (_, _) => { if (DialogResult != DialogResult.OK) _pw.Clear(); };
    }

    public byte[] TakePassword()
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(_pw.Text);
        _pw.Clear();
        return bytes;
    }
}
