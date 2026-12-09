// Copyright (c) Bartlow Enterprises. All rights reserved.
// Shared controls for the "Comms path" choice: Studio 500 OPC Server (ours) or RSLinx Classic (OPC DA). Used by the station editor and
// the Go Online form. Topic names are listed from the RSLinx configuration (read only); nothing is invented or created.
using Avalonia.Controls;
using Avalonia.Layout;
using Studio500.Core.Plc;
using Studio500.Core.Plc.OpcDa;

namespace Studio500.Desktop;

sealed class CommsPathPicker
{
    public ComboBox Path { get; }
    public ComboBox Topic { get; }
    public TextBlock Help { get; } = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = StudioUi.MutedBrush, MaxWidth = 440 };
    public Button Check { get; } = new() { Content = "Check RSLinx", MinWidth = 100 };
    public TextBlock CheckResult { get; } = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 440 };
    IReadOnlyList<RsLinxTopic> _topics = [];
    readonly Action? _changed;

    public CommsPathPicker(string? comms, string? topic, Action? changed = null)
    {
        _changed = changed;
        Path = new ComboBox { Width = 280, ItemsSource = new[] { CommsPath.StudioLabel, CommsPath.RsLinxLabel }, SelectedItem = CommsPath.Label(comms) };
        Topic = new ComboBox { Width = 280 };
        FillTopics(topic);
        Path.SelectionChanged += (_, _) => { Sync(); _changed?.Invoke(); };
        Topic.SelectionChanged += (_, _) => _changed?.Invoke();
        Check.Click += async (_, _) => await RunCheck();
        Sync();
    }

    void FillTopics(string? select)
    {
        var cfg = RsLinxConfig.Current;
        _topics = cfg.Topics;
        Topic.ItemsSource = _topics.Select(t => t.Display).ToList();
        int i = select is null ? -1 : _topics.ToList().FindIndex(t => string.Equals(t.Name, select, StringComparison.OrdinalIgnoreCase));
        Topic.SelectedIndex = i;
    }

    public bool IsRsLinx => (Path.SelectedItem as string) == CommsPath.RsLinxLabel;
    public string Comms => IsRsLinx ? CommsPath.RsLinxOpcDa : CommsPath.Native;
    public RsLinxTopic? SelectedTopic => Topic.SelectedIndex >= 0 && Topic.SelectedIndex < _topics.Count ? _topics[Topic.SelectedIndex] : null;

    void Sync()
    {
        Topic.IsEnabled = IsRsLinx;
        Check.IsEnabled = IsRsLinx;
        Help.Text = IsRsLinx ? CommsPath.RsLinxHelp : CommsPath.StudioHelp;
        if (IsRsLinx)
        {
            var s = RsLinxAvailability.CheckStatic(PlcReaders.Connector, RsLinxConfig.Current);
            CheckResult.Text = s.Ok ? "" : "RSLinx Classic is not usable here: " + s.Text;
            CheckResult.Foreground = s.Ok ? StudioUi.MutedBrush : StudioUi.DangerBrush;
        }
        else CheckResult.Text = "";
    }

    async Task RunCheck()
    {
        Check.IsEnabled = false;
        CheckResult.Foreground = StudioUi.MutedBrush;
        CheckResult.Text = "Asking RSLinx Classic (this starts RSLinx Classic if it is not running). No PLC item is read...";
        try
        {
            RsLinxConfig.Refresh();
            var r = await Task.Run(() => RsLinxAvailability.CheckLive(PlcReaders.Connector, RsLinxConfig.Current));
            CheckResult.Text = (r.Ok ? "OK. " : "Not available. ") + r.Text;
            CheckResult.Foreground = r.Ok ? StudioUi.MutedBrush : StudioUi.DangerBrush;
        }
        finally { Check.IsEnabled = IsRsLinx; }
    }

    /// <summary>Plain refusal for a chosen RSLinx path (no topic, topic missing, Exclude List), or null.</summary>
    public string? Problem()
        => !IsRsLinx ? null : RsLinxOpcReader.PreflightRefusal(PlcReaders.Connector, RsLinxConfig.Current, SelectedTopic?.Name ?? "");

    public IEnumerable<Control> Rows()
    {
        yield return Ui.LabeledRow("Comms path", Path);
        yield return Ui.LabeledRow("RSLinx topic", Topic);
        yield return Help;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bar.Children.Add(Check);
        yield return bar;
        yield return CheckResult;
    }
}
