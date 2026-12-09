// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.15.0: real-window check of the Trend window and Histogram against a running Studio 500 Emulator (loopback, your own
// port). Drives the code behind the menu items, Chart Properties, the trend window, the chart state (pause, scroll, zoom,
// cursor) and the histogram window; inputs are driven with the emulator's admin POST /io/input. Reads only; nothing is written
// to the PLC. Nobody has clicked these windows with a mouse: see docs/trend-histogram-20261205.md.
using System.Globalization;
using System.Net.Http;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunTrendCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string plc, int adminPort, string? shotDir, string? outDir)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name);
        }
        var seen = new List<Ui.OpenDialog>();
        string answer = "Delete";
        void OnDialog(Ui.OpenDialog d) { seen.Add(d); Dispatcher.UIThread.Post(() => { if (!d.Press(answer)) d.Press(d.Buttons.FirstOrDefault() ?? "OK"); }, DispatcherPriority.Background); }
        Ui.DialogOpened += OnDialog;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        async Task<bool> Input(bool on)
        {
            var r = await http.PostAsync($"http://127.0.0.1:{adminPort}/io/input", new StringContent("{\"slot\":0,\"word\":1,\"bit\":1,\"value\":" + (on ? "true" : "false") + "}", Encoding.UTF8, "application/json"));
            return r.IsSuccessStatusCode;
        }
        async Task Until(Func<bool> c, int ms = 8000) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (!c() && sw.ElapsedMilliseconds < ms) await Task.Delay(50); }
        var parts = plc.Split(':'); string host = parts[0]; int port = int.Parse(parts[1]);
        string work = outDir ?? Path.Combine(Path.GetTempPath(), "trend-check-" + Environment.ProcessId);
        Directory.CreateDirectory(work);
        try
        {
            await Task.Delay(500);
            Ok("project is open", _doc is not null && _doc.IsProjectFile);
            if (_doc is null) { desktop.Shutdown(2); return; }
            if (host != "127.0.0.1" || port is 17731 or 44818 or 0) { Ok("target is a loopback emulator on its own port", false, plc); desktop.Shutdown(2); return; }

            // ---- menu ----
            static IEnumerable<MenuItem> AllItems(IEnumerable<object?> items) => items.OfType<MenuItem>().SelectMany(m => new[] { m }.Concat(AllItems(m.Items.Cast<object?>())));
            var bar = this.GetVisualDescendants().OfType<Menu>().First();
            var trends = AllItems(bar.Items.Cast<object?>()).FirstOrDefault(m => m.Header?.ToString() == "_Trends");
            Ok("Tools menu has a Trends item", trends is not null);
            if (trends is not null) { trends.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.SubmenuOpenedEvent)); }
            var heads = (trends?.Items.OfType<MenuItem>().Select(m => m.Header?.ToString()) ?? Enumerable.Empty<string?>()).ToList();
            Ok("Trends submenu offers New trend and Histogram", heads.Contains("_New trend...") && heads.Contains("_Histogram..."), string.Join(" | ", heads));
            Ok("no trends saved in the project yet", _doc.GetTrends().Count == 0);

            // ---- new trend + Chart Properties (offline) ----
            var w1 = NewTrend()!;
            await Until(() => desktop.Windows.OfType<TrendPropertiesWindow>().Any());
            var dlg = desktop.Windows.OfType<TrendPropertiesWindow>().FirstOrDefault();
            Ok("New trend opens Chart Properties", dlg is not null);
            if (dlg is null) { desktop.Shutdown(1); return; }
            Ok("a new trend starts with the default sample rate and no pens", dlg.RateBox.Text == "0.5" && dlg.Rows.Count == 0 && w1.Definition.Pens.Count == 0, dlg.RateBox.Text);
            dlg.AddBox.Text = "N7:[N7:0]"; dlg.AddTyped();
            Ok("an indirect address is refused with a reason", dlg.Rows.Count == 0 && dlg.ErrorText.Contains("direct"), dlg.ErrorText);
            dlg.AddBox.Text = "nonsense"; dlg.AddTyped();
            Ok("a nonsense address is refused with a reason", dlg.Rows.Count == 0 && dlg.ErrorText.Length > 0, dlg.ErrorText);
            dlg.AddBox.Text = "I:0.1/1"; dlg.AddTyped();
            dlg.AddBox.Text = "T4:0.ACC"; dlg.AddTyped();
            dlg.AddBox.Text = "T4:46.ACC"; dlg.AddTyped();
            var items = (dlg.PickBox.ItemsSource as IEnumerable<string>)?.ToList() ?? new();
            int di = items.FindIndex(x => x.StartsWith("T4:0/DN", StringComparison.Ordinal));
            Ok("the picker lists the program's addresses and symbols", items.Count > 100 && di >= 0, items.Count + " items");
            if (di >= 0) dlg.PickBox.SelectedIndex = di;
            Ok("four pens added (typed and picked), each with its own color", dlg.Rows.Count == 4 && dlg.Rows.Select(r => (r.Color.SelectedItem as object)?.ToString()).Distinct().Count() == 4, dlg.ErrorText);
            dlg.AddBox.Text = "I:0.1/1"; dlg.AddTyped();
            Ok("the same address twice is refused", dlg.Rows.Count == 4 && dlg.ErrorText.Contains("already"), dlg.ErrorText);
            if (dlg.Rows.Count == 4)
            {
                dlg.Rows[1].Min.Text = "0"; dlg.Rows[1].Max.Text = "5"; dlg.Rows[2].Min.Text = "0"; dlg.Rows[2].Max.Text = "1000";
                dlg.Rows[1].Label.Text = "TIMER_1S"; dlg.Rows[1].Width.Text = "2.5";
            }
            dlg.NameBox.Text = "station A check"; dlg.RateBox.Text = "0.1"; dlg.SpanBox.Text = "20";
            dlg.RateBox.Text = "0.01"; Ok("a sample rate under 0.1 s is refused by OK", !dlg.Confirm() && dlg.ErrorText.Contains("Sample rate"), dlg.ErrorText);
            dlg.RateBox.Text = "0.1";
            Ok("OK accepts the definition", dlg.Confirm() && dlg.Accepted);
            await Until(() => !dlg.IsVisible);
            await Task.Delay(300);
            Ok("the trend window took the new definition", w1.Definition.Name == "station A check" && w1.Definition.Pens.Count == 4 && w1.Definition.SampleMs == 100 && w1.Definition.SpanSeconds == 20 && w1.Definition.Pens[1].Label == "TIMER_1S" && w1.Definition.Pens[1].Width == 2.5 && w1.Title == "Trend: station A check", w1.Title);
            Ok("the trend was saved into the project and the project shows changes", _doc.GetTrends().Count == 1 && _doc.GetTrends()[0].Pens.Count == 4 && _doc.Dirty);
            Ok("Run with no PLC address says so and does not connect", await w1.StartRunAsync() is { } m0 && m0.Contains("PLC address") && !w1.IsRunning, w1.StatusText);
            PlcContactGuard.Override = new[] { "127.0.0.1" };
            w1.SetTarget("127.0.0.1", port);
            var refused = await w1.StartRunAsync();
            PlcContactGuard.Override = null;
            Ok("Run refuses a host on the Exclude List before any contact", refused is not null && refused.Contains("Exclude List") && !w1.IsRunning, refused);
            w1.Close();
            await Task.Delay(200);
            trends?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            Ok("the saved trend is in the Trends menu", trends!.Items.OfType<MenuItem>().Any(m => m.Header?.ToString() == "Open: station A check"));

            // ---- online: the trend window picks up Logic's target ----
            await GoOnlineQuiet(host, port);
            await Until(() => _monitor.IsOnline);
            Ok("Logic is online to the emulator", _monitor.IsOnline, _status.Text);
            var w2 = OpenTrend(_doc.GetTrends()[0]);
            await Task.Delay(300);
            Ok("a trend opened while online has the PLC address and port filled in", w2.HostText == host && w2.PortText == port.ToString(), w2.HostText + ":" + w2.PortText);
            Ok("opening the same trend again brings the open window forward", ReferenceEquals(OpenTrend(_doc.GetTrends()[0]), w2));
            await Input(false); await Task.Delay(300);
            var err = await w2.StartRunAsync();
            Ok("Run starts the read-only sampler", err is null && w2.IsRunning, err ?? w2.StatusText);
            await Task.Delay(1500);
            var tHi = DateTime.UtcNow;
            Ok("the emulator accepted the input (POST /io/input)", await Input(true));
            await Task.Delay(4300);
            var tLo = DateTime.UtcNow;
            await Input(false);
            await Task.Delay(1500);
            var data = w2.Sampler!.Data;
            var snap = data.Snapshot();
            Ok("the window captured about 70 samples in 7.3 s at 0.1 s", snap.Length is >= 55 and <= 80, snap.Length + " samples, " + w2.StatusText);
            var rise = snap.FirstOrDefault(x => x.Values[0] == 1);
            var fall = snap.SkipWhile(x => x.Values[0] != 1).FirstOrDefault(x => x.Values[0] == 0);
            Ok("the input going high and low shows in the window's samples with the right timing", rise is not null && fall is not null && Math.Abs((rise.Utc - tHi).TotalSeconds) < 0.5 && Math.Abs((fall.Utc - tLo).TotalSeconds) < 0.5, rise is null || fall is null ? "missing edge" : $"rise +{(rise.Utc - tHi).TotalMilliseconds:0} ms, fall +{(fall.Utc - tLo).TotalMilliseconds:0} ms");
            var accHigh = snap.Where(x => rise is not null && fall is not null && x.Utc >= rise.Utc && x.Utc < fall.Utc).Select(x => x.Values[1]!.Value).Distinct().OrderBy(v => v).ToList();
            Ok("T4:0.ACC counted 0,1,2,3 while the input was held, as in the Verify run", accHigh.SequenceEqual(new[] { 0.0, 1, 2, 3 }), string.Join(",", accHigh));
            var acc46 = snap.Where(x => rise is not null && fall is not null && x.Utc >= rise.Utc && x.Utc < fall.Utc).Select(x => x.Values[2]!.Value).ToList();
            Ok("T4:46.ACC grew by about 100 a second (350 to 500 over the hold)", acc46.Count > 10 && acc46.Max() - acc46.Min() is >= 350 and <= 500, acc46.Count == 0 ? "" : $"{acc46.Min()} .. {acc46.Max()}");
            Ok("the legend shows the latest value of every pen", w2.NowCells.Count == 4 && w2.NowCells[0].Text == "0" && w2.NowCells[1].Text == "0", string.Join(",", w2.NowCells.Select(c => c.Text)));
            Ok("no failed reads and Logic's own monitor kept polling at the same time", w2.Sampler.FailedTicks == 0 && _monitor.IsOnline);
            if (shotDir is not null) { Directory.CreateDirectory(shotDir); await Shot(w2, Path.Combine(shotDir, "trend-live.png")); }

            // pause, scroll, zoom, cursor
            var chart = w2.Chart;
            w2.TogglePause();
            var endAtPause = chart.EndUtc; int nPause = data.Count;
            await Task.Delay(1000);
            Ok("Pause freezes the view but sampling goes on", chart.Paused && chart.EndUtc == endAtPause && data.Count > nPause + 5, $"{data.Count - nPause} new samples while paused");
            chart.ViewEndUtc = endAtPause - TimeSpan.FromSeconds(4);
            Ok("scrolling moves the visible window back in time", chart.EndUtc == endAtPause - TimeSpan.FromSeconds(4) && chart.StartUtc == chart.EndUtc - TimeSpan.FromSeconds(20));
            double span0 = chart.SpanSeconds; chart.Zoom(0.5);
            bool halved = Math.Abs(chart.SpanSeconds - span0 / 2) < 1e-9;
            chart.Zoom(2);
            Ok("zoom in halves the time span, zoom out doubles it", halved && Math.Abs(chart.SpanSeconds - span0) < 1e-9);
            chart.SpanSeconds = 1e9; Ok("the span is limited to 24 hours", chart.SpanSeconds == 86400);
            chart.SpanSeconds = 20;
            var cursorAt = rise!.Utc + TimeSpan.FromSeconds(1.5);
            chart.ViewEndUtc = rise.Utc + TimeSpan.FromSeconds(10);
            chart.SetCursor(cursorAt, true);
            await Task.Delay(300);
            var held = data.ValueAt(1, cursorAt)?.Value; var heldIn = data.ValueAt(0, cursorAt)?.Value;
            Ok("the cursor readout shows each pen's value at the cursor time", w2.CursorCells[1].Text == TrendChart.NiceNumber(held ?? -999) && w2.CursorCells[0].Text == "1" && held is 1 or 2, $"input {w2.CursorCells[0].Text}, ACC {w2.CursorCells[1].Text} (data says {held})");
            if (shotDir is not null) await Shot(w2, Path.Combine(shotDir, "trend-paused-cursor.png"));
            chart.ClearCursor();
            Ok("the cursor can be cleared", chart.CursorUtc is null);
            w2.TogglePause();
            Ok("Resume follows the live edge again", !chart.Paused);

            // CSV
            string csvPath = Path.Combine(work, "trend-check.csv");
            w2.CsvPathOverride = _ => Task.FromResult<string?>(csvPath);
            await w2.ExportCsv();
            var lines = File.Exists(csvPath) ? File.ReadAllLines(csvPath) : Array.Empty<string>();
            Ok("Export CSV writes every captured sample", lines.Length > 60 && Math.Abs(lines.Length - 1 - data.Count) <= 3, lines.Length + " lines, " + data.Count + " samples");
            Ok("the CSV header names the pens", lines.Length > 0 && lines[0].StartsWith("time_utc,elapsed_s,I:0.1/1,", StringComparison.Ordinal) && lines[0].Contains("TIMER_1S (T4:0.ACC)"), lines.FirstOrDefault());
            string od = Path.Combine(work, "OneDrive", "x.csv");
            w2.CsvPathOverride = _ => Task.FromResult<string?>(od);
            await w2.ExportCsv();
            Ok("Export CSV refuses a OneDrive folder", !File.Exists(od) && w2.StatusText.Contains("OneDrive"), w2.StatusText);

            w2.StopRun();
            Ok("Stop ends the sampler and keeps the samples", !w2.IsRunning && data.Count > 60 && w2.StatusText.StartsWith("Stopped.", StringComparison.Ordinal), w2.StatusText);
            int stopped = data.Count; await Task.Delay(500);
            Ok("no sample arrives after Stop", data.Count == stopped);

            // project round trip
            string copy = Path.Combine(work, "trend-saved.s5l");
            _doc.SaveProject(copy, LogicRevision.Version);
            var re = LadderDocument.OpenProject(copy).GetTrends();
            Ok("the project saved with the trend reopens with the same pens, scale, color and rate", re.Count == 1 && re[0].Name == "station A check" && re[0].SampleMs == 100 && re[0].Pens.Count == 4 && re[0].Pens[1].Label == "TIMER_1S" && re[0].Pens[1].Max == 5 && re[0].Pens[1].Width == 2.5 && re[0].Pens[1].Color == _doc.GetTrends()[0].Pens[1].Color);

            // histogram
            var hw = OpenHistogram();
            hw.Configure("I:0.1/1", host, port, 0.1);
            await Input(false); await Task.Delay(300);
            var herr = await hw.StartRunAsync();
            Ok("Histogram Run starts", herr is null && hw.IsRunning, herr ?? hw.StatusText);
            await Task.Delay(1000); await Input(true); await Task.Delay(2200); await Input(false); await Task.Delay(1200);
            hw.Refresh();
            Ok("Histogram lists the first value, the rising edge and the falling edge with times", hw.Log is { } hl && hl.Events.Count == 3 && hl.Events[1].Note == "rising edge" && hl.Events[2].Note == "falling edge" && hw.RowCount == 3, hw.SummaryText);
            Ok("Histogram summary says rising, falling and on-time", hw.SummaryText.Contains("1 rising") && hw.SummaryText.Contains("1 falling") && hw.SummaryText.Contains("on 2."), hw.SummaryText);
            if (shotDir is not null) await Shot(hw, Path.Combine(shotDir, "histogram.png"));
            string hcsv = Path.Combine(work, "histogram-check.csv");
            hw.CsvPathOverride = _ => Task.FromResult<string?>(hcsv);
            await hw.ExportCsv();
            Ok("Histogram CSV has the events", File.Exists(hcsv) && File.ReadAllLines(hcsv).Length == 4, File.Exists(hcsv) ? File.ReadAllLines(hcsv).Length + " lines" : "none");
            hw.Configure("N7:[N7:0]", host, port, 0.1); hw.StopRun();
            Ok("Histogram refuses an indirect address", await hw.StartRunAsync() is { } hm && hm.Length > 0 && !hw.IsRunning, hw.StatusText);
            hw.Close();

            // delete trend
            answer = "Delete";
            await w2.DeleteTrend();
            await Task.Delay(300);
            Ok("Delete trend removes it from the project", _doc.GetTrends().Count == 0);
            Ok("every trend and histogram sampler is stopped", w2.Sampler is null && !w2.IsRunning && !hw.IsRunning);
            var emTrend = seen.Select(d => d.Text).Concat(new[] { w2.StatusText }).Any(t => t.Contains('\u2014'));
            Ok("no em dash in any trend message", !emTrend);
            GoOffline();
            await Task.Delay(200);
        }
        catch (Exception ex) { Ok("no exception", false, ex.ToString()); }
        finally { Ui.DialogOpened -= OnDialog; PlcContactGuard.Override = null; }
        Console.WriteLine(fails.Count == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + fails.Count + ")");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }
}
