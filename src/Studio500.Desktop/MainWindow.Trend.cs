// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.15.0 (weekend 5 Dec 2026): Tools > Trends and Tools > Histogram. Read-only. Trend definitions live in the
// project (project.json "trends") and are written by the next Save; samples are never saved.
using Avalonia.Controls;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    readonly List<TrendWindow> _trendWindows = new();

    MenuItem BuildTrendMenu()
    {
        var m = new MenuItem { Header = "_Trends" };
        void Fill()
        {
            m.Items.Clear();
            m.Items.Add(Item("_New trend...", () => NewTrend()));
            var saved = _doc?.GetTrends() ?? new();
            if (saved.Count > 0) m.Items.Add(new Separator());
            foreach (var d in saved) { var dd = d; m.Items.Add(Item("Open: " + d.Name.Replace("_", "__"), () => OpenTrend(dd))); }
            m.Items.Add(new Separator());
            m.Items.Add(Item("_Histogram...", () => OpenHistogram()));
        }
        Fill();
        m.SubmenuOpened += (_, _) => Fill();
        return m;
    }

    Func<LadderProgram?> TrendProgram => () => _doc?.Program;

    (string? Host, int? Port) TrendTarget() =>
        _monitor.IsOnline && !_monitor.ViaRsLinx && !string.IsNullOrWhiteSpace(_monitor.Live.PlcIp) ? (_monitor.Live.PlcIp, _monitor.Live.Port != 0 ? _monitor.Live.Port : OnlineMonitor.DefaultPort) : (null, null);

    IReadOnlyList<string> OtherTrendNames(string? savedName) =>
        (_doc?.GetTrends() ?? new()).Select(t => t.Name).Where(n => !string.Equals(n, savedName, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Apply one change to the project's trend list (replace by saved name, add, or delete).</summary>
    internal void CommitTrend(string? savedName, TrendDefinition? def)
    {
        if (_doc is null) return;
        var list = _doc.GetTrends();
        int i = savedName is null ? -1 : list.FindIndex(t => string.Equals(t.Name, savedName, StringComparison.OrdinalIgnoreCase));
        if (def is null) { if (i >= 0) list.RemoveAt(i); }
        else if (i >= 0) list[i] = def;
        else list.Add(def);
        _doc.SetTrends(list);
        UpdateChrome();
    }

    internal string UniqueTrendName()
    {
        var names = (_doc?.GetTrends() ?? new()).Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int n = 1; ; n++) { var c = "Trend " + n; if (!names.Contains(c)) return c; }
    }

    internal TrendWindow? NewTrend()
    {
        if (_doc is null) { _status.Text = "Open a project first."; return null; }
        var def = new TrendDefinition { Name = UniqueTrendName() };
        var w = OpenTrendWindow(def, null);
        _ = w.EditProperties();   // RSLogix: a new trend opens its properties to choose the pens
        return w;
    }

    internal TrendWindow OpenTrend(TrendDefinition d)
    {
        var existing = _trendWindows.FirstOrDefault(t => t.IsVisible && string.Equals(t.Definition.Name, d.Name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) { existing.Activate(); return existing; }
        return OpenTrendWindow(d.Clone(), d.Name);
    }

    TrendWindow OpenTrendWindow(TrendDefinition def, string? savedName)
    {
        var (h, p) = TrendTarget();
        var w = new TrendWindow(def, TrendProgram, CommitTrend, savedName, OtherTrendNames, h, p);
        _trendWindows.Add(w);
        w.Closed += (_, _) => _trendWindows.Remove(w);
        ShowChild(w);
        return w;
    }

    internal HistogramWindow OpenHistogram()
    {
        var (h, p) = TrendTarget();
        var sel = _view.SelectedElement is Instruction ins && ins.Operands.FirstOrDefault(o => o.IsAddress && !o.IsIndirect) is { } op ? op.Text() : "";
        var w = new HistogramWindow(TrendProgram, sel, h, p ?? OnlineMonitor.DefaultPort);
        ShowChild(w);
        return w;
    }
}
