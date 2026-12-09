// Copyright (c) Bartlow Enterprises. All rights reserved.
// Captured trend samples (memory only: RSLogix 500 does not keep logged trend data either, GR002J chapter 7),
// the CSV export, and the histogram log (value changes with timestamps for one address).
using System.Globalization;
using System.Text;

namespace Studio500.Ladder;

public sealed record TrendSample(DateTime Utc, double?[] Values);

/// <summary>Thread safe sample buffer. The sampler adds on its own thread; the window reads snapshots.</summary>
public sealed class TrendData
{
    public const int DefaultCapacity = 200_000;
    readonly object _gate = new();
    readonly List<TrendSample> _samples = new();
    public int Capacity { get; }
    public int PenCount { get; }
    public long Dropped { get; private set; }
    public long Added { get; private set; }

    public TrendData(int penCount, int capacity = DefaultCapacity) { PenCount = penCount; Capacity = Math.Max(10, capacity); }

    public int Count { get { lock (_gate) return _samples.Count; } }

    public void Add(TrendSample s)
    {
        lock (_gate)
        {
            _samples.Add(s); Added++;
            if (_samples.Count > Capacity)
            {
                int drop = Math.Max(1, Capacity / 20);   // drop in blocks so Add stays cheap
                _samples.RemoveRange(0, drop); Dropped += drop;
            }
        }
    }

    public void Clear() { lock (_gate) { _samples.Clear(); Dropped = 0; Added = 0; } }

    public TrendSample[] Snapshot() { lock (_gate) return _samples.ToArray(); }

    public TrendSample? Last() { lock (_gate) return _samples.Count == 0 ? null : _samples[^1]; }

    public DateTime? FirstUtc() { lock (_gate) return _samples.Count == 0 ? null : _samples[0].Utc; }

    /// <summary>Samples with Utc in [from, to], plus the one just before from (so a line enters the chart from the left edge).</summary>
    public List<TrendSample> Window(DateTime from, DateTime to)
    {
        lock (_gate)
        {
            var o = new List<TrendSample>();
            int lo = LowerBound(from);
            if (lo > 0) lo--;
            for (int i = lo; i < _samples.Count; i++)
            {
                o.Add(_samples[i]);
                if (_samples[i].Utc > to) break;
            }
            return o;
        }
    }

    int LowerBound(DateTime t)
    {
        int lo = 0, hi = _samples.Count;
        while (lo < hi) { int m = (lo + hi) / 2; if (_samples[m].Utc < t) lo = m + 1; else hi = m; }
        return lo;
    }

    /// <summary>The value of pen <paramref name="pen"/> at time t: the last sample at or before t (sample and hold). Null before the
    /// first sample, or when that sample's read failed.</summary>
    public (DateTime Utc, double? Value)? ValueAt(int pen, DateTime t)
    {
        lock (_gate)
        {
            if (_samples.Count == 0) return null;
            int i = LowerBound(t);
            if (i >= _samples.Count || _samples[i].Utc > t) i--;
            if (i < 0) return null;
            var s = _samples[i];
            return (s.Utc, pen < s.Values.Length ? s.Values[pen] : null);
        }
    }

    /// <summary>Min and max of a pen over samples in [from, to] (for Automatic Y scaling). Null when there is no value.</summary>
    public (double Min, double Max)? Range(int pen, DateTime from, DateTime to)
    {
        double? mn = null, mx = null;
        foreach (var s in Window(from, to))
        {
            if (s.Utc > to || pen >= s.Values.Length || s.Values[pen] is not double v) continue;
            mn = mn is null ? v : Math.Min(mn.Value, v); mx = mx is null ? v : Math.Max(mx.Value, v);
        }
        return mn is double a && mx is double b ? (a, b) : null;
    }

    // ---------------- CSV ----------------

    public static string CsvField(string s)
    {
        // A leading = + - @ makes a spreadsheet read the cell as a formula; prefix it. Quote anything with , " or a line break.
        if (s.Length > 0 && s[0] is '=' or '+' or '@' or '\t' or '\r') s = "'" + s;
        return s.IndexOfAny(['"', ',', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    public static string FormatValue(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>All captured samples as CSV: UTC time (ISO 8601, milliseconds), seconds since the first sample, then one column per pen
    /// (the pen label, with the address in the second header row's place: "Label (Address)"). A failed read is an empty cell.</summary>
    public string ToCsv(TrendDefinition def, IReadOnlyList<TrendAddressInfo>? infos = null)
    {
        var snap = Snapshot();
        var sb = new StringBuilder();
        sb.Append("time_utc,elapsed_s");
        for (int i = 0; i < def.Pens.Count; i++)
        {
            var p = def.Pens[i];
            string name = string.IsNullOrWhiteSpace(p.Label) || p.Label == p.Address ? p.Address : p.Label + " (" + p.Address + ")";
            sb.Append(',').Append(CsvField(name));
        }
        sb.Append("\r\n");
        DateTime t0 = snap.Length > 0 ? snap[0].Utc : default;
        foreach (var s in snap)
        {
            sb.Append(s.Utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)).Append(',')
              .Append((s.Utc - t0).TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            for (int i = 0; i < def.Pens.Count; i++)
            {
                sb.Append(',');
                if (i < s.Values.Length && s.Values[i] is double v) sb.Append(FormatValue(v));
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }
}

public sealed record HistogramEvent(DateTime Utc, double? Old, double? New, double SinceLastChangeSeconds, string Note);

/// <summary>Histogram log of one address: every change of value seen between two samples, with the time the sample that saw it
/// was taken. The time is only as exact as the sample period (a change can have happened any time since the previous sample).
/// RSLogix 500's histogram "shows changes to an address's data value over time" (GR002J); its exact layout is not verified here.</summary>
public sealed class HistogramLog
{
    public const int MaxEvents = 100_000;
    readonly object _gate = new();
    readonly List<HistogramEvent> _events = new();
    double? _last; DateTime? _lastChange; DateTime? _prevSampleUtc; DateTime? _first;
    public TrendKind Kind { get; }
    public string Address { get; }
    public long Samples { get; private set; }
    public long BadReads { get; private set; }
    public long Changes { get; private set; }
    public long Rising { get; private set; }
    public long Falling { get; private set; }
    public double? Min { get; private set; }
    public double? Max { get; private set; }
    public double? Current => _last;
    public double OnSeconds { get; private set; }
    public double ObservedSeconds { get; private set; }
    public long Dropped { get; private set; }

    public HistogramLog(string address, TrendKind kind) { Address = address; Kind = kind; }

    public IReadOnlyList<HistogramEvent> Events { get { lock (_gate) return _events.ToArray(); } }

    public void Feed(DateTime utc, double? value)
    {
        lock (_gate)
        {
            Samples++;
            _first ??= utc;
            if (_prevSampleUtc is DateTime prev && _last is double lv)
            {
                double dt = (utc - prev).TotalSeconds;
                ObservedSeconds += dt;
                if (Kind == TrendKind.Bit && lv >= 1) OnSeconds += dt;   // sample and hold: the previous value held until this sample
            }
            _prevSampleUtc = utc;
            if (value is null) { BadReads++; return; }
            Min = Min is null ? value : Math.Min(Min.Value, value.Value);
            Max = Max is null ? value : Math.Max(Max.Value, value.Value);
            if (_last is null)
            {
                Add(new HistogramEvent(utc, null, value, 0, "first value"));
                _last = value; _lastChange = utc;
                return;
            }
            if (value.Value == _last.Value) return;
            Changes++;
            string note = "";
            if (Kind == TrendKind.Bit) { if (value > _last) { Rising++; note = "rising edge"; } else { Falling++; note = "falling edge"; } }
            double since = _lastChange is DateTime lc ? (utc - lc).TotalSeconds : 0;
            Add(new HistogramEvent(utc, _last, value, since, note));
            _last = value; _lastChange = utc;
        }
    }

    void Add(HistogramEvent e)
    {
        _events.Add(e);
        if (_events.Count > MaxEvents) { _events.RemoveRange(0, MaxEvents / 20); Dropped += MaxEvents / 20; }
    }

    public string Summary()
    {
        lock (_gate)
        {
            var inv = CultureInfo.InvariantCulture;
            if (Kind == TrendKind.Bit)
            {
                double pct = ObservedSeconds > 0 ? 100 * OnSeconds / ObservedSeconds : 0;
                return $"{Address}: {Samples} samples, {Rising} rising, {Falling} falling, on {OnSeconds.ToString("0.0", inv)} s of {ObservedSeconds.ToString("0.0", inv)} s ({pct.ToString("0.0", inv)} %)";
            }
            return $"{Address}: {Samples} samples, {Changes} changes, min {Fmt(Min)}, max {Fmt(Max)}, now {Fmt(_last)}";
        }
    }

    static string Fmt(double? v) => v is double d ? d.ToString("R", CultureInfo.InvariantCulture) : "-";

    public string ToCsv()
    {
        var sb = new StringBuilder("time_utc,address,old,new,seconds_since_previous_change,note\r\n");
        foreach (var e in Events)
            sb.Append(e.Utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)).Append(',')
              .Append(TrendData.CsvField(Address)).Append(',')
              .Append(e.Old is double o ? TrendData.FormatValue(o) : "").Append(',')
              .Append(e.New is double n ? TrendData.FormatValue(n) : "").Append(',')
              .Append(e.SinceLastChangeSeconds.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
              .Append(TrendData.CsvField(e.Note)).Append("\r\n");
        return sb.ToString();
    }
}
