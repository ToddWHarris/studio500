// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix 500 "Documentation Database ASCII Export" sidecars in the RS500 format, other than the .EAS (DocsLoader):
//   .EIC instruction comments, .ERP page titles and rung descriptions, .ESG symbol groups, .NAM program file names.
//
// DOCUMENTED (cited):
//   - Getting Results Guide LG500-GR002J-EN-E (Sept 2018), Chapter 6 "Export database", "Example text files"
//     (pp. 47-48): each field in a line is enclosed in quotation marks and separated by a comma.
//       .EIC  "B3/0","XIC","ins comment","","","",""       1 address (39), 2 instruction type (3), 3-7 comment lines 1-5 (20 each)
//       .ERP  "RUNG000002-000002","page title","rung comment\"   1 data table address or rung identifier (39),
//                                                               2 page title (help 199387/208599/209167: 80 ASCII
//                                                               characters; GR002J field 2 length is "--"),
//                                                               3 rung description (help 208599/209167: up to 64K
//                                                               characters, a different limit than the other fields.
//                                                               GR002J field 3 says 20; that is not the editor or
// import limit: the owner's 25 Nov 2026 Overwrite import kept
//                                                               a 30-character rung comment in full)
//       .ESG  "GROUP_NAME","description"                  1 symbol group name (20), 2 symbol group description (80)
//   - RSLogix 500 help (RSLX500, v12.00.00): 209968 "Documentation Database ASCII Export dialog box properties" (the five
//     check boxes: EAS, EIC, ERP, ESG, NAM); 199713 "Valid project-file extensions" (.NAM "Subroutine names (not
//     descriptions)"); 199631 "ASCII delimited format"; 208599 "Add New Rung/Page Title Record dialog box properties"
//     (attached to File:Rung or an output address; page title up to 80 characters).
//
// LEARNED FROM REAL RSLOGIX EXPORTS (eas-20261125, 8 stations; not in the help):
//   - Line ending CRLF, file ends with CRLF. A quote inside a field is doubled ("" , .ERP a station and the .EAS).
//   - .ERP rung identifier is RUNG + program file number (6 digits) + "-" + rung number (6 digits, numbered from 0 like
//     the .SLC "% Rung: n %"). Other identifiers are output addresses in the padded form B0003:069/02 (the .SLC's
//     ATTACHED TO:OUTPUT blocks). Address records come first, then rung records by file and rung.
//   - .ERP description line breaks are written as a backslash before the CRLF; a description line longer than 80
//     characters continues on the next line after a plain CRLF (one case: a station LAD 2 rung 0). A one-line
//     description has no backslash (the guide's example ends in one; the real files do not).
//   - .NAM is binary: one 11-byte record per program file number from 0, the name in Latin-1 padded with NUL bytes
//     (names up to 10 characters), the same names as the .SLC PROJECT list.
//   - .EIC and .ESG were 0 bytes at every station (no instruction comments, no symbol groups).
// A file is "Parsed" only when it has this form and the writer gives back the same bytes; otherwise it is kept raw.
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public enum DocDbKind { Eic, Erp, Esg, Nam }

/// <summary>One .ERP record: identifier, page title, rung description (line breaks as \n), and its exact text.</summary>
public sealed partial record ErpRecord(string Id, string Title, string Description, string Raw)
{
    [GeneratedRegex(@"^RUNG(\d{6})-(\d{6})$")] private static partial Regex RungIdRx();
    public (int File, int Rung)? RungRef => RungIdRx().Match(Id) is { Success: true } m
        ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : null;
}

/// <summary>One documentation database sidecar: its records when the file has the known form, else raw only.</summary>
public sealed class DocDbFile
{
    public DocDbKind Kind { get; init; }
    /// <summary>True when the file has the known form and the writer reproduces it exactly.</summary>
    public bool Parsed { get; set; }
    /// <summary>.EIC / .ESG records in file order (fields as text, quotes undoubled).</summary>
    public List<string[]> Rows { get; } = new();
    /// <summary>.ERP: output address records (file order) and rung records with no rung at that position.</summary>
    public List<ErpRecord> ErpAddress { get; } = new();
    public List<ErpRecord> ErpOrphans { get; } = new();
    /// <summary>.ERP: all records in file order (read-only view).</summary>
    public List<ErpRecord> ErpAll { get; } = new();
    /// <summary>.NAM: names by program file number.</summary>
    public List<string> NamNames { get; } = new();
    public string LineEnding { get; set; } = "\r\n";
    public bool TrailingNewline { get; set; } = true;
    public List<string> Issues { get; } = new();

    public DocDbFile Clone()
    {
        var c = new DocDbFile { Kind = Kind, Parsed = Parsed, LineEnding = LineEnding, TrailingNewline = TrailingNewline };
        c.Rows.AddRange(Rows.Select(r => r.ToArray()));
        c.ErpAddress.AddRange(ErpAddress); c.ErpOrphans.AddRange(ErpOrphans); c.ErpAll.AddRange(ErpAll);
        c.NamNames.AddRange(NamNames); c.Issues.AddRange(Issues);
        return c;
    }
}

public static class DocDatabase
{
    public static readonly DocDbKind[] All = [DocDbKind.Eic, DocDbKind.Erp, DocDbKind.Esg, DocDbKind.Nam];
    public const int NamRecord = 11, ErpWrap = 80;

    public static string Extension(DocDbKind k) => k switch
    {
        DocDbKind.Eic => ".EIC",
        DocDbKind.Erp => ".ERP",
        DocDbKind.Esg => ".ESG",
        _ => ".NAM",
    };

    /// <summary>Documented field count (GR002J pp. 47-48), or null for .NAM (binary records).</summary>
    public static int? FieldCount(DocDbKind k) => k switch
    {
        DocDbKind.Eic => 7,
        DocDbKind.Erp => 3,
        DocDbKind.Esg => 2,
        _ => null,
    };

    static int?[] MaxLen(DocDbKind k) => k switch
    {
        DocDbKind.Eic => [39, 3, 20, 20, 20, 20, 20],
        DocDbKind.Esg => [20, 80],
        _ => [],
    };

    static string Q(string s) => s.Replace("\"", "\"\"");

    /// <summary>Split quoted, comma separated records. Returns null when the text is not in that form. Each record:
    /// its fields (quotes undoubled, line breaks inside a field kept) and its exact text.</summary>
    static List<(List<string> Fields, string Raw)>? Scan(string t, string le, out bool trailing)
    {
        var o = new List<(List<string>, string)>();
        trailing = true;
        int i = 0;
        while (i < t.Length)
        {
            int start = i;
            var fields = new List<string>();
            while (true)
            {
                if (i >= t.Length || t[i] != '"') return null;
                i++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= t.Length) return null;
                    if (t[i] == '"') { if (i + 1 < t.Length && t[i + 1] == '"') { sb.Append('"'); i += 2; continue; } i++; break; }
                    sb.Append(t[i++]);
                }
                fields.Add(sb.ToString());
                if (i < t.Length && t[i] == ',') { i++; continue; }
                break;
            }
            var raw = t[start..i];
            if (i == t.Length) { trailing = false; o.Add((fields, raw)); break; }
            if (string.CompareOrdinal(t, i, le, 0, le.Length) != 0) return null;
            i += le.Length;
            o.Add((fields, raw));
        }
        return o;
    }

    /// <summary>.ERP description field as written to text (backslash line breaks, 80-character continuation).</summary>
    public static string ErpEncodeDescription(string? desc, string le = "\r\n")
    {
        if (string.IsNullOrEmpty(desc)) return "";
        var lines = desc.Replace("\r\n", "\n").Split('\n').Select(l =>
        {
            var parts = new List<string>();
            for (int k = 0; k < l.Length; k += ErpWrap) parts.Add(l.Substring(k, Math.Min(ErpWrap, l.Length - k)));
            return string.Join(le, parts.Count == 0 ? [""] : parts);
        });
        return Q(string.Join("\\" + le, lines));
    }

    static string ErpDecodeDescription(string field, string le) =>
        field.Replace("\\" + le, "\n").Replace(le, "");

    /// <summary>One .ERP record as text (without the line end).</summary>
    public static string ErpEncode(string id, string? title, string? desc, string le = "\r\n") =>
        "\"" + Q(id) + "\",\"" + Q(title ?? "") + "\",\"" + ErpEncodeDescription(desc, le) + "\"";

    /// <summary>Read a sidecar's text (Latin-1). Never throws on unexpected content: such a file is kept raw.</summary>
    public static DocDbFile Parse(DocDbKind kind, string text)
    {
        var f = new DocDbFile { Kind = kind };
        f.LineEnding = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : text.Contains('\n') && kind != DocDbKind.Nam ? "\n" : "\r\n";
        f.TrailingNewline = true;
        if (kind == DocDbKind.Nam) { ParseNam(f, text); return f; }
        int n = FieldCount(kind)!.Value;
        var recs = Scan(text, f.LineEnding, out var trailing);
        f.TrailingNewline = trailing;
        if (recs is null)
        {
            f.Issues.Add("not in the known form (every field in quotes, comma separated, quotes inside a field doubled); file kept byte for byte, records not read");
            return f;
        }
        int ln = 0;
        foreach (var (fields, raw) in recs)
        {
            ln++;
            if (fields.Count != n)
            {
                f.Issues.Add($"record {ln} has {fields.Count} fields, the documented {Extension(kind)} layout has {n}; file kept byte for byte, records not read");
                f.Rows.Clear(); f.ErpAll.Clear(); f.ErpAddress.Clear();
                return f;
            }
            if (kind == DocDbKind.Erp)
            {
                var rec = new ErpRecord(fields[0], fields[1], ErpDecodeDescription(fields[2], f.LineEnding), raw);
                f.ErpAll.Add(rec);
                if (rec.RungRef is null) f.ErpAddress.Add(rec);
            }
            else
            {
                if (fields.Any(x => x.Contains('\n') || x.Contains('\r')))
                {
                    f.Issues.Add($"record {ln} has a line break inside a field; file kept byte for byte, records not read");
                    f.Rows.Clear(); return f;
                }
                f.Rows.Add(fields.ToArray());
            }
        }
        if (kind != DocDbKind.Erp && WriteRows(f) != text)
        {
            f.Issues.Add("rewriting would not give the same bytes; file kept byte for byte, records not read");
            f.Rows.Clear(); return f;
        }
        f.Parsed = true;
        return f;
    }

    static void ParseNam(DocDbFile f, string text)
    {
        if (text.Length % NamRecord != 0)
        {
            f.Issues.Add($"length {text.Length} is not a whole number of {NamRecord}-byte name records (form learned from RSLogix 500 exports); kept byte for byte");
            return;
        }
        for (int i = 0; i < text.Length; i += NamRecord)
        {
            var rec = text.Substring(i, NamRecord);
            int z = rec.IndexOf('\0');
            var name = z < 0 ? rec : rec[..z];
            if (z < 0 || rec[z..].Any(c => c != '\0') || name.Any(c => c < ' '))
            {
                f.Issues.Add($"record {i / NamRecord} is not a NUL-padded name; kept byte for byte");
                f.NamNames.Clear(); return;
            }
            f.NamNames.Add(name);
        }
        f.Parsed = WriteNam(f.NamNames) == text;
        if (!f.Parsed) { f.Issues.Add("rewriting would not give the same bytes; kept byte for byte"); f.NamNames.Clear(); }
    }

    static string? WriteNam(IReadOnlyList<string> names)
    {
        var sb = new StringBuilder();
        foreach (var n in names)
        {
            if (n.Length >= NamRecord || n.Contains('\0')) return null;
            sb.Append(n).Append('\0', NamRecord - n.Length);
        }
        return sb.ToString();
    }

    /// <summary>.EIC / .ESG records: each field in quotation marks, separated by commas (GR002J p. 47); quotes doubled,
    /// CRLF line ends (both as in the real .EAS and .ERP).</summary>
    public static string WriteRecords(DocDbFile f) => WriteRows(f);

    static string WriteRows(DocDbFile f)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < f.Rows.Count; i++)
        {
            if (i > 0) sb.Append(f.LineEnding);
            sb.Append('"').Append(string.Join("\",\"", f.Rows[i].Select(Q))).Append('"');
        }
        if (f.Rows.Count > 0 && f.TrailingNewline) sb.Append(f.LineEnding);
        return sb.ToString();
    }

    /// <summary>Text the program's documentation gives for a sidecar now, or null when nothing is generated (raw only,
    /// or no records). Compared with the text at load: when equal, the imported bytes are written.</summary>
    public static string? Generate(LadderProgram p, DocDbKind k)
    {
        if (!p.Docs.Database.TryGetValue(k, out var f) || !f.Parsed) return null;
        return k switch
        {
            DocDbKind.Eic or DocDbKind.Esg => f.Rows.Count > 0 ? WriteRows(f) : null,
            DocDbKind.Erp => WriteErp(p, f),
            _ => WriteNam(NamFromProgram(p, f)),
        };
    }

    static List<string> NamFromProgram(LadderProgram p, DocDbFile f)
    {
        var names = f.NamNames.ToList();
        foreach (var file in p.Files)
        {
            while (names.Count <= file.Number) names.Add("");
            names[file.Number] = ProgramFileProperties.Name(p, file.Number) ?? "";
        }
        return names;
    }

    /// <summary>Attach the .ERP rung records to the rung at File:Rung (help 208599: the attachment follows the rung).</summary>
    public static void AttachErp(LadderProgram p)
    {
        if (!p.Docs.Database.TryGetValue(DocDbKind.Erp, out var f) || !f.Parsed) return;
        f.ErpOrphans.Clear();
        foreach (var file in p.Files) foreach (var r in file.Rungs) r.Erp = null;
        foreach (var rec in f.ErpAll)
        {
            if (rec.RungRef is not { } rr) continue;
            var rung = p.FindFile(rr.File)?.Rungs.FirstOrDefault(r => r.Number == rr.Rung);
            if (rung is null || rung.Erp is not null) f.ErpOrphans.Add(rec); else rung.Erp = rec;
        }
    }

    static string Norm(string? s) => string.Join("\n", (s ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.Trim())).Trim();

    /// <summary>Rungs whose .ERP record text differs from the .SLC's embedded block (expected none).</summary>
    public static List<string> ErpVersusSlc(LadderProgram p)
    {
        var o = new List<string>();
        foreach (var file in p.Files)
            foreach (var r in file.Rungs)
            {
                if (r.Erp is { } e && (Norm(e.Title) != Norm(r.Title) || Norm(e.Description) != Norm(r.Comment)))
                    o.Add($"LAD {file.Number} rung {r.Number}");
                else if (r.Erp is null && r.SlcHadRungBlock) o.Add($"LAD {file.Number} rung {r.Number} (block, no .ERP record)");
            }
        return o;
    }

    /// <summary>.ERP from the program: address records as imported, then one record per rung that has one, in file and
    /// rung order, numbered by the rung's position now; unchanged records keep their exact text (only the identifier is
    /// renumbered), a changed rung title or description is written from the rung.</summary>
    static string WriteErp(LadderProgram p, DocDbFile f)
    {
        var le = f.LineEnding;
        var recs = new List<string>();
        recs.AddRange(f.ErpAddress.Select(a => a.Raw));
        foreach (var file in p.Files.OrderBy(x => x.Number))
            foreach (var r in file.Rungs)
            {
                var id = $"RUNG{file.Number:000000}-{r.Number:000000}";
                bool text = !string.IsNullOrWhiteSpace(r.Title) || !string.IsNullOrWhiteSpace(r.Comment);
                if (r.Erp is { } e && !r.CommentChanged) recs.Add("\"" + id + "\"" + e.Raw[(Q(e.Id).Length + 2)..]);
                else if ((r.Erp is not null || r.CommentChanged) && text) recs.Add(ErpEncode(id, r.Title, r.Comment, le));
            }
        recs.AddRange(f.ErpOrphans.Select(o => o.Raw));
        var s = string.Join(le, recs);
        return recs.Count > 0 && f.TrailingNewline ? s + le : s;
    }

    static string Check(DocDbKind k, string[] fields)
    {
        var max = MaxLen(k);
        for (int i = 0; i < fields.Length; i++)
        {
            var v = fields[i];
            if (v.Contains('\r') || v.Contains('\n')) return $"field {i + 1} has a line break; not allowed in this file";
            if (i < max.Length && max[i] is int m && v.Length > m) return $"field {i + 1} is {v.Length} characters; the documented maximum is {m}";
        }
        return "";
    }

    static DocDbFile Editable(Documentation d, DocDbKind k)
    {
        if (!d.Database.TryGetValue(k, out var f)) d.Database[k] = f = new DocDbFile { Kind = k, Parsed = true };
        if (!f.Parsed) throw new InvalidOperationException($"The imported {Extension(k)} file is not in the known form ({string.Join("; ", f.Issues)}); it is kept as imported and cannot be edited in Logic.");
        return f;
    }

    /// <summary>Set, replace or (all lines empty) remove the instruction comment for address + instruction type
    /// (.EIC record: address, instruction type, five comment lines; GR002J p. 48).</summary>
    public static void SetInstructionComment(LadderProgram p, string address, string instructionType, IReadOnlyList<string>? lines)
    {
        if ((lines?.Count ?? 0) > 5) throw new InvalidOperationException("An instruction comment has at most five lines (GR002J p. 48).");
        var f = Editable(p.Docs, DocDbKind.Eic);
        var l = (lines ?? Array.Empty<string>()).Select(x => x.TrimEnd()).ToList();
        while (l.Count < 5) l.Add("");
        var row = new[] { address.Trim(), instructionType.Trim().ToUpperInvariant() }.Concat(l).ToArray();
        if (row[0].Length == 0 || row[1].Length == 0) throw new InvalidOperationException("An instruction comment needs an address and an instruction type.");
        if (Check(DocDbKind.Eic, row) is { Length: > 0 } e) throw new InvalidOperationException(".EIC: " + e);
        int i = f.Rows.FindIndex(r => r[0] == row[0] && r[1].Equals(row[1], StringComparison.OrdinalIgnoreCase));
        if (l.All(x => x.Length == 0)) { if (i >= 0) f.Rows.RemoveAt(i); return; }
        if (i >= 0) f.Rows[i] = row; else f.Rows.Add(row);
    }

    /// <summary>Set, replace or (description null) remove a symbol group (.ESG record: name, description; GR002J p. 48).</summary>
    public static void SetSymbolGroup(LadderProgram p, string name, string? description)
    {
        var f = Editable(p.Docs, DocDbKind.Esg);
        var row = new[] { name.Trim(), (description ?? "").TrimEnd() };
        if (row[0].Length == 0) throw new InvalidOperationException("A symbol group needs a name.");
        if (Check(DocDbKind.Esg, row) is { Length: > 0 } e) throw new InvalidOperationException(".ESG: " + e);
        int i = f.Rows.FindIndex(r => r[0] == row[0]);
        if (description is null) { if (i >= 0) f.Rows.RemoveAt(i); return; }
        if (i >= 0) f.Rows[i] = row; else f.Rows.Add(row);
    }

    public static IEnumerable<(string Address, string Type, string[] Lines)> InstructionComments(Documentation d) =>
        d.Database.TryGetValue(DocDbKind.Eic, out var f) ? f.Rows.Select(r => (r[0], r[1], r[2..])) : [];

    public static IEnumerable<(string Name, string Description)> SymbolGroups(Documentation d) =>
        d.Database.TryGetValue(DocDbKind.Esg, out var f) ? f.Rows.Select(r => (r[0], r[1])) : [];

    public static IEnumerable<ErpRecord> PageTitlesAndRungDescriptions(Documentation d) =>
        d.Database.TryGetValue(DocDbKind.Erp, out var f) ? f.ErpAll : [];
}
