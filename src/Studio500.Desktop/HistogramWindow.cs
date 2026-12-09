// Copyright (c) Bartlow Enterprises. All rights reserved.
// Histogram for one address (Tools > Histogram): every change of the value with the time it was seen, a strip chart of the same
// samples, a summary (rising / falling edges and on-time for a bit; changes, min, max for a word) and CSV export.
// READ-ONLY (TrendSampler, PCCC 0xA2 only). RSLogix 500: "Histograms show changes to an address's data value over time"
// (Getting Results Guide LG500-GR002J chapter 7); the layout here is ours. Times are the time of the sample that saw the change.
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class HistogramWindow : Window
{
    readonly Func<LadderProgram?> _program;
    readonly TextBox _addr = new() { Width = 200, Watermark = "address or symbol" };
    readonly TextBox _rate = new() { Width = 70, Text = "0.25" };
    readonly TextBox _host = new() { Width = 130 }, _port = new() { Width = 70, Text = "44818" };
    readonly Button _run = new() { Content = "Run" };
    readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush };
    readonly ListBox _list = new() { FontFamily = StudioUi.Mono };
    readonly TrendChart _chart = new() { Height = 150, Focusable = true };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    TrendSampler? _sampler;
    HistogramLog? _log;
    TrendData? _data;
    int _shown;

    public HistogramLog? Log => _log;
    public bool IsRunning => _sampler?.Running == true;
    public string SummaryText => _summary.Text ?? "";
    public string StatusText => _status.Text ?? "";
    public int RowCount => _shown;
    public TrendChart Chart => _chart;
    public Func<string, Task<string?>>? CsvPathOverride { get; set; }

    public HistogramWindow(Func<LadderProgram?> program, string? address, string? host, int port)
    {
        _program = program;
        Title = "Histogram";
        Width = 860; Height = 640; MinWidth = 600; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _addr.Text = address ?? ""; _host.Text = host ?? ""; _port.Text = port.ToString();
        var export = new Button { Content = "Export CSV..." }; var clear = new Button { Content = "Clear" };
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
        void T(string s) => bar.Children.Add(new TextBlock { Text = s, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 6, 2) });
        T("Address"); bar.Children.Add(_addr); T("sample every (s)"); bar.Children.Add(_rate); T("PLC"); bar.Children.Add(_host); T("port"); bar.Children.Add(_port);
        bar.Children.Add(_run); bar.Children.Add(clear); bar.Children.Add(export);
        foreach (var c in bar.Children.OfType<Control>().Where(c => c is not TextBlock)) c.Margin = new Thickness(0, 2, 10, 2);
        var top = new StackPanel { Children = { bar, new TextBlock { Text = "Read only: this window never writes to the PLC. A change is stamped with the time of the sample that saw it, so it can be up to one sample period late.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 10, 4) }, _summary, _chart } };
        _summary.Margin = new Thickness(10, 4, 10, 4);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(_status, Dock.Bottom);
        _status.Margin = new Thickness(10, 4, 10, 8);
        dock.Children.Add(top); dock.Children.Add(_status); dock.Children.Add(_list);
        Content = dock;
        _run.Click += (_, _) => { if (IsRunning) StopRun(); else _ = StartRunAsync(); };
        clear.Click += (_, _) => { if (IsRunning) { var a = _addr.Text; StopRun(); _addr.Text = a; } _log = null; _list.ItemsSource = null; _shown = 0; _summary.Text = ""; };
        export.Click += async (_, _) => await ExportCsv();
        _tick.Tick += (_, _) => Refresh();
        Opened += (_, _) => _tick.Start();
        Closing += (_, _) => StopRun();
        Closed += (_, _) => { _tick.Stop(); StopRun(); };
        _status.Text = "Stopped. Enter an address and the PLC, then Run.";
    }

    public void Configure(string address, string host, int port, double seconds) { _addr.Text = address; _host.Text = host; _port.Text = port.ToString(); _rate.Text = seconds.ToString("0.###", CultureInfo.InvariantCulture); }

    public async Task<string?> StartRunAsync()
    {
        if (IsRunning) return null;
        var prog = _program();
        var info = TrendAddress.Resolve(_addr.Text, prog);
        if (info.Error is string e) { _status.Text = "Address: " + e; return e; }
        if (!double.TryParse(_rate.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rs) || rs * 1000 < TrendDefinition.MinSampleMs || rs > 3600)
        { var m = "Sample rate must be 0.1 s to 3600 s."; _status.Text = m; return m; }
        string host = (_host.Text ?? "").Trim();
        if (host.Length == 0 || host is "0.0.0.0" or "::") { var m = "Enter the PLC address (a specific host, not 0.0.0.0)."; _status.Text = m; return m; }
        if (!int.TryParse(_port.Text, out int port) || port is < 1 or > 65535) { var m = "Port must be 1 to 65535."; _status.Text = m; return m; }
        if (PlcContactGuard.Refusal(host) is string refused) { _status.Text = "Run refused: " + refused; return refused; }
        if (await OnlineMonitor.ConnectCheckAsync(host, port).ConfigureAwait(true) is string noTcp) { var m = OnlineMonitor.NothingAnsweringText(host, port, noTcp); _status.Text = m; return m; }
        var def = new TrendDefinition { Name = "Histogram " + info.Address, SampleMs = (int)Math.Round(rs * 1000), SpanSeconds = 60, YMode = TrendYMode.Auto };
        var (mn, mx) = TrendAddress.DefaultRange(info);
        def.Pens.Add(new TrendPen { Address = info.Address, Label = info.Symbol ?? info.Address, Min = mn, Max = mx, Color = TrendPalette.Colors[0] });
        var log = new HistogramLog(info.Address, info.Kind);
        var reader = new MicroLogixTrendReader(host, port);
        TrendSampler s;
        try { s = new TrendSampler(def, prog, reader, new TrendData(1), smp => log.Feed(smp.Utc, smp.Values[0])); }
        catch (ArgumentException ex) { reader.Dispose(); _status.Text = ex.Message; return ex.Message; }
        var first = await s.SampleOnceAsync(CancellationToken.None).ConfigureAwait(true);
        if (first is null) { var m = "The PLC at " + host + ":" + port + " did not answer (" + (s.LastError ?? "no reply") + ")."; s.Dispose(); _status.Text = m; return m; }
        _sampler?.Dispose();
        _sampler = s; _log = log; _data = s.Data; _shown = 0; _list.ItemsSource = null;
        _chart.Definition = def; _chart.Kinds = new[] { info.Kind }; _chart.Data = _data;
        s.Start();
        _run.Content = "Stop";
        return null;
    }

    public void StopRun()
    {
        if (_sampler is { } s) { s.Stop(); try { s.Dispose(); } catch { } _sampler = null; }
        _run.Content = "Run";
        if (_log is not null) _status.Text = "Stopped. " + _log.Events.Count + " events kept until you close this window (not saved with the project).";
    }

    public void Refresh()
    {
        if (_log is null) return;
        _summary.Text = _log.Summary();
        var ev = _log.Events;
        if (ev.Count != _shown)
        {
            var lines = ev.Reverse().Select(Line).ToList();   // newest first
            _list.ItemsSource = lines; _shown = ev.Count;
        }
        _chart.InvalidateVisual();
        if (_sampler is { } s) _status.Text = (s.Running ? "Running. " : "Stopped. ") + _log.Samples + " samples, " + _shown + " events." + (s.LastError is { } er ? " Last problem: " + er : "");
    }

    static string Line(HistogramEvent e)
    {
        string t = e.Utc.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
        string from = e.Old is double o ? TrendChart.NiceNumber(o) : "-", to = e.New is double n ? TrendChart.NiceNumber(n) : "-";
        string since = e.Note == "first value" ? "" : "+" + e.SinceLastChangeSeconds.ToString("0.000", CultureInfo.InvariantCulture) + " s";
        return $"{t}   {from,8} -> {to,-8}   {since,-12}{e.Note}";
    }

    public async Task ExportCsv()
    {
        if (_log is null || _log.Events.Count == 0) { _status.Text = "Nothing to export yet: run the histogram first."; return; }
        string name = "histogram-" + TrendWindow.SafeFile(_log.Address) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv";
        string? path;
        if (CsvPathOverride is { } ov) path = await ov(name);
        else
        {
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export histogram events to CSV", SuggestedFileName = name, DefaultExtension = "csv",
                FileTypeChoices = new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } } },
            });
            path = f?.Path.LocalPath;
        }
        if (path is null) return;
        if (path.Contains("OneDrive", StringComparison.OrdinalIgnoreCase)) { _status.Text = "Not saved: pick a folder on the local drive, not OneDrive."; return; }
        File.WriteAllText(path, _log.ToCsv(), new UTF8Encoding(false));
        _status.Text = "Exported " + _log.Events.Count + " events to " + path;
    }
}
