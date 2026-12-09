// Copyright (c) Bartlow Enterprises. All rights reserved.
// (Logic 1.11.0): branch drags as in RSLogix 500 help 199352. Drag the right leg: red boxes mark where the branch
// end can go, the one under the pointer turns green. Drag a lower leg's left corner: small boxes move it up or down
// among the parallel legs, big boxes put it in series at that point. Move Branch End Point shows letters A, B, C.
using Avalonia;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

/// <summary>Where a branch drag can drop. EndPoint for the right leg; ToLeg (parallel) or Owner/Index (series) for a leg.</summary>
public sealed record BranchTarget(double X, double Y, bool Big, BranchEdit.EndPoint? EndPoint, int? ToLeg, List<LadderElement>? Owner, int Index);

public sealed partial class LadderView
{
    int? _downLeg;
    (int Rung, Branch Branch, int? Leg)? _branchDrag;
    readonly List<BranchTarget> _branchTargets = new();
    int? _branchHot;

    /// <summary>A branch drag ended on a target: rung, branch, the dragged leg (null = the right leg), target.</summary>
    public event Action<int, Branch, int?, BranchTarget>? BranchDropped;

    /// <summary>Move Branch End Point: letters drawn on the rung while the Target Letter dialog is open (help 199640).</summary>
    public (int Rung, List<(string Letter, double X, double Y)> Marks)? BranchLetters { get; private set; }

    HitRegion? HitAt(Point pt)
    {
        double x = pt.X / _zoom, y = pt.Y / _zoom;
        foreach (var b in _blocks)
        {
            if (b.IsEnd) continue;
            double dy = y - (b.Top + b.CommentHeight);
            if (dy < 0 || dy > b.Drawing.Height) continue;
            foreach (var h in b.Drawing.Hits)
                if (x >= h.X && x <= h.X + h.W && dy >= h.Y && dy <= h.Y + h.H) return h;
        }
        return null;
    }

    Rung? RungAt(int r) => _program?.FindFile(_file) is { } f && r >= 0 && r < f.Rungs.Count ? f.Rungs[r] : null;

    /// <summary>The gap (insert point) drawn for a list position, or null when that position is not drawn.</summary>
    static (double X, double Y)? GapPoint(RungDrawing d, List<LadderElement> owner, int index)
    {
        foreach (var g in d.Gaps)
            if (ReferenceEquals(g.Owner, owner) && g.Index == index) return (g.X, g.Y);
        return null;
    }

    void StartBranchDrag(Branch b, int rung, int? leg)
    {
        CancelDrag();
        var blk = _blocks.FirstOrDefault(x => x.Index == rung && !x.IsEnd);
        var r = RungAt(rung);
        if (blk is null || r is null) return;
        _drag = leg is null ? DragKind.BranchEnd : DragKind.BranchLeg;
        _branchDrag = (rung, b, leg);
        _branchTargets.AddRange(TargetsFor(blk.Drawing, r, b, leg));
    }

    /// <summary>Drop targets for a branch drag (also used by checks and the automation port).</summary>
    public static List<BranchTarget> TargetsFor(RungDrawing d, Rung r, Branch b, int? leg)
    {
        var o = new List<BranchTarget>();
        if (leg is null)
        {
            foreach (var ep in BranchEdit.EndPoints(r, b))
                if (!ep.Current && GapPoint(d, ep.GapOwner, ep.GapIndex) is { } gp) o.Add(new BranchTarget(gp.X, gp.Y, false, ep, null, null, 0));
            return o;
        }
        // small boxes: the other lower legs' left corners (parallel); big boxes: insert points outside this leg (series)
        foreach (var h in d.Hits.Where(h => ReferenceEquals(h.Element, b) && h.Leg is int k && k > 0 && k != leg))
            o.Add(new BranchTarget(h.X + 7, h.Y + h.H / 2, false, null, h.Leg, null, 0));
        var mine = b.Legs[leg.Value];
        bool Inside(List<LadderElement> owner) => ReferenceEquals(owner, mine) || mine.OfType<Branch>().Any(x => x.Legs.Any(l => ReferenceEquals(l, owner) || InsideOf(l, owner)));
        var seen = new HashSet<(double, double)>();
        foreach (var g in d.Gaps)
            if (!Inside(g.Owner) && seen.Add((Math.Round(g.X), Math.Round(g.Y)))) o.Add(new BranchTarget(g.X, g.Y, true, null, null, g.Owner, g.Index));
        return o;
    }

    static bool InsideOf(List<LadderElement> l, List<LadderElement> owner) => l.OfType<Branch>().Any(x => x.Legs.Any(y => ReferenceEquals(y, owner) || InsideOf(y, owner)));

    int? NearestBranchTarget(Point pt)
    {
        if (_branchDrag is not { } bd) return null;
        var blk = _blocks.FirstOrDefault(x => x.Index == bd.Rung);
        if (blk is null) return null;
        double x = pt.X / _zoom, y = pt.Y / _zoom - (blk.Top + blk.CommentHeight);
        int? best = null; double bdist = 26;
        for (int i = 0; i < _branchTargets.Count; i++)
        {
            var t = _branchTargets[i];
            double dist = Math.Abs(t.X - x) + Math.Abs(t.Y - y) * 1.5;
            if (dist < bdist) { bdist = dist; best = i; }
        }
        return best;
    }

    void DrawBranchTargets(DrawingContext ctx, RungBlock b)
    {
        if (_branchDrag is { } bd && bd.Rung == b.Index)
        {
            var red = new Pen(new SolidColorBrush(Color.FromRgb(220, 30, 30)), 1.5);
            var green = new Pen(new SolidColorBrush(Color.FromRgb(0, 170, 0)), 2.5);
            for (int i = 0; i < _branchTargets.Count; i++)
            {
                var t = _branchTargets[i];
                double s = t.Big ? 14 : 8;
                ctx.DrawRectangle(null, _branchHot == i ? green : red, new Rect(t.X - s / 2, t.Y - s / 2, s, s));
            }
        }
        if (BranchLetters is { } bl && bl.Rung == b.Index)
            foreach (var (letter, x, y) in bl.Marks)
            {
                var ft = new FormattedText(letter, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Arial", FontStyle.Normal, FontWeight.Bold), 11, Brushes.White);
                var box = new Rect(x - 7, y - 22, 14, 14);
                ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(220, 30, 30)), box);
                ctx.DrawText(ft, new Point(x - ft.Width / 2, y - 22 + (14 - ft.Height) / 2));
            }
    }

    /// <summary>Show (or clear, with null) the Move Branch End Point letters for a branch on a rung.</summary>
    public void ShowBranchLetters(int rung, Branch? b)
    {
        BranchLetters = null;
        var blk = _blocks.FirstOrDefault(x => x.Index == rung && !x.IsEnd);
        var r = RungAt(rung);
        if (b is not null && blk is not null && r is not null)
        {
            var marks = new List<(string, double, double)>();
            foreach (var ep in BranchEdit.EndPoints(r, b))
                if (GapPoint(blk.Drawing, ep.GapOwner, ep.GapIndex) is { } gp) marks.Add((ep.Letter, gp.X, gp.Y));
            BranchLetters = (rung, marks);
        }
        InvalidateVisual();
    }

    /// <summary>Checks and the automation port: drag targets for a branch on a rung, in view coordinates.</summary>
    public List<(BranchTarget Target, Point At)> BranchTargetsForCheck(int rung, Branch b, int? leg)
    {
        var blk = _blocks.FirstOrDefault(x => x.Index == rung && !x.IsEnd);
        var r = RungAt(rung);
        if (blk is null || r is null) return new();
        double top = blk.Top + blk.CommentHeight;
        return TargetsFor(blk.Drawing, r, b, leg).Select(t => (t, new Point(t.X * _zoom, (top + t.Y) * _zoom))).ToList();
    }

    /// <summary>Checks and the automation port: the view point of a branch's right leg, or of a leg's left corner.</summary>
    public Point? BranchHandle(int rung, Branch b, int? leg)
    {
        var blk = _blocks.FirstOrDefault(x => x.Index == rung && !x.IsEnd);
        if (blk is null) return null;
        var h = blk.Drawing.Hits.FirstOrDefault(x => ReferenceEquals(x.Element, b) && (leg is null ? x.RightRail : x.Leg == leg));
        if (h is null) return null;
        double top = blk.Top + blk.CommentHeight;
        return new Point((h.X + (leg is null ? h.W / 2 : 7)) * _zoom, (top + h.Y + h.H / 2) * _zoom);
    }

    /// <summary>Checks and the automation port: the same drag the mouse does (start on the handle, move to a target,
    /// release there unless finish is false, which leaves the red / green boxes showing).</summary>
    public bool SimulateBranchDrag(int rung, Branch b, int? leg, Point to, bool finish = true)
    {
        StartBranchDrag(b, rung, leg);
        if (_drag == DragKind.None) return false;
        UpdateDrag(to, Avalonia.Input.KeyModifiers.None);
        if (finish) FinishDrag(to, Avalonia.Input.KeyModifiers.None);
        return true;
    }
}
