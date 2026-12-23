// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix 500 style rung layout, port of the Renderer in ladder-viewer/ladder_render.py.
// Produces device-independent primitives (lines, text, rectangles, quadratic curves) plus hit
// regions, so the WinForms canvas and the SVG export draw exactly the same thing.
// Conventions (1763-RM001D figures and RSLogix 500): word address above a bit instruction and the
// bit number below; symbol and descriptions above; outputs right-justified; box header bar with the
// mnemonic, title, labelled fields, "value<" lines from the data table; EN/DN and CU/DN stubs;
// 4-digit rung numbers; END rung.
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public enum TextAnchor { Start, Middle, End }
public abstract record Prim;
public sealed record LinePrim(double X1, double Y1, double X2, double Y2, double Width) : Prim;
public sealed record TextPrim(double X, double Y, string Text, double Size, TextAnchor Anchor, bool Bold, bool Italic, string Fill) : Prim;
public sealed record RectPrim(double X, double Y, double W, double H, string Fill, double StrokeWidth) : Prim;
public sealed record QuadPrim(double X0, double Y0, double Cx, double Cy, double X1, double Y1, double Width) : Prim;

/// <summary>Hit region for one instruction (Element is the model object; Owner is the list that holds it).
/// For a branch, Element is the Branch: Leg is null on its rails, or the leg index on a leg's start stub
/// (or along the whole wire of an empty leg).</summary>
public sealed record HitRegion(LadderElement Element, List<LadderElement> Owner, double X, double Y, double W, double H)
{
    public int? Leg { get; init; }
    /// <summary>Address under this hit, when the region is an address or its description/symbol.</summary>
    public string? Address { get; init; }
    /// <summary>True when the hit is the description, symbol or address label (not the instruction body).</summary>
    public bool IsDescription { get; init; }
    /// <summary>the right leg of a branch (help 199352: select it to delete, copy or move the whole structure).</summary>
    public bool RightRail { get; init; }
}

/// <summary>An EN/DN (CU/DN) status stub region. On is the live control word bit; null when not read yet.</summary>
public sealed record StatusRegion(double X, double Y, double W, double H, string Stub, bool? On);

public sealed class RungDrawing
{
    /// <summary>Status stubs drawn from live bits when online; empty offline. Overrides rung-power green.</summary>
    public List<StatusRegion> Status { get; } = new();
    public double Width { get; init; }
    public double Height { get; init; }
    public double WireY { get; init; }
    public List<Prim> Prims { get; } = new();
    public List<HitRegion> Hits { get; } = new();
    /// <summary>Wrapped rungs: one entry per line (wire y, wire start x, wire end x). Empty when not wrapped.</summary>
    public List<(double Y, double X1, double X2)> Lines { get; } = new();
    /// <summary>Insert points for drag and drop: (x, y, owner list, index in owner). Filled by every layout.</summary>
    public List<(double X, double Y, List<LadderElement> Owner, int Index)> Gaps { get; } = new();
}

public sealed record AddressInfo(string Symbol, IReadOnlyList<string> Descriptions, bool Inherited, string? Value);

public sealed partial class LadderLayout
{
    public const double W = 980, LR = 60, RR = 960, CW = 124, BW = 240;
    readonly Func<string, AddressInfo?> _lookup;
    public LiveTable? Live { get; set; }
    public LadderLayout(Func<string, AddressInfo?> lookup) { _lookup = lookup; }

    [GeneratedRegex(@"^[A-Z]+\d*:")] private static partial Regex IsAddrRx();
    [GeneratedRegex(@"^(.*?)/(\w+)$")] private static partial Regex SplitBitRx();

    static bool IsAddr(string x) => IsAddrRx().IsMatch(x);
    static (string Word, string Bit) SplitBit(string a) { var m = SplitBitRx().Match(a); return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : (a, ""); }

    // ---------------- display items ----------------
    abstract record Item(LadderElement Model, List<LadderElement> Owner);
    sealed record InsItem(string Op, string[] Args, LadderElement Model, List<LadderElement> Owner) : Item(Model, Owner);
    sealed record BrItem(List<List<Item>> Legs, LadderElement Model, List<LadderElement> Owner) : Item(Model, Owner);

    /// <summary>Port of items_from_model: TON/CTU parameters come from the data table; an unknown time base draws as "?".</summary>
    List<Item> Items(List<LadderElement> els, LadderProgram p)
    {
        var o = new List<Item>();
        foreach (var e in els)
        {
            if (e is Branch b) { o.Add(new BrItem(b.Legs.Select(l => Items(l, p)).ToList(), e, els)); continue; }
            var ins = (Instruction)e;
            var a = ins.Operands.Select(x => AddressDisplay.Format(x, p, Live)).ToList();
            var spec = InstructionTable.For(ins);
            if (ins.Expression is { } expr) a.Add(expr.Trim());   // CPT: Expression row (1766-RM001J p.156)
            if (spec.IsTimer || spec.IsCounter)
            {
                var op = ins.Operands[0];
                // Online: PRE/ACC come from the live 0xA2 read; offline (or not read yet): the document.
                int[] w = LiveElementWords(op) ?? (p.Data.TryGetValue(op.DataKey, out var df) ? df.ElementWords(op.Element) : Array.Empty<int>());
                string pre = w.Length > 1 ? FileTypes.S16(w[1]).ToString(CultureInfo.InvariantCulture) : "";
                string acc = w.Length > 2 ? FileTypes.S16(w[2]).ToString(CultureInfo.InvariantCulture) : "";
                if (spec.IsTimer) a.Add(ins.Params.TryGetValue("time_base", out var tb) && tb is not null ? tb : "?");
                a.Add(pre); a.Add(acc);
            }
            o.Add(new InsItem(ins.Mnemonic, a.ToArray(), e, els));
        }
        return o;
    }

    /// <summary>The element's words (CTL, PRE, ACC) from the live table, or null when offline or not read yet.</summary>
    int[]? LiveElementWords(Operand op)
    {
        if (Live is null || !op.IsAddress || op.IsIndirect || op.FileType is not ('T' or 'C' or 'R')) return null;
        int per = FileTypes.WordsOf(op.FileType.ToString());
        var w = new int[per];
        for (int k = 0; k < per; k++)
        {
            var v = Live.GetWord(op.DataKey, op.Element * per + k);
            if (v is null) return null;
            w[k] = v.Value;
        }
        return w;
    }

    /// <summary>Control word bit for a status stub (1763-RM001: timer EN 15, TT 14, DN 13; counter CU 15, CD 14, DN 13, OV 12, UN 11).</summary>
    public static int? StubBit(string stub) => stub switch
    {
        "EN" or "CU" => 15,
        "TT" or "CD" or "EU" => 14,
        "DN" => 13,
        "OV" or "EM" => 12,
        "UN" or "ER" => 11,
        _ => null,
    };

    /// <summary>Port of model_lookup(tc_values=False).</summary>
    public static Func<string, AddressInfo?> ModelLookup(LadderProgram program, LiveTable? live = null)
    {
        return addr =>
        {
            var res = AddressAssist.ResolvedDocs(program, addr);
            var sym = res.Symbol;
            var desc = res.Description;
            bool inh = res.Inherited;
            string? val = null;
            try
            {
                var o = SlcFormat.ParseOperand(addr);
                if (o.Kind == OperandKind.NamedFile && o.Function == "ST" && !o.HashPrefix && !o.IsIndirect)
                {
                    var v = program.DataValue(o);   // ST words: offline document only (LiveTable has no ST map)
                    val = v is null ? null : FileTypes.S16(v.Value).ToString(CultureInfo.InvariantCulture);
                }
                else if (o.Kind == OperandKind.Address && !o.IsBit && o.FileType is not ('T' or 'C' or 'R'))
                {
                    var v = live?.Value(o) ?? program.DataValue(o);
                    val = v is null ? null : FileTypes.S16(v.Value).ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (FormatException) { }
            return new AddressInfo(sym ?? "", (IReadOnlyList<string>?)desc ?? Array.Empty<string>(), inh, val);
        };
    }

    // ---------------- measurement ----------------
    List<(bool IsDesc, string Text)> BitLabels(string addr)
    {
        var inf = _lookup(addr);
        var o = new List<(bool, string)>();
        if (inf is null) return o;
        foreach (var d in inf.Descriptions) o.Add((true, d));
        if (inf.Symbol.Length > 0) o.Add((false, $"<{inf.Symbol}>" + (inf.Inherited ? AddressAssist.InheritedTag(addr) : "")));
        return o;
    }

    (double W, double Up, double Dn) Measure(Item el)
    {
        if (el is BrItem br)
        {
            var ms = br.Legs.Select(MeasureSeq).ToList();
            return (ms.Max(m => m.W) + 40, ms[0].Up, ms.Sum(m => m.Up + m.Dn) + 10 * (ms.Count - 1) - ms[0].Up);
        }
        var it = (InsItem)el; var spec = SpecOf(it);
        if (spec.Kind != DrawKind.Box) return (CW, 38 + 12 * BitLabels(it.Args[0]).Count, 26);
        var rows = BoxRows(it.Op, it.Args);
        double h = 36 + rows.Sum(r => 14 + (r.VLine is not null || r.Sym.Length > 0 ? 13 : 0));
        return (BW, 24, h - 18);
    }

    (double W, double Up, double Dn) MeasureSeq(List<Item> items)
    {
        if (items.Count == 0) return (40, 10, 10);
        var ms = items.Select(Measure).ToList();
        return (ms.Sum(m => m.W), ms.Max(m => m.Up), ms.Max(m => m.Dn));
    }

    List<(string Label, string Disp, string? VLine, string Sym, string? Addr)> BoxRows(string op, string[] a)
    {
        var spec = InstructionTable.Get(op); var rows = new List<(string Label, string Disp, string? VLine, string Sym, string? Addr)>();
        foreach (var f in spec.BoxFields)
        {
            var x = f.Index < a.Length ? a[f.Index] : "";
            var disp = f.Index == 0 && spec.Fmt0 is not null ? string.Format(CultureInfo.InvariantCulture, spec.Fmt0, x) : x;
            string sym = ""; string? vline = null;
            bool isAddr = IsAddr(x) && !(spec.HasExpression && f.Index == 1);   // a CPT Expression is text, not one address
            var inf = isAddr ? _lookup(x) : null;
            if (inf is not null && inf.Symbol.Length > 0 && !inf.Inherited) sym = $"<{inf.Symbol}>";
            if (f.Value == ValueLine.InPlace) disp = $"{x}<";
            else if (f.Value is ValueLine.Value or ValueLine.Hex && isAddr)
            {
                var v = inf?.Value;
                // Hex fields draw the value as 4 hex digits and "h", as the RM figures do ("0000h<": AND/OR/XOR p.213-215,
                // TOD Dest p.208, FRD Source p.204).
                if (f.Value == ValueLine.Hex && v is not null && int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var hv))
                    v = (hv & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture) + "h";
                vline = v is not null ? $"{v}<" : "";
            }
            rows.Add((f.Label, disp, vline, sym, isAddr ? x : null));
        }
        return rows;
    }

    // ---------------- primitives ----------------
    static TextPrim T(double x, double y, string s, double size = 11, TextAnchor a = TextAnchor.Middle, bool bold = false, bool italic = false, string fill = "#000")
        => new(x, y, s, size, a, bold, italic, fill);
    static LinePrim Ln(double x1, double y1, double x2, double y2, double w = 1) => new(x1, y1, x2, y2, w);

    void BitText(string addr, double cx, double y, List<Prim> o)
    {
        var (word, bit) = SplitBit(addr);
        var lines = BitLabels(addr);
        double ty = y - 28 - 12 * lines.Count;
        foreach (var (isDesc, s) in lines)
        {
            ty += 12;
            o.Add(T(cx, ty, s, 10, italic: isDesc, fill: isDesc ? "#333" : "#000", bold: !isDesc));
        }
        o.Add(T(cx, y - 12, word, 12, bold: true));
        if (bit.Length > 0) o.Add(T(cx, y + 22, bit, 12, bold: true));
    }

    void DrawContact(InsItem it, double x, double y, double w, List<Prim> o)
    {
        double cx = x + w / 2; BitText(it.Args[0], cx, y, o);
        o.Add(Ln(x, y, cx - 7, y)); o.Add(Ln(cx + 7, y, x + w, y));
        foreach (var s in new[] { -1, 1 })
        {
            double bx = cx + 7 * s;
            o.Add(Ln(bx, y - 9, bx, y + 9, 2)); o.Add(Ln(bx, y - 9, bx + 4 * s, y - 9, 2)); o.Add(Ln(bx, y + 9, bx + 4 * s, y + 9, 2));
        }
        if (InstructionTable.Get(it.Op).Slash) o.Add(Ln(cx - 5, y + 8, cx + 5, y - 8, 1.6));
    }

    void DrawCoil(InsItem it, double x, double y, double w, List<Prim> o)
    {
        double cx = x + w / 2; BitText(it.Args[0], cx, y, o);
        var txt = InstructionTable.Get(it.Op).CoilText; double r = txt.Length > 1 ? 14 : 9;
        o.Add(Ln(x, y, cx - r - 2, y)); o.Add(Ln(cx + r + 2, y, x + w, y));
        o.Add(new QuadPrim(cx - r + 2, y - 10, cx - r - 4, y, cx - r + 2, y + 10, 2));
        o.Add(new QuadPrim(cx + r - 2, y - 10, cx + r + 4, y, cx + r - 2, y + 10, 2));
        if (txt.Length > 0) o.Add(T(cx, y + 4, txt, txt.Length > 1 ? 9 : 11, bold: true));
    }

    void DrawOns(InsItem it, double x, double y, double w, List<Prim> o)
    {
        double cx = x + w / 2; BitText(it.Args[0], cx, y, o);
        o.Add(Ln(x, y, cx - 17, y)); o.Add(Ln(cx + 17, y, x + w, y));
        foreach (var s in new[] { -1, 1 })
        {
            double bx = cx + 17 * s;
            o.Add(Ln(bx, y - 9, bx, y + 9, 2)); o.Add(Ln(bx, y - 9, bx - 4 * s, y - 9, 2)); o.Add(Ln(bx, y + 9, bx - 4 * s, y + 9, 2));
        }
        o.Add(T(cx, y + 4, it.Op, 10, bold: true));
    }

    void DrawBox(InsItem it, double x, double y, double w, RungDrawing d)
    {
        var o = d.Prims;
        var spec = InstructionTable.Get(it.Op); var stubs = spec.StatusStubs;
        var rows = BoxRows(it.Op, it.Args);
        double bx = x + 10, bw = w - 20 - (stubs.Length > 0 ? 30 : 0);
        double top = y - 16, hdr = top + 14;
        double bodyH = 22 + rows.Sum(r => 14 + (r.VLine is not null || r.Sym.Length > 0 ? 13 : 0));
        o.Add(Ln(x, y, bx, y));
        o.Add(new RectPrim(bx, top, bw, bodyH + 14, "#fff", 1.4));
        o.Add(new RectPrim(bx, top, bw, 14, "#e6e6e6", 1.4));
        o.Add(T(bx + bw / 2, top + 11, it.Op, 10, bold: true));
        o.Add(T(bx + 6, hdr + 15, spec.Title, 11, TextAnchor.Start));
        double ry = hdr + 30;
        foreach (var (label, disp, vline, sym, addr) in rows)
        {
            double rowTop = ry - 11;
            o.Add(T(bx + 6, ry, label, 10, TextAnchor.Start));
            o.Add(T(bx + bw - 8, ry, disp, 10, TextAnchor.End, bold: true));
            double rowH = 14;
            if (vline is not null || sym.Length > 0)
            {
                ry += 13;
                rowH += 13;
                if (sym.Length > 0) o.Add(T(bx + 70, ry, sym, 9, TextAnchor.Start));
                if (!string.IsNullOrEmpty(vline)) o.Add(T(bx + bw - 8, ry, vline, 10, TextAnchor.End));
            }
            if (addr is not null)
                d.Hits.Add(new HitRegion(it.Model, it.Owner, bx, rowTop, bw, rowH) { Address = addr, IsDescription = true });
            ry += 14;
        }
        if (stubs.Length > 0)
        {
            double ox = bx + bw;
            var ctl = it.Model is Instruction mi && mi.Operands.Count > 0 ? LiveElementWords(mi.Operands[0]) : null;
            for (int k = 0; k < stubs.Length; k++)
            {
                double yy = y + k * 20;
                // Online only: the stub is lit from the live control word bit, not from rung power.
                if (Live is not null)
                {
                    bool? on = ctl is not null && StubBit(stubs[k]) is int sb ? ((ctl[0] >> sb) & 1) == 1 : null;
                    d.Status.Add(new StatusRegion(ox + 1, yy - 8, 28, 16, stubs[k], on));
                }
                o.Add(Ln(ox, yy, ox + 6, yy));
                o.Add(new QuadPrim(ox + 9, yy - 7, ox + 5, yy, ox + 9, yy + 7, 1.3));
                o.Add(new QuadPrim(ox + 23, yy - 7, ox + 27, yy, ox + 23, yy + 7, 1.3));
                o.Add(T(ox + 16, yy + 3, stubs[k], 8, bold: true));
            }
            o.Add(Ln(ox + 27, y, x + w, y));
        }
        else o.Add(Ln(bx + bw, y, x + w, y));
    }

    double Draw(Item el, double x, double y, RungDrawing d)
    {
        var (w, up, dn) = Measure(el);
        var o = d.Prims;
        if (el is BrItem br)
        {
            double ly = y; var ys = new List<double>();
            for (int k = 0; k < br.Legs.Count; k++)
            {
                var m = MeasureSeq(br.Legs[k]);
                if (k > 0) ly += 10 + m.Up;
                ys.Add(ly);
                o.Add(Ln(x, ly, x + 20, ly));
                double ex = DrawSeq(br.Legs[k], x + 20, ly, d);
                o.Add(Ln(ex, ly, x + w, ly));
                // leg hit: the start stub, or the whole wire when the leg is empty
                bool emptyLeg = br.Legs[k].Count == 0;
                d.Hits.Add(new HitRegion(br.Model, br.Owner, x + 5, ly - 9, emptyLeg ? w - 10 : 15, 18) { Leg = k });
                if (emptyLeg) d.Gaps.Add((x + 30, ly, ((Branch)br.Model).Legs[k], 0));
                ly += m.Dn;
            }
            o.Add(Ln(x, ys[0], x, ys[^1])); o.Add(Ln(x + w, ys[0], x + w, ys[^1]));
            // rail hits select the whole branch
            d.Hits.Add(new HitRegion(br.Model, br.Owner, x - 5, ys[0] - 9, 10, ys[^1] - ys[0] + 18));
            d.Hits.Add(new HitRegion(br.Model, br.Owner, x + w - 5, ys[0] - 9, 10, ys[^1] - ys[0] + 18) { RightRail = true });
            return x + w;
        }
        var it = (InsItem)el;
        var kind = SpecOf(it).Kind;
        switch (kind)
        {
            case DrawKind.Contact: DrawContact(it, x, y, w, o); break;
            case DrawKind.Coil: DrawCoil(it, x, y, w, o); break;
            case DrawKind.Ons: DrawOns(it, x, y, w, o); break;
            default: DrawBox(it, x, y, w, d); break;
        }
        string? firstAddr = it.Args.Length > 0 && IsAddr(it.Args[0]) ? it.Args[0] : it.Args.FirstOrDefault(IsAddr);
        if (kind is DrawKind.Contact or DrawKind.Coil or DrawKind.Ons && firstAddr is not null)
        {
            // BitText draws symbol/description lines above the word address (word at y-12) and the bit
            // number at y+22. Help 199549 / 204756: right-click the I/O bit for Force On / Force Off /
            // Remove Force. Only the documentation lines are IsDescription. The word address and the
            // bit number are operand hits (a description hit here opened the rung menu, which
            // has no force items).
            string labelAddr = it.Args.Length > 0 ? it.Args[0] : firstAddr;
            int descCount = BitLabels(labelAddr).Count;
            double wordTop = y - 20;
            double descTop = y - up;
            double descH = wordTop - descTop;
            if (descCount > 0 && descH >= 8)
                d.Hits.Add(new HitRegion(it.Model, it.Owner, x, descTop, w, descH) { Address = firstAddr, IsDescription = true });
            d.Hits.Add(new HitRegion(it.Model, it.Owner, x, y - 20, w, 16) { Address = firstAddr });
            d.Hits.Add(new HitRegion(it.Model, it.Owner, x, y + 12, w, Math.Max(8, dn - 12)) { Address = firstAddr });
        }
        d.Hits.Add(new HitRegion(it.Model, it.Owner, x, y - up, w, up + dn) { Address = firstAddr });
        return x + w;
    }

    double DrawSeq(List<Item> items, double x, double y, RungDrawing d)
    {
        foreach (var el in items)
        {
            AddGap(el, x, y, d, before: true);
            x = Draw(el, x, y, d);
            AddGap(el, x, y, d, before: false);
        }
        return x;
    }

    /// <summary>Record the insert point before or after an element (its index in its owner list).</summary>
    static void AddGap(Item el, double x, double y, RungDrawing d, bool before)
    {
        int i = el.Owner.FindIndex(e => ReferenceEquals(e, el.Model));
        if (i < 0) return;
        d.Gaps.Add((x, y, el.Owner, before ? i : i + 1));
    }

    static bool IsOut(Item el) => el is BrItem b
        ? b.Legs.All(l => l.Count > 0 && IsOut(l[^1]))
        : SpecOf((InsItem)el).Side == InstructionSide.Output;

    /// <summary>The drawing spec of an item: OSR with one operand is the SLC 500 input form (InstructionTable.OsrSlc500).</summary>
    static InstructionSpec SpecOf(InsItem it) => it.Model is Instruction i ? InstructionTable.For(i) : InstructionTable.Get(it.Op);

    /// <summary>RSLogix right-justifies the output side: trailing output instructions (or an output branch).</summary>
    static (List<Item> Ins, List<Item> Outs) SplitIo(List<Item> items)
    {
        int k = items.Count;
        while (k > 0 && IsOut(items[k - 1])) k--;
        if (k == items.Count) k = items.Count - 1;
        if (k < 0) k = 0;
        return (items.Take(k).ToList(), items.Skip(k).ToList());
    }

    /// <summary>Lay out one rung. Width grows past the standard 980 only when the rung does not fit.
    /// (Logic 1.8.2, 2026-11-28): fitWidth &gt; 0 stretches the right power rail so the rung spans the
    /// whole editor width (outputs stay right-justified against the rail, as in RSLogix 500).</summary>
    public RungDrawing Rung(int number, List<LadderElement> elements, LadderProgram p) => RungLine(number, elements, p, 0);

    RungDrawing RungLine(int number, List<LadderElement> elements, LadderProgram p, double fitWidth)
    {
        var items = Items(elements, p);
        var (ins, outs) = SplitIo(items);
        var mi = ins.Count > 0 ? MeasureSeq(ins) : (W: 0.0, Up: 10.0, Dn: 10.0);
        var mo = MeasureSeq(outs);
        double up = Math.Max(mi.Up, mo.Up) + 8, h = up + Math.Max(mi.Dn, mo.Dn) + 10, y = up;
        double rr = Math.Max(RR, LR + 14 + mi.W + 20 + mo.W + 14);
        if (fitWidth > 0) rr = Math.Max(rr, FitRail(fitWidth));
        var d = new RungDrawing { Width = rr + (W - RR), Height = h, WireY = y };
        double x = LR + 14;
        if (elements.Count == 0) d.Gaps.Add((LR + 40, y, elements, 0));
        d.Prims.Add(Ln(LR, y, x, y));
        x = DrawSeq(ins, x, y, d);
        double ox = rr - 14 - mo.W;
        d.Prims.Add(Ln(x, y, ox, y));
        double ex = DrawSeq(outs, ox, y, d);
        d.Prims.Add(Ln(ex, y, rr, y));
        Frame(d, h, y, number, rr);
        return d;
    }

    /// <summary>Lay out one rung wrapped to maxWidth (RSLogix-style continuation lines). Top-level instructions and
    /// whole branches move to the next line when they do not fit; a branch is never split. The output side stays
    /// right-justified on the last line. Falls back to the one-line layout when the rung fits.</summary>
    public RungDrawing Rung(int number, List<LadderElement> elements, LadderProgram p, double maxWidth)
        => Rung(number, elements, p, maxWidth, 0);

    /// <summary>Right rail x for a full-width rung in an editor fitWidth wide (same right margin as the standard 980).</summary>
    public static double FitRail(double fitWidth) => Math.Max(RR, fitWidth - (W - RR));

    /// <summary>Wrapped layout (maxWidth) that also stretches to fitWidth when the rung fits on one line .</summary>
    public RungDrawing Rung(int number, List<LadderElement> elements, LadderProgram p, double maxWidth, double fitWidth)
    {
        var one = Rung(number, elements, p);
        if (maxWidth <= 0 || one.Width <= maxWidth)
            return fitWidth > 0 && FitRail(fitWidth) > one.Width - (W - RR) ? RungLine(number, elements, p, fitWidth) : one;
        var items = Items(elements, p);
        var (ins, outs) = SplitIo(items);
        double rr = Math.Max(LR + 300, maxWidth - (W - RR));
        const double Cont = 22; // room for the continuation marker
        double usable = rr - 14 - (LR + 14) - Cont;
        var lines = new List<List<Item>> { new() };
        double cur = 0;
        foreach (var it in ins)
        {
            double w = Measure(it).W;
            if (cur > 0 && cur + w > usable) { lines.Add(new()); cur = 0; }
            lines[^1].Add(it); cur += w;
        }
        double ow = MeasureSeq(outs).W;
        if (cur > 0 && cur + 20 + ow > usable + Cont) { lines.Add(new()); }
        // measure each line (the last one includes the outputs)
        var ms = new List<(double Up, double Dn, double W)>();
        for (int k = 0; k < lines.Count; k++)
        {
            var seq = k == lines.Count - 1 ? lines[k].Concat(outs).ToList() : lines[k];
            var m = seq.Count > 0 ? MeasureSeq(seq) : (W: 0.0, Up: 10.0, Dn: 10.0);
            ms.Add((m.Up, m.Dn, m.W));
        }
        double widest = ms.Max(m => m.W) + 14 + 14 + Cont + 20;
        rr = Math.Max(rr, LR + widest);
        if (fitWidth > 0) rr = Math.Max(rr, FitRail(fitWidth));
        double h = 0; var ys = new List<double>();
        foreach (var m in ms) { ys.Add(h + m.Up + 8); h += m.Up + 8 + m.Dn + 10; }
        var d = new RungDrawing { Width = rr + (W - RR), Height = h, WireY = ys[0] };
        for (int k = 0; k < lines.Count; k++)
        {
            double y = ys[k], x = LR + 14;
            bool first = k == 0, last = k == lines.Count - 1;
            if (first) d.Prims.Add(Ln(LR, y, x, y));
            else
            {
                // continuation in: marker at the left
                d.Prims.Add(T(LR + 8, y + 4, ">", 12, bold: true, fill: "#555"));
                d.Prims.Add(Ln(LR + 14, y, x, y));
            }
            x = DrawSeq(lines[k], x, y, d);
            if (!last)
            {
                double ex = rr - 14 - Cont;
                d.Prims.Add(Ln(x, y, ex, y));
                d.Prims.Add(T(ex + 10, y + 4, ">", 12, bold: true, fill: "#555"));
                d.Lines.Add((y, first ? LR : LR + 14, ex));
            }
            else
            {
                double ox = rr - 14 - ow;
                d.Prims.Add(Ln(x, y, ox, y));
                double ex = DrawSeq(outs, ox, y, d);
                d.Prims.Add(Ln(ex, y, rr, y));
                d.Lines.Add((y, first ? LR : LR + 14, rr));
            }
        }
        Frame(d, h, ys[0], number, rr);
        return d;
    }

    public RungDrawing EndRung(int number, double fitWidth = 0)
    {
        double rr = fitWidth > 0 ? FitRail(fitWidth) : RR;
        double h = 34, y = 18, mid = (LR + rr) / 2;
        var d = new RungDrawing { Width = rr + (W - RR), Height = h, WireY = y };
        d.Prims.Add(Ln(LR, y, mid - 30, y)); d.Prims.Add(Ln(mid + 30, y, rr, y)); d.Prims.Add(T(mid, y + 5, "END", 13, bold: true));
        Frame(d, h, y, number, rr);
        return d;
    }

    static void Frame(RungDrawing d, double h, double y, int rnum, double rr)
    {
        d.Prims.Insert(0, Ln(LR, 0, LR, h, 2.5));
        d.Prims.Insert(0, Ln(rr, 0, rr, h, 2.5));
        d.Prims.Add(T(LR - 8, y + 4, rnum.ToString("0000", CultureInfo.InvariantCulture), 12, TextAnchor.End, bold: true));
    }

    // ---------------- SVG export (same element order and attributes as ladder_render.py) ----------------
    static string N(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
    static string R(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    const string Font = "font-family:Arial,Helvetica,sans-serif";

    public static string ToSvg(RungDrawing d)
    {
        var sb = new StringBuilder();
        sb.Append($"<svg viewBox=\"0 0 {R(d.Width)} {R(d.Height)}\" width=\"100%\" xmlns=\"http://www.w3.org/2000/svg\" role=\"img\">");
        foreach (var p in d.Prims)
        {
            switch (p)
            {
                case LinePrim l:
                    sb.Append($"<line x1=\"{N(l.X1)}\" y1=\"{N(l.Y1)}\" x2=\"{N(l.X2)}\" y2=\"{N(l.Y2)}\" stroke=\"#000\" stroke-width=\"{R(l.Width)}\"/>"); break;
                case TextPrim t:
                    sb.Append($"<text x=\"{N(t.X)}\" y=\"{N(t.Y)}\" font-size=\"{R(t.Size)}\" text-anchor=\"{t.Anchor.ToString().ToLowerInvariant()}\" font-weight=\"{(t.Bold ? "bold" : "normal")}\" font-style=\"{(t.Italic ? "italic" : "normal")}\" fill=\"{t.Fill}\" style=\"{Font}\">{WebUtility.HtmlEncode(t.Text)}</text>"); break;
                case RectPrim r:
                    sb.Append($"<rect x=\"{R(r.X)}\" y=\"{R(r.Y)}\" width=\"{R(r.W)}\" height=\"{R(r.H)}\" fill=\"{r.Fill}\" stroke=\"#000\" stroke-width=\"{R(r.StrokeWidth)}\"/>"); break;
                case QuadPrim q:
                    sb.Append($"<path d=\"M{R(q.X0)},{R(q.Y0)} Q{R(q.Cx)},{R(q.Cy)} {R(q.X1)},{R(q.Y1)}\" fill=\"none\" stroke=\"#000\" stroke-width=\"{R(q.Width)}\"/>"); break;
            }
        }
        sb.Append("</svg>");
        return sb.ToString();
    }
}
