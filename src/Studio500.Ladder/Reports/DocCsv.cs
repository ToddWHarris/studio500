// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio 500 Logic documentation import and export.
//
// CSV (Studio 500's own format, made to be edited in Excel). One table, one header row, UTF-8 with a byte order mark,
// RFC 4180 quoting (a cell with a comma, quote or line break is quoted; a line break inside a rung comment stays in its
// cell). Columns:
//   Type, File, Rung, Address, Symbol, Description 1 .. Description 5, Rung Title, Rung Comment
//   Type ADDRESS  : Address, Symbol, Description 1 to 5 (more Description columns appear only if an address has more lines)
//   Type RUNG     : File, Rung (the rung number printed on the rung), Rung Title, Rung Comment
//   Type DATAFILE : File (the data file number), Symbol (the data file name, as in the .EAS DFILE row)
//
// RSLogix 500 database format: the ASCII export files that the repo already reads and writes byte for byte on the 8
// stations (Verify "DocDb REAL"): .EAS (address, symbol, five description lines, LG500-GR002J-EN-E pp. 47-48; DocsLoader)
// and .ERP (page titles and rung descriptions, RUNGffffff-rrrrrr records; DocDatabase). Importing them uses the same
// preview and apply path as the CSV. Whether RSLogix 500 itself accepts a file written here is NOT verified (the writers
// rebuild the owner's real exports byte for byte when nothing is edited, which is the evidence we have).
//
// Import never writes the source file, never adds or removes rungs, and never touches an original or an .RSS.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.Ladder.Reports;

public sealed record DocIssue(Severity Severity, int Row, string Message)
{
    public override string ToString() => (Severity == Severity.Error ? "Error" : "Warning") + (Row > 0 ? $" (row {Row})" : "") + ": " + Message;
}

/// <summary>Documentation read from a file (or taken from a program): the rows, before anything is compared or applied.</summary>
public sealed class DocSet
{
    public sealed record AddressRow(string Address, string Symbol, List<string> Desc, int Row);
    public sealed record RungRow(int File, int Rung, string Title, string Comment, int Row);
    public sealed record DataFileRow(int File, string Name, int Row);

    public string Source { get; set; } = "";
    public List<AddressRow> Addresses { get; } = new();
    public List<RungRow> Rungs { get; } = new();
    public List<DataFileRow> DataFiles { get; } = new();
    public List<DocIssue> Issues { get; } = new();
    /// <summary>Which kinds of documentation this source speaks for; only those are compared (and removed with "remove missing").</summary>
    public bool HasAddresses { get; set; }
    public bool HasRungs { get; set; }
    public bool HasDataFiles { get; set; }
}

public enum DocChangeKind { Added, Changed, Removed }

public sealed record DocChange(DocChangeKind Kind, string Type, string Key, string Before, string After,
    string? Address = null, string? Symbol = null, List<string>? Desc = null,
    int File = 0, int Rung = 0, string? Title = null, string? Comment = null, string? Name = null);

public sealed class DocPlan
{
    public List<DocChange> Changes { get; } = new();
    public List<DocIssue> Issues { get; } = new();
    public int Unchanged { get; set; }
    public int Skipped => Issues.Count(i => i.Severity == Severity.Error && i.Row >= 0);
    public int Count(DocChangeKind k) => Changes.Count(c => c.Kind == k);
    public bool HasErrors => Issues.Any(i => i.Severity == Severity.Error);
    public string Summary => $"{Count(DocChangeKind.Added)} added, {Count(DocChangeKind.Changed)} changed, {Count(DocChangeKind.Removed)} removed, {Unchanged} unchanged, {Skipped} skipped with errors";
}

public static class DocCsv
{
    const int BaseDescColumns = 5;

    // ---------------- program <-> DocSet ----------------

    public static DocSet FromProgram(LadderProgram p)
    {
        var s = new DocSet { Source = "program", HasAddresses = true, HasRungs = true, HasDataFiles = true };
        foreach (var a in p.Docs.Symbols.Keys.Union(p.Docs.Descriptions.Keys).OrderBy(x => x, AddressOrder.Comparer))
            s.Addresses.Add(new(a, p.Docs.Symbols.GetValueOrDefault(a) ?? "", (p.Docs.Descriptions.GetValueOrDefault(a) ?? new()).ToList(), 0));
        foreach (var f in p.Files.OrderBy(x => x.Number))
            foreach (var r in f.Rungs)
                if (!string.IsNullOrEmpty(r.Comment) || !string.IsNullOrEmpty(r.Title))
                    s.Rungs.Add(new(f.Number, r.Number, r.Title ?? "", r.Comment ?? "", 0));
        foreach (var kv in p.Docs.DataFileComments.OrderBy(k => k.Key))
            s.DataFiles.Add(new(kv.Key, kv.Value, 0));
        return s;
    }

    /// <summary>Documentation of an RSLogix 500 .EAS export (addresses, symbols, descriptions, data file names).</summary>
    public static DocSet FromEas(string easText, string source)
    {
        var d = DocsLoader.LoadText(easText, null);
        var s = new DocSet { Source = source, HasAddresses = true, HasDataFiles = true };
        var rowOf = d.EasOrder.Select((a, i) => (a, i)).GroupBy(t => t.a).ToDictionary(g => g.Key, g => g.First().i + 1);
        foreach (var a in d.Symbols.Keys.Union(d.Descriptions.Keys).OrderBy(x => x, AddressOrder.Comparer))
            s.Addresses.Add(new(a, d.Symbols.GetValueOrDefault(a) ?? "", (d.Descriptions.GetValueOrDefault(a) ?? new()).ToList(), rowOf.GetValueOrDefault(a)));
        foreach (var kv in d.DataFileComments.OrderBy(k => k.Key)) s.DataFiles.Add(new(kv.Key, kv.Value, rowOf.GetValueOrDefault($"DFILE:{kv.Key:00000}")));
        if (d.EasOrder.Count == 0) s.Issues.Add(new(Severity.Error, 0, "no rows were read: this is not an RSLogix 500 .EAS file"));
        return s;
    }

    /// <summary>Page titles and rung descriptions of an RSLogix 500 .ERP export.</summary>
    public static DocSet FromErp(string erpText, string source)
    {
        var f = DocDatabase.Parse(DocDbKind.Erp, erpText);
        var s = new DocSet { Source = source, HasRungs = true };
        if (!f.Parsed || f.ErpAll.Count == 0 && erpText.Trim().Length > 0)
        {
            s.Issues.Add(new(Severity.Error, 0, f.Issues.FirstOrDefault() ?? "not in the documented .ERP form"));
            return s;
        }
        int row = 0;
        foreach (var rec in f.ErpAll)
        {
            row++;
            if (rec.RungRef is not { } rr) continue;
            s.Rungs.Add(new(rr.File, rr.Rung, rec.Title, rec.Description, row));
        }
        return s;
    }

    // ---------------- CSV writer ----------------

    static string Cell(string? v)
    {
        v ??= "";
        bool q = v.Length > 0 && (v.IndexOfAny(new[] { ',', '"', '\r', '\n', ';', '\t' }) >= 0 || v[0] == ' ' || v[^1] == ' ');
        return q ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    public static string[] Header(int descColumns)
    {
        var h = new List<string> { "Type", "File", "Rung", "Address", "Symbol" };
        for (int i = 1; i <= descColumns; i++) h.Add("Description " + i);
        h.Add("Rung Title"); h.Add("Rung Comment");
        return h.ToArray();
    }

    /// <summary>The CSV text (no byte order mark; <see cref="Encode"/> adds it). Lines end with CRLF.</summary>
    public static string Write(DocSet s)
    {
        int dc = Math.Max(BaseDescColumns, s.Addresses.Count == 0 ? 0 : s.Addresses.Max(a => a.Desc.Count));
        var sb = new StringBuilder();
        void Row(IEnumerable<string?> cells) => sb.Append(string.Join(",", cells.Select(Cell))).Append("\r\n");
        Row(Header(dc));
        foreach (var a in s.Addresses)
        {
            var cells = new List<string?> { "ADDRESS", "", "", a.Address, a.Symbol };
            for (int i = 0; i < dc; i++) cells.Add(i < a.Desc.Count ? a.Desc[i] : "");
            cells.Add(""); cells.Add("");
            Row(cells);
        }
        foreach (var r in s.Rungs.OrderBy(x => x.File).ThenBy(x => x.Rung))
        {
            var cells = new List<string?> { "RUNG", Inv(r.File), Inv(r.Rung), "", "" };
            for (int i = 0; i < dc; i++) cells.Add("");
            cells.Add(r.Title); cells.Add(r.Comment);
            Row(cells);
        }
        foreach (var d in s.DataFiles.OrderBy(x => x.File))
        {
            var cells = new List<string?> { "DATAFILE", Inv(d.File), "", "", d.Name };
            for (int i = 0; i < dc; i++) cells.Add("");
            cells.Add(""); cells.Add("");
            Row(cells);
        }
        return sb.ToString();
    }

    static string Inv(int n) => n.ToString(CultureInfo.InvariantCulture);

    public static byte[] Encode(string csv) => new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();

    /// <summary>Text of a CSV file: UTF-8 (with or without a byte order mark); a file that is not valid UTF-8 is read as Latin-1
    /// (what Excel's plain "CSV" save writes).</summary>
    public static string Decode(byte[] bytes)
    {
        int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try { return new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes, skip, bytes.Length - skip); }
    }

    // ---------------- CSV reader ----------------

    /// <summary>RFC 4180 records. The separator is taken from the header line: comma, semicolon or tab (Excel in some regions writes semicolons).</summary>
    public static List<List<string>> Records(string text)
    {
        char sep = ',';
        int eol = text.IndexOfAny(new[] { '\r', '\n' }); var first = eol < 0 ? text : text[..eol];
        if (!first.Contains(',') && first.Contains(';')) sep = ';';
        else if (!first.Contains(',') && first.Contains('\t')) sep = '\t';
        var all = new List<List<string>>(); var row = new List<string>(); var sb = new StringBuilder();
        bool q = false, any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; } else q = false; }
                else sb.Append(c);
            }
            else if (c == '"' && sb.Length == 0) { q = true; any = true; }
            else if (c == sep) { row.Add(sb.ToString()); sb.Clear(); any = true; }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                if (any || sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); all.Add(row); }
                else all.Add(new List<string>());    // a blank line still counts as a spreadsheet row
                row = new(); sb.Clear(); any = false;
            }
            else { sb.Append(c); any = true; }
        }
        if (any || sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); all.Add(row); }
        return all;
    }

    static readonly Regex DescCol = new(@"^description\s*(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static DocSet Parse(string text, string source)
    {
        var set = new DocSet { Source = source, HasAddresses = true, HasRungs = true, HasDataFiles = true };
        var recs = Records(text);
        int hi = recs.FindIndex(r => r.Any(c => c.Trim().Length > 0));
        if (hi < 0) { set.Issues.Add(new(Severity.Error, 0, "the file is empty")); return set; }
        var head = recs[hi].Select(h => h.Trim().TrimStart('\uFEFF')).ToList();
        int Col(params string[] names) => head.FindIndex(h => names.Any(n => h.Equals(n, StringComparison.OrdinalIgnoreCase)));
        int cType = Col("Type"), cFile = Col("File"), cRung = Col("Rung"), cAddr = Col("Address"), cSym = Col("Symbol"),
            cTitle = Col("Rung Title", "Title"), cCmt = Col("Rung Comment", "Comment");
        var descCols = head.Select((h, i) => (m: DescCol.Match(h), i)).Where(t => t.m.Success).OrderBy(t => int.Parse(t.m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
        if (cAddr < 0 && cFile < 0 && cType < 0)
        {
            set.Issues.Add(new(Severity.Error, hi + 1, "the header row has none of the Studio 500 documentation columns (Type, File, Rung, Address, Symbol, Description 1..5, Rung Title, Rung Comment)"));
            return set;
        }
        for (int i = 0; i < head.Count; i++)
        {
            var h = head[i];
            bool known = i == cType || i == cFile || i == cRung || i == cAddr || i == cSym || i == cTitle || i == cCmt || descCols.Any(d => d.i == i);
            if (!known && h.Length > 0) set.Issues.Add(new(Severity.Warning, hi + 1, $"column \"{h}\" is not a documentation column and is ignored"));
        }
        string Get(List<string> r, int c) => c >= 0 && c < r.Count ? r[c] : "";
        var seenAddr = new Dictionary<string, int>(StringComparer.Ordinal);
        var seenRung = new Dictionary<(int, int), int>();
        var seenDf = new Dictionary<int, int>();
        for (int ri = hi + 1; ri < recs.Count; ri++)
        {
            var r = recs[ri]; int row = ri + 1;
            if (r.All(c => c.Trim().Length == 0)) continue;
            var type = Get(r, cType).Trim().ToUpperInvariant();
            if (type.Length == 0) type = Get(r, cAddr).Trim().Length > 0 ? "ADDRESS" : Get(r, cFile).Trim().Length > 0 && Get(r, cRung).Trim().Length > 0 ? "RUNG" : "";
            if (type == "ADDRESS")
            {
                var addr = Get(r, cAddr).Trim().ToUpperInvariant();
                if (addr.Length == 0) { set.Issues.Add(new(Severity.Error, row, "ADDRESS row has no address")); continue; }
                if (seenAddr.TryGetValue(addr, out var prev)) { set.Issues.Add(new(Severity.Error, row, $"address {addr} is already in row {prev}; this row is skipped")); continue; }
                seenAddr[addr] = row;
                var dl = descCols.Select(d => Get(r, d.i)).ToList();
                while (dl.Count > 0 && dl[^1].Length == 0) dl.RemoveAt(dl.Count - 1);   // empty trailing cells are not description lines
                set.Addresses.Add(new(addr, Get(r, cSym), dl, row));
            }
            else if (type == "RUNG")
            {
                if (!int.TryParse(Get(r, cFile).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var f) || !int.TryParse(Get(r, cRung).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var rg))
                { set.Issues.Add(new(Severity.Error, row, "RUNG row needs a numeric File and Rung")); continue; }
                if (seenRung.TryGetValue((f, rg), out var prev)) { set.Issues.Add(new(Severity.Error, row, $"rung {f}:{rg} is already in row {prev}; this row is skipped")); continue; }
                seenRung[(f, rg)] = row;
                set.Rungs.Add(new(f, rg, Get(r, cTitle), Get(r, cCmt), row));
            }
            else if (type == "DATAFILE")
            {
                if (!int.TryParse(Get(r, cFile).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var f)) { set.Issues.Add(new(Severity.Error, row, "DATAFILE row needs a numeric File")); continue; }
                if (seenDf.TryGetValue(f, out var prev)) { set.Issues.Add(new(Severity.Error, row, $"data file {f} is already in row {prev}; this row is skipped")); continue; }
                seenDf[f] = row;
                set.DataFiles.Add(new(f, Get(r, cSym), row));
            }
            else set.Issues.Add(new(Severity.Error, row, $"Type \"{Get(r, cType)}\" is not ADDRESS, RUNG or DATAFILE; this row is skipped"));
        }
        return set;
    }
}

/// <summary>Compares a <see cref="DocSet"/> with a program and applies the differences. The compare changes nothing.</summary>
public static class DocImport
{
    static string NormNl(string? s) => (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
    static string NormText(string? s) => NormNl(s).Trim();

    static List<string> TrimLines(IEnumerable<string> lines)
    {
        var d = lines.Select(x => x.TrimEnd()).ToList();
        while (d.Count > 0 && d[^1].Length == 0) d.RemoveAt(d.Count - 1);
        return d;
    }

    static List<string> DropTrailingEmpty(IEnumerable<string> lines)
    {
        var d = lines.ToList();
        while (d.Count > 0 && d[^1].Length == 0) d.RemoveAt(d.Count - 1);
        return d;
    }

    public static string DescText(IReadOnlyList<string> d) => d.Count == 0 ? "(none)" : string.Join(" / ", d.Select(x => x.Length == 0 ? "-" : x));

    static string AddrText(string sym, IReadOnlyList<string> d) => $"symbol {(sym.Length == 0 ? "(none)" : sym)}; description {DescText(d)}";

    static string Short(string s) { var t = NormNl(s).Replace("\n", " | "); return t.Length <= 120 ? t : t[..117] + "..."; }

    static string RungText(string? title, string? cmt)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(title)) parts.Add("title \"" + Short(title!.Trim()) + "\"");
        if (!string.IsNullOrWhiteSpace(cmt)) parts.Add("comment \"" + Short(cmt!.Trim()) + "\"");
        return parts.Count == 0 ? "(none)" : string.Join("; ", parts);
    }

    public static DocPlan Plan(LadderProgram p, DocSet set, bool removeMissing)
    {
        var plan = new DocPlan();
        plan.Issues.AddRange(set.Issues);
        var shim = new LadderProgram(null, null, Array.Empty<ProgramFile>(), new Dictionary<string, DataFile>());

        // ---- addresses ----
        var cand = new List<(DocSet.AddressRow Row, string Sym, List<string> Desc, bool SymChanged, bool DescChanged, DocChangeKind Kind, string Before)>();
        var final = new Dictionary<string, string>(p.Docs.Symbols, StringComparer.Ordinal);
        foreach (var a in set.Addresses)
        {
            var exSym = p.Docs.Symbols.GetValueOrDefault(a.Address) ?? "";
            var exDesc = p.Docs.Descriptions.GetValueOrDefault(a.Address) ?? new List<string>();
            var rawSym = a.Symbol.Trim();
            var rawDesc = DropTrailingEmpty(a.Desc);
            bool symSame = rawSym == exSym, descSame = rawDesc.SequenceEqual(DropTrailingEmpty(exDesc), StringComparer.Ordinal);
            if (symSame && descSame) { plan.Unchanged++; continue; }
            var sym = symSame ? exSym : rawSym.ToUpperInvariant();
            var desc = descSame ? exDesc.ToList() : TrimLines(a.Desc);
            if (sym == exSym && desc.SequenceEqual(DropTrailingEmpty(exDesc), StringComparer.Ordinal)) { plan.Unchanged++; continue; }
            var kind = exSym.Length == 0 && exDesc.Count == 0 ? DocChangeKind.Added : sym.Length == 0 && desc.Count == 0 ? DocChangeKind.Removed : DocChangeKind.Changed;
            cand.Add((a, sym, desc, !symSame, !descSame, kind, AddrText(exSym, exDesc)));
            if (sym.Length == 0) final.Remove(a.Address); else final[a.Address] = sym;
        }
        shim.Docs.Symbols.Clear();
        foreach (var kv in final) shim.Docs.Symbols[kv.Key] = kv.Value;
        foreach (var c in cand)
        {
            var a = c.Row; var errs = new List<string>(); var warns = new List<string>();
            bool known = p.Docs.Symbols.ContainsKey(a.Address) || p.Docs.Descriptions.ContainsKey(a.Address);
            if (!known && !ValidAddress(a.Address)) errs.Add($"{a.Address} is not a data table address");
            if (c.SymChanged) foreach (var (sev, m) in AddressAssist.ValidateSymbol(shim, a.Address, c.Sym)) (sev == Severity.Error ? errs : warns).Add(m);
            if (c.DescChanged) foreach (var (sev, m) in AddressAssist.ValidateDescription(c.Desc)) (sev == Severity.Error ? errs : warns).Add(m);
            foreach (var e in errs) plan.Issues.Add(new(Severity.Error, a.Row, $"{a.Address}: {e}; row skipped"));
            foreach (var w in warns) plan.Issues.Add(new(Severity.Warning, a.Row, $"{a.Address}: {w}"));
            if (errs.Count > 0) continue;
            plan.Changes.Add(new(c.Kind, "Address", a.Address, c.Before, c.Kind == DocChangeKind.Removed ? "(removed)" : AddrText(c.Sym, c.Desc), Address: a.Address, Symbol: c.Sym, Desc: c.Desc));
        }
        if (set.HasAddresses && removeMissing)
        {
            var inSet = set.Addresses.Select(x => x.Address).ToHashSet(StringComparer.Ordinal);
            foreach (var a in p.Docs.Symbols.Keys.Union(p.Docs.Descriptions.Keys).Where(k => !inSet.Contains(k)).OrderBy(k => k, AddressOrder.Comparer))
                plan.Changes.Add(new(DocChangeKind.Removed, "Address", a, AddrText(p.Docs.Symbols.GetValueOrDefault(a) ?? "", p.Docs.Descriptions.GetValueOrDefault(a) ?? new()), "(removed: not in the file)", Address: a, Symbol: "", Desc: new()));
        }

        // ---- rungs ----
        var rungsInSet = new HashSet<(int, int)>();
        foreach (var r in set.Rungs)
        {
            rungsInSet.Add((r.File, r.Rung));
            var pf = p.FindFile(r.File);
            if (pf is null) { plan.Issues.Add(new(Severity.Error, r.Row, $"program file {r.File} does not exist; rung {r.File}:{r.Rung} skipped")); continue; }
            if (r.Rung < 0 || r.Rung >= pf.Rungs.Count) { plan.Issues.Add(new(Severity.Error, r.Row, $"rung {r.File}:{r.Rung} does not exist (file {r.File} has {pf.Rungs.Count} rungs); an import never adds rungs; row skipped")); continue; }
            var rung = pf.Rungs[r.Rung];
            var nt = NormText(r.Title); var nc = NormText(r.Comment);
            if (nt == NormText(rung.Title) && nc == NormText(rung.Comment)) { plan.Unchanged++; continue; }
            var errs = new List<string>();
            if (nt.Length > DocFieldLimits.PageTitleMax) errs.Add($"page title is {nt.Length} characters; RSLogix 500 allows {DocFieldLimits.PageTitleMax}");
            if (nc.Length > DocFieldLimits.RungCommentMaxChars) errs.Add($"rung comment is {nc.Length} characters; the cap is {DocFieldLimits.RungCommentMaxChars}");
            foreach (var e in errs) plan.Issues.Add(new(Severity.Error, r.Row, $"rung {r.File}:{r.Rung}: {e}; row skipped"));
            if (errs.Count > 0) continue;
            bool had = !string.IsNullOrWhiteSpace(rung.Title) || !string.IsNullOrWhiteSpace(rung.Comment);
            var kind = !had ? DocChangeKind.Added : nt.Length == 0 && nc.Length == 0 ? DocChangeKind.Removed : DocChangeKind.Changed;
            plan.Changes.Add(new(kind, "Rung", $"LAD {r.File} rung {r.Rung}", RungText(rung.Title, rung.Comment), kind == DocChangeKind.Removed ? "(removed)" : RungText(nt, nc),
                File: r.File, Rung: r.Rung, Title: nt.Length == 0 ? null : nt, Comment: nc.Length == 0 ? null : nc));
        }
        if (set.HasRungs && removeMissing)
            foreach (var pf in p.Files.OrderBy(x => x.Number))
                foreach (var rung in pf.Rungs.Where(x => (!string.IsNullOrWhiteSpace(x.Title) || !string.IsNullOrWhiteSpace(x.Comment)) && !rungsInSet.Contains((pf.Number, x.Number))))
                    plan.Changes.Add(new(DocChangeKind.Removed, "Rung", $"LAD {pf.Number} rung {rung.Number}", RungText(rung.Title, rung.Comment), "(removed: not in the file)", File: pf.Number, Rung: rung.Number, Title: null, Comment: null));

        // ---- data file names ----
        var dfInSet = new HashSet<int>();
        foreach (var d in set.DataFiles)
        {
            dfInSet.Add(d.File);
            var ex = p.Docs.DataFileComments.GetValueOrDefault(d.File) ?? "";
            var nm = d.Name.Trim();
            if (nm == ex) { plan.Unchanged++; continue; }
            if (!p.Data.Values.Any(x => x.FileNumber == d.File)) { plan.Issues.Add(new(Severity.Error, d.Row, $"data file {d.File} does not exist; row skipped")); continue; }
            if (nm.Length > 0 && DataFileProperties.CheckName(nm) is { } bad) { plan.Issues.Add(new(Severity.Error, d.Row, $"data file {d.File}: {bad}; row skipped")); continue; }
            plan.Changes.Add(new(ex.Length == 0 ? DocChangeKind.Added : nm.Length == 0 ? DocChangeKind.Removed : DocChangeKind.Changed, "DataFile", "Data file " + d.File,
                ex.Length == 0 ? "(no name)" : ex, nm.Length == 0 ? "(removed)" : nm, File: d.File, Name: nm));
        }
        if (set.HasDataFiles && removeMissing)
            foreach (var kv in p.Docs.DataFileComments.Where(k => !dfInSet.Contains(k.Key)).OrderBy(k => k.Key))
                plan.Changes.Add(new(DocChangeKind.Removed, "DataFile", "Data file " + kv.Key, kv.Value, "(removed: not in the file)", File: kv.Key, Name: ""));
        return plan;
    }

    static bool ValidAddress(string a)
    {
        if (Regex.IsMatch(a, @"^(PFILE:\d+|U:\d+)$")) return true;   // program file rows of an .EAS (seen on all 8 station programs)
        try { var o = SlcFormat.ParseOperand(a); return o.Kind == OperandKind.Address; }
        catch (Exception) { return false; }
    }

    /// <summary>Apply the plan to <paramref name="p"/>. Call inside LadderDocument.Edit so it is one undo step.</summary>
    public static void Apply(LadderProgram p, DocPlan plan)
    {
        var files = new HashSet<int>();
        foreach (var c in plan.Changes)
        {
            switch (c.Type)
            {
                case "Address":
                    if (string.IsNullOrEmpty(c.Symbol)) p.Docs.Symbols.Remove(c.Address!); else p.Docs.Symbols[c.Address!] = c.Symbol!;
                    if (c.Desc is null || c.Desc.Count == 0) p.Docs.Descriptions.Remove(c.Address!); else p.Docs.Descriptions[c.Address!] = c.Desc.ToList();
                    break;
                case "Rung":
                    var rung = p.File(c.File).Rungs[c.Rung];
                    rung.Title = c.Title; rung.Comment = c.Comment;
                    files.Add(c.File);
                    break;
                case "DataFile":
                    if (string.IsNullOrEmpty(c.Name)) p.Docs.DataFileComments.Remove(c.File); else p.Docs.DataFileComments[c.File] = c.Name!;
                    break;
            }
        }
        foreach (var f in files) LadderDocument.SyncComments(p, p.File(f));
    }

    /// <summary>Human readable preview of the plan (the preview window shows the same lines).</summary>
    public static string PreviewText(DocPlan plan)
    {
        var sb = new StringBuilder(plan.Summary).Append('\n');
        foreach (var c in plan.Changes)
            sb.Append(c.Kind).Append(": ").Append(c.Key).Append('\n').Append("  before: ").Append(c.Before).Append('\n').Append("  after:  ").Append(c.After).Append('\n');
        foreach (var i in plan.Issues) sb.Append(i).Append('\n');
        return sb.ToString();
    }
}

public static class DocExport
{
    /// <summary>An .ERP text built from the rungs' page titles and comments (RUNGffffff-rrrrrr records, sorted), for a program that
    /// was not opened with an .ERP. The record layout is the one DocDatabase reads from the exports. That RSLogix 500 accepts
    /// a file built this way has not been tested.</summary>
    public static string WriteErpFromRungs(LadderProgram p)
    {
        var sb = new StringBuilder();
        foreach (var f in p.Files.OrderBy(x => x.Number))
            foreach (var r in f.Rungs)
                if (!string.IsNullOrWhiteSpace(r.Title) || !string.IsNullOrWhiteSpace(r.Comment))
                    sb.Append(DocDatabase.ErpEncode($"RUNG{f.Number:000000}-{r.Number:000000}", r.Title?.Trim(), r.Comment?.Trim(), "\r\n")).Append("\r\n");
        return sb.ToString();
    }
}
