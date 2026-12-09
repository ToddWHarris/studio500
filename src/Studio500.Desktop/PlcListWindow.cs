// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic > Comms > PLC List: the list of PLCs the Studio 500 Server reads. It replaces the Machines list
// that lived in Studio 500 Setup. Edits the Server project config through ServerConfigDoc, so the admin settings window
// (Topics) sees the same PLCs. Test connection is loopback only (127.0.0.1, ::1, localhost); a real PLC is never contacted here.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Config;
using Studio500.Core.Plc;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

public sealed class PlcListWindow : Window
{
    public const string WindowTitle = "PLC List";
    public const string AddButtonText = "Add PLC";
    public const string RemoveButtonText = "Remove";
    public const string TestButtonText = "Test connection";
    public const string SaveButtonText = "Save";
    public const string Intro = "The PLCs the Studio 500 Server reads. Each PLC needs a name, an address and a port. "
        + "Choose what outside OPC clients can see in Admin Settings > Topics (opened from the Launcher). Nothing here writes to a PLC.";

    readonly ServerConfigDoc _doc;
    readonly ListBox _list = new() { Width = 230, MinHeight = 220 };
    readonly TextBox _name = new() { Width = 200 };
    readonly TextBox _ip = new() { Width = 200, PlaceholderText = "for example 127.0.0.1" };
    readonly TextBox _port = new() { Width = 90, Text = "44818" };
    readonly TextBox _path = new() { Width = 120, PlaceholderText = "usually empty" };
    readonly TextBox _poll = new() { Width = 90, Text = "1000" };
    readonly TextBox _timeout = new() { Width = 90, Text = "2000" };
    readonly CheckBox _enabled = new() { Content = "Enabled (the Server reads this PLC)", IsChecked = true };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush };
    readonly TextBlock _fileLine = new() { FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
    readonly Button _add = new() { Content = AddButtonText, MinWidth = 90 };
    readonly Button _remove = new() { Content = RemoveButtonText, MinWidth = 90 };
    readonly Button _test = new() { Content = TestButtonText, MinWidth = 120 };
    readonly Button _save = new() { Content = SaveButtonText, MinWidth = 90, IsDefault = true };
    readonly Button _close = new() { Content = "Close", MinWidth = 90 };
    bool _loading;

    public ServerConfigDoc Doc => _doc;
    public UnsavedGuard Guard { get; }

    MachineConfig? Shown => _list.SelectedIndex >= 0 && _list.SelectedIndex < _doc.Config.Machines.Count ? _doc.Config.Machines[_list.SelectedIndex] : null;

    public PlcListWindow(ServerConfigDoc? doc = null)
    {
        _doc = doc ?? ServerConfigDoc.OpenDefaultOrNew();
        Title = WindowTitle;
        Width = 760; Height = 520; MinWidth = 640; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        StudioUi.Changed += () => { Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; };

        var intro = new TextBlock { Text = Intro, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush, Margin = new Thickness(0, 0, 0, 10) };

        var left = new DockPanel { Margin = new Thickness(0, 0, 12, 0) };
        var leftBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        leftBtns.Children.Add(_add); leftBtns.Children.Add(_remove);
        DockPanel.SetDock(leftBtns, Dock.Bottom);
        left.Children.Add(leftBtns);
        left.Children.Add(_list);

        var form = new StackPanel { Spacing = 6 };
        form.Children.Add(Ui.LabeledRow("Name", _name, 90));
        form.Children.Add(Ui.LabeledRow("PLC address", _ip, 90));
        form.Children.Add(Ui.LabeledRow("Port", _port, 90));
        form.Children.Add(Ui.LabeledRow("Path", _path, 90));
        form.Children.Add(Ui.LabeledRow("Poll (ms)", _poll, 90));
        form.Children.Add(Ui.LabeledRow("Timeout (ms)", _timeout, 90));
        form.Children.Add(_enabled);
        var testRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        testRow.Children.Add(_test);
        form.Children.Add(testRow);
        form.Children.Add(_status);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        bar.Children.Add(_save); bar.Children.Add(_close);

        var body = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(intro, Dock.Top);
        DockPanel.SetDock(_fileLine, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        body.Children.Add(intro);
        body.Children.Add(_fileLine);
        body.Children.Add(bar);
        body.Children.Add(left);
        body.Children.Add(form);
        Content = body;

        _list.SelectionChanged += (_, _) => ShowMachine();
        _add.Click += (_, _) => { _doc.AddMachine(); Refill(_doc.Config.Machines.Count - 1); };
        _remove.Click += async (_, _) => await RemoveAsync();
        _test.Click += async (_, _) => await TestAsync();
        _save.Click += async (_, _) => await SaveAsync();
        _close.Click += (_, _) => Close();
        foreach (var tb in new[] { _name, _ip, _port, _path, _poll, _timeout })
            tb.LostFocus += (_, _) => Apply();
        _enabled.IsCheckedChanged += (_, _) => Apply();
        Guard = UnsavedGuard.Attach(this, () => { Apply(); return _doc.IsDirty; }, SaveAsync, () => "the PLC list");
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { Close(); e.Handled = true; } };
        Refill(0);
        UpdateFileLine();
    }

    void UpdateFileLine() => _fileLine.Text = _doc.Path is null
        ? "Not saved yet. Save writes " + ServerConfigDoc.DefaultSavePath() + "."
        : "Config file: " + _doc.Path;

    void Refill(int select)
    {
        _loading = true;
        _list.Items.Clear();
        foreach (var m in _doc.Config.Machines) _list.Items.Add(Label(m));
        if (_doc.Config.Machines.Count > 0) _list.SelectedIndex = Math.Clamp(select, 0, _doc.Config.Machines.Count - 1);
        _loading = false;
        ShowMachine();
    }

    static string Label(MachineConfig m) => m.Name + "   " + m.PlcIp + ":" + m.Port + (m.Enabled ? "" : "   (disabled)");

    void ShowMachine()
    {
        _loading = true;
        var m = Shown;
        _name.Text = m?.Name ?? ""; _ip.Text = m?.PlcIp ?? ""; _port.Text = (m?.Port ?? 44818).ToString();
        _path.Text = m?.Path ?? ""; _poll.Text = (m?.PollIntervalMs ?? 1000).ToString(); _timeout.Text = (m?.TimeoutMs ?? 2000).ToString();
        _enabled.IsChecked = m?.Enabled ?? true;
        bool any = m is not null;
        foreach (Control c in new Control[] { _name, _ip, _port, _path, _poll, _timeout, _enabled, _test, _remove }) c.IsEnabled = any;
        _status.Text = any ? "" : "No PLCs yet. Choose Add PLC.";
        _loading = false;
    }

    /// <summary>Puts the fields on screen into the selected PLC. Numbers that are not numbers are left as they were (Save reports them).</summary>
    void Apply()
    {
        if (_loading) return;
        var m = Shown;
        if (m is null) return;
        string oldName = m.Name;
        string newName = _name.Text?.Trim() ?? "";
        if (newName != oldName && newName.Length > 0) _doc.RenameMachine(m, newName);
        m.PlcIp = _ip.Text?.Trim() ?? "";
        if (int.TryParse(_port.Text, out int port)) m.Port = port;
        m.Path = string.IsNullOrWhiteSpace(_path.Text) ? null : _path.Text.Trim();
        if (int.TryParse(_poll.Text, out int poll)) m.PollIntervalMs = poll;
        if (int.TryParse(_timeout.Text, out int to)) m.TimeoutMs = to;
        m.Enabled = _enabled.IsChecked == true;
        int i = _list.SelectedIndex;
        if (i >= 0 && i < _list.Items.Count) _list.Items[i] = Label(m);
    }

    async Task RemoveAsync()
    {
        var m = Shown;
        if (m is null) return;
        int topics = _doc.Config.Topics.Count(t => string.Equals(t.Machine, m.Name, StringComparison.OrdinalIgnoreCase));
        string? a = await Ui.Ask(this, "Remove PLC", "Remove " + m.Name + " from the list?" + (topics > 0 ? "\n\nIts " + topics + " Topic(s) are removed with it." : "") + "\nNothing is deleted until you choose Save.", "Remove", "Cancel");
        if (a != "Remove") return;
        int i = _list.SelectedIndex;
        _doc.RemoveMachine(m.Name);
        Refill(i);
    }

    async Task<bool> SaveAsync()
    {
        Apply();
        if (!_doc.Save(out var errs))
        {
            await Ui.Message(this, "Cannot save yet", string.Join("\n", errs));
            return false;
        }
        UpdateFileLine();
        _status.Text = "Saved.";
        return true;
    }

    /// <summary>Loopback only. Reads S2:0 (the status file's first word, present on every MicroLogix) once.</summary>
    async Task TestAsync()
    {
        Apply();
        var m = Shown;
        if (m is null) return;
        if (!IsLoopback(m.PlcIp))
        {
            _status.Text = "Test connection is allowed only on 127.0.0.1, ::1 or localhost (the emulator). This PLC is " + m.PlcIp + ", so nothing was sent.";
            _status.Foreground = StudioUi.DangerBrush;
            return;
        }
        try
        {
            using var reader = MicroLogixReader.For(m);
            var probe = new TagConfig { BrowseName = "Probe", Address = "S2:0", DataType = TagDataType.INT16 };
            var r = await reader.ReadAsync(probe, CancellationToken.None);
            _status.Text = r.Ok ? "Connected to the emulator at " + m.PlcIp + ":" + m.Port + " (read S2:0 in " + r.ElapsedMs.ToString("0") + " ms)." : "No answer: " + r.Status;
            _status.Foreground = r.Ok ? StudioUi.OkBrush : StudioUi.DangerBrush;
        }
        catch (Exception ex)
        {
            _status.Text = "Test failed: " + ex.Message;
            _status.Foreground = StudioUi.DangerBrush;
        }
    }

    public static bool IsLoopback(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || Studio500.Core.Compare.MachineCompare.IsLoopback(host);
    }
}
