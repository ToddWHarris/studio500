// Copyright (c) Bartlow Enterprises. All rights reserved.
// Trend window for Studio 500 Logic (Tools > Trends). READ-ONLY: samples are read with PCCC 0xA2 through MicroLogixReader
// (TrendSampler) and nothing is ever written to the PLC. Chart, pens, sample rate, Run / Stop, Pause, scroll, zoom, cursor
// readout and CSV export; the definition is saved in the project (project.json "trends"), the samples are not.
// RSLogix 500 reference: Getting Results Guide LG500-GR002J chapter 7 (Trends); our layout is our own, see docs/trend-histogram-20261205.md.
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class TrendWindow : Window
{
    readonly Func<LadderProgram?> _program;
    readonly Action<string?, TrendDefinition?> _commit;   // (saved name, new); new null = delete. A null name adds.
    readonly Func<string?, IReadOnlyList<string>> _otherNames;
    string? _savedName;
    TrendDefinition _def;
    readonly TrendChart _chart = new() { Focusable = true, MinHeight = 200 };
    readonly TextBox _host = new() { Width = 130, Watermark = "PLC IP (127.0.0.1 for the emulator)" };
    readonly TextBox _port = new() { Width = 70, Text = "44818" };
    readonly Button _run = new() { Content = "Run" };
    readonly Button _pause = new() { Content = "Pause", IsEnabled = false };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush };
    readonly StackPanel _legend = new() { Spacing = 2 };
    readonly ScrollBar _scroll = new() { Orientation = Orientation.Horizontal, Minimum = 0, Maximum = 0, ViewportSize = 1 };
    readonly TextBlock _name = new() { FontWeight = FontWeight.SemiBold };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly List<TextBlock> _nowCells = new(), _curCells = new();
    TrendSampler? _sampler;
    bool _inScroll;

    public TrendDefinition Definition => _def;
    public TrendChart Chart => _chart;
    public TrendSampler? Sampler => _sampler;
    public bool IsRunning => _sampler?.Running == true;
    public string StatusText => _status.Text ?? "";
    public IReadOnlyList<TextBlock> NowCells => _nowCells;
    public IReadOnlyList<TextBlock> CursorCells => _curCells;
    public Func<string, Task<string?>>? CsvPathOverride { get; set; }

    public TrendWindow(TrendDefinition def, Func<LadderProgram?> program, Action<string?, TrendDefinition?> commit, string? savedName, Func<string?, IReadOnlyList<string>> otherNames, string? host = null, int? port = null)
    {
        _def = def.Clone(); _savedName = savedName; _otherNames = otherNames;
        _program = program; _commit = commit;
        Title = "Trend: " + def.Name;
        Width = 980; Height = 640; MinWidth = 640; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (host is not null) _host.Text = host;
        if (port is int pp) _port.Text = pp.ToString();

        var props = new Button { Content = "Properties..." };
        var zin = new Button { Content = "Zoom in" }; var zout = new Button { Content = "Zoom out" };
        var export = new Button { Content = "Export CSV..." };
        var clear = new Button { Content = "Clear" };
        var del = new Button { Content = "Delete trend" };
        var hist = new Button { Content = "Histogram..." };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 8, 8, 4) };
        tools.Children.Add(_run); tools.Children.Add(_pause); tools.Children.Add(props); tools.Children.Add(zin); tools.Children.Add(zout);
        tools.Children.Add(export); tools.Children.Add(clear); tools.Children.Add(hist); tools.Children.Add(del);
        var target = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 0, 8, 4) };
        target.Children.Add(new TextBlock { Text = "PLC", VerticalAlignment = VerticalAlignment.Center });
        target.Children.Add(_host);
        target.Children.Add(new TextBlock { Text = "port", VerticalAlignment = VerticalAlignment.Center });
        target.Children.Add(_port);
        target.Children.Add(new TextBlock { Text = "Read only: this window never writes to the PLC.", Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        var top = new StackPanel { Children = { _name, tools, target } };
        _name.Margin = new Thickness(10, 8, 8, 0);

        var bottom = new StackPanel { Margin = new Thickness(8, 4, 8, 8), Spacing = 4 };
        bottom.Children.Add(_scroll);
        bottom.Children.Add(_legend);
        bottom.Children.Add(_status);

        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top); dock.Children.Add(bottom); dock.Children.Add(_chart);
        Content = dock;

        _run.Click += (_, _) => { if (IsRunning) StopRun(); else _ = StartRunAsync(); };
        _pause.Click += (_, _) => TogglePause();
        props.Click += async (_, _) => await EditProperties();
        zin.Click += (_, _) => _chart.Zoom(1 / 1.25);
        zout.Click += (_, _) => _chart.Zoom(1.25);
        clear.Click += (_, _) => { _sampler?.Data.Clear(); _lastData?.Clear(); };
        export.Click += async (_, _) => await ExportCsv();
        hist.Click += (_, _) => OpenHistogram();
        del.Click += async (_, _) => await DeleteTrend();
        _chart.ViewChanged += SyncScroll;
        _chart.SpanChanged += SyncScroll;
        _chart.CursorChanged += RefreshLegendValues;
        _scroll.ValueChanged += (_, e) =>
        {
            if (_inScroll) return;
            var first = (_sampler?.Data ?? _lastData)?.FirstUtc();
            if (first is null) return;
            // The bar covers first sample .. now; a user move freezes the view at that point.
            _chart.ViewEndUtc = first.Value + TimeSpan.FromSeconds(e.NewValue + _chart.SpanSeconds);
            _pause.Content = "Resume";
        };
        _tick.Tick += (_, _) => OnTick();
        Opened += (_, _) => { _tick.Start(); ApplyDefinition(); _chart.Focus(); };
        Closing += (_, _) => { StopRun(); };
        Closed += (_, _) => { _tick.Stop(); StopRun(); };
        ApplyDefinition();
        SetStatus("Stopped. Set the PLC address and press Run. Trends need a live PLC (or the Studio 500 Emulator).");
    }

    TrendData? _lastData;

    void SetStatus(string s) => _status.Text = s;

    public void ApplyDefinition()
    {
        Title = "Trend: " + _def.Name;
        _name.Text = _def.Name + "   (sample every " + SampleText(_def.SampleMs) + ", " + _def.Pens.Count + " pen" + (_def.Pens.Count == 1 ? "" : "s") + ", Y axis " + (_def.YMode == TrendYMode.Preset ? "preset per pen" : "automatic") + ")";
        _chart.Definition = _def;
        _chart.Kinds = _def.Pens.Select(p => TrendAddress.Resolve(p.Address, _program()) is { Ok: true } r ? r.Kind : TrendKind.Word).ToArray();
        _chart.Data = _sampler?.Data ?? _lastData;
        BuildLegend();
    }

    static string SampleText(int ms) => ms >= 1000 ? (ms / 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " s" : ms + " ms";

    void BuildLegend()
    {
        _legend.Children.Clear(); _nowCells.Clear(); _curCells.Clear();
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("22,90,170,80,80,90,90") };
        string[] cols = { "", "Address", "Label", "Now", "Cursor", "Min", "Max" };
        for (int i = 0; i < cols.Length; i++)
        {
            var t = new TextBlock { Text = cols[i], FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush };
            Grid.SetColumn(t, i); head.Children.Add(t);
        }
        _legend.Children.Add(head);
        for (int pi = 0; pi < _def.Pens.Count; pi++)
        {
            var p = _def.Pens[pi]; int idx = pi;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("22,90,170,80,80,90,90"), Background = Brushes.Transparent };
            var sw = new Border { Width = 14, Height = 14, Background = new SolidColorBrush(Color.Parse(p.Color)), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Opacity = p.Visible ? 1 : 0.25 };
            var now = new TextBlock { Text = "-" }; var cur = new TextBlock { Text = "-" };
            _nowCells.Add(now); _curCells.Add(cur);
            void Put(Control c, int col) { Grid.SetColumn(c, col); g.Children.Add(c); }
            Put(sw, 0);
            Put(new TextBlock { Text = p.Address, FontFamily = StudioUi.Mono }, 1);
            Put(new TextBlock { Text = p.Label == p.Address ? "" : p.Label, TextTrimming = TextTrimming.CharacterEllipsis }, 2);
            Put(now, 3); Put(cur, 4);
            Put(new TextBlock { Text = TrendChart.NiceNumber(p.Min) }, 5); Put(new TextBlock { Text = TrendChart.NiceNumber(p.Max) }, 6);
            g.PointerPressed += (_, _) => { _chart.SelectedPen = idx; };
            _legend.Children.Add(g);
        }
    }

    void RefreshLegendValues()
    {
        var data = _sampler?.Data ?? _lastData;
        for (int i = 0; i < _nowCells.Count; i++)
        {
            var last = data?.Last();
            _nowCells[i].Text = last is not null && i < last.Values.Length && last.Values[i] is double v ? TrendChart.NiceNumber(v) : "-";
            string c = "-";
            if (data is not null && _chart.CursorUtc is DateTime ct && data.ValueAt(i, ct) is { Value: double cv }) c = TrendChart.NiceNumber(cv);
            _curCells[i].Text = c;
        }
    }

    void OnTick()
    {
        _chart.InvalidateVisual();
        RefreshLegendValues();
        SyncScroll();
        if (_sampler is { } s)
        {
            string state = s.Running ? "Running" : "Stopped";
            string err = s.LastError is { } e ? "   Last problem: " + e : "";
            SetStatus($"{state}. {s.Data.Count} samples, {s.Ticks} reads, last read {s.LastTickMs:0} ms" + (s.Overruns > 0 ? $", {s.Overruns} late (PLC slower than the sample rate)" : "") + (s.Data.Dropped > 0 ? $", {s.Data.Dropped} oldest samples dropped" : "") + "." + err);
        }
    }

    void SyncScroll()
    {
        var data = _sampler?.Data ?? _lastData;
        var first = data?.FirstUtc();
        _inScroll = true;
        try
        {
            if (first is null) { _scroll.Maximum = 0; _scroll.Value = 0; _scroll.ViewportSize = 1; return; }
            double total = Math.Max(0, (DateTime.UtcNow - first.Value).TotalSeconds);
            double span = _chart.SpanSeconds;
            _scroll.ViewportSize = span;
            _scroll.Maximum = Math.Max(0, total - span);
            double v = (_chart.EndUtc - first.Value).TotalSeconds - span;
            _scroll.Value = Math.Clamp(v, 0, _scroll.Maximum);
        }
        finally { _inScroll = false; }
    }

    public void TogglePause()
    {
        if (_chart.Paused) { _chart.ViewEndUtc = null; _pause.Content = "Pause"; }
        else { _chart.ViewEndUtc = DateTime.UtcNow; _pause.Content = "Resume"; }
    }

    // ---------------- run ----------------

    /// <summary>Set the PLC host and port boxes (the automation check and Properties use this).</summary>
    public void SetTarget(string host, int port) { _host.Text = host; _port.Text = port.ToString(); }

    public string HostText => _host.Text ?? "";
    public string PortText => _port.Text ?? "";

    public async Task<string?> StartRunAsync()
    {
        if (IsRunning) return null;
        var problems = _def.Problems(_program());
        if (problems.Count > 0) { var m = string.Join(" ", problems); SetStatus(m); return m; }
        string host = (_host.Text ?? "").Trim();
        if (host.Length == 0 || host is "0.0.0.0" or "::") { var m = "Enter the PLC address (a specific host, not 0.0.0.0)."; SetStatus(m); return m; }
        if (!int.TryParse(_port.Text, out int port) || port is < 1 or > 65535) { var m = "Port must be 1 to 65535."; SetStatus(m); return m; }
        if (PlcContactGuard.Refusal(host) is string refused) { SetStatus("Run refused: " + refused); return refused; }
        SetStatus("Connecting to " + host + ":" + port + "...");
        if (await OnlineMonitor.ConnectCheckAsync(host, port).ConfigureAwait(true) is string noTcp)
        {
            var m = OnlineMonitor.NothingAnsweringText(host, port, noTcp); SetStatus(m); return m;
        }
        var reader = new MicroLogixTrendReader(host, port);
        try
        {
            _sampler?.Dispose();
            _sampler = new TrendSampler(_def, _program(), reader, new TrendData(_def.Pens.Count));
        }
        catch (ArgumentException ex) { reader.Dispose(); SetStatus(ex.Message); return ex.Message; }
        _lastData = _sampler.Data;
        _chart.Data = _sampler.Data;
        // first read must work before the loop starts, so a wrong address shows an error instead of an empty chart
        var first = await _sampler.SampleOnceAsync(CancellationToken.None).ConfigureAwait(true);
        if (first is null)
        {
            var m = "The PLC at " + host + ":" + port + " did not answer the reads (" + (_sampler.LastError ?? "no reply") + ").";
            _sampler.Dispose(); _sampler = null; SetStatus(m); return m;
        }
        _sampler.Start();
        _run.Content = "Stop"; _pause.IsEnabled = true;
        return null;
    }

    public void StopRun()
    {
        if (_sampler is { } s) { s.Stop(); _lastData = s.Data; }
        _run.Content = "Run";
        _pause.IsEnabled = false;
        if (_chart.Paused) { _chart.ViewEndUtc = null; _pause.Content = "Pause"; }
        else _pause.Content = "Pause";
        if (_sampler is not null) { try { _sampler.Dispose(); } catch { } _sampler = null; }
        SetStatus("Stopped. " + (_lastData?.Count ?? 0) + " samples kept in memory until you close this window (not saved with the project).");
    }

    // ---------------- properties, save, export ----------------

    public async Task EditProperties()
    {
        var dlg = new TrendPropertiesWindow(_def, _program(), _otherNames(_savedName));
        await dlg.ShowDialog(this);
        if (!dlg.Accepted) return;
        bool wasRunning = IsRunning;
        if (wasRunning) StopRun();
        _def = dlg.Result;
        _chart.SpanSeconds = _def.SpanSeconds;
        _lastData = null; _chart.Data = null;   // new pens: the old samples no longer match the columns
        ApplyDefinition();
        CommitToProject();
        if (wasRunning) await StartRunAsync();
    }

    public void CommitToProject()
    {
        _commit(_savedName, _def.Clone());
        _savedName = _def.Name;
    }

    public async Task DeleteTrend()
    {
        var a = await Ui.Ask(this, "Delete trend", "Delete the trend \"" + _def.Name + "\" from the project? Samples are not saved anyway. Save the project afterwards to keep the change.", "Delete", "Cancel");
        if (a != "Delete") return;
        _commit(_savedName ?? _def.Name, null);
        _savedName = null;
        StopRun();
        Close();
    }

    void OpenHistogram()
    {
        var pen = _def.Pens.Count > 0 ? _def.Pens[Math.Clamp(_chart.SelectedPen, 0, _def.Pens.Count - 1)].Address : "";
        var w = new HistogramWindow(_program, pen, _host.Text, int.TryParse(_port.Text, out var p) ? p : 44818);
        w.Show();
    }

    public async Task ExportCsv()
    {
        var data = _sampler?.Data ?? _lastData;
        if (data is null || data.Count == 0) { SetStatus("Nothing to export yet: run the trend first."); return; }
        string name = SafeFile(_def.Name) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv";
        string? path;
        if (CsvPathOverride is { } ov) path = await ov(name);
        else
        {
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export trend samples to CSV", SuggestedFileName = name, DefaultExtension = "csv",
                FileTypeChoices = new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } } },
            });
            path = f?.Path.LocalPath;
        }
        if (path is null) return;
        if (path.Contains("/OneDrive", StringComparison.OrdinalIgnoreCase) || path.Contains("\\OneDrive", StringComparison.OrdinalIgnoreCase))
        { SetStatus("Not saved: pick a folder on the local drive, not OneDrive."); return; }
        var infos = _def.Pens.Select(p => TrendAddress.Resolve(p.Address, _program())).ToList();
        File.WriteAllText(path, data.ToCsv(_def, infos), new UTF8Encoding(false));
        SetStatus("Exported " + data.Count + " samples to " + path);
    }

    internal static string SafeFile(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        var t = new string(s.Select(c => bad.Contains(c) || c == ' ' ? '_' : c).ToArray());
        return t.Length == 0 ? "trend" : t;
    }
}
