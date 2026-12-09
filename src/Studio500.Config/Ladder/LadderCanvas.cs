// Copyright (c) Bartlow Enterprises. All rights reserved.
// Draws one program file with the Studio500.Ladder layout (same rules as ladder_render.py) using GDI+.
// Offline display only.
using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Studio500.Ladder;

namespace Studio500.Config.Ladder;

public sealed class LadderCanvas : Control
{
    public sealed record RungBlock(int Index, double Top, double CommentHeight, RungDrawing Drawing, bool IsEnd);

    LadderProgram? _program;
    int _file;
    float _zoom = 1f;
    readonly List<RungBlock> _blocks = new();
    double _totalHeight, _totalWidth = LadderLayout.W;
    const double CommentLine = 15, Gap = 6;

    public int SelectedRung { get; private set; } = -1;
    public LadderElement? SelectedElement { get; private set; }
    /// <summary>When SelectedElement is a Branch: the selected leg, or null when the branch rails are selected.</summary>
    public int? SelectedLeg { get; private set; }
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowComments { get; set; } = true;
    public event Action? SelectionChanged;
    /// <summary>Rung index to problems; those rungs are shaded red (RungHealth). Set by the form after each change.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyDictionary<int, List<string>> Unhealthy { get; set; } = new Dictionary<int, List<string>>();
    public event Action<int, LadderElement?>? ElementDoubleClicked;
    /// <summary>Double-click on the rung number area (left of the left rail): Start Rung Edit.</summary>
    public event Action<int>? RungNumberDoubleClicked;
    /// <summary>Rung in rung edit mode (marked with 'e' on both rails), or null.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int? EditRung { get; set; }

    public const string InstructionFormat = "Studio500.Instruction", AddressFormat = "Studio500.Address";
    /// <summary>Palette instruction dropped on an insert point: rung, index into that rung's Drawing.Gaps, mnemonic.</summary>
    public event Action<int, int, string>? PaletteDropped;
    /// <summary>Address dropped on an instruction: rung, instruction, address text.</summary>
    public event Action<int, Instruction, string>? AddressDropped;
    (int Rung, int Gap)? _dropGap; (int Rung, Instruction Ins)? _dropIns;
    Point _downAt; LadderElement? _downEl;

    public LadderCanvas()
    {
        AllowDrop = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.White;
        TabStop = true;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Zoom
    {
        get => _zoom;
        set { _zoom = Math.Clamp(value, 0.4f, 3f); Relayout(); }
    }

    public IReadOnlyList<RungBlock> Blocks => _blocks;
    /// <summary>Wrap long rungs to the visible width (continuation lines). On by default.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool WrapRungs { get; set; } = true;
    double _wrapWidth;
    double WrapWidth => WrapRungs && Parent is not null ? Math.Max(520, (Parent.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4) / _zoom) : 0;

    /// <summary>Re-wrap when the visible width changed (window resize).</summary>
    public void OnViewportResized()
    {
        if (Math.Abs(WrapWidth - _wrapWidth) > 1) Relayout();
    }
    public LadderProgram? Program => _program;
    public int FileNumber => _file;

    public void SetProgram(LadderProgram? p, int file, bool keepSelection = false)
    {
        _program = p; _file = file;
        if (!keepSelection) { SelectedRung = -1; SelectedElement = null; SelectedLeg = null; }
        Relayout();
    }

    public void Relayout()
    {
        _blocks.Clear(); _totalHeight = 8; _totalWidth = LadderLayout.W; _wrapWidth = WrapWidth;
        var f = _program?.FindFile(_file);
        if (_program is not null && f is not null)
        {
            var lay = new LadderLayout(LadderLayout.ModelLookup(_program));
            for (int i = 0; i < f.Rungs.Count; i++)
            {
                var r = f.Rungs[i];
                var d = lay.Rung(r.Number, r.Elements, _program, _wrapWidth);
                double ch = ShowComments && !string.IsNullOrWhiteSpace(r.Comment) ? CommentLine * WrapComment(r.Comment!).Count + 4 : 0;
                _blocks.Add(new RungBlock(i, _totalHeight, ch, d, false));
                _totalHeight += ch + d.Height + Gap;
                _totalWidth = Math.Max(_totalWidth, d.Width);
            }
            var e = lay.EndRung(f.Rungs.Count);
            _blocks.Add(new RungBlock(f.Rungs.Count, _totalHeight, 0, e, true));
            _totalHeight += e.Height + Gap;
        }
        if (SelectedRung >= (f?.Rungs.Count ?? 0)) { SelectedRung = -1; SelectedElement = null; SelectedLeg = null; }
        UpdateSize(); Invalidate();
    }

    static List<string> WrapComment(string c)
    {
        var o = new List<string>();
        foreach (var para in c.Replace("\r\n", "\n").Split('\n'))
        {
            var words = para.Split(' '); var line = "";
            foreach (var w in words)
            {
                if (line.Length + w.Length + 1 > 120 && line.Length > 0) { o.Add(line); line = w; }
                else line = line.Length == 0 ? w : line + " " + w;
            }
            o.Add(line);
        }
        return o;
    }

    void UpdateSize()
    {
        var sz = new Size((int)Math.Ceiling(_totalWidth * _zoom) + 4, (int)Math.Ceiling(_totalHeight * _zoom) + 4);
        if (Size != sz) Size = sz;
    }

    public void Select(int rung, LadderElement? el, int? leg = null)
    {
        SelectedRung = rung; SelectedElement = el; SelectedLeg = el is Branch ? leg : null; Invalidate(); SelectionChanged?.Invoke();
    }

    public Rectangle RungBounds(int rung)
    {
        var b = _blocks.FirstOrDefault(x => x.Index == rung && !x.IsEnd);
        if (b is null) return Rectangle.Empty;
        return new Rectangle(0, (int)(b.Top * _zoom), Width, (int)((b.CommentHeight + b.Drawing.Height) * _zoom));
    }

    (int Rung, LadderElement? El, int? Leg) HitTest(Point pt)
    {
        double x = pt.X / _zoom, y = pt.Y / _zoom;
        foreach (var b in _blocks)
        {
            double top = b.Top, bottom = b.Top + b.CommentHeight + b.Drawing.Height;
            if (y < top || y > bottom) continue;
            if (b.IsEnd) return (b.Index, null, null);
            double dy = y - (b.Top + b.CommentHeight);
            foreach (var h in b.Drawing.Hits)
                if (x >= h.X && x <= h.X + h.W && dy >= h.Y && dy <= h.Y + h.H) return (b.Index, h.Element, h.Leg);
            return (b.Index, null, null);
        }
        return (-1, null, null);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); Focus();
        var (r, el, leg) = HitTest(e.Location);
        Select(r, el, leg);
        _downAt = e.Location; _downEl = e.Button == MouseButtons.Left ? el : null;
    }

    /// <summary>Dragging an instruction drags its first address (drop it on another instruction's operand).</summary>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left || _downEl is not Instruction ins) return;
        var ds = SystemInformation.DragSize;
        if (Math.Abs(e.X - _downAt.X) < ds.Width && Math.Abs(e.Y - _downAt.Y) < ds.Height) return;
        _downEl = null;
        var a = ins.Operands.FirstOrDefault(o => o.IsAddress);
        if (a is null) return;
        DoDragDrop(new DataObject(AddressFormat, a.Text()), DragDropEffects.Link | DragDropEffects.Copy);
    }

    (int Rung, int Gap)? NearestGap(Point pt)
    {
        double x = pt.X / _zoom, y = pt.Y / _zoom; (int, int)? best = null; double bd = 28;
        foreach (var b in _blocks.Where(b => !b.IsEnd))
        {
            double top = b.Top + b.CommentHeight;
            if (y < b.Top - 10 || y > top + b.Drawing.Height + 10) continue;
            for (int i = 0; i < b.Drawing.Gaps.Count; i++)
            {
                var g = b.Drawing.Gaps[i];
                double d = Math.Abs(g.X - x) + Math.Abs(top + g.Y - y) * 1.5;
                if (d < bd) { bd = d; best = (b.Index, i); }
            }
        }
        return best;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        var pt = PointToClient(new Point(e.X, e.Y));
        _dropGap = null; _dropIns = null; e.Effect = DragDropEffects.None;
        if (e.Data?.GetDataPresent(InstructionFormat) == true)
        {
            _dropGap = NearestGap(pt);
            if (_dropGap is not null) e.Effect = DragDropEffects.Copy;
        }
        else if (e.Data?.GetDataPresent(AddressFormat) == true)
        {
            var (r, el, _) = HitTest(pt);
            if (r >= 0 && el is Instruction ins && ins.Operands.Count > 0) { _dropIns = (r, ins); e.Effect = DragDropEffects.Link; }
        }
        Invalidate();
    }

    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); _dropGap = null; _dropIns = null; Invalidate(); }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        var gap = _dropGap; var ins = _dropIns; _dropGap = null; _dropIns = null; Invalidate();
        if (gap is { } g && e.Data?.GetData(InstructionFormat) is string m) PaletteDropped?.Invoke(g.Rung, g.Gap, m);
        else if (ins is { } t && e.Data?.GetData(AddressFormat) is string a) AddressDropped?.Invoke(t.Rung, t.Ins, a);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var (r, el, _) = HitTest(e.Location);
        if (r < 0) return;
        if (e.X / _zoom < LadderLayout.LR && el is null && _blocks.Any(b => b.Index == r && !b.IsEnd)) { RungNumberDoubleClicked?.Invoke(r); return; }
        ElementDoubleClicked?.Invoke(r, el);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Render(e.Graphics, e.ClipRectangle);
    }

    /// <summary>Paint into any Graphics (screen or bitmap). Clip is in device pixels.</summary>
    public void Render(Graphics g, Rectangle clip)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.White);
        if (_program is null) { g.DrawString("No program open. File > Open .SLC or Open upload folder.", Font, Brushes.DimGray, 12, 12); return; }
        var state = g.Save();
        g.ScaleTransform(_zoom, _zoom);
        var f = _program.FindFile(_file);
        foreach (var b in _blocks)
        {
            double bottom = b.Top + b.CommentHeight + b.Drawing.Height;
            if (bottom * _zoom < clip.Top - 4 || b.Top * _zoom > clip.Bottom + 4) continue;
            bool sel = b.Index == SelectedRung && !b.IsEnd;
            bool bad = !b.IsEnd && Unhealthy.ContainsKey(b.Index);
            if (bad)
                using (var rb = new SolidBrush(sel ? Color.FromArgb(246, 214, 232) : Color.FromArgb(255, 232, 232)))
                    g.FillRectangle(rb, 0, (float)b.Top, (float)Math.Max(_totalWidth, b.Drawing.Width), (float)(b.CommentHeight + b.Drawing.Height));
            else if (sel) using (var br = new SolidBrush(Color.FromArgb(232, 240, 255))) g.FillRectangle(br, 0, (float)b.Top, (float)Math.Max(_totalWidth, b.Drawing.Width), (float)(b.CommentHeight + b.Drawing.Height));
            if (b.CommentHeight > 0 && f is not null)
            {
                using var cf = new Font("Arial", 11, FontStyle.Italic, GraphicsUnit.Pixel);
                double ty = b.Top + 2;
                foreach (var line in WrapComment(f.Rungs[b.Index].Comment!))
                {
                    g.DrawString(line, cf, Brushes.DarkGreen, (float)LadderLayout.LR + 4, (float)ty);
                    ty += CommentLine;
                }
            }
            var s2 = g.Save();
            g.TranslateTransform(0, (float)(b.Top + b.CommentHeight));
            DrawPrims(g, b.Drawing);
            if (bad)
            {
                // red rung-number marker and a red rung line over the black one
                using var rp = new Pen(Color.FromArgb(200, 30, 30), 2.5f);
                if (b.Drawing.Lines.Count == 0)
                    g.DrawLine(rp, (float)LadderLayout.LR, (float)b.Drawing.WireY, (float)(b.Drawing.Width - (LadderLayout.W - LadderLayout.RR)), (float)b.Drawing.WireY);
                else foreach (var (ly, x1, x2) in b.Drawing.Lines) g.DrawLine(rp, (float)x1, (float)ly, (float)x2, (float)ly);
                using var rb2 = new SolidBrush(Color.FromArgb(200, 30, 30));
                g.FillRectangle(rb2, 2, 2, 6, (float)b.Drawing.Height - 4);
                using var mf = new Font("Arial", 11, FontStyle.Bold, GraphicsUnit.Pixel);
                g.DrawString("!", mf, rb2, 10, (float)b.Drawing.WireY + 4);
            }
            if (!b.IsEnd && EditRung == b.Index)
            {
                // rung edit mode marker: 'e' beside both rails, like RSLogix 500 offline rung edits
                using var ef2 = new Font("Arial", 12, FontStyle.Bold, GraphicsUnit.Pixel);
                using var eb = new SolidBrush(Color.FromArgb(0, 110, 0));
                float ey = (float)b.Drawing.WireY - 20;
                for (float y = ey; y < b.Drawing.Height - 10; y += 22)
                {
                    g.DrawString("e", ef2, eb, (float)LadderLayout.LR - 11, y);
                    g.DrawString("e", ef2, eb, (float)(b.Drawing.Width - (LadderLayout.W - LadderLayout.RR)) + 3, y);
                }
            }
            if (!b.IsEnd && f is not null && b.Index < f.Rungs.Count && f.Rungs[b.Index].Elements.Count == 0)
            {
                // empty rung: say so on the wire, so it reads as a place to add instructions
                using var ef = new Font("Arial", 11, FontStyle.Italic, GraphicsUnit.Pixel);
                g.DrawString("(empty rung: select it, then click an instruction in the palette)", ef, Brushes.Gray,
                    (float)LadderLayout.LR + 30, (float)b.Drawing.WireY - 17);
            }
            if (_dropGap is { } dg && dg.Rung == b.Index && dg.Gap < b.Drawing.Gaps.Count)
            {
                var gp = b.Drawing.Gaps[dg.Gap];
                using var dp = new Pen(Color.FromArgb(0, 150, 0), 3f);
                g.DrawLine(dp, (float)gp.X, (float)gp.Y - 14, (float)gp.X, (float)gp.Y + 14);
            }
            if (_dropIns is { } di && di.Rung == b.Index)
                foreach (var h in b.Drawing.Hits.Where(x => ReferenceEquals(x.Element, di.Ins)))
                    using (var pen = new Pen(Color.FromArgb(0, 150, 0), 2.5f)) g.DrawRectangle(pen, (float)h.X + 1, (float)h.Y, (float)h.W - 2, (float)h.H);
            if (sel && SelectedElement is not null)
            {
                var leg = SelectedElement is Branch ? SelectedLeg : null;
                foreach (var h in b.Drawing.Hits.Where(x => ReferenceEquals(x.Element, SelectedElement) && x.Leg == leg))
                    using (var pen = new Pen(Color.FromArgb(0, 90, 220), 2f) { DashStyle = DashStyle.Dash })
                        g.DrawRectangle(pen, (float)h.X + 1, (float)h.Y, (float)h.W - 2, (float)h.H);
            }
            g.Restore(s2);
        }
        g.Restore(state);
    }

    static Color Hex(string c)
    {
        var s = c.TrimStart('#');
        if (s.Length == 3) s = string.Concat(s.Select(ch => $"{ch}{ch}"));
        return Color.FromArgb(Convert.ToInt32(s[..2], 16), Convert.ToInt32(s[2..4], 16), Convert.ToInt32(s[4..6], 16));
    }

    static readonly Dictionary<(double, bool, bool), Font> Fonts = new();
    static Font FontFor(double size, bool bold, bool italic)
    {
        if (!Fonts.TryGetValue((size, bold, italic), out var f))
            Fonts[(size, bold, italic)] = f = new Font("Arial", (float)size, (bold ? FontStyle.Bold : 0) | (italic ? FontStyle.Italic : 0), GraphicsUnit.Pixel);
        return f;
    }

    public static void DrawPrims(Graphics g, RungDrawing d)
    {
        var fmt = StringFormat.GenericTypographic;
        foreach (var p in d.Prims)
        {
            switch (p)
            {
                case LinePrim l:
                    using (var pen = new Pen(Color.Black, (float)l.Width)) g.DrawLine(pen, (float)l.X1, (float)l.Y1, (float)l.X2, (float)l.Y2);
                    break;
                case RectPrim r:
                    using (var br = new SolidBrush(Hex(r.Fill))) g.FillRectangle(br, (float)r.X, (float)r.Y, (float)r.W, (float)r.H);
                    using (var pen = new Pen(Color.Black, (float)r.StrokeWidth)) g.DrawRectangle(pen, (float)r.X, (float)r.Y, (float)r.W, (float)r.H);
                    break;
                case QuadPrim q:
                    {
                        // quadratic to cubic Bezier
                        var p0 = new PointF((float)q.X0, (float)q.Y0); var p3 = new PointF((float)q.X1, (float)q.Y1);
                        var c1 = new PointF((float)(q.X0 + 2.0 / 3 * (q.Cx - q.X0)), (float)(q.Y0 + 2.0 / 3 * (q.Cy - q.Y0)));
                        var c2 = new PointF((float)(q.X1 + 2.0 / 3 * (q.Cx - q.X1)), (float)(q.Y1 + 2.0 / 3 * (q.Cy - q.Y1)));
                        using var pen = new Pen(Color.Black, (float)q.Width);
                        g.DrawBezier(pen, p0, c1, c2, p3);
                        break;
                    }
                case TextPrim t:
                    {
                        var font = FontFor(t.Size, t.Bold, t.Italic);
                        var ff = font.FontFamily; var style = font.Style;
                        float ascent = font.Size * ff.GetCellAscent(style) / ff.GetEmHeight(style);
                        var sz = g.MeasureString(t.Text, font, PointF.Empty, fmt);
                        float x = (float)t.X - t.Anchor switch { TextAnchor.Middle => sz.Width / 2, TextAnchor.End => sz.Width, _ => 0 };
                        using var br = new SolidBrush(Hex(t.Fill));
                        g.DrawString(t.Text, font, br, x, (float)t.Y - ascent, fmt);
                        break;
                    }
            }
        }
    }

    /// <summary>Render the whole file to a bitmap (used by --ladder-snapshot; no window needed).</summary>
    public Bitmap RenderToBitmap()
    {
        var bmp = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
        using var g = Graphics.FromImage(bmp);
        Render(g, new Rectangle(0, 0, bmp.Width, bmp.Height));
        return bmp;
    }
}
