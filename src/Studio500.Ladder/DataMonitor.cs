// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.16 work (weekend, "Get it done!"): data table monitor additions.
// RSLogix 500 Getting Results Guide LG500-GR002J-EN-E ("Monitor data files"): "While monitoring data files you can:
// Define the selection grid display. Change values in the data table. Change the display radix. Show which addresses
// are used in your ladder logic. Switch between files. Jump to another address in another data table file. Cross
// reference data." and "Data changes made offline only affect the disk file unless the program is restored to the
// processor. Data changes made online only affect the processor file unless the program is saved or uploaded".
// RSLinx Classic Getting Results (data monitor, same grid idea): "Columns ... change the number of elements that can be
// shown in a row ... If you view Binary data the default is 16 and cannot be modified."
// NOT VERIFIED against RSLogix 500 itself: the column choices offered and the default count (Logic keeps 1 per row as
// before), and how RSLogix draws Usage (Logic marks used cells and lists them; RSLogix screens were not captured).
// Offline and headless: nothing here talks to a PLC.
using System.Globalization;

namespace Studio500.Ladder;

/// <summary>Several words or elements per grid row ("Columns") for one-value-per-element files.</summary>
public static class DataColumnsLayout
{
    public static readonly int[] Choices = { 1, 2, 4, 5, 8, 10, 16 };

    /// <summary>True when the file shows one value per element in this radix (N, S, A, L, F, and B/I/O outside Binary).
    /// The B/I/O bit grid is fixed at 16 bits; T, C, R and ST keep one element per row.</summary>
    public static bool Applies(string typeName, DataRadix radix)
        => !DataTableEdit.BitGrid(typeName, radix) && typeName is "N" or "S" or "A" or "L" or "F" or "B" or "I" or "O";

    public static int Normalize(string typeName, DataRadix radix, int columns)
        => Applies(typeName, radix) ? (Choices.Contains(columns) ? columns : 1) : 1;

    /// <summary>Value count before the column split (words for N/S/A/B/I/O, elements for L/F).</summary>
    public static int Count(DataFile f, DataRadix radix) => DataTableEdit.RowCount(f, radix);

    public static int Rows(DataFile f, DataRadix radix, int columns)
    {
        columns = Normalize(f.TypeName, radix, columns);
        int n = Count(f, radix);
        return (n + columns - 1) / columns;
    }

    /// <summary>Index into the one-per-row model, or -1 past the end of the file.</summary>
    public static int Index(DataFile f, DataRadix radix, int columns, int row, int col)
    {
        columns = Normalize(f.TypeName, radix, columns);
        if (col < 0 || col >= columns || row < 0) return -1;
        int i = row * columns + col;
        return i < Count(f, radix) ? i : -1;
    }

    public static IReadOnlyList<string> Headers(DataFile f, DataRadix radix, int columns)
    {
        columns = Normalize(f.TypeName, radix, columns);
        if (columns == 1) return DataTableEdit.Columns(f.TypeName, radix).Select(c => c.Header).ToList();
        var h = new List<string> { "Offset" };
        for (int c = 0; c < columns; c++) h.Add(c.ToString(CultureInfo.InvariantCulture));
        return h;
    }

    static DataColumn ValueColumn(DataFile f, DataRadix radix) => DataTableEdit.Columns(f.TypeName, radix).First(c => c.Kind != DataColumnKind.Label);

    public static string RowLabel(DataFile f, DataRadix radix, int columns, int row)
        => DataTableEdit.OffsetText(f, Math.Max(0, Index(f, radix, columns, row, 0)), radix);

    /// <summary>Address of a value cell (col 0 based, not counting the Offset column), or null past the end.</summary>
    public static string? CellAddress(DataFile f, DataRadix radix, int columns, int row, int col)
    {
        int i = Index(f, radix, columns, row, col);
        return i < 0 ? null : DataTableEdit.CellAddress(f, i, ValueColumn(f, radix), radix);
    }

    public static string FormatCell(DataFile f, DataRadix radix, int columns, int row, int col)
    {
        int i = Index(f, radix, columns, row, col);
        return i < 0 ? "" : DataTableEdit.FormatCell(f, i, ValueColumn(f, radix), radix);
    }

    /// <summary>Offline edit of one value cell. Null when applied, else the reason (nothing changed).</summary>
    public static string? TryApply(LadderProgram p, string key, DataRadix radix, int columns, int row, int col, string text)
    {
        if (!p.Data.TryGetValue(key, out var f)) return key + " is not in this program";
        int i = Index(f, radix, columns, row, col);
        if (i < 0) return "that cell is past the end of " + key;
        return DataTableEdit.TryApply(p, key, i, ValueColumn(f, radix).Id, text, radix);
    }

    /// <summary>Plain-text grid for tests and the copy command.</summary>
    public static string Text(DataFile f, DataRadix radix, int columns)
    {
        columns = Normalize(f.TypeName, radix, columns);
        var sb = new System.Text.StringBuilder();
        sb.Append(string.Join("\t", Headers(f, radix, columns))).Append('\n');
        int rows = columns == 1 ? DataTableEdit.RowCount(f, radix) : Rows(f, radix, columns);
        var cols = DataTableEdit.Columns(f.TypeName, radix);
        for (int r = 0; r < rows; r++)
        {
            if (columns == 1)
                sb.Append(string.Join("\t", cols.Select(c => DataTableEdit.FormatCell(f, r, c, radix))));
            else
            {
                sb.Append(RowLabel(f, radix, columns, r));
                for (int c = 0; c < columns; c++) sb.Append('\t').Append(FormatCell(f, radix, columns, r, c));
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}

/// <summary>Which data table addresses the ladder uses (RSLogix "Show which addresses are used in your ladder logic").
/// Direct addresses only; an indirect address marks its pointer words, not the words it may point at.</summary>
public sealed class DataUsage
{
    // (data key, word index in the file, bit or -1) -> count. Element files (T, C, R, L, F, ST) count at the element's first word.
    readonly Dictionary<(string Key, int Word, int Bit), int> _n = new();
    readonly Dictionary<(string Key, int Word), int> _word = new();
    public int Operands { get; private set; }

    public static DataUsage Build(LadderProgram p)
    {
        var u = new DataUsage();
        foreach (var f in p.Files)
            foreach (var r in f.Rungs)
                foreach (var (ins, _) in ProgramVerifier.Walk(r.Elements))
                    foreach (var op in ins.Operands) u.AddOperand(p, op);
        return u;
    }

    void AddOperand(LadderProgram p, Operand op)
    {
        if (op.Kind != OperandKind.Address) return;
        if (op.IsIndirect) { foreach (var ptr in new[] { op.FilePtr, op.ElementPtr, op.BitPtr }) if (ptr is not null) AddOperand(p, ptr); return; }
        if (!CrossReference.TryKey(op, out var k)) return;
        string key = k.Type == '\0' ? "" : k.Type + k.FileNumber.ToString(CultureInfo.InvariantCulture);
        if (!p.Data.TryGetValue(key, out var df)) return;
        int word = WordOf(df, k);
        if (word < 0) return;
        Operands++;
        var t = (key, word, k.Bit ?? -1);
        _n[t] = _n.GetValueOrDefault(t) + 1;
        _word[(key, word)] = _word.GetValueOrDefault((key, word)) + 1;
    }

    /// <summary>Word index inside the data file: I/O word, element for one-word files, element's first word otherwise.</summary>
    static int WordOf(DataFile df, CrossReference.Key k)
    {
        if (k.Type is 'O' or 'I') return k.Element == 0 ? k.Word : -1;   // slot 0 image only (expansion slots live in IoSlotImages)
        int per = Math.Max(1, df.WordsPerElement);
        return per == 1 ? k.Element : k.Element * per;
    }

    /// <summary>Uses of a word (any bit of it, or the word itself), or of an element for T/C/R/L/F/ST.</summary>
    public int WordCount(string key, int word) => _word.GetValueOrDefault((key, word));

    /// <summary>Uses of one bit of a word, plus uses of the whole word (a word instruction uses every bit).</summary>
    public int BitCount(string key, int word, int bit) => _n.GetValueOrDefault((key, word, bit)) + _n.GetValueOrDefault((key, word, -1));

    /// <summary>Count for a grid cell in the one-per-row model (row = DataTableEdit row index).</summary>
    public int CellCount(DataFile f, DataRadix radix, int row, DataColumn col)
    {
        if (col.Kind == DataColumnKind.Label) return 0;
        if (DataTableEdit.BitGrid(f.TypeName, radix)) return BitCount(f.Key, row, col.Bit ?? 0);
        int word = f.TypeName is "N" or "S" or "A" or "B" or "I" or "O" ? row : row * Math.Max(1, f.WordsPerElement);
        return WordCount(f.Key, word);
    }

    /// <summary>"Used list" text for one file: every used word/element, with the bits used when any.</summary>
    public IReadOnlyList<string> UsedList(DataFile f)
    {
        var o = new List<string>();
        foreach (var g in _word.Keys.Where(k => k.Key == f.Key).Select(k => k.Word).OrderBy(w => w))
        {
            string at = f.TypeName is "N" or "S" or "A" or "B" or "I" or "O" ? DataTableEdit.WordAddr(f, g) : f.Key + ":" + (g / Math.Max(1, f.WordsPerElement)).ToString(CultureInfo.InvariantCulture);
            var bits = _n.Keys.Where(k => k.Key == f.Key && k.Word == g && k.Bit >= 0).Select(k => k.Bit).OrderBy(b => b).ToList();
            o.Add(at + "  (" + WordCount(f.Key, g).ToString(CultureInfo.InvariantCulture) + " uses" + (bits.Count > 0 ? ", bits " + string.Join(",", bits) : "") + ")");
        }
        return o;
    }

    /// <summary>One-line usage for the docs pane under the grid.</summary>
    public static string PaneText(LadderProgram p, string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return "";
        var r = CrossReference.Find(p, address);
        if (r.Error is not null) return "Usage: " + r.Error;
        return "Usage: " + r.Exact.Count.ToString(CultureInfo.InvariantCulture) + " in ladder"
            + (r.Related.Count > 0 ? ", " + r.Related.Count.ToString(CultureInfo.InvariantCulture) + " related (word, element or bits)" : "")
            + (r.Exact.Count > 0 ? ". First: file " + r.Exact[0].File + " rung " + r.Exact[0].Rung + " " + r.Exact[0].Mnemonic : "") + ".";
    }
}

/// <summary>One row of the Force List (every installed force, project and processor).</summary>
public sealed record ForceListEntry(string Address, char Io, int Slot, int Word, int Bit, char State, string Source, string Verification);

public static class ForceList
{
    /// <summary>Expansion-slot forces: the emulator only (Logic refuses them online, SlotNotMapped), so never bench verified.
    /// Slot 0 (embedded) I and O forces were bench verified on the MicroLogix 1400 at the bench PLC on 4 Dec 2026, 10:03 PM ET
    /// (dtm-find-evidence/bench-251): Logic's 0F AB force frames were accepted, read back from the processor force table over
    /// 0F A2, S2:1 bit 6 set then cleared by Remove All (0F 63 0F). Nothing is wired to the bench outputs and the bench was in
    /// Remote Program, so a physical output or input change was not observed. Input slot 0 frames also match the RSLogix capture
    /// on the 1100 bench (1 Dec 2026, frames.md); Logic's output forces were not bench tested on the 1100 in this work.</summary>
    public const string EmulatorOnly = "emulator only, not bench verified";
    public const string InputSlot0 = "bench verified on the 1400 (.251, 4 Dec 2026); RSLogix frames captured on the 1100 bench";
    public const string OutputSlot0 = "bench verified on the 1400 (.251, 4 Dec 2026, force table and S2 only; no output wired)";
    public const string OfflineOnly = "project force table (offline)";

    public static string Verification(char io, int slot) => slot != 0 ? EmulatorOnly : io == 'I' ? InputSlot0 : OutputSlot0;

    public static string Address(char io, int slot, int word, int bit)
        => slot == 0 && word == 0 ? $"{io}:0/{bit}" : $"{io}:{slot}.{word}/{bit}";

    /// <summary>Project force table entries (FORCE sections), O before I, by slot, word, bit.</summary>
    public static List<ForceListEntry> Project(LadderProgram p)
    {
        var o = new List<ForceListEntry>();
        foreach (var s in p.ForceSections.OrderBy(s => s.Io == 'O' ? 0 : 1).ThenBy(s => s.Slot))
            foreach (var (w, _, _) in s.Words.OrderBy(x => x.Word))
                for (int b = 0; b < 16; b++)
                {
                    char c = ForceTable.Cell(p, s.Io, s.Slot, w, b);
                    if (c == '.') continue;
                    o.Add(new ForceListEntry(Address(s.Io, s.Slot, w, b), s.Io, s.Slot, w, b, c, "Project", OfflineOnly));
                }
        return o;
    }

    /// <summary>Processor force table (slot 0 as read online).</summary>
    public static List<ForceListEntry> Processor(ForceSnapshot? live)
    {
        var o = new List<ForceListEntry>();
        if (live is null) return o;
        foreach (var io in new[] { 'O', 'I' })
        {
            if (!live.Has(io)) continue;
            for (int w = 0; w < live.Words(io); w++)
                for (int b = 0; b < 16; b++)
                {
                    char c = live.Cell(io, w, b);
                    if (c == '.') continue;
                    o.Add(new ForceListEntry(Address(io, 0, w, b), io, 0, w, b, c, "Processor", Verification(io, 0)));
                }
        }
        return o;
    }

    public static string StateText(char c) => c == '1' ? "Forced ON" : c == '0' ? "Forced OFF" : "";

    public static string Text(IEnumerable<ForceListEntry> rows)
    {
        var sb = new System.Text.StringBuilder("Address | State | Source | Verification\n");
        int n = 0;
        foreach (var r in rows) { sb.Append($"{r.Address} | {StateText(r.State)} | {r.Source} | {r.Verification}\n"); n++; }
        if (n == 0) sb.Append("No Forces\n");
        return sb.ToString();
    }
}
