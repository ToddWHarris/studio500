// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio 500 Logic reports: a small PDF 1.4 writer built only on the .NET base library (no package).
// Pages hold simple drawing operations (text, line, rectangle, curve) in points with the origin at the top left;
// the writer flips them to PDF space. Text uses the 14 standard PDF fonts (Helvetica and Courier families) with
// WinAnsi encoding, so nothing is embedded and no font file is needed. Characters outside Latin-1 print as "?".
// Helvetica widths are the published Adobe core-14 AFM widths for ASCII 32 to 126 (used only to centre and right
// align text; left aligned text does not depend on them).
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Studio500.Ladder.Reports;

public enum RFont { Sans, SansBold, SansItalic, SansBoldItalic, Mono, MonoBold }

public abstract record ROp;
public sealed record RText(double X, double Y, string Text, double Size, RFont Font, string Color, TextAnchor Anchor) : ROp;
public sealed record RLine(double X1, double Y1, double X2, double Y2, double Width, string Color) : ROp;
public sealed record RRect(double X, double Y, double W, double H, string? Fill, double Stroke, string Color) : ROp;
public sealed record RQuad(double X0, double Y0, double Cx, double Cy, double X1, double Y1, double Width, string Color) : ROp;

public sealed class ReportPage
{
    public double Width { get; init; } = 792;
    public double Height { get; init; } = 612;
    /// <summary>Section label for the page header and the contents list on the title page.</summary>
    public string Section { get; set; } = "";
    public List<ROp> Ops { get; } = new();
}

public static class PdfFonts
{
    // Helvetica regular, characters 32..126.
    static readonly int[] Reg =
    {
        278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,
        556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
        1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,
        667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
        333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,
        556,556,333,500,278,556,500,722,500,500,500,334,260,334,584,
    };
    // Helvetica-Bold, characters 32..126.
    static readonly int[] Bold =
    {
        278,333,474,556,556,889,722,238,333,333,389,584,278,333,278,278,
        556,556,556,556,556,556,556,556,556,556,333,333,584,584,584,611,
        975,722,722,722,722,667,611,778,722,278,556,722,611,833,722,778,
        667,778,722,667,611,722,667,944,667,667,611,333,278,333,584,556,
        333,556,611,556,611,556,333,611,611,278,278,556,278,889,611,611,
        611,611,389,556,333,611,556,778,556,556,500,389,280,389,584,
    };

    public static double Width(string text, double size, RFont font)
    {
        if (font is RFont.Mono or RFont.MonoBold) return text.Length * 0.6 * size;
        var t = font is RFont.SansBold or RFont.SansBoldItalic ? Bold : Reg;
        double w = 0;
        foreach (var ch in text) w += ch >= 32 && ch <= 126 ? t[ch - 32] : 556;
        return w * size / 1000.0;
    }

    public static string BaseName(RFont f) => f switch
    {
        RFont.Sans => "Helvetica", RFont.SansBold => "Helvetica-Bold", RFont.SansItalic => "Helvetica-Oblique",
        RFont.SansBoldItalic => "Helvetica-BoldOblique", RFont.Mono => "Courier", _ => "Courier-Bold",
    };
}

public static class PdfWriter
{
    static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>"#rgb" or "#rrggbb" to PDF "r g b" (0 to 1). Anything else is black.</summary>
    static string Rgb(string? c)
    {
        int r = 0, g = 0, b = 0;
        if (c is { Length: 4 } && c[0] == '#' && int.TryParse(c[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var s3))
        { r = ((s3 >> 8) & 15) * 17; g = ((s3 >> 4) & 15) * 17; b = (s3 & 15) * 17; }
        else if (c is { Length: 7 } && c[0] == '#' && int.TryParse(c[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var s6))
        { r = (s6 >> 16) & 255; g = (s6 >> 8) & 255; b = s6 & 255; }
        return $"{N(r / 255.0)} {N(g / 255.0)} {N(b / 255.0)}";
    }

    /// <summary>WinAnsi bytes for a PDF string literal body, with ( ) \ escaped. Characters above U+00FF become '?'.</summary>
    internal static string Escape(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            char c = ch < 32 && ch != '\t' ? ' ' : ch == '\t' ? ' ' : ch;
            if (c > 0xFF || (c >= 0x7F && c <= 0x9F)) c = '?';
            if (c is '(' or ')' or '\\') sb.Append('\\').Append(c);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    static string Content(ReportPage pg)
    {
        var sb = new StringBuilder();
        double H = pg.Height;
        foreach (var op in pg.Ops)
        {
            switch (op)
            {
                case RLine l:
                    sb.Append($"{N(l.Width)} w {Rgb(l.Color)} RG {N(l.X1)} {N(H - l.Y1)} m {N(l.X2)} {N(H - l.Y2)} l S\n"); break;
                case RRect r:
                    if (r.Fill is not null) sb.Append($"{Rgb(r.Fill)} rg ");
                    sb.Append($"{N(r.Stroke)} w {Rgb(r.Color)} RG {N(r.X)} {N(H - r.Y - r.H)} {N(r.W)} {N(r.H)} re {(r.Fill is not null ? (r.Stroke > 0 ? "B" : "f") : "S")}\n"); break;
                case RQuad q:
                {
                    double c1x = q.X0 + 2.0 / 3 * (q.Cx - q.X0), c1y = q.Y0 + 2.0 / 3 * (q.Cy - q.Y0);
                    double c2x = q.X1 + 2.0 / 3 * (q.Cx - q.X1), c2y = q.Y1 + 2.0 / 3 * (q.Cy - q.Y1);
                    sb.Append($"{N(q.Width)} w {Rgb(q.Color)} RG {N(q.X0)} {N(H - q.Y0)} m {N(c1x)} {N(H - c1y)} {N(c2x)} {N(H - c2y)} {N(q.X1)} {N(H - q.Y1)} c S\n");
                    break;
                }
                case RText t:
                {
                    if (t.Text.Length == 0) break;
                    double x = t.X, w = PdfFonts.Width(t.Text, t.Size, t.Font);
                    if (t.Anchor == TextAnchor.Middle) x -= w / 2; else if (t.Anchor == TextAnchor.End) x -= w;
                    sb.Append($"BT /F{(int)t.Font + 1} {N(t.Size)} Tf {Rgb(t.Color)} rg {N(x)} {N(H - t.Y)} Td ({Escape(t.Text)}) Tj ET\n");
                    break;
                }
            }
        }
        return sb.ToString();
    }

    /// <summary>Write the pages as a PDF. <paramref name="keep"/> (1-based page numbers) selects pages; null keeps all.</summary>
    public static byte[] Write(IReadOnlyList<ReportPage> pages, string title, string author, IEnumerable<int>? keep = null)
    {
        var use = keep is null ? pages.ToList() : keep.Where(n => n >= 1 && n <= pages.Count).Distinct().OrderBy(n => n).Select(n => pages[n - 1]).ToList();
        if (use.Count == 0) throw new ArgumentException("No pages selected.");
        var ms = new MemoryStream();
        var offs = new List<long>();
        void Put(string s) { var b = Encoding.Latin1.GetBytes(s); ms.Write(b, 0, b.Length); }
        void Obj(int id, Action body)
        {
            while (offs.Count < id) offs.Add(0);
            offs[id - 1] = ms.Position;
            Put($"{id} 0 obj\n"); body(); Put("endobj\n");
        }
        Put("%PDF-1.4\n"); ms.Write(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });
        int nFonts = 6, firstFont = 3, firstPage = firstFont + nFonts;
        int Info = firstPage + use.Count * 2;
        Obj(1, () => Put("<< /Type /Catalog /Pages 2 0 R >>\n"));
        Obj(2, () => Put("<< /Type /Pages /Count " + use.Count + " /Kids [" + string.Join(" ", Enumerable.Range(0, use.Count).Select(i => $"{firstPage + i * 2} 0 R")) + "] >>\n"));
        for (int f = 0; f < nFonts; f++)
            Obj(firstFont + f, () => Put($"<< /Type /Font /Subtype /Type1 /BaseFont /{PdfFonts.BaseName((RFont)f)} /Encoding /WinAnsiEncoding >>\n"));
        var fontRes = string.Join(" ", Enumerable.Range(0, nFonts).Select(f => $"/F{f + 1} {firstFont + f} 0 R"));
        for (int i = 0; i < use.Count; i++)
        {
            var pg = use[i];
            int pid = firstPage + i * 2, cid = pid + 1;
            Obj(pid, () => Put($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(pg.Width)} {N(pg.Height)}] /Resources << /Font << {fontRes} >> >> /Contents {cid} 0 R >>\n"));
            var raw = Encoding.Latin1.GetBytes(Content(pg));
            byte[] z;
            using (var o = new MemoryStream()) { using (var zs = new ZLibStream(o, CompressionLevel.Optimal, true)) zs.Write(raw, 0, raw.Length); z = o.ToArray(); }
            Obj(cid, () => { Put($"<< /Length {z.Length} /Filter /FlateDecode >>\nstream\n"); ms.Write(z, 0, z.Length); Put("\nendstream\n"); });
        }
        Obj(Info, () => Put($"<< /Title ({Escape(title)}) /Author ({Escape(author)}) /Producer (Studio 500 Logic report writer) >>\n"));
        long xref = ms.Position;
        Put($"xref\n0 {Info + 1}\n0000000000 65535 f \n");
        foreach (var o in offs) Put(o.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        Put($"trailer\n<< /Size {Info + 1} /Root 1 0 R /Info {Info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }
}

/// <summary>Reads back what <see cref="PdfWriter"/> wrote (Verify only): checks the cross reference table and pulls out the text.</summary>
public static class PdfInspector
{
    public sealed record Result(bool Ok, string Problem, int Pages, List<string> PageText);

    public static Result Inspect(byte[] pdf)
    {
        var s = Encoding.Latin1.GetString(pdf);
        if (!s.StartsWith("%PDF-1.", StringComparison.Ordinal)) return Fail("no %PDF header");
        if (!s.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal)) return Fail("no %%EOF");
        int sx = s.LastIndexOf("startxref", StringComparison.Ordinal);
        if (sx < 0) return Fail("no startxref");
        if (!long.TryParse(s[(sx + 9)..].Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim(), out var xo) || xo < 0 || xo >= s.Length) return Fail("bad startxref");
        if (!s[(int)xo..].StartsWith("xref\n", StringComparison.Ordinal)) return Fail("startxref does not point at xref");
        var lines = s[(int)xo..].Split('\n');
        var head = lines[1].Split(' ');
        int count = int.Parse(head[1], CultureInfo.InvariantCulture);
        for (int i = 1; i < count; i++)
        {
            var ent = lines[2 + i];
            if (ent.Length != 19 || !ent.EndsWith(" 00000 n ", StringComparison.Ordinal)) return Fail($"bad xref entry {i}");
            long off = long.Parse(ent[..10], CultureInfo.InvariantCulture);
            if (!s[(int)off..].StartsWith($"{i} 0 obj\n", StringComparison.Ordinal)) return Fail($"object {i} is not at its xref offset");
        }
        int pages = System.Text.RegularExpressions.Regex.Matches(s, "/Type /Page /Parent").Count;
        int declared = int.Parse(System.Text.RegularExpressions.Regex.Match(s, "/Type /Pages /Count (\\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
        if (pages != declared) return Fail($"page objects {pages} differ from /Count {declared}");
        var text = new List<string>();
        int pos = 0;
        while ((pos = s.IndexOf("stream\n", pos, StringComparison.Ordinal)) >= 0)
        {
            int start = pos + 7, end = s.IndexOf("\nendstream", start, StringComparison.Ordinal);
            if (end < 0) return Fail("unterminated stream");
            string content;
            try
            {
                using var zs = new ZLibStream(new MemoryStream(pdf, start, end - start), CompressionMode.Decompress);
                using var o = new MemoryStream(); zs.CopyTo(o); content = Encoding.Latin1.GetString(o.ToArray());
            }
            catch (Exception ex) { return Fail("stream does not inflate: " + ex.Message); }
            var sb = new StringBuilder();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(content, @"\(((?:\\.|[^\\)])*)\) Tj"))
                sb.Append(System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")).Append('\n');
            text.Add(sb.ToString());
            pos = end + 10;
        }
        if (text.Count != pages) return Fail($"content streams {text.Count} differ from pages {pages}");
        return new Result(true, "", pages, text);
    }

    static Result Fail(string why) => new(false, why, 0, new());
}
