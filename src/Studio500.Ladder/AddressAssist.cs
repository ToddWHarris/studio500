// Copyright (c) Bartlow Enterprises. All rights reserved.
// Address guidance for typed operands: completions from the open program's data files and symbols,
// symbol lookup, and the documentation (symbol and description) rules for one address.
// Symbol and description limits are from the RSLogix 500 help on the box (topics 199698, 199390, 199387,
// 209134). Where the help says nothing, the checks are conservative and are listed in DESIGN.md section 9.
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public sealed record AddressCompletion(string Insert, string Display, bool IsFinal);

public static partial class AddressAssist
{
    public const int SymbolMax = 20, DescriptionLines = 5, DescriptionLineMax = 20;

    /// <summary>Symbol suffixes RSLogix 500 does not allow at the end of a symbol name (help topic 199698).</summary>
    public static readonly string[] SymbolBadSuffixes =
    {
        "_PRE", "_ACC", "_LEN", "_POS", "_DN", "_TT", "_EN", "_IE", "_LS", "_PE", "_IL", "_IH", "_IN", "_IV", "_LP", "_HP",
        "_UA", "_UN", "_OV", "_CD", "_CU", "_FD", "_UL", "_ER", "_EM", "_EU",
    };

    [GeneratedRegex(@"^[A-Z0-9_]+$")] private static partial Regex SymCharsRx();
    [GeneratedRegex(@"^\d+[DOHEB]$")] private static partial Regex NumLetterRx();
    [GeneratedRegex(@"^[IOS]\d$")] private static partial Regex IosDigitRx();
    [GeneratedRegex(@"^[A-Z]_")] private static partial Regex LetterUnderscoreRx();
    [GeneratedRegex(@"^([TC]\d+:\d+)[./]")] private static partial Regex ElemParentRx();
    [GeneratedRegex(@"^(.*?)/(\w+)$")] private static partial Regex BitParentRx();

    /// <summary>Every address in the program that fits the operand role (data files, I/O words, documented
    /// and used addresses), in file order.</summary>
    public static List<string> Candidates(LadderProgram p, int fileNumber, InstructionSpec spec, OperandRole role)
    {
        var o = new List<string>(); var seen = new HashSet<string>();
        void Add(Operand op)
        {
            var t = op.Text();
            if (!seen.Add(t)) return;
            if (ProgramVerifier.CheckOperand(p, fileNumber, spec, role, op, p.SourceKind == ProgramSourceKind.Slc).Any(x => x.Item1 == Severity.Error)) return;
            o.Add(t);
        }
        if (role == OperandRole.ProgramFile)
        {
            foreach (var f in p.Files.Where(f => f.Number >= 3 && f.Number != fileNumber)) Add(Operand.Immediate(f.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            return o;
        }
        foreach (var df in p.Data.Values)
        {
            char t = df.FileType; int fn = df.FileNumber;
            if (t is 'O' or 'I')
            {
                for (int w = 0; w < df.Words.Count; w++)
                {
                    Add(new Operand(OperandKind.Address, t, fn, 0, w));
                    for (int b = 0; b < 16; b++) Add(new Operand(OperandKind.Address, t, fn, 0, w, b));
                }
                continue;
            }
            if (t is 'S' or 'F') continue;
            for (int e = 0; e < df.ElementCount; e++)
            {
                switch (role)
                {
                    case OperandRole.Bit:
                        if (t is 'B' or 'N') for (int b = 0; b < 16; b++) Add(new Operand(OperandKind.Address, t, fn, e, 0, b));
                        else if (FileTypes.BitNames.TryGetValue(t, out var bn)) foreach (var b in bn.Keys.OrderByDescending(k => k)) Add(new Operand(OperandKind.Address, t, fn, e, 0, b));
                        break;
                    case OperandRole.Source: case OperandRole.Dest:
                        if (t is 'B' or 'N') Add(new Operand(OperandKind.Address, t, fn, e));
                        else if (FileTypes.SubWord.TryGetValue(t, out var sw)) foreach (var w in sw.Values) Add(new Operand(OperandKind.Address, t, fn, e, w));
                        break;
                    default:
                        Add(new Operand(OperandKind.Address, t, fn, e));
                        break;
                }
            }
        }
        // documented and used addresses (I/O and S in an .SLC have no DATA section)
        foreach (var a in p.Docs.Symbols.Keys.Concat(p.Docs.Descriptions.Keys)
                     .Concat(p.Files.SelectMany(f => f.Rungs).SelectMany(r => ProgramVerifier.Walk(r.Elements)).SelectMany(x => x.Ins.Operands).Where(x => x.IsAddress).Select(x => x.Text())))
        {
            try { var op = SlcFormat.ParseOperand(a); if (op.IsAddress) Add(op); } catch (FormatException) { }
        }
        return o;
    }

    /// <summary>Completions for what has been typed so far (case-insensitive). Typing B lists the B files (B3:),
    /// B3: lists its elements, B3:0/ lists bits 0-15. Symbols that start with the typed text are listed too;
    /// picking one inserts its address.</summary>
    public static List<AddressCompletion> Completions(LadderProgram p, int fileNumber, InstructionSpec spec, OperandRole role, string typed, int max = 200)
    {
        var t = (typed ?? "").Trim().ToUpperInvariant();
        var cands = Candidates(p, fileNumber, spec, role);
        var o = new List<AddressCompletion>(); var seen = new HashSet<string>();
        var look = LadderLayout.ModelLookup(p);
        // symbols first when the text does not look like an address yet
        if (t.Length > 0 && !t.Contains(':'))
            foreach (var kv in p.Docs.Symbols.Where(kv => kv.Value.StartsWith(t, StringComparison.OrdinalIgnoreCase)).OrderBy(kv => kv.Value, StringComparer.Ordinal))
                if (cands.Contains(kv.Key) && seen.Add("sym:" + kv.Value))
                    o.Add(new AddressCompletion(kv.Key, $"{kv.Value}  = {kv.Key}", true));
        foreach (var c in cands)
        {
            if (!c.StartsWith(t, StringComparison.Ordinal)) continue;
            int d = c.IndexOfAny(new[] { ':', '/', '.' }, t.Length);
            string ins = d >= 0 && d < c.Length - 1 ? c[..(d + 1)] : c;
            if (!seen.Add(ins)) continue;
            bool fin = ins == c;
            string disp = ins;
            if (fin)
            {
                var inf = look(c);
                if (inf is not null && (inf.Symbol.Length > 0 || inf.Descriptions.Count > 0))
                    disp += "  " + (inf.Symbol.Length > 0 ? $"<{inf.Symbol}> " : "") + string.Join(" / ", inf.Descriptions);
            }
            else disp += $"  ({cands.Count(x => x.StartsWith(ins, StringComparison.Ordinal))} addresses)";
            o.Add(new AddressCompletion(ins, disp, fin));
            if (o.Count >= max) break;
        }
        return o;
    }

    /// <summary>Address for a symbol typed in an operand box (case-insensitive), or null.</summary>
    public static string? ResolveSymbol(LadderProgram p, string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return null;
        var hits = p.Docs.Symbols.Where(kv => string.Equals(kv.Value, t, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    /// <summary>Documentation stored for exactly this address (not inherited from the element or word).</summary>
    public static (string Symbol, List<string> Description) ExactDocs(LadderProgram p, string addr)
    {
        p.Docs.Symbols.TryGetValue(addr, out var s);
        p.Docs.Descriptions.TryGetValue(addr, out var d);
        return (s ?? "", d?.ToList() ?? new List<string>());
    }

    /// <summary>The word or element address a bit or sub-element inherits documentation from, or null.
    /// T4:0/DN and T4:0.PRE inherit from T4:0; B3:0/5 inherits from B3:0; I:0.0/3 inherits from I:0.0.</summary>
    public static string? ParentAddress(string addr)
    {
        if (string.IsNullOrWhiteSpace(addr)) return null;
        var e = ElemParentRx().Match(addr);
        if (e.Success) return e.Groups[1].Value;
        var b = BitParentRx().Match(addr);
        return b.Success ? b.Groups[1].Value : null;
    }

    /// <summary>Documentation shown for an address: exact docs if present, otherwise inherited from
    /// <see cref="ParentAddress"/>. Symbol and description inherit independently.</summary>
    public static (string Symbol, List<string> Description, bool Inherited, string? From) ResolvedDocs(LadderProgram p, string addr)
    {
        var (s, d) = ExactDocs(p, addr);
        var from = ParentAddress(addr);
        if (from is null) return (s, d, false, null);
        var (ps, pd) = ExactDocs(p, from);
        bool inhSym = s.Length == 0 && ps.Length > 0;
        bool inhDesc = d.Count == 0 && pd.Count > 0;
        if (inhSym) s = ps;
        if (inhDesc) d = pd;
        bool inh = inhSym || inhDesc;
        return (s, d, inh, inh ? from : null);
    }

    /// <summary>Canvas suffix when a symbol is inherited: " (element)" for T/C, " (word)" for a bit.</summary>
    public static string InheritedTag(string addr)
    {
        var from = ParentAddress(addr);
        if (from is null) return " (word)";
        return ElemParentRx().IsMatch(addr) ? " (element)" : " (word)";
    }

    /// <summary>Split a description box into lines (blank trailing lines dropped).</summary>
    public static List<string> DescriptionLinesOf(string text)
    {
        var l = (text ?? "").Replace("\r\n", "\n").Split('\n').Select(x => x.TrimEnd()).ToList();
        while (l.Count > 0 && l[^1].Length == 0) l.RemoveAt(l.Count - 1);
        return l;
    }

    /// <summary>Symbol rules. Errors from RSLogix 500 help 199698/199390 (length 20, A-Z 0-9 and underscore,
    /// not all numerals, no numeral plus D/O/H/E/B, no I/O/S plus one numeral, no single letter plus underscore,
    /// the listed suffixes). Unique per address is a conservative check of this editor.</summary>
    public static List<(Severity Severity, string Message)> ValidateSymbol(LadderProgram p, string addr, string symbol)
    {
        var o = new List<(Severity, string)>();
        var s = (symbol ?? "").Trim().ToUpperInvariant();
        if (s.Length == 0) return o;
        if (s.Length > SymbolMax) o.Add((Severity.Error, $"symbol is {s.Length} characters; RSLogix 500 allows up to {SymbolMax}"));
        if (!SymCharsRx().IsMatch(s)) o.Add((Severity.Error, "symbol may use only letters A-Z, numerals 0-9 and the underscore (no spaces)"));
        else
        {
            if (s.All(char.IsDigit)) o.Add((Severity.Error, "symbol cannot be all numerals"));
            if (NumLetterRx().IsMatch(s)) o.Add((Severity.Error, "symbol cannot be a numeral followed by D, O, H, E or B (read as a number)"));
            if (IosDigitRx().IsMatch(s)) o.Add((Severity.Error, "symbol cannot be I, O or S followed by one numeral"));
            if (LetterUnderscoreRx().IsMatch(s)) o.Add((Severity.Error, "symbol cannot start with a single letter and an underscore (read as an address)"));
            var bad = SymbolBadSuffixes.FirstOrDefault(x => s.EndsWith(x, StringComparison.Ordinal));
            if (bad is not null) o.Add((Severity.Error, $"symbol cannot end with {bad}"));
        }
        var other = p.Docs.Symbols.FirstOrDefault(kv => kv.Key != addr && string.Equals(kv.Value, s, StringComparison.OrdinalIgnoreCase)).Key;
        if (other is not null) o.Add((Severity.Error, $"symbol {s} is already used for {other}"));
        return o;
    }

    /// <summary>Address description: up to 5 lines of 20 characters (RSLogix 500 help 199387, 209134).</summary>
    public static List<(Severity Severity, string Message)> ValidateDescription(IReadOnlyList<string> lines)
    {
        var o = new List<(Severity, string)>();
        if (lines.Count > DescriptionLines) o.Add((Severity.Error, $"description has {lines.Count} lines; RSLogix 500 allows {DescriptionLines}"));
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Length > DescriptionLineMax) o.Add((Severity.Error, $"description line {i + 1} is {lines[i].Length} characters; RSLogix 500 allows {DescriptionLineMax} per line"));
            if (lines[i].Contains('"')) o.Add((Severity.Error, $"description line {i + 1}: leave out the \" character (CSV export)"));
        }
        return o;
    }

    /// <summary>Instructions in the program that use this address (any operand), excluding one instance.</summary>
    public static int UsageCount(LadderProgram p, string addr, Instruction? except = null) =>
        p.Files.SelectMany(f => f.Rungs).SelectMany(r => ProgramVerifier.Walk(r.Elements)).Select(x => x.Ins)
         .Count(i => !ReferenceEquals(i, except) && i.Operands.Any(o => o.IsAddress && o.Text() == addr));
}

/// <summary>Live Symbol and Description autofill for one operand of the instruction dialog:
/// when the typed address becomes valid and has docs, fill the fields; if the user typed their own text, keep it
/// and offer the existing doc as a hint instead; clear auto-filled values when the address has no docs.</summary>
public sealed class DocAutofill
{
    public string Symbol { get; private set; } = "";
    public string Description { get; private set; } = "";
    /// <summary>"existing doc: ..." when the user's own text differs from the docs of the address; null otherwise.</summary>
    public string? Hint { get; private set; }
    public string? Address { get; private set; }
    string _autoSym = "", _autoDesc = "";
    (string Sym, string Desc)? _pending;

    /// <summary>The user typed in the Symbol or Description field.</summary>
    public void UserEdited(string symbol, string description) { Symbol = symbol ?? ""; Description = description ?? ""; }

    bool UserOwned => (Symbol != _autoSym || Description != _autoDesc) && (Symbol.Length > 0 || Description.Length > 0);

    /// <summary>The operand box now holds this valid address (null when not a valid address).</summary>
    public void AddressChanged(LadderProgram p, string? addr)
    {
        if (addr is null) { Hint = null; _pending = null; return; }
        Address = addr;
        var (s, d) = AddressAssist.ExactDocs(p, addr);
        var desc = string.Join("\r\n", d);
        if (!UserOwned)
        {
            Symbol = s; Description = desc; _autoSym = s; _autoDesc = desc; Hint = null; _pending = null;
            return;
        }
        bool differs = !string.Equals(Symbol.Trim(), s, StringComparison.OrdinalIgnoreCase) || AddressAssist.DescriptionLinesOf(Description).SequenceEqual(d) == false;
        if (differs && (s.Length > 0 || d.Count > 0))
        {
            Hint = $"existing doc: {(s.Length > 0 ? s : "(no symbol)")}" + (d.Count > 0 ? " / " + string.Join(" ", d) : "");
            _pending = (s, desc);
        }
        else { Hint = null; _pending = null; }
    }

    /// <summary>[Use]: take the existing doc of the address into the fields.</summary>
    public void UseExisting()
    {
        if (_pending is not { } p) return;
        Symbol = p.Sym; Description = p.Desc; _autoSym = p.Sym; _autoDesc = p.Desc; Hint = null; _pending = null;
    }

    /// <summary>The documentation change this operand makes, or null when the fields equal the stored docs.</summary>
    public (string Address, string Symbol, List<string> Description)? Edit(LadderProgram p)
    {
        if (Address is null) return null;
        var (s, d) = AddressAssist.ExactDocs(p, Address);
        var ns = Symbol.Trim().ToUpperInvariant(); var nd = AddressAssist.DescriptionLinesOf(Description);
        if (ns == s && nd.SequenceEqual(d)) return null;
        return (Address, ns, nd);
    }
}
