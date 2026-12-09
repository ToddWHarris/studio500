// Copyright (c) Bartlow Enterprises. All rights reserved.
// Address text (RSLogix form) resolved against the I/O layout and the data table (spec section 6 Rules).
using System.Text.RegularExpressions;
using Studio500.Sim.Contracts;

namespace Studio500.Sim;

public enum SimAddrKind
{
    None,
    InputBit,     // I:s.w/b  field input terminal (sim may write)
    InputWord,    // I:s.w    analog input word (sim may write)
    OutputBit,    // O:s.w/b  physical output terminal (read only)
    OutputWord,   // O:s.w    analog output word (read only)
    TableBit,     // B3:0/1, T4:0/DN, C5:0/DN, N7:0/3, S2:1/13 (read only)
    TableWord,    // N7:0, T4:0.ACC, C5:0.PRE (read only)
}

/// <summary>A resolved address. FlatWord is the field-image / physical-output index only (IoLayout order). File/Type/Element/Sub address the data table; for I:/O: element = slot and sub = word.</summary>
public readonly record struct SimAddr(SimAddrKind Kind, int FlatWord, int Bit, int File, int Type, int Element, int Sub, char Letter, string Text)
{
    public bool IsBit => Kind is SimAddrKind.InputBit or SimAddrKind.OutputBit or SimAddrKind.TableBit;
    public bool IsWord => Kind is SimAddrKind.InputWord or SimAddrKind.OutputWord or SimAddrKind.TableWord;
    /// <summary>Signed 16-bit table words (N, T, C, S). I:/O: analog words are unsigned raw values.</summary>
    public bool Signed => Kind == SimAddrKind.TableWord;
}

public static partial class SimAddress
{
    [GeneratedRegex(@"^(?<l>[IO])(?<f>\d*):(?<s>\d+)(?:\.(?<w>\d+))?(?:/(?<b>\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex IoRx();
    [GeneratedRegex(@"^(?<l>[BNTCS])(?<f>\d+):(?<e>\d+)(?:\.(?<m>\d+|PRE|ACC|CTL))?(?:/(?<b>\d+|EN|TT|DN|CU|CD|OV|UN))?$", RegexOptions.CultureInvariant)]
    private static partial Regex TableRx();
    [GeneratedRegex(@"^B(?<f>\d+)/(?<b>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex BFlatRx();

    // T and C control-word status bits, 1763-RM001D around line 8229 (timer word 0: EN 15, TT 14, DN 13) and
    // around line 8522 (counter word 0: CU 15, CD 14, DN 13, OV 12, UN 11). Sub-elements: 0 control, 1 PRE, 2 ACC.
    private static int StatusBit(char letter, string name) => (letter, name) switch
    {
        ('T', "EN") => 15, ('T', "TT") => 14, ('T', "DN") => 13,
        ('C', "CU") => 15, ('C', "CD") => 14, ('C', "DN") => 13, ('C', "OV") => 12, ('C', "UN") => 11,
        _ => -1,
    };

    /// <summary>
    /// Resolve text. Error is a user-facing reason when it fails. layout is required for I:/O:.
    /// table (optional) checks that B/N/T/C/S files and elements exist in the project data table.
    /// </summary>
    public static bool TryResolve(string? text, SimIoLayout layout, ISimTable? table, out SimAddr addr, out string? error)
    {
        addr = default; error = null;
        string t = (text ?? "").Trim().ToUpperInvariant();
        if (t.Length == 0) { error = "address is empty"; return false; }

        var m = IoRx().Match(t);
        if (m.Success)
        {
            char l = m.Groups["l"].Value[0];
            if (m.Groups["f"].Value.Length > 0 && m.Groups["f"].Value != (l == 'I' ? "1" : "0"))
            { error = $"{text}: the {(l == 'I' ? "input file is I1" : "output file is O0")}"; return false; }
            int slot = int.Parse(m.Groups["s"].Value);
            int word = m.Groups["w"].Success ? int.Parse(m.Groups["w"].Value) : 0;
            bool hasBit = m.Groups["b"].Success;
            int bit = hasBit ? int.Parse(m.Groups["b"].Value) : -1;
            // 1763-RM001D lines 1186-1196: Id:s.w/b, slot 0 embedded, slots 1 to 4 expansion, word 0 to 255, bit 0 to 15
            // (a word number is required above bit 15, line 1194; I:0/17 style is folded to I:0.1/1).
            if (hasBit && bit > 15) { word += bit / 16; bit %= 16; }
            bool input = l == 'I';
            string dir = input ? "input" : "output";
            if (slot > layout.MaxSlot) { error = $"{text}: the {SimIoLayout.FamilyName(layout.Family)} has slot 0 (embedded) and expansion slots 1 to {layout.MaxSlot} ({layout.SlotRangeSource})"; return false; }
            if (word > 255) { error = $"{text}: word number range is 0 to 255 ({(layout.Family == "1766" ? "1766-RM001J line 1360" : "1763-RM001D line 1196")})"; return false; }
            int flat = input ? layout.InputIndex(slot, word) : layout.OutputIndex(slot, word);
            if (flat < 0)
            {
                var si = layout.Slot(slot);
                int n = si is null ? 0 : input ? si.InputWords : si.OutputWords;
                error = si is null
                    ? $"{text}: slot {slot} is empty in the I/O configuration ({layout.Expansion.Count} expansion module(s))"
                    : n == 0
                        ? $"{text}: slot {slot} ({si.Catalog}) has no {dir} words, so there is no {l}:{slot} file"
                        : slot == 0
                            ? $"{text}: word {word} is not on the {layout.Catalog} embedded I/O ({dir} words 0 to {n - 1})"
                            : $"{text}: slot {slot} ({si.Catalog}) has {dir} words 0 to {n - 1}";
                return false;
            }
            var w = input ? layout.Inputs[flat] : layout.Outputs[flat];
            if (w.Kind == SimWordKind.Reserved)
            {
                // "no embedded analog" labels (1766-L32 without the A suffix) already say why; others are words our manuals do not describe.
                error = w.Label.Contains("no embedded analog", StringComparison.Ordinal)
                    ? $"{text}: no embedded analog {dir}s on {layout.Catalog} (only the 1766-L32BWAA, AWAA and BXBA have them), so the sim does not use it"
                    : $"{text}: {w.Label}: not described in the manuals we hold, so the sim does not use it";
                return false;
            }
            string canon;
            SimAddrKind kind;
            if (hasBit)
            {
                if (w.Kind != SimWordKind.Discrete) { error = $"{text}: {w.Label} is an analog word; use {SimIoLayout.WordText(l, slot, word)}"; return false; }
                if ((w.PointMask & (1 << bit)) == 0) { error = $"{text}: no terminal at bit {bit} ({w.Label})"; return false; }
                canon = SimIoLayout.BitText(l, slot, word, bit);
                kind = input ? SimAddrKind.InputBit : SimAddrKind.OutputBit;
            }
            else
            {
                if (w.Kind != SimWordKind.Analog) { error = $"{text}: {w.Label} is a discrete word; give a bit, for example {SimIoLayout.BitText(l, slot, word, 0)}"; return false; }
                canon = SimIoLayout.WordText(l, slot, word);
                kind = input ? SimAddrKind.InputWord : SimAddrKind.OutputWord;
            }
            // Data-table location: each slot is its own data area, I:slot.word / O:slot.word (SLOTS.SLC DATA I:0, I:1,
            // I:3, I:4, lines 71-91): element = slot, sub = word, in I1 / O0 (slot 0 is the I1/O0 file as before,
            // I:0.4 = element 0 sub 4). FlatWord is only the field-image / physical-output index (notes section 8).
            addr = new SimAddr(kind, flat, hasBit ? bit : -1, input ? 1 : 0, input ? SimFileTypes.I : SimFileTypes.O, slot, word, l, canon);
            return true;
        }

        int file, element, sub = 0, b = -1; char letter;
        var bf = BFlatRx().Match(t);
        if (bf.Success)
        {
            letter = 'B'; file = int.Parse(bf.Groups["f"].Value);
            int flatBit = int.Parse(bf.Groups["b"].Value);
            element = flatBit / 16; b = flatBit % 16;
        }
        else
        {
            var tm = TableRx().Match(t);
            if (!tm.Success) { error = $"{text}: not an address (examples: I:0/3, I:0.4, O:0/2, B3:0/1, T4:0/DN, N7:0)"; return false; }
            letter = tm.Groups["l"].Value[0];
            file = int.Parse(tm.Groups["f"].Value);
            element = int.Parse(tm.Groups["e"].Value);
            string sm = tm.Groups["m"].Success ? tm.Groups["m"].Value : "";
            string bs = tm.Groups["b"].Success ? tm.Groups["b"].Value : "";
            bool tc = letter is 'T' or 'C';
            if (sm.Length > 0)
            {
                if (!tc) { error = $"{text}: .{sm} is only for timer and counter files"; return false; }
                sub = sm switch { "CTL" => 0, "PRE" => 1, "ACC" => 2, _ => int.TryParse(sm, out var n) ? n : 99 };
                if (sub > 2) { error = $"{text}: timer and counter sub-elements are 0 to 2 (CTL, PRE, ACC)"; return false; }
            }
            if (bs.Length > 0)
            {
                if (char.IsDigit(bs[0])) b = int.Parse(bs);
                else
                {
                    if (!tc || sm.Length > 0 && sub != 0) { error = $"{text}: /{bs} is a timer or counter status bit"; return false; }
                    b = StatusBit(letter, bs);
                    if (b < 0) { error = $"{text}: /{bs} is not a {(letter == 'T' ? "timer (EN, TT, DN)" : "counter (CU, CD, DN, OV, UN)")} bit"; return false; }
                }
                if (b > 15) { error = $"{text}: bit numbers in an element are 0 to 15"; return false; }
            }
            else if (tc && sm.Length == 0) { error = $"{text}: give a status bit (/DN) or a word (.ACC, .PRE)"; return false; }
        }
        int type = SimFileTypes.OfLetter(letter);
        if (letter == 'S' && file != 2) { error = $"{text}: the status file is S2"; return false; }
        if (table is not null)
        {
            int count = table.ElementCount(file, type);
            if (count <= 0) { error = $"{text}: file {letter}{file} is not in the project data table"; return false; }
            if (element >= count) { error = $"{text}: {letter}{file} has {count} element(s) (0 to {count - 1})"; return false; }
        }
        bool isBit = b >= 0;
        string ctext = letter is 'T' or 'C'
            ? (isBit && sub == 0 ? $"{letter}{file}:{element}/{StatusName(letter, b) ?? b.ToString()}" : $"{letter}{file}:{element}.{SubName(sub)}{(isBit ? "/" + b : "")}")
            : $"{letter}{file}:{element}{(isBit ? "/" + b : "")}";
        addr = new SimAddr(isBit ? SimAddrKind.TableBit : SimAddrKind.TableWord, -1, b, file, type, element, sub, letter, ctext);
        return true;
    }

    private static string SubName(int sub) => sub switch { 0 => "CTL", 1 => "PRE", _ => "ACC" };
    private static string? StatusName(char letter, int bit) => (letter, bit) switch
    {
        ('T', 15) => "EN", ('T', 14) => "TT", ('T', 13) => "DN",
        ('C', 15) => "CU", ('C', 14) => "CD", ('C', 13) => "DN", ('C', 12) => "OV", ('C', 11) => "UN",
        _ => null,
    };

    public static bool TryResolve(string? text, SimIoLayout layout, ISimTable? table, out SimAddr addr) => TryResolve(text, layout, table, out addr, out _);
}
