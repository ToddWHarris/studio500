// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio 500 OPC setup app (Windows). Edits the per-project JSON config, shows live
// values from the running Studio500.Server over OPC UA, and runs the read-only
// PLC probe. Phase 1: there is no write code path anywhere in this app. The
// write controls are present only to show they are locked.

using System.ComponentModel;
using Studio500.Core.Config;
using Studio500.Core.Security;
using Studio500.Core.Plc;
using Studio500.Ua;
using Opc.Ua;
using Studio500.Core;

namespace Studio500.Config;

public sealed class MainForm : Form
{
    private const string WritesLockedNote = "This app does not write. Writable is set in the JSON file (N/B words, B bits only) and used by Studio500.Client plc-write and, for whitelisted tags and Operator users, by the OPC UA server";

    private ProjectConfig _config = NewConfig();
    private string? _path;
    private bool _dirty;
    private UaReadClient? _ua;
    private readonly System.Windows.Forms.Timer _liveTimer = new() { Interval = 1000 };
    private bool _liveBusy;

    // Project and endpoint
    private readonly TextBox _projectName = new() { Width = 220 };
    private readonly TextBox _endpoint = new() { Width = 300, Text = "opc.tcp://{hostname}:4840/Studio500" };
    private readonly CheckBox _trustServer = new() { Text = "Trust server cert (local test)", AutoSize = true };
    private readonly Button _connect = new() { Text = "Connect to server", AutoSize = true };
    private readonly Label _serverStatus = new() { Text = "Not connected", AutoSize = true, ForeColor = Color.DimGray };

    // Machines
    private readonly ListBox _machines = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly TextBox _mName = new() { Width = 180 };
    private readonly TextBox _mIp = new() { Width = 140 };
    private readonly NumericUpDown _mPort = new() { Minimum = 1, Maximum = 65535, Value = 44818, Width = 80 };
    private readonly TextBox _mPath = new() { Width = 140 };
    private readonly NumericUpDown _mPoll = new() { Minimum = 50, Maximum = 600000, Value = 1000, Width = 80, Increment = 100 };
    private readonly NumericUpDown _mTimeout = new() { Minimum = 100, Maximum = 60000, Value = 2000, Width = 80, Increment = 100 };
    private readonly CheckBox _mEnabled = new() { Text = "Enabled", AutoSize = true, Checked = true };
    private readonly Label _machineStatus = new() { Text = "Connection: (server not connected)", AutoSize = true };
    private readonly Button _testPlc = new() { Text = "Test PLC connection (read-only)", AutoSize = true };

    // Tags
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = true };
    private BindingList<TagConfig> _tagRows = new();
    private readonly Dictionary<TagConfig, (string Value, string Status)> _live = new();

    // Locked write controls (phase 2 placeholder; no handlers are attached)
    private readonly TextBox _writeValue = new() { Width = 120, Enabled = false, ReadOnly = true };
    private readonly Button _writeButton = new() { Text = "Write", Enabled = false, AutoSize = true };

    private readonly TextBox _log = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font(FontFamily.GenericMonospace, 9) };
    private bool _loadingMachine;

    public MainForm(string? path)
    {
        Text = Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppSetup);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Width = 1250;
        Height = 820;
        StartPosition = FormStartPosition.CenterScreen;
        BuildLayout();
        _liveTimer.Tick += async (_, _) => await RefreshLiveAsync();
        FormClosing += OnClosing;
        if (path != null && File.Exists(path)) OpenFile(path); else ShowConfig();
    }

    private static ProjectConfig NewConfig() => new() { ProjectName = "NewProject" };

    private void BuildLayout()
    {
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add("&New", null, (_, _) => { if (ConfirmDiscard()) { _config = NewConfig(); _path = null; ShowConfig(); } });
        file.DropDownItems.Add("&Open...", null, (_, _) => OpenDialog());
        file.DropDownItems.Add("&Save", null, (_, _) => Save(false));
        file.DropDownItems.Add("Save &As...", null, (_, _) => Save(true));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("E&xit", null, (_, _) => Close());
        menu.Items.Add(file);
        menu.Items.Add(new ToolStripMenuItem("&Validate", null, (_, _) => ShowValidation(true)));
        menu.Items.Add(new ToolStripMenuItem("&Users...", null, (_, _) => OpenUsers()));
        menu.Items.Add(new ToolStripMenuItem("Regenerate &certificate...", null, async (_, _) => await RegenerateCertificate()));
        menu.Items.Add(new ToolStripMenuItem("&Ladder editor (offline)...", null, (_, _) => new Ladder.LadderForm().Show(this)));
        // I/O sim panel: OPC UA only, writes only SIM_Inputs (B10:0) and SIM_MODE (B11:0/0) through the server's write policy.
        menu.Items.Add(new ToolStripMenuItem("&I/O sim panel...", null, (_, _) => new IoSimForm(_config, _endpoint.Text.Trim(), _trustServer.Checked, _shown?.Name).Show(this)));
        MainMenuStrip = menu;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(6), WrapContents = false };
        top.Controls.AddRange(new Control[]
        {
            Lbl("Project:"), _projectName, Lbl("   Server endpoint:"), _endpoint, _trustServer, _connect, _serverStatus,
        });
        _projectName.TextChanged += (_, _) => { _config.ProjectName = _projectName.Text.Trim(); MarkDirty(); };
        _connect.Click += async (_, _) => await ToggleConnectAsync();

        // Left: machines
        var left = new Panel { Dock = DockStyle.Left, Width = 230, Padding = new Padding(6) };
        var mButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 36 };
        var add = new Button { Text = "Add machine", AutoSize = true };
        var del = new Button { Text = "Delete", AutoSize = true };
        add.Click += (_, _) => AddMachine();
        del.Click += (_, _) => DeleteMachine();
        mButtons.Controls.AddRange(new Control[] { add, del });
        left.Controls.Add(_machines);
        left.Controls.Add(mButtons);
        left.Controls.Add(new Label { Text = "Machines", Dock = DockStyle.Top, Height = 20, Font = new Font(Font, FontStyle.Bold) });
        _machines.SelectedIndexChanged += (_, _) => ShowMachine();

        // Machine details
        var details = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 74, Padding = new Padding(4) };
        details.Controls.AddRange(new Control[]
        {
            Lbl("Name"), _mName, Lbl("PLC IP"), _mIp, Lbl("Port"), _mPort, Lbl("Path"), _mPath,
            Lbl("Poll ms"), _mPoll, Lbl("Timeout ms"), _mTimeout, _mEnabled, _testPlc, _machineStatus,
        });
        _mName.Leave += (_, _) => ApplyMachine();
        _mIp.Leave += (_, _) => ApplyMachine();
        _mPath.Leave += (_, _) => ApplyMachine();
        _mPort.ValueChanged += (_, _) => ApplyMachine();
        _mPoll.ValueChanged += (_, _) => ApplyMachine();
        _mTimeout.ValueChanged += (_, _) => ApplyMachine();
        _mEnabled.CheckedChanged += (_, _) => ApplyMachine();
        _testPlc.Click += async (_, _) => await TestPlcAsync();

        // Tag grid
        BuildGrid();

        // Locked writes
        var writes = new GroupBox { Text = "Writes (phase 2)", Dock = DockStyle.Bottom, Height = 58 };
        var wflow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        var lockNote = new Label { Text = "\U0001F512 " + WritesLockedNote, AutoSize = true, ForeColor = Color.DarkRed, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(0, 6, 0, 0) };
        wflow.Controls.AddRange(new Control[] { Lbl("Value"), _writeValue, _writeButton, lockNote });
        writes.Controls.Add(wflow);
        writes.Enabled = false; // greyed out as a whole; nothing in it does anything
        var tip = new ToolTip();
        tip.SetToolTip(_writeButton, WritesLockedNote);
        tip.SetToolTip(_writeValue, WritesLockedNote);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };
        right.Controls.Add(_grid);
        right.Controls.Add(writes);
        right.Controls.Add(details);

        var logPanel = new Panel { Dock = DockStyle.Bottom, Height = 170, Padding = new Padding(4) };
        logPanel.Controls.Add(_log);

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(logPanel);
        Controls.Add(top);
        Controls.Add(menu);
    }

    private void BuildGrid()
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(TagConfig.BrowseName), HeaderText = "Browse name", Width = 170 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(TagConfig.Address), HeaderText = "PLC address", Width = 100 });
        var type = new DataGridViewComboBoxColumn { DataPropertyName = nameof(TagConfig.DataType), HeaderText = "Data type", Width = 110, DataSource = Enum.GetValues<TagDataType>(), ValueType = typeof(TagDataType) };
        _grid.Columns.Add(type);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(TagConfig.Count), HeaderText = "Count", Width = 55 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(TagConfig.Description), HeaderText = "Description", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        // Writable: shown, not editable here. This app never writes.
        _grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = "Writable", DataPropertyName = nameof(TagConfig.Writable), HeaderText = "Writable (locked)", Width = 95, ReadOnly = true,
            ToolTipText = WritesLockedNote,
            DefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.Gainsboro, ForeColor = Color.Gray },
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Live", HeaderText = "Live value", Width = 160, ReadOnly = true, DefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.Honeydew } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "Status", Width = 160, ReadOnly = true, DefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.Honeydew } });

        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _tagRows.Count) return;
            string col = _grid.Columns[e.ColumnIndex].Name;
            if (col is "Live" or "Status")
            {
                // Rows with no live value yet (server not connected, or a tag the
                // server did not publish) have no _live entry, so the default tuple
                // holds null strings. A null formatted value with FormattingApplied
                // makes the grid raise DataError "Formatted value of the cell has a
                // wrong type" (the cell style NullValue is "", not null), once per
                // painted cell. Always hand the grid a string.
                string? text = _live.TryGetValue(_tagRows[e.RowIndex], out var lv)
                    ? (col == "Live" ? lv.Value : lv.Status)
                    : null;
                e.Value = text ?? "";
                e.FormattingApplied = true;
            }
        };
        _grid.RowValidating += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _tagRows.Count) return;
            TagConfig t = _tagRows[e.RowIndex];
            string? err = string.IsNullOrWhiteSpace(t.BrowseName) && string.IsNullOrWhiteSpace(t.Address) ? null : RowError(t);
            _grid.Rows[e.RowIndex].ErrorText = err ?? "";
        };
        _grid.CellEndEdit += (_, _) => MarkDirty();
        _grid.UserDeletedRow += (_, _) => MarkDirty();
        _grid.DataError += (_, e) => { e.ThrowException = false; Log("Grid input error: " + e.Exception?.Message); };
        _grid.DefaultValuesNeeded += (_, e) =>
        {
            e.Row.Cells[2].Value = TagDataType.INT16;
            e.Row.Cells[3].Value = 1;
        };
    }

    private static string? RowError(TagConfig t)
    {
        if (!ConfigStore.IsSafeName(t.BrowseName)) return "Browse name: letters, digits, '_', '-', '.' only.";
        if (string.Equals(t.BrowseName, ConfigStore.ReservedMachineChildName, StringComparison.OrdinalIgnoreCase)) return "'Diagnostics' is reserved.";
        return PcccAddress.ValidateTag(t);
    }

    private static Label Lbl(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };

    // ---------- config file ----------

    private void OpenDialog()
    {
        if (!ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog { Filter = "Studio 500 config (*.json)|*.json|All files|*.*" };
        if (dlg.ShowDialog(this) == DialogResult.OK) OpenFile(dlg.FileName);
    }

    private void OpenFile(string path)
    {
        try
        {
            _config = ConfigStore.Load(path);
            _path = path;
            _endpoint.Text = _config.Server.EndpointUrl;
            ShowConfig();
            Log($"Opened {path}");
            ShowValidation(false);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Cannot open config", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void Save(bool saveAs)
    {
        _grid.EndEdit();
        ApplyMachine();
        DropBlankRows();
        List<string> errors = ConfigStore.Validate(_config);
        if (errors.Count > 0)
        {
            MessageBox.Show(this, "Fix these before saving. The server would refuse this config.\r\n\r\n" + string.Join("\r\n", errors),
                "Config not valid", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (saveAs || _path == null)
        {
            using var dlg = new SaveFileDialog { Filter = "Studio 500 config (*.json)|*.json", FileName = _config.ProjectName + ".json" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            _path = dlg.FileName;
        }
        if (Uri.TryCreate(_endpoint.Text.Trim().Replace("{hostname}", System.Net.Dns.GetHostName(), StringComparison.OrdinalIgnoreCase), UriKind.Absolute, out _)) _config.Server.EndpointUrl = _endpoint.Text.Trim();
        // Writable is not editable here (column is read-only); it is saved as loaded.
        ConfigStore.Save(_config, _path);
        _dirty = false;
        UpdateTitle();
        Log($"Saved {_path}. A Studio500.Server watching this file reloads it in about 2 seconds (clients reconnect).");
    }

    private void DropBlankRows()
    {
        foreach (MachineConfig m in _config.Machines)
            m.Tags.RemoveAll(t => string.IsNullOrWhiteSpace(t.BrowseName) && string.IsNullOrWhiteSpace(t.Address));
    }

    private void ShowValidation(bool popup)
    {
        _grid.EndEdit();
        ApplyMachine();
        DropBlankRows();
        List<string> errors = ConfigStore.Validate(_config);
        string msg = errors.Count == 0 ? "Config is valid." : string.Join("\r\n", errors);
        Log(errors.Count == 0 ? "Validation: OK" : "Validation problems:\r\n  " + string.Join("\r\n  ", errors));
        if (popup) MessageBox.Show(this, msg, "Validation", MessageBoxButtons.OK, errors.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private bool ConfirmDiscard() =>
        !_dirty || MessageBox.Show(this, "Discard unsaved changes?", "Unsaved changes", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    /// <summary>Opens the Users page for server.usersFile, resolved next to the saved config like the server does.</summary>
    private void OpenUsers()
    {
        string usersFile = UsersLocation.Resolve(configPath: _path);
        using var f = new UsersForm(usersFile, Log);
        f.ShowDialog(this);
    }

    /// <summary>Same as Studio500.Server --regenerate-cert: backup of the pki folder, then a new RSA 2048 SHA256
    /// server certificate for this PC's host name, current IPv4 addresses and server.certificateExtraDomains.</summary>
    private async Task RegenerateCertificate()
    {
        if (_path == null)
        {
            MessageBox.Show(this, "Save or open a config first. The server pki folder (server.pkiRoot) is resolved next to the config file.",
                "Regenerate certificate", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (System.Diagnostics.Process.GetProcessesByName("Studio500.Server").Length > 0)
        {
            MessageBox.Show(this, "Studio500.Server is running. Stop it first, then regenerate.", "Regenerate certificate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string pkiRoot = ConfigStore.ResolveRelative(_path, _config.Server.PkiRoot);
        string backupParent = Path.Combine(Path.GetDirectoryName(_path)!, "cert-backups");
        var domains = Studio500.Ua.ServerCertificateTool.DefaultDomains(_config.Server.CertificateExtraDomains);
        string msg = "Make a new server certificate?\r\n\r\n" +
            $"Names and addresses: {string.Join(", ", domains)}\r\nRSA 2048, SHA256, valid 12 months.\r\n\r\n" +
            $"The current pki folder is copied first to {backupParent}\\server-cert-<date-time>.\r\n\r\n" +
            "Every OPC UA client that trusted the old certificate (HMI, simulator, this app, the console client) must trust the new one before it can connect again.";
        if (MessageBox.Show(this, msg, "Regenerate certificate", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            Studio500.Ua.CertRegenResult r = await Studio500.Ua.ServerCertificateTool.RegenerateAsync(pkiRoot, backupParent, _config.Server.CertificateExtraDomains);
            Log($"Certificate regenerated: {r.Thumbprint}, SAN {string.Join(", ", r.Domains)}, valid to {r.NotAfterUtc:yyyy-MM-dd} UTC. Backup {r.BackupFolder}.");
            MessageBox.Show(this, $"New server certificate {r.Thumbprint}\r\nSAN: {string.Join(", ", r.Domains)}\r\nValid to {r.NotAfterUtc:yyyy-MM-dd} UTC\r\nBackup: {r.BackupFolder}\r\n\r\nStart the server, then re-trust the new certificate on each client.",
                "Regenerate certificate", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log("Certificate regenerate failed: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Regenerate certificate", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void MarkDirty() { if (!_loadingMachine) { _dirty = true; UpdateTitle(); } }

    private void UpdateTitle() => Text = $"{Studio500.Core.StudioProduct.Title(Studio500.Core.StudioProduct.AppSetup)} - {(_path ?? "unsaved")}{(_dirty ? " *" : "")}";

    // ---------- machines ----------

    private void ShowConfig()
    {
        _loadingMachine = true;
        _projectName.Text = _config.ProjectName;
        _machines.Items.Clear();
        foreach (MachineConfig m in _config.Machines) _machines.Items.Add(m.Name);
        _loadingMachine = false;
        if (_machines.Items.Count > 0) _machines.SelectedIndex = 0; else ShowMachine();
        _dirty = false;
        UpdateTitle();
    }

    private MachineConfig? Selected =>
        _machines.SelectedIndex >= 0 && _machines.SelectedIndex < _config.Machines.Count ? _config.Machines[_machines.SelectedIndex] : null;

    private MachineConfig? _shown;

    private void ShowMachine()
    {
        _grid.EndEdit();
        _loadingMachine = true;
        _shown = Selected;
        MachineConfig? m = _shown;
        foreach (Control c in new Control[] { _mName, _mIp, _mPort, _mPath, _mPoll, _mTimeout, _mEnabled, _testPlc, _grid }) c.Enabled = m != null;
        if (m != null)
        {
            _mName.Text = m.Name;
            _mIp.Text = m.PlcIp;
            _mPort.Value = Math.Clamp(m.Port, 1, 65535);
            _mPath.Text = m.Path ?? "";
            _mPoll.Value = Math.Clamp(m.PollIntervalMs, 50, 600000);
            _mTimeout.Value = Math.Clamp(m.TimeoutMs, 100, 60000);
            _mEnabled.Checked = m.Enabled;
            _tagRows = new BindingList<TagConfig>(m.Tags) { AllowNew = true };
        }
        else
        {
            _tagRows = new BindingList<TagConfig>();
        }
        _grid.DataSource = _tagRows;
        _live.Clear();
        _machineStatus.Text = "Connection: " + (_ua == null ? "(server not connected)" : "...");
        _loadingMachine = false;
    }

    private void ApplyMachine()
    {
        if (_loadingMachine || _shown == null) return;
        MachineConfig m = _shown;
        string newName = _mName.Text.Trim();
        bool changed = m.Name != newName || m.PlcIp != _mIp.Text.Trim() || m.Port != (int)_mPort.Value
            || (m.Path ?? "") != _mPath.Text.Trim() || m.PollIntervalMs != (int)_mPoll.Value
            || m.TimeoutMs != (int)_mTimeout.Value || m.Enabled != _mEnabled.Checked;
        if (!changed) return;
        m.Name = newName;
        m.PlcIp = _mIp.Text.Trim();
        m.Port = (int)_mPort.Value;
        m.Path = string.IsNullOrWhiteSpace(_mPath.Text) ? null : _mPath.Text.Trim();
        m.PollIntervalMs = (int)_mPoll.Value;
        m.TimeoutMs = (int)_mTimeout.Value;
        m.Enabled = _mEnabled.Checked;
        int i = _config.Machines.IndexOf(m);
        if (i >= 0 && (string?)_machines.Items[i] != m.Name)
        {
            _loadingMachine = true;
            _machines.Items[i] = m.Name;
            _loadingMachine = false;
        }
        MarkDirty();
    }

    private void AddMachine()
    {
        ApplyMachine();
        string name = "Machine" + (_config.Machines.Count + 1);
        // PLC IP left blank on purpose: it must be entered from the real network plan.
        _config.Machines.Add(new MachineConfig { Name = name, PlcIp = "" });
        _machines.Items.Add(name);
        _machines.SelectedIndex = _machines.Items.Count - 1;
        MarkDirty();
    }

    private void DeleteMachine()
    {
        MachineConfig? m = Selected;
        if (m == null) return;
        if (MessageBox.Show(this, $"Delete machine '{m.Name}' and its tag map?", "Delete machine", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        int i = _machines.SelectedIndex;
        _config.Machines.RemoveAt(i);
        _machines.Items.RemoveAt(i);
        _shown = null;
        if (_machines.Items.Count > 0) _machines.SelectedIndex = Math.Min(i, _machines.Items.Count - 1); else ShowMachine();
        MarkDirty();
    }

    // ---------- PLC probe ----------

    private async Task TestPlcAsync()
    {
        _grid.EndEdit();
        ApplyMachine();
        MachineConfig? m = Selected;
        if (m == null) return;
        if (string.IsNullOrWhiteSpace(m.PlcIp)) { MessageBox.Show(this, "Enter the PLC IP first."); return; }
        TagConfig? n = m.Tags.FirstOrDefault(t => t.DataType == TagDataType.INT16 && t.Address.StartsWith("N", StringComparison.OrdinalIgnoreCase));
        TagConfig? f = m.Tags.FirstOrDefault(t => t.DataType == TagDataType.FLOAT32);
        TagConfig? b = m.Tags.FirstOrDefault(t => t.DataType == TagDataType.BOOL);
        TagConfig? blk = m.Tags.FirstOrDefault(t => t.DataType == TagDataType.INT16_ARRAY);
        if (m.Tags.Count == 0) { MessageBox.Show(this, "This machine has no tags to read."); return; }
        string plan = $"Read-only probe of {m.PlcIp}:{m.Port}\r\n\r\nReads every tag in this machine's map: " +
                      string.Join(", ", m.Tags.Select(t => t.Address)) +
                      (n == null ? "" : $", then 100 timed reads of {n.Address}") + ".\r\n" +
                      "Addresses come from this machine's tag map. No writes.\r\n\r\nContinue?";
        if (MessageBox.Show(this, plan, "Test PLC connection", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        _testPlc.Enabled = false;
        try
        {
            var o = new ProbeOptions
            {
                PlcIp = m.PlcIp, Port = m.Port, Path = m.Path, TimeoutMs = m.TimeoutMs,
                IntAddress = n?.Address, FloatAddress = f?.Address, BitAddress = b?.Address,
                BlockAddress = blk?.Address, BlockCount = blk?.Count ?? 10,
                Tags = m.Tags.ToList(),
            };
            // Runs off the UI thread; output is marshalled back.
            await Task.Run(() => PlcProbe.RunAsync(o, line => BeginInvoke(() => Log(line)), CancellationToken.None));
        }
        catch (Exception ex)
        {
            Log("Probe error: " + ex.Message);
        }
        finally
        {
            _testPlc.Enabled = true;
        }
    }

    // ---------- live values over OPC UA ----------

    private async Task ToggleConnectAsync()
    {
        _connect.Enabled = false;
        try
        {
            if (_ua != null)
            {
                _liveTimer.Stop();
                await _ua.DisposeAsync();
                _ua = null;
                _serverStatus.Text = "Not connected";
                _serverStatus.ForeColor = Color.DimGray;
                _connect.Text = "Connect to server";
                _live.Clear();
                _grid.Invalidate();
                return;
            }
            string pki = Path.Combine(AppContext.BaseDirectory, "pki-config-app");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            _serverStatus.Text = "Connecting...";
            _ua = await UaReadClient.ConnectAsync(_endpoint.Text.Trim().Replace("{hostname}", System.Net.Dns.GetHostName(), StringComparison.OrdinalIgnoreCase), _trustServer.Checked, pki, cts.Token);
            _serverStatus.Text = "Connected (read-only)";
            _serverStatus.ForeColor = Color.DarkGreen;
            _connect.Text = "Disconnect";
            Log($"Connected to {_endpoint.Text.Trim()}. Client certificate folder: {pki}");
            _liveTimer.Start();
        }
        catch (Exception ex)
        {
            _ua = null;
            _serverStatus.Text = "Connect failed";
            _serverStatus.ForeColor = Color.DarkRed;
            Log("Connect failed: " + ex.Message + "\r\n  If the server rejected this app's certificate, move the .der from the server's pki/rejected/certs to pki/trusted/certs and retry.");
        }
        finally
        {
            _connect.Enabled = true;
        }
    }

    private async Task RefreshLiveAsync()
    {
        if (_ua == null || _liveBusy) return;
        MachineConfig? m = _shown;
        if (m == null) return;
        _liveBusy = true;
        try
        {
            // Values shown are what the RUNNING server publishes, which reflects the
            // last saved config, not unsaved edits in this window.
            string prefix = $"{_config.ProjectName}/{m.Name}/";
            var tags = m.Tags.Where(t => ConfigStore.IsSafeName(t.BrowseName)).ToList();
            var ids = new List<NodeId>
            {
                _ua.StudioNodeId(prefix + "Diagnostics/State"),
                _ua.StudioNodeId(prefix + "Diagnostics/LastError"),
            };
            ids.AddRange(tags.Select(t => _ua.StudioNodeId(prefix + t.BrowseName)));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            List<DataValue> values = await _ua.ReadManyAsync(ids, cts.Token);
            if (!ReferenceEquals(m, _shown)) return;

            DataValue state = values[0], err = values[1];
            _machineStatus.Text = StatusCode.IsGood(state.StatusCode)
                ? $"Connection: {state.WrappedValue} {(err.WrappedValue.ToString() is { Length: > 0 } e ? "(" + e + ")" : "")}"
                : $"Connection: not published by server ({state.StatusCode}). Save and let the server reload.";
            _machineStatus.ForeColor = state.WrappedValue.ToString() == "Connected" ? Color.DarkGreen : Color.DarkRed;
            _live.Clear();
            for (int i = 0; i < tags.Count; i++)
            {
                DataValue v = values[i + 2];
                _live[tags[i]] = (StatusCode.IsBad(v.StatusCode) ? "" : v.WrappedValue.ToString() ?? "", v.StatusCode.ToString() ?? "");
            }
            _grid.Invalidate();
        }
        catch (Exception ex)
        {
            _machineStatus.Text = "Connection: read failed: " + ex.Message;
            _machineStatus.ForeColor = Color.DarkRed;
        }
        finally
        {
            _liveBusy = false;
        }
    }

    private void Log(string line) => _log.AppendText($"{DateTime.Now:HH:mm:ss} {line}\r\n");

    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (!ConfirmDiscard()) { e.Cancel = true; return; }
        _liveTimer.Stop();
        if (_ua != null)
        {
            UaReadClient ua = _ua;
            _ua = null;
            try { await ua.DisposeAsync(); } catch { }
        }
    }
}
