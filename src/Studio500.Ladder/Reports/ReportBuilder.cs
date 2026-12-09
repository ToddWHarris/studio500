// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio 500 Logic reports: builds the report pages for one program. Read-only: the program is never changed.
// The ladder listing draws each rung with the same layout code the Logic window uses (LadderLayout), so the printed
// ladder matches the screen. Everything else is fixed-width text.
using System.Globalization;
using System.Text;

namespace Studio500.Ladder.Reports;

public sealed record ReportStats(int LadderFiles, int Rungs, int XrefRows, int XrefAddresses, int DataFiles, int Symbols, int SymbolRows);

public sealed record ReportResult(List<ReportPage> Pages, Dictionary<ReportSection, int> SectionStart, List<string> Notes, ReportStats Stats);

public static class ReportBuilder
{
    const double PW = 792, PH = 612, ML = 36, MR = 36, MT = 46, MB = 38;
    const double Mono = 8, MonoLead = 9.6;

    sealed class Flow
    {
        public readonly List<ReportPage> Pages = new();
        public ReportPage Cur = null!;
        public double Y;
        public string Section = "";
        public Action? PageHead;
        public double Bottom => PH - MB;
        public int Cols => (int)Math.Floor((PW - ML - MR) / (0.6 * Mono));

        public void NewPage(bool head = true)
        {
            Cur = new ReportPage { Width = PW, Height = PH, Section = Section };
            Pages.Add(Cur); Y = MT;
            if (head) PageHead?.Invoke();
        }

        public void Ensure(double h) { if (Y + h > Bottom) NewPage(); }

        public void Line(string text, bool bold = false, string color = "#000", double size = Mono, double lead = MonoLead)
        {
            Ensure(lead);
            Cur.Ops.Add(new RText(ML, Y + size, text, size, bold ? RFont.MonoBold : RFont.Mono, color, TextAnchor.Start));
            Y += lead;
        }

        public void Sans(string text, double size, bool bold = false, bool italic = false, string color = "#000", double x = -1)
        {
            double lead = size * 1.25;
            Ensure(lead);
            Cur.Ops.Add(new RText(x < 0 ? ML : x, Y + size, text, size, bold ? (italic ? RFont.SansBoldItalic : RFont.SansBold) : italic ? RFont.SansItalic : RFont.Sans, color, TextAnchor.Start));
            Y += lead;
        }

        public void Gap(double h) { Y += h; }
        public void Rule() { Ensure(4); Cur.Ops.Add(new RLine(ML, Y + 1, PW - MR, Y + 1, 0.5, "#888")); Y += 4; }
    }

    static List<string> WrapMono(string text, int width)
    {
        var o = new List<string>();
        foreach (var para in (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = new StringBuilder();
            foreach (var w in para.Split(' '))
            {
                var word = w;
                while (word.Length > width) { if (line.Length > 0) { o.Add(line.ToString()); line.Clear(); } o.Add(word[..width]); word = word[width..]; }
                if (line.Length + word.Length + (line.Length > 0 ? 1 : 0) > width) { o.Add(line.ToString()); line.Clear(); }
                if (line.Length > 0) line.Append(' ');
                line.Append(word);
            }
            o.Add(line.ToString());
        }
        return o;
    }

    static List<string> WrapSans(string text, double size, double maxW, RFont font = RFont.Sans)
    {
        var o = new List<string>();
        foreach (var para in (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = "";
            foreach (var w in para.Split(' '))
            {
                var t = line.Length == 0 ? w : line + " " + w;
                if (line.Length > 0 && PdfFonts.Width(t, size, font) > maxW) { o.Add(line); line = w; } else line = t;
            }
            o.Add(line);
        }
        return o;
    }

    static string Pad(string s, int w) => s.Length >= w ? s : s + new string(' ', w - s.Length);
    static string PadL(string s, int w) => s.Length >= w ? s : new string(' ', w - s.Length) + s;
    static string Clip(string s, int w) => s.Length <= w ? s : s[..Math.Max(0, w - 3)] + "...";
    static string Inv(int n) => n.ToString(CultureInfo.InvariantCulture);

    public static ReportResult Build(LadderProgram p, ReportOptions o)
    {
        var f = new Flow();
        var starts = new Dictionary<ReportSection, int>();
        var notes = new List<string>();
        int ladFiles = 0, rungs = 0, xrefRows = 0, xrefAddr = 0, dataFiles = 0, symRows = 0;
        bool title = o.Sections.HasFlag(ReportSection.TitlePage);
        if (title) { f.Section = "Program title page"; f.NewPage(false); }

        void Start(ReportSection s)
        {
            f.Section = ReportSections.NameOf(s); f.PageHead = null;
            f.NewPage(false); starts[s] = f.Pages.Count;
        }

        if (o.Sections.HasFlag(ReportSection.LadderListing))
        {
            Start(ReportSection.LadderListing);
            (ladFiles, rungs) = Ladder(p, o, f, notes);
        }
        if (o.Sections.HasFlag(ReportSection.CrossReference)) { Start(ReportSection.CrossReference); (xrefRows, xrefAddr) = Xref(p, f); }
        if (o.Sections.HasFlag(ReportSection.DataTable)) { Start(ReportSection.DataTable); dataFiles = Data(p, f); }
        if (o.Sections.HasFlag(ReportSection.SymbolDatabase)) { Start(ReportSection.SymbolDatabase); symRows = Symbols(p, f); }
        if (o.Sections.HasFlag(ReportSection.IoConfiguration)) { Start(ReportSection.IoConfiguration); Io(p, f, notes); }
        if (o.Sections.HasFlag(ReportSection.ProcessorInfo)) { Start(ReportSection.ProcessorInfo); Processor(p, f, notes); }
        if (o.Sections.HasFlag(ReportSection.MemoryUsage)) { Start(ReportSection.MemoryUsage); Memory(p, f, notes); }

        if (f.Pages.Count == 0) { f.Section = "Report"; f.NewPage(false); f.Line("No section was selected."); }
        var stats = new ReportStats(ladFiles, rungs, xrefRows, xrefAddr, dataFiles, p.Docs.Symbols.Count, symRows);
        if (title) TitlePage(p, o, f.Pages[0], starts, stats, f.Pages.Count);
        HeadersAndFooters(p, o, f.Pages);
        return new ReportResult(f.Pages, starts, notes, stats);
    }

    public static string ProgramTitle(LadderProgram p, ReportOptions o) =>
        !string.IsNullOrWhiteSpace(o.Title) ? o.Title.Trim()
        : !string.IsNullOrWhiteSpace(p.Source) && Path.GetFileNameWithoutExtension(p.Source.TrimEnd('/', '\\')) is { Length: > 0 } sn ? sn
        : !string.IsNullOrWhiteSpace(p.Name) ? p.Name! : "Untitled program";

    // ---------------- title page and page furniture ----------------

    static void TitlePage(LadderProgram p, ReportOptions o, ReportPage pg, Dictionary<ReportSection, int> starts, ReportStats st, int total)
    {
        double y = 90;
        void T(string s, double size, bool bold = false, string color = "#000", double x = ML + 8, bool italic = false)
        {
            pg.Ops.Add(new RText(x, y + size, s, size, bold ? RFont.SansBold : italic ? RFont.SansItalic : RFont.Sans, color, TextAnchor.Start));
            y += size * 1.35;
        }
        T("Studio 500 Logic", 12, false, "#555");
        T("Program Report", 30, true); y += 4;
        pg.Ops.Add(new RLine(ML + 8, y, PW - MR - 8, y, 1.5, "#000")); y += 14;
        T(ProgramTitle(p, o), 20, true); y += 6;
        var rows = new List<(string, string)>();
        if (!string.IsNullOrWhiteSpace(p.Processor)) rows.Add(("Processor", p.Processor!.Trim()));
        if (!string.IsNullOrWhiteSpace(p.ControllerCatalog)) rows.Add(("Controller catalog", p.ControllerCatalog!));
        if (!string.IsNullOrWhiteSpace(p.Source)) rows.Add(("Source file", Path.GetFileName(p.Source.TrimEnd('/', '\\'))));
        if (!string.IsNullOrWhiteSpace(p.RevisionNote)) rows.Add(("Revision note", p.RevisionNote!.Trim()));
        if (p.RevisionVersion is int rv) rows.Add(("Version", Inv(rv)));
        if (!string.IsNullOrWhiteSpace(o.PreparedBy)) rows.Add(("Prepared by", o.PreparedBy.Trim()));
        rows.Add(("Printed", o.Printed.ToString("yyyy-MM-dd h:mm tt", CultureInfo.InvariantCulture)));
        rows.Add(("Program files", Inv(p.Files.Count) + " (" + Inv(p.Files.Sum(x => x.Rungs.Count)) + " rungs)"));
        rows.Add(("Data files", Inv(p.Data.Count)));
        rows.Add(("Documentation", $"{p.Docs.Symbols.Count} symbols, {p.Docs.Descriptions.Count} address descriptions, {p.Docs.RungComments.Count} rung comments"));
        int scale = LadderScales.Clamp(o.LadderScalePercent);
        rows.Add(("Ladder scale", scale == LadderScales.FitToWidthPercent ? "100% (fit to page width)" : scale + "% of page width"));
        foreach (var (k, v) in rows)
        {
            pg.Ops.Add(new RText(ML + 8, y + 10, k, 10, RFont.SansBold, "#444", TextAnchor.Start));
            pg.Ops.Add(new RText(ML + 140, y + 10, Clip(v, 95), 10, RFont.Sans, "#000", TextAnchor.Start));
            y += 15;
        }
        y += 14;
        T("Contents", 13, true);
        pg.Ops.Add(new RLine(ML + 8, y, ML + 300, y, 0.6, "#888")); y += 6;
        foreach (var (sec, name) in ReportSections.Names)
        {
            if (sec == ReportSection.TitlePage || !starts.TryGetValue(sec, out var start)) continue;
            pg.Ops.Add(new RText(ML + 8, y + 10, name, 10, RFont.Sans, "#000", TextAnchor.Start));
            pg.Ops.Add(new RText(ML + 340, y + 10, "page " + Inv(start), 10, RFont.Sans, "#000", TextAnchor.End));
            y += 15;
        }
        y += 10;
        pg.Ops.Add(new RText(ML + 8, y + 8, "Read-only report of the program as loaded. Nothing in the program, the .SLC or the .RSS was changed.", 8, RFont.SansItalic, "#555", TextAnchor.Start));
    }

    static void HeadersAndFooters(LadderProgram p, ReportOptions o, List<ReportPage> pages)
    {
        int n = pages.Count;
        var name = ProgramTitle(p, o);
        for (int i = 0; i < n; i++)
        {
            var pg = pages[i];
            if (i == 0 && o.Sections.HasFlag(ReportSection.TitlePage))
            {
                pg.Ops.Add(new RText(PW - MR, PH - 22, $"Page 1 of {n}", 8, RFont.Sans, "#555", TextAnchor.End));
                continue;
            }
            pg.Ops.Add(new RText(ML, 24, Clip(name, 70), 9, RFont.SansBold, "#000", TextAnchor.Start));
            pg.Ops.Add(new RText(PW - MR, 24, pg.Section, 9, RFont.Sans, "#333", TextAnchor.End));
            pg.Ops.Add(new RLine(ML, 30, PW - MR, 30, 0.6, "#444"));
            pg.Ops.Add(new RLine(ML, PH - 30, PW - MR, PH - 30, 0.4, "#888"));
            pg.Ops.Add(new RText(ML, PH - 19, o.Producer + "   printed " + o.Printed.ToString("yyyy-MM-dd h:mm tt", CultureInfo.InvariantCulture), 7.5, RFont.Sans, "#555", TextAnchor.Start));
            pg.Ops.Add(new RText(PW - MR, PH - 19, $"Page {i + 1} of {n}", 8, RFont.Sans, "#333", TextAnchor.End));
        }
    }

    // ---------------- ladder listing ----------------

    static (int Files, int Rungs) Ladder(LadderProgram p, ReportOptions o, Flow f, List<string> notes)
    {
        Func<string, AddressInfo?> look = LadderLayout.ModelLookup(p);
        Func<string, AddressInfo?> lookup = a =>
        {
            var i = look(a);
            if (i is null) return null;
            return new AddressInfo(o.ShowSymbols ? i.Symbol : "", o.ShowDescriptions ? i.Descriptions : Array.Empty<string>(), i.Inherited, i.Value);
        };
        var lay = new LadderLayout(lookup);
        double avail = PW - ML - MR, s0 = avail / LadderLayout.W;
        double scale = LadderScales.Clamp(o.LadderScalePercent) / 100.0;
        int files = 0, rungs = 0;
        foreach (var pf in p.Files.OrderBy(x => x.Number))
        {
            if (o.LadderFiles is not null && !o.LadderFiles.Contains(pf.Number)) continue;
            files++;
            var name = ProgramFileProperties.Name(p, pf.Number) ?? pf.Name;
            f.Section = "Ladder listing: LAD " + Inv(pf.Number) + (string.IsNullOrWhiteSpace(name) ? "" : " " + name);
            if (files > 1 || f.Cur.Ops.Count > 0) f.NewPage(false);
            f.Cur.Section = f.Section;
            f.Sans("LAD " + Inv(pf.Number) + (string.IsNullOrWhiteSpace(name) ? "" : " - " + name) + "     " + Inv(pf.Rungs.Count) + " rungs", 12, bold: true);
            var desc = ProgramFileProperties.Get(p, pf.Number).Description;
            if (!string.IsNullOrWhiteSpace(desc)) f.Sans(desc!, 9, italic: true, color: "#333");
            f.Gap(6);
            foreach (var r in pf.Rungs)
            {
                rungs++;
                var d = lay.Rung(r.Number, r.Elements, p, LadderLayout.W);
                DrawRung(f, d, s0, avail, scale, o.ShowRungComments ? r : null, r.NotVerified);
            }
            DrawRung(f, lay.EndRung(pf.Rungs.Count), s0, avail, scale, null, null);
        }
        if (files == 0) f.Line("No program file was selected.");
        return (files, rungs);
    }

    static void DrawRung(Flow f, RungDrawing d, double s0, double avail, double scale, Rung? commentOf, string? notVerified)
    {
        var textLines = new List<(string Text, bool Bold, bool Italic)>();
        const double CS = 8;
        if (commentOf is not null)
        {
            if (!string.IsNullOrWhiteSpace(commentOf.Title)) foreach (var l in WrapSans(commentOf.Title!, CS + 1, avail - 12, RFont.SansBold)) textLines.Add((l, true, false));
            if (!string.IsNullOrWhiteSpace(commentOf.Comment)) foreach (var l in WrapSans(commentOf.Comment!, CS, avail - 12)) textLines.Add((l, false, false));
        }
        if (!string.IsNullOrWhiteSpace(notVerified)) foreach (var l in WrapSans("NOT VERIFIED (.RSS): " + notVerified, CS, avail - 12, RFont.SansItalic)) textLines.Add((l, false, true));
        double lead = CS * 1.25, ch = textLines.Count == 0 ? 0 : textLines.Count * lead + 4;
        // Fit-to-width first, then apply the chosen percent so a narrow rung is not stretched back to full width.
        double sFit = Math.Min(s0, avail / Math.Max(1, d.Width));
        double s = sFit * scale;
        double body = f.Bottom - MT - ch;
        if (d.Height * s > body) s = body / d.Height;   // a single tall rung is never taller than one page
        double need = ch + d.Height * s + 6;
        f.Ensure(need);
        if (textLines.Count > 0)
        {
            double top = f.Y, bar = textLines.Count * lead;
            f.Cur.Ops.Add(new RLine(ML + 2, top + 1, ML + 2, top + bar, 1.2, "#999"));
            double ty = top;
            foreach (var (t, b, i) in textLines)
            {
                f.Cur.Ops.Add(new RText(ML + 8, ty + CS, t, b ? CS + 1 : CS, b ? RFont.SansBold : i ? RFont.SansItalic : RFont.Sans, i ? "#7a3b00" : "#222", TextAnchor.Start));
                ty += lead;
            }
            f.Y += ch;
        }
        double ox = ML - 30 * s, oy = f.Y;
        foreach (var prim in d.Prims)
        {
            switch (prim)
            {
                case LinePrim l: f.Cur.Ops.Add(new RLine(ox + l.X1 * s, oy + l.Y1 * s, ox + l.X2 * s, oy + l.Y2 * s, Math.Max(0.35, l.Width * s), "#000")); break;
                case RectPrim r: f.Cur.Ops.Add(new RRect(ox + r.X * s, oy + r.Y * s, r.W * s, r.H * s, r.Fill, Math.Max(0.35, r.StrokeWidth * s), "#000")); break;
                case QuadPrim q: f.Cur.Ops.Add(new RQuad(ox + q.X0 * s, oy + q.Y0 * s, ox + q.Cx * s, oy + q.Cy * s, ox + q.X1 * s, oy + q.Y1 * s, Math.Max(0.35, q.Width * s), "#000")); break;
                case TextPrim t:
                    f.Cur.Ops.Add(new RText(ox + t.X * s, oy + t.Y * s, t.Text, Math.Max(4.5, t.Size * s),
                        t.Bold ? (t.Italic ? RFont.SansBoldItalic : RFont.SansBold) : t.Italic ? RFont.SansItalic : RFont.Sans, t.Fill, t.Anchor)); break;
            }
        }
        f.Y += d.Height * s + 6;
    }

    // ---------------- cross reference ----------------

    static (int Rows, int Addresses) Xref(LadderProgram p, Flow f)
    {
        var rows = new List<(string Addr, string Sym, string Mn, int File, string FName, int Rung)>();
        var symCache = new Dictionary<string, string>(StringComparer.Ordinal);
        string Sym(string a)
        {
            if (symCache.TryGetValue(a, out var s)) return s;
            try { s = AddressAssist.ResolvedDocs(p, a).Symbol ?? ""; } catch (Exception) { s = ""; }
            return symCache[a] = s;
        }
        foreach (var pf in p.Files.OrderBy(x => x.Number))
            for (int r = 0; r < pf.Rungs.Count; r++)
                foreach (var (ins, _) in ProgramVerifier.Walk(pf.Rungs[r].Elements))
                    foreach (var top in ins.Operands)
                        foreach (var op in CrossReference.Uses(top))
                        {
                            if (!CrossReference.TryKey(op, out _)) continue;
                            var text = op.Text();
                            rows.Add((text, Sym(text), ins.Mnemonic, pf.Number, ProgramFileProperties.Name(p, pf.Number) ?? pf.Name ?? "", r));
                        }
        var order = rows.Select(x => x.Addr).Distinct(StringComparer.Ordinal).OrderBy(x => x, AddressOrder.Comparer).Select((a, i) => (a, i)).ToDictionary(t => t.a, t => t.i, StringComparer.Ordinal);
        var sorted = rows.OrderBy(x => order[x.Addr]).ThenBy(x => x.File).ThenBy(x => x.Rung).ToList();
        f.Line("Cross reference of every address used by an instruction in a ladder program file.", bold: true);
        foreach (var l in WrapMono("Columns follow the Cross Reference window (" + CrossReference.Cite + "). Indirect addresses are listed by their pointer words; the indirectly addressed target is not known offline. Rung numbers are the numbers printed on the rungs.", f.Cols)) f.Line(l);
        f.Gap(4);
        string Head() => Pad("Address", 16) + Pad("Symbol", 22) + Pad("Instr", 7) + PadL("File", 4) + "  " + Pad("File name", 12) + PadL("Rung", 5);
        void Header() { f.Line(Head(), bold: true); f.Rule(); }
        f.PageHead = Header; Header();
        string? last = null;
        foreach (var x in sorted)
        {
            bool first = x.Addr != last; last = x.Addr;
            f.Line(Pad(first ? Clip(x.Addr, 15) : "", 16) + Pad(first ? Clip(x.Sym, 21) : "", 22) + Pad(x.Mn, 7) + PadL(Inv(x.File), 4) + "  " + Pad(Clip(x.FName, 11), 12) + PadL(Inv(x.Rung), 5));
        }
        f.PageHead = null;
        if (sorted.Count == 0) f.Line("No addresses are used in the ladder program files.");
        f.Gap(6);
        f.Line($"{sorted.Count} references to {order.Count} addresses.");
        return (sorted.Count, order.Count);
    }

    // ---------------- data table ----------------

    static readonly Dictionary<string, string> TypeNames = new()
    {
        ["O"] = "Output", ["I"] = "Input", ["S"] = "Status", ["B"] = "Bit", ["T"] = "Timer", ["C"] = "Counter", ["R"] = "Control",
        ["N"] = "Integer", ["F"] = "Float", ["L"] = "Long word", ["A"] = "ASCII", ["ST"] = "String",
    };

    static int DataRank(DataFile d) => Math.Max(0, "OISBTCRNFLA".IndexOf(d.FileType == '\0' ? 'z' : d.FileType)) + (d.FileType == '\0' ? 100 : 0);

    static int Data(LadderProgram p, Flow f)
    {
        f.Line("Data table contents as held in the program (offline values, not read from a processor).", bold: true);
        f.Line("Bit files show bits 15 to 0 left to right. Integer, status and ASCII files show 10 words per row.");
        f.Gap(4);
        int count = 0;
        foreach (var d in p.Data.Values.OrderBy(DataRank).ThenBy(x => x.FileNumber))
        {
            count++;
            string key = d.TypeName is "O" or "I" or "S" ? d.TypeName + ":" : d.Key;
            var head = $"{d.Key}  {TypeNames.GetValueOrDefault(d.TypeName, d.TypeName)} file   {d.ElementCount} elements, {d.Words.Count} words";
            var desc = p.DataFileAttributes.GetValueOrDefault(d.FileNumber)?.Description;
            var cmt = p.Docs.DataFileComments.GetValueOrDefault(d.FileNumber);
            if (!string.IsNullOrWhiteSpace(cmt)) head += "   \"" + cmt!.Trim() + "\"";
            else if (!string.IsNullOrWhiteSpace(desc)) head += "   \"" + desc!.Trim() + "\"";
            f.Ensure(MonoLead * 5);
            f.Line(Clip(head, f.Cols), bold: true);
            var table = new List<string[]>(); string[] header;
            if (d.TypeName is "N" or "S" or "A")
            {
                var radix = d.TypeName == "A" ? DataRadix.Ascii : DataRadix.Decimal;
                header = new[] { "Offset" }.Concat(Enumerable.Range(0, 10).Select(Inv)).ToArray();
                for (int w = 0; w < d.Words.Count; w += 10)
                {
                    var row = new List<string> { DataTableEdit.WordAddr(d, w) };
                    for (int k = 0; k < 10; k++) row.Add(w + k < d.Words.Count ? DataTableEdit.FormatSigned16(d.Words[w + k], radix) : "");
                    table.Add(row.ToArray());
                }
            }
            else
            {
                var radix = d.TypeName is "B" or "I" or "O" ? DataRadix.Binary : DataRadix.Decimal;
                var cols = DataTableEdit.Columns(d.TypeName, radix);
                header = cols.Select(c => c.Header).ToArray();
                int rows = DataTableEdit.RowCount(d, radix);
                for (int r = 0; r < rows; r++)
                    table.Add(cols.Select(c => Clip(DataTableEdit.FormatCell(d, r, c, radix), 60)).ToArray());
            }
            var wd = header.Select((h, i) => Math.Max(h.Length, table.Count == 0 ? 0 : table.Max(r => r[i].Length))).ToArray();
            string Fmt(string[] r) => string.Join(" ", r.Select((c, i) => i == 0 || header[i] == "DATA" ? Pad(c, wd[i]) : PadL(c, wd[i])));
            Action hdr = () => f.Line(Clip(Fmt(header), f.Cols), bold: true, color: "#333");
            hdr(); f.PageHead = hdr;
            foreach (var r in table) f.Line(Clip(Fmt(r), f.Cols));
            f.PageHead = null;
            f.Gap(8);
        }
        if (count == 0) f.Line("The program has no data files.");
        return count;
    }

    // ---------------- address / symbol database ----------------

    static int Symbols(LadderProgram p, Flow f)
    {
        var addrs = p.Docs.Symbols.Keys.Union(p.Docs.Descriptions.Keys).OrderBy(x => x, AddressOrder.Comparer).ToList();
        f.Line("Address / symbol database: every address that has a symbol or description (RSLogix 500 .EAS database content).", bold: true);
        f.Line("Symbols are up to 20 characters; each address description has up to five lines of 20 characters (LG500-GR002J-EN-E pp. 47-48).");
        f.Gap(4);
        string Row(string a, string s, IReadOnlyList<string> d) => Pad(Clip(a, 15), 16) + Pad(Clip(s, 20), 21) + string.Join(" ", Enumerable.Range(0, 5).Select(i => Pad(i < d.Count ? Clip(d[i], 21) : "", 21)));
        Action hdr = () => { f.Line(Pad("Address", 16) + Pad("Symbol", 21) + string.Join(" ", Enumerable.Range(1, 5).Select(i => Pad("Description " + i, 21))), bold: true); f.Rule(); };
        hdr(); f.PageHead = hdr;
        foreach (var a in addrs)
            f.Line(Clip(Row(a, p.Docs.Symbols.GetValueOrDefault(a) ?? "", p.Docs.Descriptions.GetValueOrDefault(a) ?? new()), f.Cols));
        f.PageHead = null;
        if (addrs.Count == 0) f.Line("The program has no symbols or address descriptions.");
        f.Gap(6);
        f.Line($"{p.Docs.Symbols.Count} symbols, {p.Docs.Descriptions.Count} addresses with descriptions, {addrs.Count} rows.");
        return addrs.Count;
    }

    // ---------------- I/O configuration ----------------

    static void Io(LadderProgram p, Flow f, List<string> notes)
    {
        IoConfiguration cfg;
        try { cfg = IoConfiguration.FromProgram(p); }
        catch (Exception ex)
        {
            f.Line("I/O configuration is not available for this program: " + ex.Message, bold: true);
            notes.Add("I/O configuration section: not available (" + ex.Message + ")");
            return;
        }
        f.Line($"{cfg.FamilyName}, Bul.{cfg.Bulletin}: up to {cfg.MaxModules} expansion modules.", bold: true);
        f.Gap(4);
        Action hdr = () => { f.Line(Pad("Slot", 5) + Pad("Catalog", 18) + PadL("In", 4) + PadL("Out", 5) + PadL("Config", 8) + "  " + "Description", bold: true); f.Rule(); };
        hdr(); f.PageHead = hdr;
        foreach (var s in cfg.Slots.OrderBy(x => x.Number))
            f.Line(Clip(Pad(Inv(s.Number), 5) + Pad(Clip(s.Catalog, 17), 18) + PadL(Inv(s.InWords), 4) + PadL(Inv(s.OutWords), 5) + PadL(s.ConfigWords is int c ? Inv(c) : "", 8) + "  " + s.Description + (s.IsEmbedded ? "  (embedded)" : ""), f.Cols));
        f.PageHead = null;
        f.Gap(6);
        f.Line("Image words per slot (the I: and O: addresses a slot owns):", bold: true);
        foreach (var s in cfg.Slots.OrderBy(x => x.Number))
        {
            var parts = new List<string>();
            if (s.InWords > 0) parts.Add($"I:{s.Number}.0 to I:{s.Number}.{s.InWords - 1}");
            if (s.OutWords > 0) parts.Add($"O:{s.Number}.0 to O:{s.Number}.{s.OutWords - 1}");
            f.Line($"  Slot {s.Number}: " + (parts.Count == 0 ? "no I/O image words" : string.Join(", ", parts)));
        }
        foreach (var w in cfg.Warnings) foreach (var l in WrapMono("Warning: " + w, f.Cols)) f.Line(l, color: "#7a3b00");
        var entry = ControllerCatalog.Find(p.ControllerCatalog);
        if (entry is not null)
        {
            f.Gap(6);
            f.Line("Embedded I/O of " + entry.Catalog + " (" + entry.Summary + "), " + entry.SizesProvenance + ":", bold: true);
            foreach (var l in entry.EmbeddedAddressLines()) foreach (var w in WrapMono("  " + l, f.Cols)) f.Line(w);
        }
        f.Gap(6);
        foreach (var l in WrapMono(cfg.PowerBudgetNote(), f.Cols)) f.Line(l, color: "#333");
        notes.Add("I/O configuration: read from the program's SLOT lines; no hardware was read.");
    }

    // ---------------- processor information ----------------

    static void Processor(LadderProgram p, Flow f, List<string> notes)
    {
        void KV(string k, string v) { var ls = WrapMono(v, f.Cols - 44); for (int i = 0; i < ls.Count; i++) f.Line(Pad(i == 0 ? k : "", 44) + ls[i]); }
        f.Line("Processor", bold: true); f.Rule();
        KV("Processor (as in the file)", string.IsNullOrWhiteSpace(p.Processor) ? "not stated in the source file" : p.Processor!.Trim());
        if (!string.IsNullOrWhiteSpace(p.ProcessorOverride)) KV("Processor chosen in Logic", p.ProcessorOverride!);
        KV("Controller catalog", string.IsNullOrWhiteSpace(p.ControllerCatalog) ? "not chosen" : p.ControllerCatalog!);
        var e = ControllerCatalog.Find(p.ControllerCatalog);
        if (e is not null)
        {
            KV("Family", e.Family == "ML1400" ? "MicroLogix 1400" : "MicroLogix 1100");
            KV("Power", e.Power);
            KV("Embedded discrete I/O", e.DiscreteIo);
            KV("Embedded analog", e.HasEmbeddedAnalog ? $"{e.AnalogIn} in, {e.AnalogOut} out, range {e.AnalogRange}" : "none");
            KV("Max expansion modules", Inv(e.MaxExpansion));
            KV("Embedded I/O sizes", e.SizesProvenance);
            KV("Catalog source", e.Source);
        }
        else if (!string.IsNullOrWhiteSpace(p.ControllerCatalog)) KV("Catalog details", "not in the Studio 500 catalog");
        f.Gap(6);
        f.Line("Processor status file (S2) identity", bold: true); f.Rule();
        if (p.Data.TryGetValue("S2", out var s2) && !p.S2IsOfflineDefault)
        {
            var tab = StatusFile.Decode(s2).First(t => t.Name == "Proc");
            foreach (var it in tab.Items) KV(it.Label + " (" + it.Address + ")", it.Value);
        }
        else
        {
            f.Line("No processor S2 file with real values in this program (the S file here is the documented offline default or absent).");
            notes.Add("Processor information: S2 identity words not printed because the program holds no S2 from a processor or export.");
        }
        f.Gap(6);
        f.Line("Communication channels", bold: true); f.Rule();
        var cc = p.ChannelConfig;
        if (cc is null) f.Line("No channel configuration is stored for this program.");
        else
        {
            KV("Source", cc.Source switch { ChannelConfigSource.ProjectDefaults => "offline project defaults (not read from a processor): " + cc.SourceNote,
                ChannelConfigSource.LastUpload => "last upload" + (cc.SourceTime is DateTime t ? " " + t.ToString("yyyy-MM-dd h:mm tt", CultureInfo.InvariantCulture) : ""),
                _ => "processor" });
            var c0 = cc.Channel0;
            KV("Channel 0", $"{c0.Driver}, {c0.BaudRate}, parity {c0.Parity}, source ID {c0.SourceId}, {c0.DataBits} data bits, {c0.StopBits} stop bit, {c0.ControlLine}, {c0.ErrorDetection}");
            if (cc.Source == ChannelConfigSource.ProjectDefaults) KV("Channel 1 (Ethernet)", "network addresses not set (project defaults); none are printed");
            else
            {
                var c1 = cc.Channel1;
                KV("Channel 1 (Ethernet)", $"IP {c1.IpAddress}, subnet {c1.SubnetMask}, gateway {c1.GatewayAddress}, BootP {(c1.BootpEnable ? "on" : "off")}, DHCP {(c1.DhcpEnable ? "on" : "off")}");
            }
        }
        f.Gap(6);
        f.Line("Program", bold: true); f.Rule();
        KV("Source kind", p.SourceKind == ProgramSourceKind.Slc ? "RSLogix 500 .SLC text" : "processor upload image");
        KV("Program files", Inv(p.Files.Count));
        KV("Data files", Inv(p.Data.Count));
        if (!string.IsNullOrWhiteSpace(p.RevisionNote)) KV("Revision note", p.RevisionNote!);
        foreach (var n in p.Notes.Take(12)) KV("Load note", n);
        if (p.Notes.Count > 12) KV("", $"... and {p.Notes.Count - 12} more load notes");
    }

    // ---------------- memory usage ----------------

    static void Memory(LadderProgram p, Flow f, List<string> notes)
    {
        f.Line("Memory usage (what Studio 500 can count from the program itself)", bold: true);
        f.Gap(4);
        f.Line("Program files", bold: true);
        Action h1 = () => { f.Line(Pad("File", 6) + Pad("Name", 12) + PadL("Rungs", 7) + PadL("Instructions", 14), bold: true); f.Rule(); };
        h1();
        int totRungs = 0, totIns = 0;
        foreach (var pf in p.Files.OrderBy(x => x.Number))
        {
            int ins = pf.Rungs.Sum(r => ProgramVerifier.Walk(r.Elements).Count());
            totRungs += pf.Rungs.Count; totIns += ins;
            f.Line(Pad("LAD " + Inv(pf.Number), 6) + Pad(Clip(ProgramFileProperties.Name(p, pf.Number) ?? pf.Name ?? "", 11), 12) + PadL(Inv(pf.Rungs.Count), 7) + PadL(Inv(ins), 14));
        }
        f.Line(Pad("Total", 18) + PadL(Inv(totRungs), 7) + PadL(Inv(totIns), 14), bold: true);
        f.Gap(8);
        f.Line("Data files (one data table word is 16 bits, 2 bytes)", bold: true);
        Action h2 = () => { f.Line(Pad("File", 8) + Pad("Type", 12) + PadL("Elements", 10) + PadL("Words", 8) + PadL("Bytes", 8), bold: true); f.Rule(); };
        h2();
        int words = 0;
        foreach (var d in p.Data.Values.OrderBy(DataRank).ThenBy(x => x.FileNumber))
        {
            words += d.Words.Count;
            f.Line(Pad(d.Key, 8) + Pad(TypeNames.GetValueOrDefault(d.TypeName, d.TypeName), 12) + PadL(Inv(d.ElementCount), 10) + PadL(Inv(d.Words.Count), 8) + PadL(Inv(d.Words.Count * 2), 8));
        }
        f.Line(Pad("Total", 20) + PadL("", 10) + PadL(Inv(words), 8) + PadL(Inv(words * 2), 8), bold: true);
        if (p.Directory is { Count: > 0 } dir)
        {
            f.Gap(8);
            f.Line("SYS 0 directory entries from the processor upload (Size as stored; its unit is not verified)", bold: true);
            h2 = () => { f.Line(Pad("Section", 9) + PadL("File", 6) + PadL("Type", 6) + PadL("Size", 8) + PadL("Addr", 8), bold: true); f.Rule(); };
            h2();
            foreach (var e in dir.OrderBy(x => x.Section).ThenBy(x => x.File)) f.Line(Pad(Inv(e.Section), 9) + PadL(Inv(e.File), 6) + PadL(Inv(e.Type), 6) + PadL(Inv(e.Size), 8) + PadL(Inv(e.Addr), 8));
        }
        f.Gap(10);
        foreach (var l in WrapMono("NOT KNOWN to Studio 500 and not printed: instruction words used, total user memory and memory remaining. RSLogix 500 computes those from its own compile of the program, and no processor memory size is in the Studio 500 catalog. They are left out instead of estimated.", f.Cols)) f.Line(l, color: "#7a3b00");
        notes.Add("Memory usage: instruction words, total user memory and memory remaining are not known to Studio 500 and are not printed; counts shown are rungs, instructions and data table words from the program.");
    }

    // ---------------- output ----------------

    /// <summary>Write the report as a PDF, keeping only the pages in the options' page range. Throws ArgumentException on a bad range.</summary>
    public static byte[] ToPdf(ReportResult r, LadderProgram p, ReportOptions o)
    {
        if (!PageRanges.TryParse(o.PageRange, r.Pages.Count, out var pages, out var err)) throw new ArgumentException(err ?? "No pages selected.");
        return PdfWriter.Write(r.Pages, "Studio 500 report: " + ProgramTitle(p, o), string.IsNullOrWhiteSpace(o.PreparedBy) ? "Studio 500 Logic" : o.PreparedBy, pages);
    }

    /// <summary>Plain text of the whole report (tests and screen readers): every text operation in page order.</summary>
    public static string PlainText(ReportResult r) =>
        string.Join("\f\n", r.Pages.Select(pg => string.Join("\n", pg.Ops.OfType<RText>().Select(t => t.Text))));
}
