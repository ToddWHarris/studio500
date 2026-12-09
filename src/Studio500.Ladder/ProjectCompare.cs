// Copyright (c) Bartlow Enterprises. All rights reserved.
// Tools > Compare (Studio 500 Logic, 5 Dec 2026). Read-only: compares two LadderPrograms and never writes either one.
//
// What RSLogix 500 does (cited): Tools > Compare opens a Compare Projects window with a base project and a compare
// project (help 199331); Compare Options choose processor information, common files, "show other files" (base only,
// compare only, type mismatch) and "Show Only Differences In Project Tree" (help 199584, 215234); the Compare Results
// view is a project tree with a red X on every file that has differences (help 199331, 204000); double-clicking a ladder
// file shows both ladder files side by side, rungs coded by a letter ("d" deleted, "md" modified in the example, help
// 204000) with a drop-down for "all rungs" or "only rungs with differences" (help 199590); data tables show a size
// mismatch or "Base project only" and the words that differ (help 204000, 199587); nothing is editable in the compare
// views (help 199590, 199587). A project in a processor is compared after an Upload (help 199331).
//
// Studio 500 choices that are NOT cited from RSLogix 500 (our design, unverified against the real dialog):
//   - Rung letter codes i (inserted), d (deleted), m (modified), c (comment or title only). Only "d" and "md" appear
//     in the RSLogix help example; the other letters here are ours.
//   - Rungs are aligned by a longest-common-subsequence of the rung logic text, so a rung moved to another place shows
//     as one deleted and one inserted rung (RSLogix 500 also calls out "moved" rungs; the rule it uses is not documented).
//   - Timer and counter preset and accumulated values are data table values, so they are compared in the data table, not
//     as part of the rung (a TON with a different preset shows as an N/T data difference, the rung stays "same").
//   - Symbols, descriptions, data file comments and program file names are compared too (RSLogix compares ladder and
//     data files, processor information, I/O and channel configuration, function files and forces). Added 5 Dec 2026
//     (compare-gaps-20261205): data values per element and per field (PRE, ACC, bits ...), I/O configuration per slot, a longer
//     processor list, and the offline force table. A part is compared only when BOTH sides carry it; otherwise the result says
//     which side does not. Channel configuration and function files are still not compared.
//   - What each source carries (compare-gaps round 2, 5 Dec 2026; every field read from a real file, see docs/compare-gaps-20261205.md):
//     a .s5l (program kept as RSLogix .SLC text) carries data values, the SLOT lines and the FORCE sections. An upload folder
//     carries data values (what the processor held when it was uploaded), the processor name (SYS 0) and the slot 0 force files
//     (A1 and A2, ON and OFF words); it carries no I/O configuration Logic can read (no sample has an expansion card). A read-only
//     .RSS carries ladder, documentation, the processor name, the I/O slots (scan words always; G_FILE and card code on the newest
//     file versions; card names only for three codes seen in samples) and the unforced force table; no data values, no processor
//     type, and a forced value is not read. Every part not read says why, and is "not compared", never "equal".
//   - A read-only .RSS has no data values (RssImport reads ladder and documentation only), so its data tables are
//     reported as "not compared" instead of as differences.
using System.Globalization;
using System.Text;

namespace Studio500.Ladder;

public enum RungChange { Same, Modified, Inserted, Deleted, CommentOnly }

public enum FileStatus { Same, Different, LeftOnly, RightOnly }

/// <summary>One rung pair. Left is the base project, right the compare project (RSLogix 500 "Project 1" and "Project 2").</summary>
public sealed record RungDiff(RungChange Change, int? LeftRung, int? RightRung, string LeftText, string RightText,
                              string? LeftComment, string? RightComment, int NearLeft = -1, int NearRight = -1)
{
    /// <summary>Rung index in the base project to show for this row: its own rung, or (inserted rung) the base rung that follows the gap.</summary>
    public int LeftTarget => LeftRung ?? Math.Max(0, NearLeft);
    /// <summary>Same for the compare project.</summary>
    public int RightTarget => RightRung ?? Math.Max(0, NearRight);
    /// <summary>Letter code: d deleted (RSLogix 500 help 204000), i inserted, m modified, c comment only (the last three are our design).</summary>
    public string Code => Change switch { RungChange.Deleted => "d", RungChange.Inserted => "i", RungChange.Modified => "m", RungChange.CommentOnly => "c", _ => "" };
}

public sealed record FileDiff(int Number, string? LeftName, string? RightName, FileStatus Status, int LeftRungCount, int RightRungCount,
                              IReadOnlyList<RungDiff> Rungs)
{
    public IEnumerable<RungDiff> Differences => Rungs.Where(r => r.Change != RungChange.Same);
    public int DifferenceCount => Rungs.Count(r => r.Change != RungChange.Same);
    public string Label => "LAD " + Number + (string.IsNullOrWhiteSpace(LeftName ?? RightName) ? "" : " " + (LeftName ?? RightName));
}

public enum DataStatus { Same, Different, SizeMismatch, TypeMismatch, LeftOnly, RightOnly }

/// <summary>One data table element whose words differ (or that exists on one side only). Address is built from the file and element index only.</summary>
public sealed record ElementDiff(string Address, string Left, string Right)
{
    /// <summary>The fields of the element that differ (PRE, ACC, DN, Value, Binary ...), in decimal. Empty for an element on one side only.</summary>
    public IReadOnlyList<FieldDiff> Fields { get; init; } = Array.Empty<FieldDiff>();
    /// <summary>Row text: the differing fields when known, else the raw words.</summary>
    public string Summary => Fields.Count == 0 ? Left + " | " + Right : string.Join(", ", Fields.Select(f => f.Field + " " + f.Left + " | " + f.Right));
}

/// <summary>One field of a data table element (a timer's PRE, a counter's DN bit, a word's Value) on each side.</summary>
public sealed record FieldDiff(string Field, string Left, string Right);

/// <summary>One I/O configuration item that differs: slot 0 is the embedded I/O. Item is Card, Description, Input words, Output words or Config words.</summary>
public sealed record IoDiff(int Slot, string Item, string Left, string Right);

/// <summary>One force that differs, by address (O:0/3, I:1.0/5). Left and Right are Forced ON, Forced OFF or (no force).</summary>
public sealed record ForceDiff(string Address, string Left, string Right);

public sealed record DataFileDiff(string Key, DataStatus Status, int LeftElements, int RightElements, IReadOnlyList<ElementDiff> Elements)
{
    public string Label => Status switch
    {
        DataStatus.LeftOnly => Key + " (base project only)",
        DataStatus.RightOnly => Key + " (compare project only)",
        DataStatus.SizeMismatch => Key + " (size mismatch: " + LeftElements + " vs " + RightElements + " elements)",
        DataStatus.TypeMismatch => Key + " (file type mismatch)",
        _ => Key,
    };
}

public sealed record TextDiff(string Kind, string Key, string? Left, string? Right);

public sealed record ProcessorDiff(string Item, string Left, string Right)
{
    public const string NotSet = "(not set)";
    /// <summary>False when one side does not carry the item (an upload or .RSS has no catalog number, say): nothing to compare, so no difference is claimed.</summary>
    public bool Compared => Left != NotSet && Right != NotSet;
    public bool Differs => Compared && !string.Equals(Left, Right, StringComparison.Ordinal);
    /// <summary>True when exactly one side carries the item (shown, not counted as a difference).</summary>
    public bool OneSided => !Compared && !(Left == NotSet && Right == NotSet);
}

public sealed class CompareResult
{
    public string LeftLabel { get; init; } = "";
    public string RightLabel { get; init; } = "";
    public List<ProcessorDiff> Processor { get; } = new();
    public List<FileDiff> Files { get; } = new();
    public List<DataFileDiff> Data { get; } = new();
    public List<TextDiff> Symbols { get; } = new();
    public List<TextDiff> Descriptions { get; } = new();
    public List<TextDiff> DataFileComments { get; } = new();
    public List<TextDiff> FileNames { get; } = new();
    public List<IoDiff> Io { get; } = new();
    public List<ForceDiff> Forces { get; } = new();
    /// <summary>Why the I/O configuration was not compared (a side without SLOT lines: an upload, an .RSS); null when it was.</summary>
    public string? IoNotCompared { get; set; }
    /// <summary>Why the force tables were not compared (a side that carries no force table); null when they were.</summary>
    public string? ForcesNotCompared { get; set; }
    public int IoSlotsCompared { get; set; }
    public int ForcesBase { get; set; }
    public int ForcesCompare { get; set; }
    /// <summary>Set when only some slots were compared (an upload holds slot 0 only); null when every forced bit of both sides was compared.</summary>
    public string? ForcesScope { get; set; }
    /// <summary>Why the data tables were not compared (an .RSS side has no data values); null when they were.</summary>
    public string? DataNotCompared { get; set; }
    public List<string> Notes { get; } = new();

    public int RungDifferences => Files.Sum(f => f.DifferenceCount);
    public int FilesWithDifferences => Files.Count(f => f.Status != FileStatus.Same);
    public int DataFilesWithDifferences => Data.Count(d => d.Status != DataStatus.Same);
    public int DataElementDifferences => Data.Sum(d => d.Elements.Count);
    public int TextDifferences => Symbols.Count + Descriptions.Count + DataFileComments.Count + FileNames.Count;
    public int ProcessorDifferences => Processor.Count(p => p.Differs);
    public bool Identical => FilesWithDifferences == 0 && DataFilesWithDifferences == 0 && TextDifferences == 0 && Io.Count == 0 && Forces.Count == 0;

    public string Summary =>
        (Identical ? "No differences. " : "Differences: ") +
        FilesWithDifferences + " program file(s) with " + RungDifferences + " rung difference(s); " +
        (DataNotCompared is null ? DataFilesWithDifferences + " data file(s) with " + DataElementDifferences + " element difference(s); " : "data tables not compared; ") +
        Symbols.Count + " symbol, " + Descriptions.Count + " description, " + DataFileComments.Count + " data file comment and " + FileNames.Count + " file name difference(s); " +
        (IoNotCompared is null ? Io.Count + " I/O configuration difference(s); " : "I/O configuration not compared; ") +
        (ForcesNotCompared is null ? Forces.Count + " force difference(s)." : "forces not compared.");
}

public static class ProjectCompare
{
    public const string Cite = "RSLogix 500 help 199331, 199584, 199587, 199590, 204000, 215234; LG500-GR002J-EN-E p. 28 (Tools > Compare)";

    /// <summary>The processor name the source stores: the .SLC PROJECT line of a .s5l, SYS 0 of an upload, the PROCESSOR section of an .RSS.</summary>
    public static string? ProcessorNameOf(LadderProgram p)
        => p.SourceKind == ProgramSourceKind.Slc ? (string.IsNullOrWhiteSpace(p.Name) ? null : p.Name) : p.Facts?.ProcessorName;

    public static bool HasDataValues(LadderProgram p) => p.SourceKind != ProgramSourceKind.Rss;

    /// <summary>Compare two programs. Neither is modified.</summary>
    public static CompareResult Compare(LadderProgram left, LadderProgram right, string leftLabel = "Base project", string rightLabel = "Compare project")
    {
        var r = new CompareResult { LeftLabel = leftLabel, RightLabel = rightLabel };

        // Processor information (a short list; RSLogix also compares memory words, revision and checksum).
        void Proc(string item, string? l, string? rr) => r.Processor.Add(new ProcessorDiff(item, l ?? "(not set)", rr ?? "(not set)"));
        Proc("Processor name", ProcessorNameOf(left), ProcessorNameOf(right));
        Proc("Processor", left.ProcessorOverride ?? left.Processor, right.ProcessorOverride ?? right.Processor);
        Proc("Instruction set", InstructionSets.ProcessorOf(left), InstructionSets.ProcessorOf(right));
        Proc("Bulletin", ControllerIdentityCheck.ProjectBulletin(left), ControllerIdentityCheck.ProjectBulletin(right));
        Proc("Series", ControllerIdentityCheck.ProjectSeries(left), ControllerIdentityCheck.ProjectSeries(right));
        Proc("Catalog number", left.ControllerCatalog, right.ControllerCatalog);
        Proc("Revision note", left.RevisionNote, right.RevisionNote);
        Proc("Revision version", left.RevisionVersion?.ToString(CultureInfo.InvariantCulture), right.RevisionVersion?.ToString(CultureInfo.InvariantCulture));
        Proc("Program files", left.Files.Count.ToString(CultureInfo.InvariantCulture), right.Files.Count.ToString(CultureInfo.InvariantCulture));
        Proc("Data files", left.Data.Count.ToString(CultureInfo.InvariantCulture), right.Data.Count.ToString(CultureInfo.InvariantCulture));
        Proc("Source", left.SourceKind.ToString(), right.SourceKind.ToString());
        foreach (var f in new[] { left, right })
            if (f.SourceKind != ProgramSourceKind.Slc && f.Facts?.ProcessorTypeNote is { } tn) r.Notes.Add("Processor (" + (f == left ? "base" : "compare") + "): " + tn);

        // Program files and rungs.
        foreach (int n in left.Files.Select(f => f.Number).Union(right.Files.Select(f => f.Number)).OrderBy(x => x))
        {
            var lf = left.FindFile(n); var rf = right.FindFile(n);
            if (lf is null || rf is null)
            {
                var only = (lf ?? rf)!;
                var rungs = only.Rungs.Select(x => lf is not null
                    ? new RungDiff(RungChange.Deleted, x.Number, null, RungText(x), "", Cmt(x), null, x.Number, 0)
                    : new RungDiff(RungChange.Inserted, null, x.Number, "", RungText(x), null, Cmt(x), 0, x.Number)).ToList();
                r.Files.Add(new FileDiff(n, lf?.Name, rf?.Name, lf is not null ? FileStatus.LeftOnly : FileStatus.RightOnly,
                    lf?.Rungs.Count ?? 0, rf?.Rungs.Count ?? 0, rungs));
                continue;
            }
            var pairs = AlignRungs(lf, rf);
            bool any = pairs.Any(x => x.Change != RungChange.Same);
            r.Files.Add(new FileDiff(n, lf.Name, rf.Name, any ? FileStatus.Different : FileStatus.Same, lf.Rungs.Count, rf.Rungs.Count, pairs));
            if (!string.Equals(lf.Name ?? "", rf.Name ?? "", StringComparison.Ordinal))
                r.FileNames.Add(new TextDiff("File name", "LAD " + n, lf.Name, rf.Name));
        }

        // Data tables.
        if (!HasDataValues(left) || !HasDataValues(right))
        {
            var which = !HasDataValues(left) && !HasDataValues(right) ? "Both sides are" : !HasDataValues(left) ? "The base project is" : "The compare project is";
            r.DataNotCompared = which + " a read-only .RSS: Logic reads its ladder and documentation only, no data values, so data tables are not compared.";
            r.Notes.Add(r.DataNotCompared);
        }
        else
            foreach (var key in left.Data.Keys.Union(right.Data.Keys).OrderBy(k => k, DataKeyOrder.Instance))
                r.Data.Add(CompareData(key, left.Data.GetValueOrDefault(key), right.Data.GetValueOrDefault(key)));

        // I/O configuration (SLOT lines of the project) and the offline force table: only when both sides carry them.
        CompareIo(r, left, right);
        CompareForces(r, left, right);

        // Documentation.
        DiffMap(r.Symbols, "Symbol", left.Docs.Symbols, right.Docs.Symbols, s => s);
        DiffMap(r.Descriptions, "Description", left.Docs.Descriptions, right.Docs.Descriptions, d => string.Join(" / ", d.Select(x => x.Trim())));
        DiffMap(r.DataFileComments, "Data file comment", left.Docs.DataFileComments.ToDictionary(k => "File " + k.Key, k => k.Value),
            right.Docs.DataFileComments.ToDictionary(k => "File " + k.Key, k => k.Value), s => s);
        return r;
    }

    sealed class DataKeyOrder : IComparer<string>
    {
        public static readonly DataKeyOrder Instance = new();
        public int Compare(string? a, string? b)
        {
            static (string T, int N) P(string s) { int i = 0; while (i < s.Length && !char.IsDigit(s[i])) i++; return (s[..i], int.TryParse(s[i..], out var n) ? n : 0); }
            var (ta, na) = P(a ?? ""); var (tb, nb) = P(b ?? "");
            int c = na.CompareTo(nb);
            return c != 0 ? c : string.CompareOrdinal(ta, tb);
        }
    }

    static void DiffMap<T>(List<TextDiff> into, string kind, IReadOnlyDictionary<string, T> l, IReadOnlyDictionary<string, T> rr, Func<T, string> show)
    {
        var lk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var rk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in l) lk[kv.Key] = show(kv.Value);
        foreach (var kv in rr) rk[kv.Key] = show(kv.Value);
        foreach (var key in lk.Keys.Union(rk.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            lk.TryGetValue(key, out var a); rk.TryGetValue(key, out var b);
            if (!string.Equals(a, b, StringComparison.Ordinal)) into.Add(new TextDiff(kind, key, a, b));
        }
    }

    static string? Cmt(Rung r)
    {
        string c = string.Join(" ", ((r.Title is { Length: > 0 } t ? "[" + t.Trim() + "] " : "") + (r.Comment ?? "")).Split((char[])['\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
        return c.Length == 0 ? null : c;
    }

    /// <summary>Rung logic as one line of SLC-style tokens (BST ... NXB ... BND). Timer and counter preset and accumulated values are
    /// left out on purpose (see the header): they are data table values.</summary>
    public static string RungText(Rung r)
    {
        // An ML1400 upload rung Logic could not decode is compared by its raw bytes, never as an empty rung.
        if (r.RawBody is { } raw) return "UNDECODED " + Convert.ToHexString(raw).ToLowerInvariant();
        var o = new List<string>();
        void Emit(LadderElement e)
        {
            if (e is Branch b)
            {
                o.Add("BST");
                for (int i = 0; i < b.Legs.Count; i++) { if (i > 0) o.Add("NXB"); foreach (var x in b.Legs[i]) Emit(x); }
                o.Add("BND"); return;
            }
            var ins = (Instruction)e;
            o.Add(ins.Mnemonic);
            o.AddRange(ins.Operands.Select(x => x.Text()));
            if (ins.Mnemonic is "TON" or "TOF" or "RTO") o.Add(ins.TimeBase ?? "None");
        }
        foreach (var e in r.Elements) Emit(e);
        return string.Join(" ", o);
    }

    static List<RungDiff> AlignRungs(ProgramFile lf, ProgramFile rf)
    {
        var a = lf.Rungs; var b = rf.Rungs;
        var ka = a.Select(RungText).ToArray(); var kb = b.Select(RungText).ToArray();
        int n = ka.Length, m = kb.Length;
        var lcs = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--)
                lcs[i, j] = ka[i] == kb[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var o = new List<RungDiff>();
        int x = 0, y = 0;
        var gapL = new List<int>(); var gapR = new List<int>();
        void Flush()
        {
            int k = Math.Min(gapL.Count, gapR.Count);
            int endL = Math.Min(x, n - 1), endR = Math.Min(y, m - 1);
            for (int t = 0; t < k; t++)
            {
                var ra = a[gapL[t]]; var rb = b[gapR[t]];
                o.Add(new RungDiff(RungChange.Modified, ra.Number, rb.Number, ka[gapL[t]], kb[gapR[t]], Cmt(ra), Cmt(rb), gapL[t], gapR[t]));
            }
            for (int t = k; t < gapL.Count; t++) o.Add(new RungDiff(RungChange.Deleted, a[gapL[t]].Number, null, ka[gapL[t]], "", Cmt(a[gapL[t]]), null, gapL[t], endR));
            for (int t = k; t < gapR.Count; t++) o.Add(new RungDiff(RungChange.Inserted, null, b[gapR[t]].Number, "", kb[gapR[t]], null, Cmt(b[gapR[t]]), endL, gapR[t]));
            gapL.Clear(); gapR.Clear();
        }
        while (x < n || y < m)
        {
            if (x < n && y < m && ka[x] == kb[y])
            {
                Flush();
                string? ca = Cmt(a[x]), cb = Cmt(b[y]);
                o.Add(new RungDiff(string.Equals(ca, cb, StringComparison.Ordinal) ? RungChange.Same : RungChange.CommentOnly, a[x].Number, b[y].Number, ka[x], kb[y], ca, cb, x, y));
                x++; y++;
            }
            else if (y >= m || (x < n && lcs[x + 1, y] >= lcs[x, y + 1])) gapL.Add(x++);
            else gapR.Add(y++);
        }
        Flush();
        return o;
    }

    static string ElementAddress(DataFile f, int e) =>
        f.FileType is 'O' or 'I' or 'S' && f.TypeName.Length == 1 ? $"{f.TypeName}:{e}" : $"{f.TypeName}{f.FileNumber}:{e}";

    static string Words(DataFile f, int e) => string.Join(" ", f.ElementWords(e).Select(w => w.ToString("X4", CultureInfo.InvariantCulture)));

    /// <summary>The fields of element <paramref name="e"/> that differ, in decimal, named as the data file window names its columns
    /// (T: EN TT DN PRE ACC Base; C: CU CD DN OV UN PRE ACC; R: ... LEN POS; F and L: Value; ST: LEN DATA; others: Value). B, I and O
    /// also list the 16 bits (bit 15 first) so a flipped bit is visible. Values come from the same formatter the data file window uses.</summary>
    public static IReadOnlyList<FieldDiff> FieldDiffs(DataFile l, DataFile r, int e)
    {
        var o = new List<FieldDiff>();
        foreach (var col in DataTableEdit.Columns(l.TypeName, DataRadix.Decimal))
        {
            if (col.Kind == DataColumnKind.Label) continue;
            string a = DataTableEdit.FormatCell(l, e, col, DataRadix.Decimal), b = DataTableEdit.FormatCell(r, e, col, DataRadix.Decimal);
            if (a != b) o.Add(new FieldDiff(col.Id, a, b));
        }
        if (l.TypeName is "B" or "I" or "O" && e < l.Words.Count && e < r.Words.Count)
        {
            string a = Convert.ToString(l.Words[e] & 0xFFFF, 2).PadLeft(16, '0'), b = Convert.ToString(r.Words[e] & 0xFFFF, 2).PadLeft(16, '0');
            if (a != b) o.Add(new FieldDiff("Bits 15..0", a, b));
        }
        return o;
    }

    static DataFileDiff CompareData(string key, DataFile? l, DataFile? r)
    {
        if (l is null) return new DataFileDiff(key, DataStatus.RightOnly, 0, r!.ElementCount, Array.Empty<ElementDiff>());
        if (r is null) return new DataFileDiff(key, DataStatus.LeftOnly, l.ElementCount, 0, Array.Empty<ElementDiff>());
        if (l.TypeName != r.TypeName) return new DataFileDiff(key, DataStatus.TypeMismatch, l.ElementCount, r.ElementCount, Array.Empty<ElementDiff>());
        var diffs = new List<ElementDiff>();
        int common = Math.Min(l.ElementCount, r.ElementCount);
        for (int e = 0; e < common; e++)
            if (!l.ElementWords(e).SequenceEqual(r.ElementWords(e))) diffs.Add(new ElementDiff(ElementAddress(l, e), Words(l, e), Words(r, e)) { Fields = FieldDiffs(l, r, e) });
        for (int e = common; e < l.ElementCount; e++) diffs.Add(new ElementDiff(ElementAddress(l, e), Words(l, e), "(not in compare project)"));
        for (int e = common; e < r.ElementCount; e++) diffs.Add(new ElementDiff(ElementAddress(r, e), "(not in base project)", Words(r, e)));
        var st = l.ElementCount != r.ElementCount ? DataStatus.SizeMismatch : diffs.Count > 0 ? DataStatus.Different : DataStatus.Same;
        return new DataFileDiff(key, st, l.ElementCount, r.ElementCount, diffs);
    }

    // ------------------------------------------------------------------ I/O configuration

    static readonly System.Text.RegularExpressions.Regex SlotRx = new(@"^SLOT\s+(\d+)\s+(\S+)\s*(?:%\s*(.*?)\s*%)?\s*(.*)$", System.Text.RegularExpressions.RegexOptions.Compiled);
    static int? IntField(string rest, string name) => System.Text.RegularExpressions.Regex.Match(rest, name + @"\s*=?\s*(\d+)") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    /// <summary>The slots a project records in the SLOT lines of its header (the same lines IoConfiguration reads), or null when the
    /// program carries none: only an RSLogix .SLC based program has them (a .s5l does; an upload and an .RSS do not).</summary>
    public static SortedDictionary<int, IoSlot>? IoSlotsOf(LadderProgram p)
    {
        if (p.SourceKind != ProgramSourceKind.Slc || string.IsNullOrWhiteSpace(p.SlcHeaderText)) return null;
        var o = new SortedDictionary<int, IoSlot>();
        foreach (var line in p.SlcHeaderText.Split('\n'))
        {
            var m = SlotRx.Match(line.TrimEnd('\r', ' '));
            if (!m.Success) continue;
            string rest = m.Groups[4].Value.Trim();
            int n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            o[n] = new IoSlot { Number = n, Catalog = m.Groups[2].Value.Trim(), Description = m.Groups[3].Success ? m.Groups[3].Value.Trim() : "",
                                InWords = IntField(rest, "SCAN_IN") ?? 0, OutWords = IntField(rest, "SCAN_OUT") ?? 0, ConfigWords = IntField(rest, "G_FILE") };
        }
        return o.Count == 0 ? null : o;
    }

    /// <summary>One slot as Compare sees it, from a .s5l (SLOT lines) or an .RSS (CIOInfo). Known flags say whether the source gave the item: an .RSS
    /// has no G_FILE size for expansion slots and names only the cards that an RSLogix export named, so those are skipped, never guessed.</summary>
    sealed record IoView(int Slot, string? Catalog, string? Description, int In, int Out, int? GFile, bool GKnown, int? Code, bool CatalogKnown);

    static readonly System.Text.RegularExpressions.Regex CodeLineRx = new(@"^\s+(\d+)\s", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The I/O slots a program carries in a proven form, or null with the reason (NotCarried says why).</summary>
    static SortedDictionary<int, IoView>? IoViewsOf(LadderProgram p)
    {
        if (p.SourceKind == ProgramSourceKind.Slc)
        {
            if (IoSlotsOf(p) is not { } slc) return null;
            var o = new SortedDictionary<int, IoView>();
            var lines = p.SlcHeaderText!.Split('\n');
            foreach (var kv in slc)
            {
                int? code = null;
                if (kv.Key == 0)
                {
                    int at = Array.FindIndex(lines, l => SlotRx.Match(l.TrimEnd('\r', ' ')) is { Success: true } m && m.Groups[1].Value == "0");
                    if (at >= 0 && at + 1 < lines.Length && CodeLineRx.Match(lines[at + 1].TrimEnd('\r')) is { Success: true } cm) code = int.Parse(cm.Groups[1].Value, CultureInfo.InvariantCulture);
                }
                o[kv.Key] = new IoView(kv.Key, kv.Value.Catalog, kv.Value.Description, kv.Value.InWords, kv.Value.OutWords, kv.Value.ConfigWords, true, code, true);
            }
            return o;
        }
        if (p.Facts?.IoSlots is not { } slots) return null;
        return new SortedDictionary<int, IoView>(slots.ToDictionary(s => s.Slot, s => new IoView(s.Slot, s.Catalog, s.Description, s.ScanIn, s.ScanOut, s.GFile, s.GFile is not null, s.CardCode, s.Catalog is not null)));
    }

    /// <summary>Why a program carries no readable I/O configuration (null when it does).</summary>
    static string? IoNotCarried(LadderProgram p)
    {
        if (IoViewsOf(p) is not null) return null;
        return p.SourceKind switch
        {
            ProgramSourceKind.Slc => "has no SLOT lines in its header",
            ProgramSourceKind.BinaryUpload => p.Facts?.IoNote ?? UploadFacts.IoNotRead,
            ProgramSourceKind.Rss => p.Facts?.IoNote ?? "its IO CONFIGURATION was not read",
            _ => "has no I/O configuration Logic can read",
        };
    }

    static string Side(LadderProgram l, LadderProgram r, bool leftHas, bool rightHas)
        => !leftHas && !rightHas ? "Neither side carries" : !leftHas ? "The base project does not carry" : "The compare project does not carry";

    static void CompareIo(CompareResult r, LadderProgram left, LadderProgram right)
    {
        var a = IoViewsOf(left); var b = IoViewsOf(right);
        if (a is null || b is null)
        {
            string who = Side(left, right, a is not null, b is not null);
            var why = new List<string>();
            if (a is null) why.Add((b is null ? "base: " : "") + IoNotCarried(left));
            if (b is null) why.Add((a is null ? "compare: " : "") + IoNotCarried(right));
            r.IoNotCompared = who + " an I/O configuration in a form Logic can read (" + string.Join("; ", why) + "), so the I/O configuration is not compared.";
            r.Notes.Add(r.IoNotCompared);
            return;
        }
        r.IoSlotsCompared = a.Keys.Union(b.Keys).Count();
        foreach (var f in new[] { left, right })
            if (f.SourceKind != ProgramSourceKind.Slc && f.Facts?.IoNote is { } n) r.Notes.Add("I/O (" + (f == left ? "base" : "compare") + "): " + n);
        foreach (int n in a.Keys.Union(b.Keys).OrderBy(x => x))
        {
            a.TryGetValue(n, out var x); b.TryGetValue(n, out var y);
            const string none = "(no card)";
            void D(string item, string? l, string? rr) { if (!string.Equals(l, rr, StringComparison.Ordinal)) r.Io.Add(new IoDiff(n, item, l ?? none, rr ?? none)); }
            if (x is null || y is null)
            {
                r.Io.Add(new IoDiff(n, "Card", x is null ? none : x.Catalog ?? "card code " + x.Code, y is null ? none : y.Catalog ?? "card code " + y.Code));
                continue;
            }
            bool names = x.CatalogKnown && y.CatalogKnown;
            if (names) { D("Card", x.Catalog, y.Catalog); D("Description", x.Description, y.Description); }
            if (x.Code is int cx && y.Code is int cy) D("Card code", cx.ToString(CultureInfo.InvariantCulture), cy.ToString(CultureInfo.InvariantCulture));
            else if (!names && n > 0) r.Notes.Add($"I/O slot {n}: the card name is known on one side only (an .RSS stores a card code, and no sample named it), so the card is not compared.");
            D("Input words", x.In.ToString(CultureInfo.InvariantCulture), y.In.ToString(CultureInfo.InvariantCulture));
            D("Output words", x.Out.ToString(CultureInfo.InvariantCulture), y.Out.ToString(CultureInfo.InvariantCulture));
            if (x.GKnown && y.GKnown) D("Config words", x.GFile?.ToString(CultureInfo.InvariantCulture), y.GFile?.ToString(CultureInfo.InvariantCulture));
        }
    }

    // ------------------------------------------------------------------ forces (offline project force table)

    /// <summary>A program carries a force table in a proven form when it is an RSLogix .SLC based program (FORCE sections), or an upload or an .RSS
    /// whose force words were read (SourceFacts.Forces).</summary>
    public static bool CarriesForceTable(LadderProgram p) => p.SourceKind == ProgramSourceKind.Slc || p.Facts?.Forces is not null;

    static string? ForcesNotCarried(LadderProgram p)
        => CarriesForceTable(p) ? null : p.SourceKind switch
        {
            ProgramSourceKind.BinaryUpload or ProgramSourceKind.Rss => p.Facts?.ForcesNote ?? "its force table was not read",
            _ => "carries no force table",
        };

    /// <summary>Forced bits of a program, with the (I/O, slot) the source covers, with how many words of that slot it holds (null = every slot, every word).</summary>
    static (List<ForceListEntry> Entries, Dictionary<(char, int), int>? Covered) ForcesOf(LadderProgram p)
    {
        if (p.SourceKind == ProgramSourceKind.Slc) return (ForceList.Project(p), null);
        var o = new List<ForceListEntry>();
        foreach (var s in p.Facts!.Forces!.OrderBy(s => s.Io == 'O' ? 0 : 1).ThenBy(s => s.Slot))
            foreach (var (w, _, _) in s.Words.OrderBy(x => x.Word))
                for (int bit = 0; bit < 16; bit++)
                {
                    char c = ((s.ForcedOn(w) >> bit) & 1) == 1 ? '1' : ((s.ForcedOff(w) >> bit) & 1) == 1 ? '0' : '.';
                    if (c != '.') o.Add(new ForceListEntry(ForceList.Address(s.Io, s.Slot, w, bit), s.Io, s.Slot, w, bit, c, "Source", ForceList.OfflineOnly));
                }
        var cov = p.Facts.ForcesCovered is null ? null
            : p.Facts.Forces!.Where(s => p.Facts.ForcesCovered.Contains((s.Io, s.Slot))).ToDictionary(s => (s.Io, s.Slot), s => s.Words.Count);
        return (o, cov);
    }

    static void CompareForces(CompareResult r, LadderProgram left, LadderProgram right)
    {
        if (!CarriesForceTable(left) || !CarriesForceTable(right))
        {
            bool lh = CarriesForceTable(left), rh = CarriesForceTable(right);
            var why = new List<string>();
            if (!lh) why.Add((!rh ? "base: " : "") + ForcesNotCarried(left));
            if (!rh) why.Add((!lh ? "compare: " : "") + ForcesNotCarried(right));
            r.ForcesNotCompared = Side(left, right, lh, rh) + " a force table in a form Logic can read (" + string.Join("; ", why) + "), so forces are not compared. The processor's own force table is read online and is not part of Compare.";
            r.Notes.Add(r.ForcesNotCompared);
            return;
        }
        var (ea, ca) = ForcesOf(left); var (eb, cb) = ForcesOf(right);
        // The part of the table both sides hold: an (I/O, slot) both cover, and only the words both hold (an upload's force file has 4 output and 6 input words
        // for slot 0 of an ML1100 where its .SLC SLOT line scans 6 and 8, so words past those are on one side only and are not compared).
        Dictionary<(char, int), int>? scope = ca is null ? cb : cb is null ? ca : ca.Where(k => cb.ContainsKey(k.Key)).ToDictionary(k => k.Key, k => Math.Min(k.Value, cb[k.Key]));
        bool In(ForceListEntry e) => scope is null || (scope.TryGetValue((e.Io, e.Slot), out int lim) && e.Word < lim);
        int outside = ea.Count(e => !In(e)) + eb.Count(e => !In(e));
        var a = ea.Where(In).ToDictionary(x => x.Address, x => x.State);
        var b = eb.Where(In).ToDictionary(x => x.Address, x => x.State);
        r.ForcesBase = a.Count; r.ForcesCompare = b.Count;
        if (scope is not null)
        {
            r.ForcesScope = "Forces compared for " + string.Join(", ", scope.OrderBy(x => x.Key.Item1 == 'O' ? 0 : 1).ThenBy(x => x.Key.Item2).Select(x => x.Key.Item1 + ":" + x.Key.Item2 + " (words 0 to " + (x.Value - 1) + ")")) + " only: the other side stores only those words in a proven form."
                + (outside > 0 ? " " + outside + " forced bit(s) outside them were not compared." : "");
            r.Notes.Add(r.ForcesScope);
        }
        foreach (var f in new[] { left, right })
            if (f.SourceKind != ProgramSourceKind.Slc && f.Facts?.ForcesNote is { } n) r.Notes.Add("Forces (" + (f == left ? "base" : "compare") + "): " + n);
        string Show(char c) => c == '1' ? "Forced ON" : c == '0' ? "Forced OFF" : "(no force)";
        foreach (var addr in a.Keys.Union(b.Keys).OrderBy(x => x, new ForceAddressOrder()))
        {
            a.TryGetValue(addr, out var x); b.TryGetValue(addr, out var y);
            if (x != y) r.Forces.Add(new ForceDiff(addr, x == 0 ? "(no force)" : Show(x), y == 0 ? "(no force)" : Show(y)));
        }
    }

    sealed class ForceAddressOrder : IComparer<string>
    {
        public int Compare(string? a, string? b)
        {
            static (int Io, int Slot, int Word, int Bit) K(string s)
            {
                var m = System.Text.RegularExpressions.Regex.Match(s, @"^([IO]):(\d+)(?:\.(\d+))?/(\d+)$");
                if (!m.Success) return (9, 0, 0, 0);
                // O:0/3 is slot 0 word 0; O:2.1/5 is slot 2 word 1 (ForceList.Address)
                bool hasWord = m.Groups[3].Success;
                return (m.Groups[1].Value == "O" ? 0 : 1, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), hasWord ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0, int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture));
            }
            return K(a ?? "").CompareTo(K(b ?? ""));
        }
    }

    // ------------------------------------------------------------------ side-by-side rung view

    /// <summary>The two rungs of a rung difference row, for the side-by-side ladder view (null on the side that has no rung).</summary>
    public static (Rung? Left, Rung? Right) RungsOf(LadderProgram left, LadderProgram right, FileDiff f, RungDiff d)
        => (d.LeftRung is int a ? left.FindFile(f.Number)?.Rungs.FirstOrDefault(x => x.Number == a) : null,
            d.RightRung is int b ? right.FindFile(f.Number)?.Rungs.FirstOrDefault(x => x.Number == b) : null);

    /// <summary>One instruction as text (mnemonic and operands, plus the time base for TON, TOF and RTO), for the "only here" lists.</summary>
    public static string InstructionText(Instruction ins)
        => string.Join(" ", new[] { ins.Mnemonic }.Concat(ins.Operands.Select(x => x.Text())).Concat(ins.Mnemonic is "TON" or "TOF" or "RTO" ? new[] { ins.TimeBase ?? "None" } : Array.Empty<string>()));

    public static IEnumerable<string> InstructionTexts(Rung? r)
    {
        if (r is null) yield break;
        foreach (var (ins, _) in ProgramVerifier.Walk(r.Elements)) yield return InstructionText(ins);
    }

    /// <summary>The instructions of <paramref name="r"/> that are not matched in the other rung (use with the lists of <see cref="InstructionDelta"/>): the ones to outline.</summary>
    public static List<Instruction> UnmatchedInstructions(Rung? r, List<string> only)
    {
        var rest = only.ToList(); var o = new List<Instruction>();
        if (r is null) return o;
        foreach (var (ins, _) in ProgramVerifier.Walk(r.Elements))
        {
            int i = rest.IndexOf(InstructionText(ins));
            if (i >= 0) { rest.RemoveAt(i); o.Add(ins); }
        }
        return o;
    }

    /// <summary>Instructions that are in one rung and not the other (as a multiset, so a second identical instruction counts).</summary>
    public static (List<string> OnlyBase, List<string> OnlyCompare) InstructionDelta(Rung? l, Rung? r)
    {
        var a = InstructionTexts(l).ToList(); var b = InstructionTexts(r).ToList();
        var onlyA = new List<string>(); 
        foreach (var x in a) { int i = b.IndexOf(x); if (i >= 0) b.RemoveAt(i); else onlyA.Add(x); }
        return (onlyA, b);
    }

    /// <summary>Plain text report of a result (Save report). Rows show only differences.</summary>
    public static string Report(CompareResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Studio 500 Logic compare report (read-only, nothing was changed)");
        sb.AppendLine("Base project:    " + r.LeftLabel);
        sb.AppendLine("Compare project: " + r.RightLabel);
        sb.AppendLine(r.Summary);
        sb.AppendLine();
        sb.AppendLine("Processor information");
        foreach (var p in r.Processor) sb.AppendLine("  " + (p.Differs ? "* " : "  ") + p.Item + ": " + p.Left + " | " + p.Right + (p.OneSided ? "   (not compared: only one side carries it)" : ""));
        foreach (var f in r.Files.Where(f => f.Status != FileStatus.Same))
        {
            sb.AppendLine();
            sb.AppendLine(f.Label + " (" + f.Status + ", " + f.LeftRungCount + " vs " + f.RightRungCount + " rungs)");
            foreach (var d in f.Differences)
            {
                string at = (d.LeftRung is int lr ? "base " + lr : "") + (d.LeftRung is not null && d.RightRung is not null ? ", " : "") + (d.RightRung is int rr ? "compare " + rr : "");
                sb.AppendLine("  [" + d.Code + "] rung " + at);
                if (d.LeftText.Length > 0) sb.AppendLine("      base:    " + d.LeftText);
                if (d.RightText.Length > 0) sb.AppendLine("      compare: " + d.RightText);
                if (d.LeftComment != d.RightComment) sb.AppendLine("      comment: " + (d.LeftComment ?? "(none)") + " | " + (d.RightComment ?? "(none)"));
            }
        }
        if (r.DataNotCompared is not null) { sb.AppendLine(); sb.AppendLine(r.DataNotCompared); }
        foreach (var d in r.Data.Where(d => d.Status != DataStatus.Same))
        {
            sb.AppendLine();
            sb.AppendLine("Data file " + d.Label);
            foreach (var e in d.Elements)
            {
                sb.AppendLine("  " + e.Address + ": " + e.Left + " | " + e.Right);
                foreach (var f in e.Fields) sb.AppendLine("      " + f.Field + ": " + f.Left + " | " + f.Right);
            }
        }
        sb.AppendLine();
        if (r.IoNotCompared is not null) sb.AppendLine(r.IoNotCompared);
        else
        {
            sb.AppendLine("I/O configuration (" + r.IoSlotsCompared + " slot(s) compared, " + r.Io.Count + " difference(s))");
            foreach (var d in r.Io) sb.AppendLine("  slot " + d.Slot + " " + d.Item + ": " + d.Left + " | " + d.Right);
        }
        sb.AppendLine();
        if (r.ForcesNotCompared is not null) sb.AppendLine(r.ForcesNotCompared);
        else
        {
            if (r.ForcesScope is not null) sb.AppendLine(r.ForcesScope);
            sb.AppendLine("Forces (base " + r.ForcesBase + ", compare " + r.ForcesCompare + " installed; " + r.Forces.Count + " difference(s))");
            foreach (var d in r.Forces) sb.AppendLine("  " + d.Address + ": " + d.Left + " | " + d.Right);
        }
        void Section(string title, List<TextDiff> l)
        {
            if (l.Count == 0) return;
            sb.AppendLine(); sb.AppendLine(title);
            foreach (var t in l) sb.AppendLine("  " + t.Key + ": " + (t.Left ?? "(none)") + " | " + (t.Right ?? "(none)"));
        }
        Section("Symbols", r.Symbols); Section("Descriptions", r.Descriptions);
        Section("Data file comments", r.DataFileComments); Section("Program file names", r.FileNames);
        var notes = r.Notes.Where(x => x != r.DataNotCompared && x != r.IoNotCompared && x != r.ForcesNotCompared && x != r.ForcesScope).Distinct().ToList();
        if (notes.Count > 0) { sb.AppendLine(); sb.AppendLine("Notes on what is and is not compared"); foreach (var t in notes) sb.AppendLine("  " + t); }
        return sb.ToString();
    }
}

/// <summary>Loads one side of a compare. Every source is only read.</summary>
public static class CompareSources
{

    /// <summary>.s5l project, .RSS (read-only open), or an upload folder (PcccUpload set, read-only). Never writes.</summary>
    public static (LadderProgram Program, string Kind) Open(string path)
    {
        var full = Path.GetFullPath(path);
        if (Directory.Exists(full))
        {
            if (!LadderApi.IsUploadFolder(full) && !LadderApi.IsMl1400UploadFolder(full)) throw new InvalidOperationException(LadderApi.NotUploadFolderMessage(full));
            return (LadderApi.LoadUpload(full), "upload");
        }
        if (!File.Exists(full)) throw new FileNotFoundException("Not found: " + full);
        if (Studio500.Core.Studio.LogicProjectArchive.IsProjectPath(full)) return (LogicProject.Open(full).Program, "project");
        if (Rss.RssImport.IsRssPath(full)) return (Rss.RssImport.Load(full).Program, "rss");
        throw new InvalidOperationException("Compare takes a Studio 500 project (.s5l), a read-only RSLogix 500 .RSS, or an upload folder.");
    }
}
