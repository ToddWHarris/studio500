// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.16 work (weekend, "Get it done!"): Search > Find / Find All / Replace.
// RSLogix 500 Getting Results Guide (LG500-GR002J-EN-E, Sept 2018, "Search and replace instructions"):
//   "Use Find to locate instructions, addresses, and symbols in program files. Use Replace to search and replace items.
//    You can use wildcards in a search." and "From the Search menu, click Find or Replace. Enter the mnemonic (XIC, TON,
//    etc.), the address (B3/4, etc.) or both mnemonic and address (XIC B3/4), or mnemonic and symbol (XIC SYMBOL)."
// What is ours (NOT VERIFIED against RSLogix 500, which was not opened for this work): the exact dialog fields, the
// wildcard syntax (here * and ? in symbol and description text only), description-text search, the scope choices,
// the "include bits and sub-elements" option, and the result list columns.
// OFFLINE ONLY: nothing here talks to a PLC. Replace changes the in-memory program through LadderDocument.Edit (one undo
// step); it never writes a file, and it refuses a program that came from an .RSS file.
using System.Globalization;
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public enum FindKind { Auto, Address, Symbol, Mnemonic, Description }

public enum FindScopeKind { CurrentFile, AllFiles, SelectedFiles }

public sealed record FindScope(FindScopeKind Kind, int CurrentFile = 2, IReadOnlyCollection<int>? Files = null)
{
    public static FindScope All => new(FindScopeKind.AllFiles);
    public bool Includes(int file) => Kind switch
    {
        FindScopeKind.CurrentFile => file == CurrentFile,
        FindScopeKind.SelectedFiles => Files is not null && Files.Contains(file),
        _ => true,
    };
    public string Label => Kind switch
    {
        FindScopeKind.CurrentFile => "file " + CurrentFile.ToString(CultureInfo.InvariantCulture),
        FindScopeKind.SelectedFiles => "files " + string.Join(", ", (Files ?? Array.Empty<int>()).OrderBy(x => x)),
        _ => "all program files",
    };
}

public sealed record FindOptions(FindKind Kind = FindKind.Auto, bool MatchCase = false, bool IncludeBits = false,
    bool IncludeRungComments = true);

/// <summary>Where a hit is. Instruction = an operand or mnemonic of an instruction; RungComment = rung comment text;
/// DataTable = an address description or symbol whose address no instruction in scope uses (File and Rung are -1).</summary>
public enum FindWhere { Instruction, RungComment, DataTable }

public sealed record FindHit(int File, string FileName, int Rung, int Instruction, string Mnemonic, string Address,
    string Symbol, FindWhere Where, string Detail)
{
    public bool CanJump => File >= 0 && Rung >= 0;
}

public sealed record FindResult(string Query, FindKind Resolved, string Explanation, IReadOnlyList<FindHit> Hits, string? Error)
{
    public bool Ok => Error is null;
}

public sealed record ReplaceChange(int File, int Rung, int Instruction, int OperandIndex, string Mnemonic, string OldText, string NewText);

public sealed record ReplacePlan(string From, string To, FindScope Scope, bool IncludeSymbols, bool IncludeBits,
    IReadOnlyList<ReplaceChange> Changes, IReadOnlyList<string> Errors, IReadOnlyList<string> Skipped)
{
    public bool CanApply => Errors.Count == 0 && Changes.Count > 0;
    public string Label => $"Replace {From} with {To} ({Changes.Count})";
}

public static class FindReplace
{
    public const string Cite = "LG500-GR002J-EN-E (RSLogix 500 Getting Results Guide, Sept 2018), Search and replace instructions";
    public const string Unverified = "Dialog layout, wildcard syntax, scope names and the include options are Logic's own; they were not compared with RSLogix 500 side by side.";
    public const string DocsNotMoved = "Symbols and descriptions stay on the old address; Replace changes instruction operands only.";
    public const string RssRefusal = "This program was opened from an RSLogix .RSS file, which is read-only in Logic. Save As .s5l first, then Replace.";
    public static readonly string[] ResultColumns = { "File #", "File Name", "Rung #", "Mnemonic", "Address", "Symbol", "Found in" };

    // ------------------------------------------------------------------ Find

    public static FindResult Find(LadderProgram p, string query, FindScope scope, FindOptions? options = null)
    {
        options ??= new FindOptions();
        var q = (query ?? "").Trim();
        if (q.Length == 0) return new FindResult(q, options.Kind, "", Array.Empty<FindHit>(), "Type an address, symbol, mnemonic or description text.");
        var plan = Resolve(p, q, options);
        if (plan.Error is not null) return new FindResult(q, plan.Kind, plan.Explain, Array.Empty<FindHit>(), plan.Error);
        var hits = new List<FindHit>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in p.Files.OrderBy(f => f.Number))
        {
            if (!scope.Includes(f.Number)) continue;
            for (int r = 0; r < f.Rungs.Count; r++)
            {
                var rung = f.Rungs[r];
                int i = 0;
                foreach (var (ins, _) in ProgramVerifier.Walk(rung.Elements))
                {
                    bool mnOk = plan.Mnemonic is null || string.Equals(ins.Mnemonic, plan.Mnemonic, StringComparison.OrdinalIgnoreCase);
                    if (plan.Kind == FindKind.Mnemonic)
                    {
                        if (mnOk) hits.Add(new FindHit(f.Number, f.Name ?? "", r, i, ins.Mnemonic, string.Join(" ", ins.Operands.Select(o => o.Text())), "", FindWhere.Instruction, ins.Mnemonic));
                    }
                    else if (mnOk)
                    {
                        foreach (var op in ins.Operands)
                        {
                            if (!OperandMatches(p, op, plan, options, out var detail)) continue;
                            var text = op.Text();
                            used.Add(text);
                            hits.Add(new FindHit(f.Number, f.Name ?? "", r, i, ins.Mnemonic, text, SymbolOf(p, text), FindWhere.Instruction, detail));
                            break;   // one row per instruction
                        }
                    }
                    i++;
                }
                if (plan.Kind == FindKind.Description && options.IncludeRungComments && !string.IsNullOrEmpty(rung.Comment) && plan.Text!.IsMatch(rung.Comment!))
                    hits.Add(new FindHit(f.Number, f.Name ?? "", r, -1, "", "", "", FindWhere.RungComment, Snip(rung.Comment!)));
            }
        }
        // Description / symbol text on addresses no instruction in scope uses: listed so nothing is hidden, not jumpable.
        if (plan.Kind is FindKind.Description or FindKind.Symbol && plan.Text is not null)
        {
            foreach (var addr in p.Docs.Symbols.Keys.Concat(p.Docs.Descriptions.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => a, StringComparer.Ordinal))
            {
                if (used.Contains(addr)) continue;
                var (sym, desc) = AddressAssist.ExactDocs(p, addr);
                string? d = plan.Kind == FindKind.Symbol
                    ? (plan.Text.IsMatch(sym) ? sym : null)
                    : (desc.FirstOrDefault(l => plan.Text.IsMatch(l)) ?? (plan.Text.IsMatch(sym) ? sym : null));
                if (d is null) continue;
                if (hits.Any(h => h.Where == FindWhere.Instruction && string.Equals(h.Address, addr, StringComparison.OrdinalIgnoreCase))) continue;
                hits.Add(new FindHit(-1, "", -1, -1, "", addr, sym, FindWhere.DataTable, Snip(d)));
            }
        }
        return new FindResult(q, plan.Kind, plan.Explain, hits, null);
    }

    /// <summary>Next hit after (file, rung, instruction) in program order, wrapping to the first (F3 style). Null when none.</summary>
    public static FindHit? Next(FindResult r, int file, int rung, int ins)
    {
        var j = r.Hits.Where(h => h.CanJump).ToList();
        if (j.Count == 0) return null;
        foreach (var h in j)
            if (h.File > file || (h.File == file && (h.Rung > rung || (h.Rung == rung && h.Instruction > ins)))) return h;
        return j[0];
    }

    public static string[] Row(FindHit h) => new[]
    {
        h.File < 0 ? "" : h.File.ToString(CultureInfo.InvariantCulture), h.FileName,
        h.Rung < 0 ? "" : h.Rung.ToString(CultureInfo.InvariantCulture), h.Mnemonic, h.Address, h.Symbol,
        h.Where switch { FindWhere.RungComment => "Rung comment: " + h.Detail, FindWhere.DataTable => "Data table docs only: " + h.Detail, _ => h.Detail },
    };

    public static string Text(FindResult r)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("Find All - ").Append(r.Query).Append(" (").Append(r.Explanation).Append(")\n");
        if (r.Error is not null) return sb.Append(r.Error).Append('\n').ToString();
        sb.Append(string.Join(" | ", ResultColumns)).Append('\n');
        foreach (var h in r.Hits) sb.Append(string.Join(" | ", Row(h))).Append('\n');
        sb.Append(r.Hits.Count.ToString(CultureInfo.InvariantCulture)).Append(" found.\n");
        return sb.ToString();
    }

    sealed record FindPlan(FindKind Kind, string Explain, string? Error, string? Mnemonic = null, CrossReference.Key? Key = null,
        string? AddressText = null, Regex? Text = null);

    static FindPlan Resolve(LadderProgram p, string q, FindOptions o)
    {
        var parts = q.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // "XIC B3/4" or "XIC SYMBOL" (LG500-GR002J). Only when the first word is a mnemonic Logic knows.
        if (o.Kind is FindKind.Auto && parts.Length == 2 && IsMnemonic(parts[0]))
        {
            var mn = parts[0].ToUpperInvariant();
            var inner = Resolve(p, parts[1], o with { Kind = FindKind.Auto });
            if (inner.Error is not null) return inner;
            if (inner.Kind is not (FindKind.Address or FindKind.Symbol))
                return new FindPlan(FindKind.Address, "", $"After {mn}, type an address or a symbol (for example {mn} followed by an address from your program).");
            return inner with { Mnemonic = mn, Explain = mn + " with " + inner.Explain };
        }
        switch (o.Kind)
        {
            case FindKind.Mnemonic:
                return IsMnemonic(q) ? new FindPlan(FindKind.Mnemonic, "instruction " + q.ToUpperInvariant(), null, q.ToUpperInvariant())
                    : new FindPlan(FindKind.Mnemonic, "", q + " is not an instruction mnemonic Logic knows.");
            case FindKind.Address:
                return AddressPlan(q) ?? new FindPlan(FindKind.Address, "", AddressError(q));
            case FindKind.Symbol:
            {
                if (HasWildcard(q)) return new FindPlan(FindKind.Symbol, "symbol pattern " + q, null, Text: Wild(q, o.MatchCase, whole: true));
                var a = AddressAssist.ResolveSymbol(p, q);
                if (a is null) return new FindPlan(FindKind.Symbol, "", "No address has the symbol " + q + ".");
                return (AddressPlan(a) ?? new FindPlan(FindKind.Symbol, "", AddressError(a))) with { Kind = FindKind.Symbol, Explain = "symbol " + q + " = " + a };
            }
            case FindKind.Description:
                return new FindPlan(FindKind.Description, "description text " + q, null, Text: Wild(q, o.MatchCase, whole: false));
        }
        // Auto: address, then mnemonic, then exact symbol, then description text.
        if (AddressPlan(q) is { } ap) return ap;
        if (IsMnemonic(q)) return new FindPlan(FindKind.Mnemonic, "instruction " + q.ToUpperInvariant(), null, q.ToUpperInvariant());
        if (!HasWildcard(q) && AddressAssist.ResolveSymbol(p, q) is { } sa && AddressPlan(sa) is { } sp)
            return sp with { Kind = FindKind.Symbol, Explain = "symbol " + q + " = " + sa };
        return new FindPlan(FindKind.Description, "description text " + q, null, Text: Wild(q, o.MatchCase, whole: false));
    }

    static FindPlan? AddressPlan(string q)
    {
        if (!LooksLikeAddress(q)) return null;
        if (!CrossReference.TryKey(q, out var key, out _)) return null;
        return new FindPlan(FindKind.Address, "address " + q.ToUpperInvariant(), null, Key: key, AddressText: q.ToUpperInvariant());
    }

    static string AddressError(string q)
    {
        CrossReference.TryKey(q, out _, out var err);
        return err ?? (q + " is not a data table address.");
    }

    static bool LooksLikeAddress(string q) => Regex.IsMatch(q.Trim(), @"^#?[A-Za-z]{1,2}\d*[:/\[]");

    public static bool IsMnemonic(string s) => InstructionTable.All.ContainsKey(s.Trim().ToUpperInvariant());

    static bool HasWildcard(string s) => s.IndexOfAny(new[] { '*', '?' }) >= 0;

    static Regex Wild(string s, bool matchCase, bool whole)
    {
        var body = Regex.Escape(s).Replace(@"\*", ".*").Replace(@"\?", ".");
        if (whole) body = "^" + body + "$";
        return new Regex(body, (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant);
    }

    static bool OperandMatches(LadderProgram p, Operand op, FindPlan plan, FindOptions o, out string detail)
    {
        detail = "";
        switch (plan.Kind)
        {
            case FindKind.Address:
            case FindKind.Symbol when plan.Key is not null:
            {
                if (!CrossReference.TryKey(op, out var k)) return false;
                var m = CrossReference.Classify(plan.Key!.Value, k);
                if (m == XrefMatch.Exact) { detail = plan.Kind == FindKind.Symbol ? "symbol" : "address"; return true; }
                if (o.IncludeBits && m == XrefMatch.Child) { detail = "bit or sub-element of " + plan.AddressText; return true; }
                return false;
            }
            case FindKind.Symbol:
            {
                var s = SymbolOf(p, op.Text());
                if (s.Length > 0 && plan.Text!.IsMatch(s)) { detail = "symbol " + s; return true; }
                return false;
            }
            case FindKind.Description:
            {
                if (op.Kind != OperandKind.Address) return false;
                var d = DocsOf(p, op.Text());
                var line = d.Desc.FirstOrDefault(l => plan.Text!.IsMatch(l));
                if (line is not null) { detail = "description: " + Snip(line); return true; }
                if (d.Sym.Length > 0 && plan.Text!.IsMatch(d.Sym)) { detail = "symbol " + d.Sym; return true; }
                return false;
            }
        }
        return false;
    }

    static (string Sym, List<string> Desc) DocsOf(LadderProgram p, string addr)
    {
        try { var r = AddressAssist.ResolvedDocs(p, addr); return (r.Symbol, r.Description); } catch { return ("", new List<string>()); }
    }

    static string SymbolOf(LadderProgram p, string addr) => DocsOf(p, addr).Sym;

    static string Snip(string s) { s = s.Replace('\r', ' ').Replace('\n', ' ').Trim(); return s.Length > 80 ? s[..77] + "..." : s; }

    // ------------------------------------------------------------------ Replace (addresses)

    /// <summary>Build a checked replace plan without changing <paramref name="p"/>. From / To are addresses; with
    /// includeSymbols either may also be a symbol (resolved to its address). With includeBits a word or element
    /// (B3:1, T4:2, N7:0) also moves its bits and sub-elements (B3:1/4 to B3:9/4, T4:2.ACC to T4:5.ACC).</summary>
    public static ReplacePlan Plan(LadderProgram p, string from, string to, FindScope scope, bool includeSymbols, bool includeBits = false)
    {
        var errors = new List<string>(); var skipped = new List<string>(); var changes = new List<ReplaceChange>();
        from = (from ?? "").Trim(); to = (to ?? "").Trim();
        if (IsRss(p)) errors.Add(RssRefusal);
        string? fa = AsAddress(p, from, includeSymbols, "Find What", errors);
        string? ta = AsAddress(p, to, includeSymbols, "Replace With", errors);
        if (errors.Count > 0 || fa is null || ta is null) return new ReplacePlan(from, to, scope, includeSymbols, includeBits, changes, errors, skipped);
        var fop = SlcFormat.ParseOperand(Canon(fa)); var top = SlcFormat.ParseOperand(Canon(ta));
        CrossReference.TryKey(fop, out var fk); CrossReference.TryKey(top, out var tk);
        if (fk.Type != tk.Type) errors.Add($"{fa} is a {fk.Type} file address and {ta} is a {tk.Type} file address. Replace keeps the file type the same.");
        if ((fk.Bit is null) != (tk.Bit is null)) errors.Add($"{fa} and {ta} must both be bits or both be words/elements.");
        if (fk.Word != tk.Word && fk.Type is not ('O' or 'I')) errors.Add($"{fa} and {ta} must name the same sub-element (for example both .ACC).");
        if (fk == tk) errors.Add("Find What and Replace With are the same address.");
        if (AddressDisplay.RangeError(top, p) is string re) errors.Add(ta + ": " + re + ". Create or resize the data file first (Data File Properties).");
        if (includeBits && fk.Bit is not null) includeBits = false;
        if (errors.Count > 0) return new ReplacePlan(from, to, scope, includeSymbols, includeBits, changes, errors, skipped);

        foreach (var f in p.Files.OrderBy(f => f.Number))
        {
            if (!scope.Includes(f.Number)) continue;
            for (int r = 0; r < f.Rungs.Count; r++)
            {
                int i = 0;
                foreach (var (ins, _) in ProgramVerifier.Walk(f.Rungs[r].Elements))
                {
                    for (int k = 0; k < ins.Operands.Count; k++)
                    {
                        var op = ins.Operands[k];
                        if (op.Kind == OperandKind.Address && op.IsIndirect && Mentions(op, fk))
                        { skipped.Add($"File {f.Number} rung {r} {ins.Mnemonic} {op.Text()}: indirect address, not changed"); continue; }
                        if (!CrossReference.TryKey(op, out var uk)) continue;
                        var m = CrossReference.Classify(fk, uk);
                        Operand? n = null;
                        if (m == XrefMatch.Exact) n = op.HashPrefix ? top with { HashPrefix = true } : top;
                        else if (includeBits && m == XrefMatch.Child)
                            n = new Operand(OperandKind.Address, tk.Type, tk.FileNumber, tk.Element,
                                fk.Type is 'O' or 'I' && fk.Word != 0 ? tk.Word : uk.Word, uk.Bit, HashPrefix: op.HashPrefix);
                        if (n is null) continue;
                        if (n.IsAddress && !n.IsIndirect && AddressDisplay.RangeError(n, p) is string ce)
                        { errors.Add($"File {f.Number} rung {r} {ins.Mnemonic} {op.Text()} -> {n.Text()}: {ce}"); continue; }
                        changes.Add(new ReplaceChange(f.Number, r, i, k, ins.Mnemonic, op.Text(), n.Text()));
                    }
                    i++;
                }
            }
        }
        if (changes.Count == 0 && errors.Count == 0) errors.Add($"{fa} is not used in {scope.Label}; nothing to replace.");
        if (changes.Count > 0 && errors.Count == 0)
        {
            // Check before apply: the replaced copy must not add any Verify error.
            var copy = p.Clone();
            ApplyTo(copy, changes);
            var before = ProgramVerifier.Verify(p).Where(v => v.Severity == Severity.Error).Select(v => v.Message).ToHashSet();
            foreach (var v in ProgramVerifier.Verify(copy).Where(v => v.Severity == Severity.Error && !before.Contains(v.Message)))
                errors.Add("Verify after replace: " + (v.File is int vf ? $"file {vf} " : "") + (v.Rung is int vr ? $"rung {vr}: " : "") + v.Message);
        }
        return new ReplacePlan(from, to, scope, includeSymbols, includeBits, changes, errors, skipped);
    }

    /// <summary>Apply a checked plan as one undo step. Throws when the plan has errors or the document changed since.</summary>
    public static int Apply(LadderDocument doc, ReplacePlan plan)
    {
        if (!plan.CanApply) throw new InvalidOperationException(plan.Errors.Count > 0 ? plan.Errors[0] : "Nothing to replace.");
        if (IsRss(doc.Program)) throw new InvalidOperationException(RssRefusal);
        var again = Plan(doc.Program, plan.From, plan.To, plan.Scope, plan.IncludeSymbols, plan.IncludeBits);
        if (!again.CanApply || again.Changes.Count != plan.Changes.Count || !again.Changes.SequenceEqual(plan.Changes))
            throw new InvalidOperationException("The program changed after the replace was checked. Check it again.");
        doc.Edit(plan.Label, prog => ApplyTo(prog, plan.Changes));
        return plan.Changes.Count;
    }

    static void ApplyTo(LadderProgram p, IReadOnlyList<ReplaceChange> changes)
    {
        foreach (var g in changes.GroupBy(c => (c.File, c.Rung)))
        {
            var list = ProgramVerifier.Walk(p.File(g.Key.File).Rungs[g.Key.Rung].Elements).Select(x => x.Ins).ToList();
            foreach (var c in g)
            {
                var ins = list[c.Instruction];
                if (ins.Operands[c.OperandIndex].Text() != c.OldText) throw new InvalidOperationException($"File {c.File} rung {c.Rung}: {c.OldText} is no longer there.");
                ins.Operands[c.OperandIndex] = SlcFormat.ParseOperand(c.NewText);
            }
        }
    }

    public static string Summary(ReplacePlan plan)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(plan.Label).Append(" in ").Append(plan.Scope.Label).Append('\n');
        foreach (var e in plan.Errors) sb.Append("ERROR: ").Append(e).Append('\n');
        foreach (var c in plan.Changes) sb.Append($"File {c.File} rung {c.Rung} {c.Mnemonic}: {c.OldText} -> {c.NewText}\n");
        foreach (var s in plan.Skipped) sb.Append("Skipped: ").Append(s).Append('\n');
        sb.Append(DocsNotMoved).Append('\n');
        return sb.ToString();
    }

    static bool Mentions(Operand op, CrossReference.Key k)
    {
        foreach (var ptr in new[] { op.FilePtr, op.ElementPtr, op.BitPtr })
            if (ptr is not null && CrossReference.TryKey(ptr, out var pk) && pk == k) return true;
        return op.FileType == k.Type && op.FileNumber == k.FileNumber && op.ElementPtr is not null;
    }

    static string Canon(string a)
    {
        var bo = Regex.Match(a.Trim().ToUpperInvariant(), @"^B(\d+)/(\d+)$");
        if (!bo.Success) return a;
        int b = int.Parse(bo.Groups[2].Value, CultureInfo.InvariantCulture);
        return $"B{bo.Groups[1].Value}:{b / 16}/{b % 16}";
    }

    static string? AsAddress(LadderProgram p, string text, bool includeSymbols, string field, List<string> errors)
    {
        if (text.Length == 0) { errors.Add(field + " is empty."); return null; }
        if (LooksLikeAddress(text))
        {
            if (!CrossReference.TryKey(text, out _, out var err)) { errors.Add(field + ": " + err); return null; }
            return text.ToUpperInvariant();
        }
        if (!includeSymbols) { errors.Add($"{field}: {text} is not an address. Tick \"Include symbols\" to replace by symbol."); return null; }
        var a = AddressAssist.ResolveSymbol(p, text);
        if (a is null) { errors.Add($"{field}: no single address has the symbol {text}."); return null; }
        if (!CrossReference.TryKey(a, out _, out var e2)) { errors.Add(field + ": " + e2); return null; }
        return a.ToUpperInvariant();
    }

    public static bool IsRss(LadderProgram p) =>
        p.Source.EndsWith(".rss", StringComparison.OrdinalIgnoreCase) || p.SourceKind.ToString() == "Rss";
}
