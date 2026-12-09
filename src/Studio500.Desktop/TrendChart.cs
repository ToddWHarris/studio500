// Copyright (c) Bartlow Enterprises. All rights reserved.
// Trend chart control: strip chart with one pen per address, drawn with Avalonia's own drawing (no charting package).
// Live mode follows "now"; a fixed ViewEndUtc (Pause, scroll, drag) freezes the view while sampling goes on in the background.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class TrendChart : Control
{
    TrendData? _data;
    TrendDefinition _def = new();
    TrendKind[] _kinds = Array.Empty<TrendKind>();
    double _span = TrendDefinition.DefaultSpanSeconds;
    DateTime? _viewEnd;
    DateTime? _cursor;
    bool _cursorPinned;
    int _selected;
    bool _dragging; double _dragX; DateTime _dragEnd;

    /// <summary>Inner top and bottom margin (fraction of the plot height) so a bit pen at its Min or Max is not hidden by the frame.</summary>
    public const double YPad = 0.05;
    public const double LeftMargin = 62, RightMargin = 14, TopMargin = 10, BottomMargin = 30;

    public TrendData? Data { get => _data; set { _data = value; InvalidateVisual(); } }
    public TrendDefinition Definition { get => _def; set { _def = value; _span = Math.Clamp(value.SpanSeconds, TrendDefinition.MinSpanSeconds, TrendDefinition.MaxSpanSeconds); InvalidateVisual(); } }
    public TrendKind[] Kinds { get => _kinds; set { _kinds = value; InvalidateVisual(); } }
    public double SpanSeconds { get => _span; set { _span = Math.Clamp(value, TrendDefinition.MinSpanSeconds, TrendDefinition.MaxSpanSeconds); InvalidateVisual(); SpanChanged?.Invoke(); } }
    /// <summary>Null = live (follow now). A time = frozen view that ends there.</summary>
    public DateTime? ViewEndUtc { get => _viewEnd; set { _viewEnd = value; InvalidateVisual(); ViewChanged?.Invoke(); } }
    public bool Paused => _viewEnd is not null;
    public DateTime? CursorUtc => _cursor;
    public bool CursorPinned => _cursorPinned;
    public int SelectedPen { get => _selected; set { _selected = value; InvalidateVisual(); } }
    public event Action? ViewChanged, SpanChanged, CursorChanged;

    /// <summary>Right edge of the plot in UTC.</summary>
    public DateTime EndUtc => _viewEnd ?? DateTime.UtcNow;
    public DateTime StartUtc => EndUtc - TimeSpan.FromSeconds(_span);

    public void ClearCursor() { _cursor = null; _cursorPinned = false; InvalidateVisual(); CursorChanged?.Invoke(); }
    public void SetCursor(DateTime? t, bool pinned) { _cursor = t; _cursorPinned = pinned && t is not null; InvalidateVisual(); CursorChanged?.Invoke(); }

    public Rect PlotRect => new(LeftMargin, TopMargin, Math.Max(10, Bounds.Width - LeftMargin - RightMargin), Math.Max(10, Bounds.Height - TopMargin - BottomMargin));

    public DateTime TimeAtX(double x)
    {
        var r = PlotRect;
        double f = Math.Clamp((x - r.X) / r.Width, 0, 1);
        return StartUtc + TimeSpan.FromSeconds(_span * f);
    }

    double XOf(DateTime t, Rect r) => r.X + r.Width * ((t - StartUtc).TotalSeconds / _span);

    // ---------------- input ----------------

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_dragging)
        {
            double dt = -(p.X - _dragX) / PlotRect.Width * _span;
            var end = _dragEnd + TimeSpan.FromSeconds(dt);
            ViewEndUtc = ClampEnd(end);
            return;
        }
        if (_cursorPinned) return;
        _cursor = PlotRect.Contains(p) ? TimeAtX(p.X) : null;
        InvalidateVisual(); CursorChanged?.Invoke();
    }

    DateTime ClampEnd(DateTime end)
    {
        var first = _data?.FirstUtc();
        var now = DateTime.UtcNow;
        if (end > now) end = now;
        if (first is DateTime f && end < f + TimeSpan.FromSeconds(_span * 0.1)) end = f + TimeSpan.FromSeconds(_span * 0.1);
        return end;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed) { ClearCursor(); return; }
        if (!props.IsLeftButtonPressed || !PlotRect.Contains(p)) return;
        // Click pins the cursor at that time; click again at the same place unpins. Drag scrolls (and pauses the view).
        _dragging = true; _dragX = p.X; _dragEnd = EndUtc; _pressTime = TimeAtX(p.X); _moved = false;
        e.Pointer.Capture(this);
    }

    DateTime _pressTime; bool _moved;

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _dragX) < 4)
        {
            if (_cursorPinned && _cursor is DateTime c && Math.Abs((c - _pressTime).TotalSeconds) < _span * 0.01) ClearCursor();
            else SetCursor(_pressTime, true);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_cursorPinned && !_dragging) { _cursor = null; InvalidateVisual(); CursorChanged?.Invoke(); }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Zoom(e.Delta.Y > 0 ? 1 / 1.25 : 1.25);
        e.Handled = true;
    }

    /// <summary>Time zoom: factor below 1 zooms in. The right edge stays put.</summary>
    public void Zoom(double factor) => SpanSeconds = _span * factor;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = _span * 0.1;
        switch (e.Key)
        {
            case Key.Left: ViewEndUtc = ClampEnd(EndUtc - TimeSpan.FromSeconds(step)); e.Handled = true; break;
            case Key.Right: ViewEndUtc = ClampEnd(EndUtc + TimeSpan.FromSeconds(step)); e.Handled = true; break;
            case Key.OemPlus or Key.Add: Zoom(1 / 1.25); e.Handled = true; break;
            case Key.OemMinus or Key.Subtract: Zoom(1.25); e.Handled = true; break;
            case Key.Escape: ClearCursor(); e.Handled = true; break;
        }
    }

    // ---------------- drawing ----------------

    static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));

    FormattedText Text(string s, double size, IBrush brush, FontWeight w = FontWeight.Normal)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(StudioUi.Sans, FontStyle.Normal, w), size, brush);

    public static string NiceNumber(double v)
    {
        double a = Math.Abs(v);
        if (a >= 1e6 || (a > 0 && a < 1e-3)) return v.ToString("0.###e+0", CultureInfo.InvariantCulture);
        if (a >= 100) return v.ToString("0", CultureInfo.InvariantCulture);
        if (a >= 10) return v.ToString("0.#", CultureInfo.InvariantCulture);
        return v.ToString("0.##", CultureInfo.InvariantCulture);
    }

    static readonly double[] TickSteps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 21600, 43200, 86400 };

    /// <summary>The Y range a pen is drawn in: its own Min / Max in Preset mode, a shared fit of all visible pens in Automatic mode.</summary>
    public (double Min, double Max) RangeFor(int pen, DateTime from, DateTime to)
    {
        if (_def.YMode == TrendYMode.Preset && pen >= 0 && pen < _def.Pens.Count) return (_def.Pens[pen].Min, _def.Pens[pen].Max);
        double? mn = null, mx = null;
        if (_data is not null)
            for (int i = 0; i < _def.Pens.Count; i++)
            {
                if (!_def.Pens[i].Visible) continue;
                if (_data.Range(i, from, to) is var (a, b)) { mn = mn is null ? a : Math.Min(mn.Value, a); mx = mx is null ? b : Math.Max(mx.Value, b); }
            }
        if (mn is null || mx is null) return (0, 1);
        double lo = mn.Value, hi = mx.Value;
        if (hi - lo < 1e-9) { lo -= 0.5; hi += 0.5; }
        double pad = (hi - lo) * 0.05;
        return (lo - pad, hi + pad);
    }

    public override void Render(DrawingContext ctx)
    {
        var all = new Rect(0, 0, Bounds.Width, Bounds.Height);
        ctx.FillRectangle(StudioUi.CanvasBrush, all);
        var r = PlotRect;
        var muted = StudioUi.MutedBrush;
        var gridPen = new Pen(StudioUi.LineBrush, 1);
        ctx.DrawRectangle(StudioUi.BoxBgBrush, new Pen(StudioUi.LineStrongBrush, 1), r);
        DateTime from = StartUtc, to = EndUtc;

        // time grid
        double step = TickSteps.FirstOrDefault(s => _span / s <= 10, 86400);
        var local0 = from.ToLocalTime();
        double sinceMidnight = local0.TimeOfDay.TotalSeconds;
        double firstTick = Math.Ceiling(sinceMidnight / step) * step;
        for (double s = firstTick; ; s += step)
        {
            var t = local0.Date + TimeSpan.FromSeconds(s);
            var tu = t.ToUniversalTime();
            if (tu > to) break;
            double x = XOf(tu, r);
            if (x < r.X - 0.5) continue;
            ctx.DrawLine(gridPen, new Point(x, r.Y), new Point(x, r.Bottom));
            string lbl = step >= 60 ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            var ft = Text(lbl, 11, muted);
            ctx.DrawText(ft, new Point(x - ft.Width / 2, r.Bottom + 4));
        }
        var spanText = Text(SpanLabel(_span) + (Paused ? "   paused" : "   live"), 11, muted);
        ctx.DrawText(spanText, new Point(r.Right - spanText.Width, r.Bottom + 15));

        // horizontal grid + axis labels for the selected pen (Preset) or the shared fit (Automatic)
        int sel = Math.Clamp(_selected, 0, Math.Max(0, _def.Pens.Count - 1));
        var (ymin, ymax) = RangeFor(sel, from, to);
        for (int i = 0; i <= 4; i++)
        {
            double y = r.Bottom - r.Height * (YPad + (1 - 2 * YPad) * i / 4.0);
            ctx.DrawLine(gridPen, new Point(r.X, y), new Point(r.Right, y));
            var ft = Text(NiceNumber(ymin + (ymax - ymin) * i / 4.0), 11, _def.Pens.Count > sel && _def.YMode == TrendYMode.Preset ? B(_def.Pens[sel].Color) : muted);
            ctx.DrawText(ft, new Point(r.X - 6 - ft.Width, y - ft.Height / 2));
        }

        if (_data is null || _def.Pens.Count == 0)
        {
            var ft = Text("No pens yet. Use Properties to add pens.", 13, muted);
            ctx.DrawText(ft, new Point(r.X + 12, r.Y + 12));
            return;
        }

        using (ctx.PushClip(r))
        {
            var win = _data.Window(from, to);
            for (int pi = 0; pi < _def.Pens.Count; pi++)
            {
                var pen = _def.Pens[pi];
                if (!pen.Visible) continue;
                var (lo, hi) = RangeFor(pi, from, to);
                bool step2 = pi < _kinds.Length && _kinds[pi] == TrendKind.Bit;
                var drawPen = new Pen(B(pen.Color), pen.Width + (pi == sel ? 0.5 : 0));
                DrawSeries(ctx, drawPen, win, pi, r, lo, hi, step2);
            }
        }

        // cursor
        if (_cursor is DateTime ct && ct >= from && ct <= to)
        {
            double x = XOf(ct, r);
            ctx.DrawLine(new Pen(StudioUi.TextBrush, 1, dashStyle: DashStyle.Dash), new Point(x, r.Y), new Point(x, r.Bottom));
            string head = ct.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + (_cursorPinned ? "  (pinned)" : "");
            var lines = new List<(string, IBrush)> { (head, StudioUi.TextBrush) };
            for (int pi = 0; pi < _def.Pens.Count; pi++)
            {
                if (!_def.Pens[pi].Visible) continue;
                var v = _data.ValueAt(pi, ct);
                string name = string.IsNullOrWhiteSpace(_def.Pens[pi].Label) ? _def.Pens[pi].Address : _def.Pens[pi].Label;
                lines.Add((name + " = " + (v?.Value is double d ? NiceNumber(d) : "-"), B(_def.Pens[pi].Color)));
            }
            var fts = lines.Select((l, i) => Text(l.Item1, 11, l.Item2, i == 0 ? FontWeight.SemiBold : FontWeight.Normal)).ToList();
            double w = fts.Max(f => f.Width) + 10, h = fts.Sum(f => f.Height) + 8;
            double bx = x + 8 + w > r.Right ? x - 8 - w : x + 8;
            var box = new Rect(bx, r.Y + 6, w, h);
            ctx.DrawRectangle(StudioUi.CardBrush, new Pen(StudioUi.LineStrongBrush, 1), box);
            double ty = box.Y + 4;
            foreach (var f in fts) { ctx.DrawText(f, new Point(box.X + 5, ty)); ty += f.Height; }
        }
    }

    static string SpanLabel(double s) => s >= 3600 ? (s / 3600).ToString("0.##", CultureInfo.InvariantCulture) + " h" : s >= 60 ? (s / 60).ToString("0.##", CultureInfo.InvariantCulture) + " min" : s.ToString("0.##", CultureInfo.InvariantCulture) + " s";

    void DrawSeries(DrawingContext ctx, Pen pen, List<TrendSample> win, int pi, Rect r, double lo, double hi, bool stepStyle)
    {
        if (win.Count == 0) return;
        double Y(double v) => r.Bottom - r.Height * (YPad + (1 - 2 * YPad) * Math.Clamp((v - lo) / (hi - lo), -0.05, 1.05));
        // One column per pixel: when samples are denser than that keep the first, min, max and last of the column, in order.
        double lastX = double.NaN; double? lastY = null;
        bool gap = true;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            bool open = false;
            void Break() { if (open) { g.EndFigure(false); open = false; } }
            void LineTo(Point p, bool newFigure)
            {
                if (newFigure || !open) { Break(); g.BeginFigure(p, false); g.LineTo(new Point(p.X + 0.01, p.Y)); open = true; }
                else g.LineTo(p);
            }
            int i = 0;
            while (i < win.Count)
            {
                double x = XOf(win[i].Utc, r);
                int col = (int)Math.Floor(x);
                int j = i; double? mn = null, mx = null; double? first = null, lastv = null;
                while (j < win.Count && (int)Math.Floor(XOf(win[j].Utc, r)) == col)
                {
                    if (pi < win[j].Values.Length && win[j].Values[pi] is double v)
                    {
                        first ??= v; lastv = v;
                        mn = mn is null ? v : Math.Min(mn.Value, v); mx = mx is null ? v : Math.Max(mx.Value, v);
                    }
                    else { gap = true; Break(); }
                    j++;
                }
                if (first is double f0)
                {
                    double px = Math.Clamp(XOf(win[i].Utc, r), r.X - 2, r.Right + 2);
                    bool newFig = gap; gap = false;
                    if (stepStyle && lastY is double ly && !newFig) LineTo(new Point(px, ly), false);
                    LineTo(new Point(px, Y(f0)), newFig);
                    if (mn is double a && mx is double b && (a != f0 || b != f0))
                    {
                        bool firstIsMin = f0 == a;
                        LineTo(new Point(px, Y(firstIsMin ? b : a)), false);
                        LineTo(new Point(px, Y(lastv!.Value)), false);
                    }
                    else LineTo(new Point(px, Y(lastv!.Value)), false);
                    lastY = Y(lastv!.Value); lastX = px;
                }
                i = j;
            }
            // hold the last value to the right edge (sample and hold) when the view ends after the last sample
            if (stepStyle && lastY is double ly2 && !gap && lastX < r.Right) LineTo(new Point(Math.Min(r.Right, Math.Max(lastX, XOf(win[^1].Utc, r))), ly2), false);
            Break();
        }
        ctx.DrawGeometry(null, pen, geo);
    }
}
