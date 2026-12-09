// Copyright (c) Bartlow Enterprises. All rights reserved.
// Documentation sidecars, not part of the processor image: the .EAS export (CSV) and the
// RUNGS.txt rung list. Port of ladder-viewer/docs_loader.py, plus a RUNGS.txt writer.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public static partial class DocsLoader
{
    [GeneratedRegex(@"^LAD (\d+) (\S+)")] private static partial Regex LadRx();
    [GeneratedRegex(@"^Rung (\d+): (.*)")] private static partial Regex RungRx();

    /// <summary>
    /// Find .EAS and RUNGS.txt next to an .SLC: same base name, or a base name that is a prefix of it
    /// (so BENCH_R0.EAS and BENCH_R0_RUNGS.txt sit next to BENCH_R0_ML1100.SLC). Same rule the
    /// WinForms editor used; case-insensitive so Linux and Windows match the same files.
    /// </summary>
    public static (string? Eas, string? Rungs) FindSidecars(string slcPath)
    {
        var (eas, rungs, _) = FindAll(slcPath);
        return (eas, rungs);
    }

    /// <summary>The RSLogix 500 documentation database ASCII export files beside an .SLC (.EIC, .ERP, .ESG, .NAM; the
    /// .EAS is FindSidecars). Same rule as the .EAS: same base name, or a base name that is a prefix of the .SLC base
    /// name (station prefix such as a station), the longest match wins; extension in either case.</summary>
    public static Dictionary<DocDbKind, string> FindDatabaseFiles(string slcPath) => FindAll(slcPath).Db;

    static (string? Eas, string? Rungs, Dictionary<DocDbKind, string> Db) FindAll(string slcPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(slcPath))!;
        var b = Path.GetFileNameWithoutExtension(slcPath);
        IEnumerable<(string f, string k)> Matches(Func<string, string?> baseOf) =>
            Directory.EnumerateFiles(dir)
                .Select(f => (f, k: baseOf(f)))
                .Where(x => x.k is not null && b.StartsWith(x.k, StringComparison.OrdinalIgnoreCase))
                .Select(x => (x.f, x.k!))
                .OrderByDescending(x => x.Item2.Length);
        string? eas = Matches(f =>
            Path.GetExtension(f).Equals(".EAS", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(f) : null).Select(x => x.f).FirstOrDefault();
        string? rungs = Matches(f =>
        {
            if (!Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase)) return null;
            var name = Path.GetFileNameWithoutExtension(f);
            return name.EndsWith("_RUNGS", StringComparison.OrdinalIgnoreCase) ? name[..^"_RUNGS".Length] : null;
        }).Select(x => x.f).FirstOrDefault();
        var db = new Dictionary<DocDbKind, string>();
        foreach (var k in DocDatabase.All)
        {
            var ext = DocDatabase.Extension(k);
            var hit = Matches(f => Path.GetExtension(f).Equals(ext, StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(f) : null).Select(x => x.f).FirstOrDefault();
            if (hit is not null) db[k] = hit;
        }
        return (eas, rungs, db);
    }

    public static Documentation Load(string? easPath, string? rungsTxtPath, Documentation? docs = null)
        => LoadText(easPath is null ? null : File.ReadAllText(easPath, Encoding.Latin1),
                    rungsTxtPath is null ? null : File.ReadAllText(rungsTxtPath, Encoding.Latin1), docs);

    /// <summary>Same as Load, from the file text (Latin-1) instead of a path. Used by the .s5l project, whose
    /// sidecars live inside the project file.</summary>
    public static Documentation LoadText(string? easText, string? rungsText, Documentation? docs = null)
    {
        var d = docs ?? new Documentation();
        if (easText is not null)
        {
            foreach (var line in Lines(easText))
            {
                var r = SplitCsv(line);
                if (r.Count == 0 || (r.Count == 1 && r[0].Length == 0)) continue;
                var addr = r[0];
                if (!d.EasFields.ContainsKey(addr)) d.EasOrder.Add(addr);
                d.EasFields[addr] = r;
                if (addr.StartsWith("DFILE:", StringComparison.Ordinal))
                {
                    if (int.TryParse(addr[6..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && r.Count > 3 && r[3].Length > 0)
                        d.DataFileComments[n] = r[3];
                    continue;
                }
                if (r.Count > 2 && r[2].Length > 0) d.Symbols[addr] = r[2];
                // Description lines by position (an empty line between two lines is kept, as RSLogix 500 exports it:
                // a station I:0/15); empty lines after the last one are dropped.
                var desc = r.Skip(3).Take(5).ToList();
                while (desc.Count > 0 && desc[^1].Length == 0) desc.RemoveAt(desc.Count - 1);
                if (desc.Count > 0) d.Descriptions[addr] = desc;
            }
        }
        if (rungsText is not null)
        {
            int? cur = null;
            foreach (var ln in Lines(rungsText))
            {
                var m = LadRx().Match(ln);
                if (m.Success)
                {
                    cur = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    d.FileNames.TryAdd(cur.Value, m.Groups[2].Value); continue;
                }
                m = RungRx().Match(ln);
                if (m.Success && cur is not null)
                    d.RungComments[(cur.Value, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))] = m.Groups[2].Value.Trim();
            }
        }
        return d;
    }

    /// <summary>Lines as File.ReadAllLines splits them (CR, LF or CRLF; no trailing empty line).</summary>
    static IEnumerable<string> Lines(string text)
    {
        using var r = new StringReader(text);
        string? l;
        while ((l = r.ReadLine()) is not null) yield return l;
    }

    /// <summary>Minimal RFC 4180 style split (quoted fields, doubled quotes).</summary>
    public static List<string> SplitCsv(string line)
    {
        var o = new List<string>(); var sb = new StringBuilder(); bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; }
                else sb.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { o.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        o.Add(sb.ToString());
        return o;
    }

    /// <summary>Write an .EAS sidecar (address, symbol, five description lines) in the 13-column layout of
    /// BENCH_R0.EAS, which Load reads back. Columns other than address, symbol and description copy the
    /// values seen in every BENCH_R0.EAS row ("0" in columns 2, 9 and 12, empty elsewhere).</summary>
    public static string WriteEas(LadderProgram p)
    {
        const string NL = "\r\n";
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder();
        var addrKeys = p.Docs.Symbols.Keys.Union(p.Docs.Descriptions.Keys).ToList();
        // Imported row order first (RSLogix 500 order, DFILE and PFILE rows where they were), then new rows.
        var keys = new List<string>();
        var seen = new HashSet<string>();
        foreach (var k in p.Docs.EasOrder)
        {
            if (k.StartsWith("DFILE:", StringComparison.Ordinal)) { keys.Add(k); seen.Add(k); continue; }
            var was = p.Docs.EasFields.GetValueOrDefault(k);
            bool wasEmpty = was is not null && (was.Count < 3 || was[2].Length == 0) && was.Skip(3).Take(5).All(x => x.Length == 0);
            if (addrKeys.Contains(k) || wasEmpty) { keys.Add(k); seen.Add(k); }
        }
        keys.AddRange(addrKeys.Where(k => !seen.Contains(k)));
        foreach (var kv in p.Docs.DataFileComments.OrderBy(k => k.Key))
            if (!seen.Contains($"DFILE:{kv.Key:00000}") && !p.Docs.EasOrder.Any(k => k.StartsWith("DFILE:", StringComparison.Ordinal) && int.TryParse(k[6..], out var n) && n == kv.Key))
                keys.Add($"DFILE:{kv.Key:00000}");
        foreach (var a in keys)
        {
            if (a.StartsWith("DFILE:", StringComparison.Ordinal))
            {
                if (!int.TryParse(a[6..], NumberStyles.None, CultureInfo.InvariantCulture, out var dn) || !p.Docs.DataFileComments.TryGetValue(dn, out var dc)) continue;
                var drow = p.Docs.EasFields.TryGetValue(a, out var dw) && dw.Count >= 4 ? dw.ToList()
                    : new List<string> { a, "0", "", "", "", "", "", "", "0", "", "", "0", "" };
                drow[3] = dc;
                sb.Append(string.Join(",", drow.Select(Q))).Append(NL);
                continue;
            }
            p.Docs.Symbols.TryGetValue(a, out var sym);
            p.Docs.Descriptions.TryGetValue(a, out var desc);
            var d = (desc ?? new List<string>()).Take(5).ToList(); while (d.Count < 5) d.Add("");
            var row = new List<string> { a, "0", sym ?? "" }; row.AddRange(d); row.AddRange(new[] { "0", "", "", "0", "" });
            // A row read from an .EAS keeps its other fields (scope, device code and descriptions, xref flag, group).
            if (p.Docs.EasFields.TryGetValue(a, out var was) && was.Count >= 8)
            {
                row = was.ToList();
                row[0] = a; row[2] = sym ?? "";
                for (int i = 0; i < 5; i++) row[3 + i] = d[i];
            }
            sb.Append(string.Join(",", row.Select(Q))).Append(NL);
        }
        return sb.ToString();
    }

    /// <summary>Write a RUNGS.txt style sidecar (same layout as BENCH_R0_RUNGS.txt): rung comments plus the
    /// typed rung text for the ASCII editor fallback. Comments are kept to one line.</summary>
    public static string WriteRungsTxt(LadderProgram p, string title)
    {
        const string NL = "\r\n";
        var sb = new StringBuilder(title).Append(NL);
        foreach (var f in p.Files)
        {
            sb.Append(NL).Append("LAD ").Append(f.Number).Append(' ').Append(f.Name ?? $"FILE{f.Number}").Append(NL);
            foreach (var r in f.Rungs)
            {
                var c = (r.Comment ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                sb.Append("Rung ").Append(r.Number).Append(": ").Append(c).Append(NL);
                sb.Append("  Type: ").Append(string.Join(" ", Canon.Tokens(r.Elements, p, "?"))).Append(NL);
            }
        }
        return sb.ToString();
    }
}
