// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.6: right-click Cross Reference on an address in the ladder or a data file table.
// RSLogix 500 12.00 help, RSLX500 book (box: references/rslogix-500/txt/help/RSLX500/):
//   199661 "Cross Reference": "The cross reference function searches the entire project and finds every occurrence of the
//          selected element address only." Ladder: "Click the instruction in the ladder program, right-click and select
//          Cross Reference." Data file dialog box: "Click an address ... right-click and select Cross Reference."
//   199684 "Data Table, right mouse functions": item "Cross Reference"; "if you perform a cross-reference search of the timer
//          address T4:3, only occurrences of the timer element are displayed in a separate Cross Reference tab. The cross
//          reference search will not indicate timer done bit instructions and preset and accumulator words."
//   199662 "Cross Reference Report dialog box": "A cross reference listing includes the address, symbol, mnemonic, file #, and
//          rung #." Tip: "Double-click a rung number in the cross reference display to go directly to the instruction".
//   209037 "Cross Reference Report dialog box properties": right mouse "Go to Rung" ("Go to Rung 2:6").
//   Getting Results Guide LG500-GR002J-EN-E p. 54: "address, symbol, instruction mnemonic, file number and name, and rung number".
// So the Cross Reference list holds exact matches of the selected address only (RSLogix). Logic adds a separate, labeled
// "Related" list (not RSLogix 500 behavior) with the word or element a bit belongs to and, for an element, its sub-elements
// and bits (T4:0/DN, T4:0.PRE), so nothing is hidden. Indirect operands are listed by their pointer words only.
namespace Studio500.Ladder;

public enum XrefMatch
{
    /// <summary>The selected address itself (RSLogix 500 Cross Reference).</summary>
    Exact,
    /// <summary>Logic addition: the word or element that holds the selected bit (B3:0 for B3:0/15, T4:0 for T4:0/DN).</summary>
    Parent,
    /// <summary>Logic addition: a bit or sub-element of the selected word or element (T4:0/DN, T4:0.PRE for T4:0).</summary>
    Child,
}

/// <summary>One usage: program file number and name, rung index (0-based, shown as RSLogix rung number), instruction index
/// in walk order (ProgramVerifier.Walk), mnemonic and the operand as written.</summary>
public sealed record XrefHit(int File, string FileName, int Rung, int Instruction, string Mnemonic, string Address, string Symbol, XrefMatch Match)
{
    /// <summary>RSLogix status bar form "2:0006" is OnlineBar.FileRung; the report entry form is "File #2 - 6".</summary>
    public string GoToRungText => CrossReference.GoToRungLabel(File, Rung);
}

public sealed record XrefResult(string Address, string Symbol, IReadOnlyList<XrefHit> Exact, IReadOnlyList<XrefHit> Related, string? Error)
{
    public bool Empty => Exact.Count == 0;
}

public static class CrossReference
{
    /// <summary>Ladder operand menu text (RSLogix capture 2026-11-24): "Cross Reference - N7:0".</summary>
    public static string LadderMenuText(string addr) => "Cross Reference - " + addr;
    /// <summary>Data table right mouse item (help 199684): "Cross Reference".</summary>
    public const string DataTableMenuText = "Cross Reference";
    /// <summary>RSLogix shows the results "in a separate Cross Reference tab" (help 199684). Logic shows them in a window.</summary>
    public const string TabName = "Cross Reference";
    public static string WindowTitle(string addr) => TabName + " - " + addr;
    /// <summary>Logic 1.7.7: label of the docked tab a Cross Reference window folds into after a jump,
    /// for example "Cross Reference: B3:0/15 (4)". N is the number of exact uses.</summary>
    public static string DockedTabText(string addr, int count) => TabName + ": " + addr + " (" + count + ")";
    public const string DockedTabTip = "Click to bring the Cross Reference window back and go to another location. Close in that window removes this tab.";
    public const string WindowHint = "Double-click a row (or select it and click Go to Rung) to go to that rung. The window then folds into a Cross Reference tab in the Logic status bar; click the tab to bring it back.";
    /// <summary>Columns: help 199662 (address, symbol, mnemonic, file #, rung #) and LG500-GR002J p. 54 (file number and name).</summary>
    public static readonly string[] Columns = { "Address", "Symbol", "Mnemonic", "File #", "File Name", "Rung #" };
    /// <summary>Right mouse item (help 209037): "Go to Rung 2:6".</summary>
    public static string GoToRungLabel(int file, int rung) => "Go to Rung " + file + ":" + rung;
    public const string RelatedHeading = "Related (Logic addition, not in RSLogix 500): the word or element this address belongs to, and its bits and sub-elements";
    public static string EmptyText(string addr) => "No occurrences of " + addr + " in the ladder program files (0 found).";
    public const string Cite = "RSLogix 500 help 199661, 199684, 199662, 209037; LG500-GR002J-EN-E p. 54";

    /// <summary>Address key with bit-only forms folded (B3/15 = B3:0/15, B3/31 = B3:1/15) and I/O word 0 explicit.</summary>
    public readonly record struct Key(char Type, int FileNumber, int Element, int Word, int? Bit)
    {
        public bool SameElement(Key o) => Type == o.Type && FileNumber == o.FileNumber && Element == o.Element;
    }

    public static bool TryKey(Operand op, out Key key)
    {
        key = default;
        if (op.Kind != OperandKind.Address || op.IsIndirect) return false;
        int elem = op.Element, word = op.Word;
        int? bit = op.Bit;
        if (op.BitOnly && bit is int b)
        {
            int perWord = 16;
            elem = b / perWord; bit = b % perWord; word = 0;
            if (op.FileType is 'O' or 'I') { elem = op.Element; word = b / perWord; }
        }
        key = new Key(op.FileType, op.FileNumber, elem, word, bit);
        return true;
    }

    public static bool TryKey(string addr, out Key key, out string? error)
    {
        key = default; error = null;
        Operand op;
        // Bit-only text (B3/15, B3/496) as RSLogix shows B file bits; the rung text parser does not take it, so build it here.
        var bo = System.Text.RegularExpressions.Regex.Match(addr.Trim().ToUpperInvariant(), @"^B(\d+)/(\d+)$");
        if (bo.Success)
            return TryKey(new Operand(OperandKind.Address, 'B', int.Parse(bo.Groups[1].Value), 0, Bit: int.Parse(bo.Groups[2].Value), BitOnly: true), out key);
        try { op = SlcFormat.ParseOperand(addr); }
        catch (FormatException ex)
        {
            var two = System.Text.RegularExpressions.Regex.Match(addr.Trim().ToUpperInvariant(), @"^(ST|MG|PD)\d+:");
            error = two.Success ? $"{addr}: {two.Groups[1].Value} file addresses are not modeled in Logic's ladder, so Cross Reference cannot search them." : ex.Message;
            return false;
        }
        // ST and M0/M1 operands load and draw since 7 Dec 2026, but the Key here holds a one-letter file type.
        if (op.Kind == OperandKind.NamedFile) { error = $"{addr}: {op.Function} file addresses are not modeled in Logic's cross reference yet, so Cross Reference cannot search them."; return false; }
        if (op.Kind != OperandKind.Address) { error = addr + " is not a data table address"; return false; }
        if (op.IsIndirect) { error = addr + " is an indirect address; pick the pointer word instead"; return false; }
        return TryKey(op, out key);
    }

    /// <summary>Element-level form: T, C, R and the other multi-word types address the element with word 0 and no bit.</summary>
    static bool HasSubWords(char t) => FileTypes.SubWord.ContainsKey(t);

    public static XrefMatch? Classify(Key target, Key used)
    {
        if (!target.SameElement(used)) return null;
        if (used.Word == target.Word && used.Bit == target.Bit) return XrefMatch.Exact;
        if (target.Bit is int)
        {
            // B3:0 (word) for B3:0/15; T4:0 (element) for T4:0/DN.
            if (used.Bit is null && (used.Word == target.Word || (used.Word == 0 && HasSubWords(target.Type)))) return XrefMatch.Parent;
            return null;
        }
        if (target.Word == 0)
        {
            // Word or element: its bits (B3:0/5) and sub-elements (T4:0/DN, T4:0.PRE).
            return HasSubWords(target.Type) || used.Word == 0 ? XrefMatch.Child : null;
        }
        // A sub-element word (T4:0.PRE, O:0.1): its bits, and the element it belongs to.
        if (used.Word == target.Word && used.Bit is int) return XrefMatch.Child;
        if (used.Word == 0 && used.Bit is null && HasSubWords(target.Type)) return XrefMatch.Parent;
        return null;
    }

    /// <summary>Every operand an instruction uses, including the pointer words of an indirect address (N10:0 in N7:[N10:0]).</summary>
    /// <summary>Logic 1.7.11: the instruction a Cross Reference jump lands on. The hit's own index when that
    /// instruction has the hit's mnemonic and address; otherwise the first instruction on the rung with both (then with the
    /// address only); otherwise the index as given. -1 when the rung has no such instruction at all.</summary>
    public static int JumpIndex(Rung rung, int index, string? mnemonic, string? address)
    {
        var list = ProgramVerifier.Walk(rung.Elements).Select(x => x.Ins).ToList();
        bool Has(int i) => AddressMatches(list[i], address);
        bool Mn(int i) => mnemonic is null || string.Equals(list[i].Mnemonic, mnemonic, StringComparison.OrdinalIgnoreCase);
        if (index >= 0 && index < list.Count && Mn(index) && Has(index)) return index;
        for (int i = 0; i < list.Count; i++) if (Mn(i) && Has(i)) return i;
        for (int i = 0; i < list.Count; i++) if (Has(i)) return i;
        return index >= 0 && index < list.Count ? index : -1;
    }

    /// <summary>True when the instruction uses this address exactly, or a parent/child of it (T4:3 for T4:3/DN, B3:0 for B3:0/15).</summary>
    public static bool AddressMatches(Instruction ins, string? address)
    {
        if (address is null) return true;
        foreach (var o in AllOperands(ins).SelectMany(Uses))
        {
            var text = o.Text();
            if (string.Equals(text, address, StringComparison.OrdinalIgnoreCase)) return true;
            if (TryKey(o, out var used) && TryKey(address, out var target, out _) && Classify(target, used) is not null)
                return true;
        }
        return false;
    }

    /// <summary>True when two displayed addresses are the same element or a parent/child (used when painting the jump highlight).</summary>
    public static bool DisplayAddressMatches(string? shown, string? selected)
    {
        if (string.IsNullOrWhiteSpace(selected)) return false;
        if (string.IsNullOrWhiteSpace(shown)) return false;
        if (string.Equals(shown, selected, StringComparison.OrdinalIgnoreCase)) return true;
        return TryKey(shown, out var used, out _) && TryKey(selected, out var target, out _) && Classify(target, used) is not null;
    }

    /// <summary>The instruction's operands plus the addresses named in a CPT Expression (1766-RM001J p.156).</summary>
    public static IEnumerable<Operand> AllOperands(Instruction ins)
    {
        foreach (var o in ins.Operands) yield return o;
        if (ins.Expression is not { } x) yield break;
        List<Operand> more;
        try { more = CptExpression.Operands(x).ToList(); } catch (FormatException) { yield break; }
        foreach (var o in more) yield return o;
    }

    public static IEnumerable<Operand> Uses(Operand op)
    {
        if (op.Kind != OperandKind.Address) yield break;
        if (!op.IsIndirect) yield return op;
        foreach (var p in new[] { op.FilePtr, op.ElementPtr, op.BitPtr })
            if (p is not null) foreach (var u in Uses(p)) yield return u;
    }

    public static XrefResult Find(LadderProgram program, string address)
    {
        var shown = address.Trim().ToUpperInvariant();
        if (!TryKey(shown, out var target, out var err))
            return new XrefResult(shown, "", Array.Empty<XrefHit>(), Array.Empty<XrefHit>(), err);
        var exact = new List<XrefHit>();
        var related = new List<XrefHit>();
        foreach (var f in program.Files.OrderBy(f => f.Number))
        {
            for (int r = 0; r < f.Rungs.Count; r++)
            {
                int i = 0;
                foreach (var (ins, _) in ProgramVerifier.Walk(f.Rungs[r].Elements))
                {
                    foreach (var top in AllOperands(ins))
                        foreach (var op in Uses(top))
                        {
                            if (!TryKey(op, out var k)) continue;
                            if (Classify(target, k) is not { } m) continue;
                            var text = op.Text();
                            var hit = new XrefHit(f.Number, f.Name ?? "", r, i, ins.Mnemonic, text, SymbolFor(program, text), m);
                            (m == XrefMatch.Exact ? exact : related).Add(hit);
                        }
                    i++;
                }
            }
        }
        return new XrefResult(shown, SymbolFor(program, shown), exact, related, null);
    }

    static string SymbolFor(LadderProgram p, string addr)
    {
        try { return AddressAssist.ResolvedDocs(p, addr).Symbol; } catch { return ""; }
    }

    /// <summary>Row cells in <see cref="Columns"/> order. Rung # is the RSLogix rung number (0-based index, as on the rung).</summary>
    public static string[] Row(XrefHit h) => new[]
    {
        h.Address, h.Symbol, h.Mnemonic, h.File.ToString(System.Globalization.CultureInfo.InvariantCulture), h.FileName,
        h.Rung.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };

    /// <summary>Plain text listing (tests, screenshots): one line per usage, exact first, then the labeled Related list.</summary>
    public static string Text(XrefResult r)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(WindowTitle(r.Address)).Append('\n');
        if (r.Error is not null) { sb.Append(r.Error).Append('\n'); return sb.ToString(); }
        sb.Append(string.Join(" | ", Columns)).Append('\n');
        if (r.Exact.Count == 0) sb.Append(EmptyText(r.Address)).Append('\n');
        foreach (var h in r.Exact) sb.Append(string.Join(" | ", Row(h))).Append('\n');
        if (r.Related.Count > 0)
        {
            sb.Append(RelatedHeading).Append('\n');
            foreach (var h in r.Related) sb.Append(string.Join(" | ", Row(h))).Append('\n');
        }
        return sb.ToString();
    }
}
