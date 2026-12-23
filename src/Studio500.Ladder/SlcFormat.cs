// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix 500 .SLC library text: loader (port of ladder-viewer/slc_loader.py) and writer.
// Formats are copied from files on hand, not from a specification:
//   * BENCH_R0.SLC / BENCH_R0_ML1100.SLC (bench/rev0): header, PROJECT, LADDER, rungs, DATA B/T/C/N.
//   * PV_ML1200dh.SLC (bench/source/rockwell-demo): embedded rung comment blocks
//     "% TITLE/RUNG DESCRIPTION  ATTACHED TO:RUNG", 10 words per DATA line, R file header.
// The writer reproduces BENCH_R0_ML1100.SLC byte for byte (checked in Studio500.Ladder.Verify).
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public static partial class SlcFormat
{
    [GeneratedRegex(@"^([A-Z])(\d*):(\d+)(?:\.(\w+))?(?:/(\w+))?$")] private static partial Regex AddrRx();
    [GeneratedRegex(@"^-?\d+$")] private static partial Regex IntRx();
    [GeneratedRegex(@"^-?(\d+\.\d*|\.\d+)([Ee][-+]?\d+)?$|^-?\d+[Ee][-+]?\d+$")] private static partial Regex FloatRx();
    [GeneratedRegex(@"^\s+(\d+)\s+""([^""]*)""")] private static partial Regex NameRx();
    [GeneratedRegex(@"^% Rung: (\d+) %$")] private static partial Regex RungRx();
    [GeneratedRegex(@"^([A-Z]+)(\d*):(\d+)")] private static partial Regex DataNameRx();
    [GeneratedRegex(@"^PROJECT\s+""([^""]*)""", RegexOptions.Multiline)] private static partial Regex ProjectRx();
    [GeneratedRegex(@"^START\s+(.*)$", RegexOptions.Multiline)] private static partial Regex StartRx();

    static bool IsSectionLine(string l) => l.StartsWith("DATA ", StringComparison.Ordinal) || l.StartsWith("FORCE ", StringComparison.Ordinal)
        || l.StartsWith("LADDER ", StringComparison.Ordinal);

    public const string CommentMarker = "% TITLE/RUNG DESCRIPTION  ATTACHED TO:RUNG";
    /// <summary>Output comment block (8 station SLCs, e.g. a station line 74): same layout, attached to the rung's output.</summary>
    public const string OutputCommentMarker = "% TITLE/RUNG DESCRIPTION  ATTACHED TO:OUTPUT";
    [GeneratedRegex(@"^0X([0-9A-F]{4})\s+0X([0-9A-F]{4})\s+%\s*FORCE\s+[IO]:\d+\.(\d+)\s*%", RegexOptions.IgnoreCase)] private static partial Regex ForceLineRx();

    // ---------------- operands and rung text ----------------

    /// <summary>Parse one SLC operand token. Throws FormatException for an address this port does not model.
    /// Direct forms keep the existing model. Bracketed pointers and a leading # are parsed as
    /// MicroLogix 1100/1400 indirect and indexed addresses (1763-RM001D pp. 84-87; RSLogix help 199356).</summary>
    public static Operand ParseOperand(string tok)
    {
        tok = tok.Trim();
        if (tok.Length == 0) throw new FormatException("empty operand");
        if (TryParseNamedFile(tok, out var named)) return named!;
        if (tok.Contains('[') || tok.StartsWith('#'))
            return ParseLogical(tok.ToUpperInvariant());
        var m = AddrRx().Match(tok);
        if (!m.Success)
        {
            // Typed addresses may use lowercase letters (b3:0/0, t4:0.acc, t4:0/dn); normalize them to uppercase.
            var up = tok.ToUpperInvariant();
            var mu = AddrRx().Match(up);
            if (mu.Success) { tok = up; m = mu; }
        }
        if (!m.Success)
        {
            if (IntRx().IsMatch(tok)) return Operand.Immediate(tok);
            if (FloatRx().IsMatch(tok)) return new Operand(OperandKind.Constant, Value: tok);
            if (FunctionFiles.TryParse(tok, out var ff, out var fferr)) return ff!;
            // Never a silent Constant: an operand that is not a number and not an address this port models is an error.
            throw new FormatException(fferr ?? $"operand not recognised as an address or a number ({tok})");
        }
        char t = m.Groups[1].Value[0];
        if (!FileTypes.WordsPerElement.ContainsKey(t)) throw new FormatException($"file type {t} not modeled ({tok})");
        string fn = m.Groups[2].Value;
        int fnum;
        if (fn.Length > 0) fnum = int.Parse(fn, CultureInfo.InvariantCulture);
        else if (!FileTypes.ImpliedFileNumber.TryGetValue(t, out fnum)) throw new FormatException($"file number missing in {tok}");
        int word = 0;
        if (m.Groups[4].Success)
        {
            var sub = m.Groups[4].Value;
            if (sub.All(char.IsDigit)) word = int.Parse(sub, CultureInfo.InvariantCulture);
            else if (FileTypes.SubWord.TryGetValue(t, out var sw) && sw.TryGetValue(sub, out var w)) word = w;
            else throw new FormatException($"sub-element .{sub} not modeled ({tok})");
        }
        int? bit = null;
        if (m.Groups[5].Success)
        {
            var b = m.Groups[5].Value;
            if (b.All(char.IsDigit)) bit = int.Parse(b, CultureInfo.InvariantCulture);
            else if (FileTypes.BitNames.TryGetValue(t, out var bn) && bn.ContainsValue(b)) bit = bn.First(kv => kv.Value == b).Key;
            else throw new FormatException($"bit name /{b} not modeled ({tok})");
        }
        return new Operand(OperandKind.Address, t, fnum, int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), word, bit);
    }

    [GeneratedRegex(@"^\.(?:(LEN)|DATA\[(\d+)\]|(\d+))$")] private static partial Regex StSubRx();
    [GeneratedRegex(@"^(#?)M([01]):(\d+)(?:\.(\d+))?(?:/(\d+))?$")] private static partial Regex MRx();

    /// <summary>ST string file addresses (1766-RM001J Table 142, p. 241: STf:e, STf:e.s with s 0 to 41, .LEN for word 0,
    /// .DATA[0] to .DATA[40] for words 1 to 41; file 3 to 255, element 0 to 255; indirect file/element forms such as
    /// ST9:[N12:0] and #ST9:[N12:0]; the # form, e.g. Source #ST10:1.DATA[0], is in the same manual's ASCII instruction
    /// figures) and SLC 500 M0/M1 module file addresses (1747-RM001G p. E-20: Mf:e.s/b, f 0 or 1, slot e 1 to 30,
    /// bit 0 to 15; the # file indicator form #M1:1.0 is in the Rockwell PanelBuilder demo PV_DNet). The text is kept as
    /// written, so the .SLC export writes exactly what was read. No bit form is documented for ST, so none is accepted.</summary>
    static bool TryParseNamedFile(string tok, out Operand? op)
    {
        op = null;
        var up = tok.ToUpperInvariant();
        if (TryParseSt(up, tok, out op)) return true;
        var m = MRx().Match(up);
        if (m.Success)
        {
            int f = m.Groups[2].Value[0] - '0', e = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            if (e < 1 || e > 30) throw new FormatException($"M{f} slot must be 1 to 30 ({tok}; 1747-RM001G p. E-20)");
            int word = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
            int? bit = m.Groups[5].Success ? int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) : null;
            if (bit > 15) throw new FormatException($"bit must be 0 to 15 ({tok}; 1747-RM001G p. E-20)");
            op = new Operand(OperandKind.NamedFile, '\0', f, e, word, bit, up, m.Groups[1].Value == "#", Function: "M");
            return true;
        }
        return false;
    }

    static bool TryParseSt(string up, string tok, out Operand? op)
    {
        op = null;
        int i = 0;
        bool hash = false;
        if (i < up.Length && up[i] == '#') { hash = true; i++; }
        if (i + 2 >= up.Length || up[i] != 'S' || up[i + 1] != 'T') return false;
        i += 2;
        if (up[i] != '[' && !char.IsDigit(up[i])) return false;

        Operand? filePtr = null;
        int f = 0;
        if (up[i] == '[')
        {
            filePtr = ParsePointer(up, ref i, "file");
            if (filePtr.IsIndirect) throw new FormatException($"nested brackets are not modeled ({tok})");
        }
        else
        {
            int taken = 0;
            while (i + taken < up.Length && char.IsDigit(up[i + taken])) taken++;
            f = int.Parse(up.AsSpan(i, taken), CultureInfo.InvariantCulture);
            i += taken;
            if (f < 3 || f > 255) throw new FormatException($"string file number must be 3 to 255 ({tok}; 1766-RM001J Table 142)");
        }

        if (i >= up.Length || up[i] != ':')
            throw new FormatException($"string address missing ':' ({tok}; 1766-RM001J Table 142)");
        i++;

        Operand? elemPtr = null;
        int e = 0;
        if (i < up.Length && up[i] == '[')
        {
            elemPtr = ParsePointer(up, ref i, "element");
            if (elemPtr.IsIndirect) throw new FormatException($"nested brackets are not modeled ({tok})");
        }
        else
        {
            int taken = 0;
            while (i + taken < up.Length && char.IsDigit(up[i + taken])) taken++;
            if (taken == 0) throw new FormatException($"string element missing in {tok}");
            e = int.Parse(up.AsSpan(i, taken), CultureInfo.InvariantCulture);
            i += taken;
            if (e > 255) throw new FormatException($"string element must be 0 to 255 ({tok}; 1766-RM001J Table 142)");
        }

        int word = 0;
        if (i < up.Length)
        {
            var sub = up[i..];
            var sm = StSubRx().Match(sub);
            if (!sm.Success)
                throw new FormatException($"string sub-element not modeled ({tok}; 1766-RM001J Table 142)");
            if (sm.Groups[2].Success)
            {
                int d = int.Parse(sm.Groups[2].Value, CultureInfo.InvariantCulture);
                if (d > 40) throw new FormatException($".DATA[{d}]: the range is .DATA[0] to .DATA[40] ({tok}; 1766-RM001J Table 142)");
                word = d + 1;
            }
            else if (sm.Groups[3].Success)
            {
                word = int.Parse(sm.Groups[3].Value, CultureInfo.InvariantCulture);
                if (word > 41) throw new FormatException($"string sub-element must be 0 to 41 ({tok}; 1766-RM001J Table 142)");
            }
        }

        op = new Operand(OperandKind.NamedFile, '\0', f, e, word, null, up, hash, filePtr, elemPtr, null, false, Function: "ST");
        return true;
    }

    /// <summary>Parse N7:[N10:0], N[N10:1]:5, B3/[N10:2], B3:[N7:1]/[N7:12], #N7:2, I1:[N7:0].0, and combinations.</summary>
    static Operand ParseLogical(string tok)
    {
        int i = 0;
        bool hash = false;
        if (tok[i] == '#') { hash = true; i++; }
        if (i >= tok.Length || tok[i] < 'A' || tok[i] > 'Z')
            throw new FormatException($"file type missing in {tok}");
        char t = tok[i++];
        if (!FileTypes.WordsPerElement.ContainsKey(t))
            throw new FormatException($"file type {t} not modeled ({tok})");

        Operand? filePtr = null;
        int fnum;
        if (i < tok.Length && tok[i] == '[')
            filePtr = ParsePointer(tok, ref i, "file");
        int taken = 0;
        while (i + taken < tok.Length && char.IsDigit(tok[i + taken])) taken++;
        if (taken > 0)
        {
            fnum = int.Parse(tok.AsSpan(i, taken), CultureInfo.InvariantCulture);
            i += taken;
        }
        else if (filePtr is not null) fnum = 0;
        else if (!FileTypes.ImpliedFileNumber.TryGetValue(t, out fnum))
            throw new FormatException($"file number missing in {tok}");

        Operand? elemPtr = null, bitPtr = null;
        int elem = 0, word = 0;
        int? bit = null;
        bool bitOnly = false;

        if (i < tok.Length && tok[i] == ':')
        {
            i++;
            if (i < tok.Length && tok[i] == '[')
                elemPtr = ParsePointer(tok, ref i, "element");
            else
            {
                taken = 0;
                while (i + taken < tok.Length && char.IsDigit(tok[i + taken])) taken++;
                if (taken == 0) throw new FormatException($"element missing in {tok}");
                elem = int.Parse(tok.AsSpan(i, taken), CultureInfo.InvariantCulture);
                i += taken;
            }
            if (i < tok.Length && tok[i] == '.')
            {
                i++;
                taken = 0;
                while (i + taken < tok.Length && (char.IsLetterOrDigit(tok[i + taken]))) taken++;
                if (taken == 0) throw new FormatException($"sub-element missing in {tok}");
                var sub = tok.Substring(i, taken);
                i += taken;
                if (sub.All(char.IsDigit)) word = int.Parse(sub, CultureInfo.InvariantCulture);
                else if (FileTypes.SubWord.TryGetValue(t, out var sw) && sw.TryGetValue(sub, out var w)) word = w;
                else throw new FormatException($"sub-element .{sub} not modeled ({tok})");
            }
            if (i < tok.Length && tok[i] == '/')
            {
                i++;
                (bit, bitPtr) = ParseBitSpec(tok, ref i, t);
            }
        }
        else if (i < tok.Length && tok[i] == '/')
        {
            i++;
            bitOnly = true;
            (bit, bitPtr) = ParseBitSpec(tok, ref i, t);
        }
        else throw new FormatException($"address form not modeled ({tok})");

        if (i != tok.Length) throw new FormatException($"unexpected text in {tok}");
        if (filePtr is not null && filePtr.IsIndirect)
            throw new FormatException($"nested brackets are not modeled ({tok})");
        if (elemPtr is not null && elemPtr.IsIndirect)
            throw new FormatException($"nested brackets are not modeled ({tok})");
        if (bitPtr is not null && bitPtr.IsIndirect)
            throw new FormatException($"nested brackets are not modeled ({tok})");
        return new Operand(OperandKind.Address, t, fnum, elem, word, bit, null, hash, filePtr, elemPtr, bitPtr, bitOnly);
    }

    static (int? bit, Operand? ptr) ParseBitSpec(string tok, ref int i, char fileType)
    {
        if (i < tok.Length && tok[i] == '[')
            return (null, ParsePointer(tok, ref i, "bit"));
        int taken = 0;
        while (i + taken < tok.Length && (char.IsLetterOrDigit(tok[i + taken]))) taken++;
        if (taken == 0) throw new FormatException($"bit missing in {tok}");
        var b = tok.Substring(i, taken);
        i += taken;
        if (b.All(char.IsDigit)) return (int.Parse(b, CultureInfo.InvariantCulture), null);
        if (FileTypes.BitNames.TryGetValue(fileType, out var bn) && bn.ContainsValue(b))
            return (bn.First(kv => kv.Value == b).Key, null);
        throw new FormatException($"bit name /{b} not modeled ({tok})");
    }

    static Operand ParsePointer(string tok, ref int i, string role)
    {
        if (i >= tok.Length || tok[i] != '[') throw new FormatException($"{role} pointer missing in {tok}");
        int start = i + 1, depth = 1, j = i + 1;
        for (; j < tok.Length; j++)
        {
            if (tok[j] == '[') depth++;
            else if (tok[j] == ']') { depth--; if (depth == 0) break; }
        }
        if (depth != 0) throw new FormatException($"unclosed bracket in {tok}");
        var inner = tok[start..j];
        i = j + 1;
        if (inner.Length == 0) throw new FormatException($"empty {role} pointer in {tok}");
        var ptr = ParseOperand(inner);
        if (!ptr.IsAddress) throw new FormatException($"{role} pointer must be an address, not {inner}");
        return ptr;
    }

    /// <summary>Inline PRE/ACC found in SLC text for TON/TOF/RTO/CTU/CTD (they live in the data table in the model).</summary>
    public sealed record InlineParams(Operand Target, int Preset, int Accum);

    [GeneratedRegex(@"^([A-Za-z])(\d*):(\d+)\.(\d+)$")] private static partial Regex DotBitRx();

    /// <summary>Example of the expected form for an operand role, for error messages.</summary>
    public static string ExampleFor(OperandRole role) => role switch
    {
        OperandRole.Bit => "B3:0/0",
        OperandRole.Source => "N7:0 or a constant such as 5",
        OperandRole.Dest => "N7:0",
        OperandRole.Timer => "T4:0",
        OperandRole.Counter => "C5:0",
        OperandRole.ResetTarget => "T4:0 or C5:0",
        OperandRole.ProgramFile => "3",
        _ => "B3:0/0",
    };

    /// <summary>Specific message for a typed operand that has a known wrong shape, or null.
    /// A bit operand typed as word.bit (B3:0.0) is not converted: RSLogix uses a slash for bits.</summary>
    public static string? TypedOperandHint(string tok, OperandRole role)
    {
        if (role != OperandRole.Bit) return null;
        var m = DotBitRx().Match(tok.Trim());
        if (!m.Success) return null;
        string f = m.Groups[1].Value.ToUpperInvariant() + m.Groups[2].Value, e = m.Groups[3].Value, b = m.Groups[4].Value;
        return $"bit addresses use a slash: {f}:{e}/{b} (word {e}, bit {b})";
    }

    /// <summary>Parse "SOR ... EOR" (SOR/EOR optional) into model elements. typed: text a person typed
    /// (rung text dialogs): mnemonics may be lowercase, and a bit operand in word.bit dot form is refused with a hint.</summary>
    public static List<LadderElement> ParseRungText(string mn, List<InlineParams>? extra = null, bool typed = false)
    {
        // CPT: RSLogix writes the Expression as stored, with a space before and after it, so the export has two spaces
        // between Dest and the Expression and two after it ("CPT N7:2  N7:0 + N7:1  EOR", UNTITLED_R1.SLC rung 41). The
        // Expression is lifted out before the rung is split into tokens and kept verbatim.
        var exprs = new List<string>();
        mn = CptExprRx().Replace(mn, m =>
        {
            exprs.Add(m.Groups[3].Value);
            return m.Groups[1].Value + " " + m.Groups[2].Value + " \u0001" + (exprs.Count - 1).ToString(CultureInfo.InvariantCulture) + " ";
        });
        var tok = mn.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (typed)
            for (int q = 0; q < tok.Count; q++)
            {
                var u = tok[q].ToUpperInvariant();
                if (u is "SOR" or "EOR" or "BST" or "NXB" or "BND" || InstructionTable.All.ContainsKey(u)) tok[q] = u;
            }
        if (tok.Count > 0 && tok[0] == "SOR") tok.RemoveAt(0);
        if (tok.Count > 0 && tok[^1] == "EOR") tok.RemoveAt(tok.Count - 1);
        int i = 0;
        List<LadderElement> Seq(HashSet<string> stop)
        {
            var o = new List<LadderElement>();
            while (i < tok.Count && !stop.Contains(tok[i]))
            {
                var t = tok[i++];
                if (t == "BST")
                {
                    var legs = new List<List<LadderElement>>();
                    while (true)
                    {
                        legs.Add(Seq(new HashSet<string> { "NXB", "BND" }));
                        if (i >= tok.Count) throw new FormatException("BST without BND");
                        var t2 = tok[i++];
                        if (t2 == "BND") break;
                    }
                    o.Add(new Branch(legs)); continue;
                }
                if (t is "NXB" or "BND") throw new FormatException($"{t} outside a branch");
                if (!InstructionTable.All.TryGetValue(t, out var spec)) throw new FormatException($"instruction {t} is not in the instruction table");
                int n = spec.SlcArgs;
                // OSR with one operand is the SLC 500 / MicroLogix 1000 form (InstructionTable.OsrSlc500): the token after
                // its bit is a rung keyword or an instruction, never a second operand.
                if (t == "OSR" && (i + 1 >= tok.Count || IsKeywordOrMnemonic(tok[i + 1]))) n = 1;
                if (t == "CPT")
                {
                    if (i + 2 > tok.Count || !tok[i + 1].StartsWith('\u0001'))
                        throw new FormatException("CPT: the Expression must follow Dest with two spaces before and after it, as RSLogix 500 exports it (CPT N7:2  N7:0 + N7:1  )");
                    var dest = ParseOperand(tok[i]);
                    var expr = exprs[int.Parse(tok[i + 1].AsSpan(1), CultureInfo.InvariantCulture)];
                    CptExpression.Check(expr);
                    i += 2;
                    o.Add(new Instruction("CPT", new[] { dest }, new() { ["expression"] = expr }));
                    continue;
                }
                if (i + n > tok.Count) throw new FormatException($"{t}: expected {n} operands");
                var args = tok.GetRange(i, n); i += n;
                if (typed)
                    for (int q = 0; q < args.Count && q < spec.Roles.Length; q++)
                        if (TypedOperandHint(args[q], spec.Roles[q]) is { } hint) throw new FormatException($"{t} {args[q]}: {hint}");
                if (spec.IsTimer)
                {
                    var ins = new Instruction(t, new[] { ParseOperand(args[0]) }, new() { ["time_base"] = args[1] }) { TimeBaseSource = TimeBaseSource.SlcText };
                    extra?.Add(new InlineParams(ins.Operands[0], ParseInt(args[2]), ParseInt(args[3])));
                    o.Add(ins);
                }
                else if (spec.IsCounter)
                {
                    var ins = new Instruction(t, new[] { ParseOperand(args[0]) });
                    extra?.Add(new InlineParams(ins.Operands[0], ParseInt(args[1]), ParseInt(args[2])));
                    o.Add(ins);
                }
                else o.Add(new Instruction(t, args.Select(ParseOperand)));
            }
            return o;
        }
        var res = Seq(new HashSet<string>());
        if (i != tok.Count) throw new FormatException($"unexpected token {tok[i]}");
        return res;
    }

    // CPT, Dest, then the stored Expression: a leading space, words separated by single spaces, a trailing space.
    [GeneratedRegex(@"(?<=^|\s)(CPT) (\S+) ( \S+(?: \S+)* )(?= |$)")] private static partial Regex CptExprRx();

    static bool IsKeywordOrMnemonic(string t) => t is "SOR" or "EOR" or "BST" or "NXB" or "BND" || InstructionTable.All.ContainsKey(t);

    private static int ParseInt(string s) => int.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    // ---------------- loader ----------------

    public static LadderProgram Load(string path, string? easPath = null, string? rungsTxtPath = null)
    {
        var bytes = System.IO.File.ReadAllBytes(path);
        var raw = Encoding.Latin1.GetString(bytes);
        return Parse(raw, path, DocsLoader.Load(easPath, rungsTxtPath));
    }

    public static LadderProgram Parse(string raw, string source, Documentation? docs = null)
    {
        var pm = ProjectRx().Match(raw);
        if (!pm.Success) throw new FormatException("no PROJECT line");
        string header = raw[..pm.Index];
        string text = raw.Replace("\r\n", "\n");
        var sm = StartRx().Match(text);
        string? proc = null;
        if (sm.Success)
        {
            var pc = Regex.Match(sm.Groups[1].Value, @"%\s*(.*?)\s*%");
            proc = pc.Success ? pc.Groups[1].Value.Trim() : sm.Groups[1].Value.Trim();
        }
        var lines = text[(text.IndexOf("\nPROJECT", StringComparison.Ordinal) + 1)..].Split('\n').Skip(1).ToList();
        if (text.StartsWith("PROJECT", StringComparison.Ordinal)) lines = text.Split('\n').Skip(1).ToList();
        var projectNames = new SortedDictionary<int, string>(); var titles = new Dictionary<(int, int), string>(); var dataRaw = new Dictionary<string, (List<int>, string)>();
        var files = new List<ProgramFile>();
        var data = new Dictionary<string, DataFile>();
        var notes = new List<string>();
        var dataOrder = new List<string>();
        var ioImages = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var unparsed = new List<(string, string)>();
        var inline = new List<(int File, int Rung, InlineParams P)>();
        var comments = new Dictionary<(int, int), string>();
        var outputComments = new Dictionary<(int, int), (string, string)>();
        var forces = new List<SlcForceSection>();
        ProgramFile? cur = null;
        int li = 0;
        // PROJECT names
        while (li < lines.Count && NameRx().IsMatch(lines[li]))
        {
            var m = NameRx().Match(lines[li]);
            projectNames[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = m.Groups[2].Value; li++;
        }
        while (li < lines.Count)
        {
            var ln = lines[li];
            if (ln.StartsWith("LADDER ", StringComparison.Ordinal))
            {
                int num = int.Parse(ln[7..].Trim(), CultureInfo.InvariantCulture);
                cur = new ProgramFile(num, projectNames.TryGetValue(num, out var nm) ? nm : null, Array.Empty<Rung>());
                files.Add(cur); li++; continue;
            }
            var rm = RungRx().Match(ln);
            if (rm.Success && cur is not null)
            {
                int rn = int.Parse(rm.Groups[1].Value, CultureInfo.InvariantCulture);
                var sor = li + 1 < lines.Count ? lines[li + 1].Trim() : "";
                if (!sor.StartsWith("SOR", StringComparison.Ordinal) || !sor.EndsWith("EOR", StringComparison.Ordinal))
                    throw new FormatException($"LAD {cur.Number} rung {rn}: SOR ... EOR line expected");
                var extra = new List<InlineParams>();
                var els = ParseRungText(sor, extra);
                foreach (var e in extra) inline.Add((cur.Number, rn, e));
                cur.Rungs.Add(new Rung(rn, els));
                li += 2;
                if (li < lines.Count && lines[li].StartsWith(OutputCommentMarker, StringComparison.Ordinal))
                {
                    li++;
                    string otitle = "";
                    if (li < lines.Count && lines[li].StartsWith("TITLE:", StringComparison.Ordinal)) { otitle = lines[li][6..]; li++; }
                    if (li < lines.Count && lines[li].StartsWith("RUNG DESCRIPTION:", StringComparison.Ordinal)) li++;
                    var od = new List<string>();
                    while (li < lines.Count)
                    {
                        var d = lines[li++];
                        if (d.TrimEnd().EndsWith('%')) { od.Add(d.TrimEnd()[..^1].TrimEnd()); break; }
                        od.Add(d);
                    }
                    outputComments[(cur.Number, rn)] = (otitle.Trim(), string.Join("\n", od).Trim());
                }
                if (li < lines.Count && lines[li].StartsWith(CommentMarker, StringComparison.Ordinal))
                {
                    li++;
                    string title = "";
                    if (li < lines.Count && lines[li].StartsWith("TITLE:", StringComparison.Ordinal)) { title = lines[li][6..]; li++; }
                    if (li < lines.Count && lines[li].StartsWith("RUNG DESCRIPTION:", StringComparison.Ordinal)) li++;
                    var desc = new List<string>();
                    while (li < lines.Count)
                    {
                        var d = lines[li++];
                        if (d.TrimEnd().EndsWith('%')) { desc.Add(d.TrimEnd()[..^1].TrimEnd()); break; }
                        desc.Add(d);
                    }
                    var c = string.Join("\n", desc).Trim();
                    if (c.Length > 0) comments[(cur.Number, rn)] = c;
                    if (title.Trim().Length > 0) titles[(cur.Number, rn)] = title.Trim();
                }
                continue;
            }
            if (ln.StartsWith("FORCE ", StringComparison.Ordinal))
            {
                cur = null;
                string fname = ln[6..].Trim();
                li++;
                var fw = new List<(int, int, int)>();
                while (li < lines.Count && !lines[li].StartsWith("FORCE ", StringComparison.Ordinal) && !lines[li].StartsWith("DATA ", StringComparison.Ordinal)
                       && !lines[li].StartsWith("LADDER ", StringComparison.Ordinal))
                {
                    var fm = ForceLineRx().Match(lines[li++].Trim());
                    if (fm.Success)
                        fw.Add((int.Parse(fm.Groups[3].Value, CultureInfo.InvariantCulture),
                                int.Parse(fm.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                                int.Parse(fm.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
                }
                var nm2 = Regex.Match(fname, @"^([IO]):(\d+)$");
                forces.Add(new SlcForceSection(fname, nm2.Success ? nm2.Groups[1].Value[0] : '?', nm2.Success ? int.Parse(nm2.Groups[2].Value, CultureInfo.InvariantCulture) : -1, fw));
                continue;
            }
            if (ln.StartsWith("DATA ", StringComparison.Ordinal))
            {
                cur = null;
                string name = ln[5..].Trim();
                var body = new List<string>(); li++;
                // A DATA section runs to the next section line. Function files with several entries (HSC0:0, HSC0:1, HSC0:2)
                // have blank lines between entries (a station lines 1287-1318, 1121 UNTITLED.SLC lines 56-70), so a blank line does not end it.
                while (li < lines.Count && !IsSectionLine(lines[li])) body.Add(lines[li++]);
                while (body.Count > 0 && body[^1].Trim().Length == 0) body.RemoveAt(body.Count - 1);
                dataOrder.Add(name);
                var rawBody = string.Join("\r\n", body);
                var df = TryParseData(name, body);
                if (IoConfiguration.TryParseIoName(name, out var ioDir, out var ioSlot) && ioSlot != 0 && df is not null)
                {
                    // Expansion DATA I:n / O:n must not overwrite I1 / O0 (those keys are the embedded files).
                    ioImages[name] = df.Words.ToList();
                    dataRaw[name] = (df.Words.ToList(), rawBody);
                }
                else if (df is null) unparsed.Add((name, rawBody));
                else
                {
                    data[df.Key] = df;
                    dataRaw[name] = (df.Words.ToList(), rawBody);
                    if (IoConfiguration.TryParseIoName(name, out _, out var slot0) && slot0 == 0)
                        ioImages[name] = df.Words.ToList();
                }
                continue;
            }
            li++;
        }
        var p = new LadderProgram(pm.Groups[1].Value, proc, files, data)
        {
            Source = source, SourceKind = ProgramSourceKind.Slc, SlcHeaderText = header,
            Docs = docs ?? new Documentation(),
        };
        p.DataOrder.AddRange(dataOrder); p.UnparsedDataSections.AddRange(unparsed);
        foreach (var (f, rn, ip) in inline)
        {
            int[]? w = data.TryGetValue(ip.Target.DataKey, out var df) ? df.ElementWords(ip.Target.Element) : null;
            if (w is null || w.Length < 3 || w[1] != (ip.Preset & 0xFFFF) || w[2] != (ip.Accum & 0xFFFF))
                notes.Add($"LAD {f} rung {rn}: {ip.Target.Text()} inline PRE/ACC {ip.Preset}/{ip.Accum} vs DATA " +
                          (w is null ? "missing" : "[" + string.Join(", ", w) + "]"));
        }
        p.Notes.AddRange(notes);
        foreach (var kv in projectNames) { p.ProjectNames[kv.Key] = kv.Value; p.Docs.FileNames[kv.Key] = kv.Value; }
        foreach (var kv in titles) p.RungTitles[kv.Key] = kv.Value;
        foreach (var kv in dataRaw) p.DataRaw[kv.Key] = kv.Value;
        foreach (var kv in comments) p.Docs.RungComments[kv.Key] = kv.Value;   // embedded comments win over sidecar
        foreach (var kv in ioImages) p.IoSlotImages[kv.Key] = kv.Value;
        foreach (var kv in outputComments) p.OutputComments[kv.Key] = kv.Value;
        p.ForceSections.AddRange(forces);
        p.ApplyDocs();
        AttachTrailers(p, raw);
        p.SlcOriginalText = raw;
        try { p.SlcLoadFingerprints = SlcSections.Fingerprints(p, Generate(p, null)); }
        catch (InvalidOperationException) { p.SlcLoadFingerprints = null; }
        return p;
    }

    /// <summary>F2: give each rung the exact text that followed its SOR line in the file (its embedded
    /// comment blocks), its title, and a snapshot of comment and title, so the block travels with the rung.</summary>
    static void AttachTrailers(LadderProgram p, string raw)
    {
        foreach (var (key, text) in SlcSections.Split(raw))
        {
            int bar = key.IndexOf('|');
            if (bar < 0 || !key.StartsWith("LADDER ", StringComparison.Ordinal)) continue;
            if (!int.TryParse(key[7..bar], NumberStyles.Integer, CultureInfo.InvariantCulture, out var fn)) continue;
            var rk = key[(bar + 1)..].Replace("% Rung: ", "").Replace(" %", "").Trim();
            if (!int.TryParse(rk, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rn)) continue;
            var r = p.FindFile(fn)?.Rungs.FirstOrDefault(x => x.Number == rn);
            if (r is null) continue;
            // skip the "% Rung: n %" line and the SOR ... EOR line
            int a = text.IndexOf('\n'); if (a < 0) continue;
            int b = text.IndexOf('\n', a + 1); if (b < 0) continue;
            var trailer = text[(b + 1)..];
            r.SlcSorLine = text[(a + 1)..(b + 1)];
            r.SlcTokensAtLoad = string.Join(" ", Canon.Tokens(r.Elements, p));
            r.SlcTrailer = trailer;
            int ri = trailer.IndexOf(CommentMarker, StringComparison.Ordinal);
            r.SlcHadRungBlock = ri >= 0;
            if (trailer.StartsWith(OutputCommentMarker, StringComparison.Ordinal))
                r.SlcOutputBlock = ri >= 0 ? trailer[..ri] : trailer;
        }
        foreach (var f in p.Files)
            foreach (var r in f.Rungs)
            {
                r.Title = p.RungTitles.TryGetValue((f.Number, r.Number), out var t) ? t : null;
                r.CommentAtLoad = r.Comment; r.TitleAtLoad = r.Title;
            }
    }

    /// <summary>An "ATTACHED TO:RUNG" block in the form RSLogix 500 exports (station files): TITLE line,
    /// RUNG DESCRIPTION line, description lines with "%" closing the last one (a lone "%" when empty), blank line.</summary>
    public static string RungBlockText(string? title, string? comment) => RungBlock(title, comment);

    internal static string RungBlock(string? title, string? comment)
    {
        const string NL = "\r\n";
        var sb = new StringBuilder(CommentMarker).Append(NL)
            .Append("TITLE:").Append((title ?? "").Replace("%", " ").Replace("\r", " ").Replace("\n", " ")).Append(NL)
            .Append("RUNG DESCRIPTION:").Append(NL);
        var lines = string.IsNullOrWhiteSpace(comment) ? new List<string>()
            : comment.Replace("\r\n", "\n").Replace("%", " ").Trim().Split('\n').Select(l => l.TrimEnd()).ToList();
        if (lines.Count == 0) sb.Append('%').Append(NL);
        else { for (int i = 0; i < lines.Count - 1; i++) sb.Append(lines[i]).Append(NL); sb.Append(lines[^1]).Append('%').Append(NL); }
        return sb.Append(NL).ToString();
    }

    private static DataFile? TryParseData(string name, List<string> body)
    {
        var m = DataNameRx().Match(name);
        if (!m.Success) return null;
        string typeName = m.Groups[1].Value;
        if (!FileTypes.IsKnownType(typeName)) return null;
        int fn;
        if (m.Groups[2].Value.Length > 0) fn = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        else if (typeName.Length == 1 && FileTypes.ImpliedFileNumber.TryGetValue(typeName[0], out fn)) { }
        else return null;
        try
        {
            var words = typeName switch
            {
                "F" => ParseFloatBody(body),
                "L" => ParseLongBody(body),
                "ST" => ParseStringBody(body),
                _ => ParseWordBody(body),
            };
            if (words is null) return null;
            if (words.Count % FileTypes.WordsOf(typeName) != 0) return null;
            return new DataFile(typeName, fn, words);
        }
        catch (FormatException) { return null; }
        catch (ArgumentException) { return null; }
    }

    static List<int>? ParseWordBody(List<string> body)
    {
        var words = new List<int>();
        foreach (var l0 in body)
        {
            var line = l0.Trim();
            if (line.StartsWith("% .", StringComparison.Ordinal)) continue;
            string vals;
            if (line.StartsWith('%'))
            {
                var parts = line.Split('%');
                if (parts.Length < 3) return null;
                vals = parts[2];
            }
            else vals = line.Split('%')[0];
            foreach (var v in vals.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                words.Add((v.StartsWith("0X", StringComparison.OrdinalIgnoreCase)
                    ? int.Parse(v[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    : ParseInt(v)) & 0xFFFF);
        }
        return words;
    }

    static List<int>? ParseFloatBody(List<string> body)
    {
        var words = new List<int>();
        foreach (var tok in BodyValues(body))
        {
            var v = DataTableEdit.ParseFloat(tok, out var err);
            if (err is not null) return null;
            int bits = BitConverter.SingleToInt32Bits(v);
            words.Add(bits & 0xFFFF);
            words.Add((bits >> 16) & 0xFFFF);
        }
        return words;
    }

    static List<int>? ParseLongBody(List<string> body)
    {
        var words = new List<int>();
        foreach (var tok in BodyValues(body))
        {
            var v = DataTableEdit.ParseSigned32(tok, DataRadix.Decimal, out var err);
            if (err is not null) return null;
            words.Add(v & 0xFFFF);
            words.Add((v >> 16) & 0xFFFF);
        }
        return words;
    }

    static List<int>? ParseStringBody(List<string> body)
    {
        var words = new List<int>();
        foreach (var l0 in body)
        {
            var line = l0.Trim();
            if (line.Length == 0) continue;
            string vals;
            if (line.StartsWith('%'))
            {
                var parts = line.Split('%');
                if (parts.Length < 3) return null;
                vals = string.Join("%", parts.Skip(2));
            }
            else vals = line;
            vals = vals.Trim();
            string s;
            if (vals.StartsWith('"'))
            {
                int end = vals.LastIndexOf('"');
                s = end > 0 ? vals[1..end] : vals.Trim('"');
            }
            else
            {
                var sp = vals.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
                if (sp.Length == 0) s = "";
                else if (int.TryParse(sp[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out _) && sp.Length > 1)
                    s = sp[1];
                else if (int.TryParse(sp[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var onlyLen) && sp.Length == 1)
                    s = new string(' ', Math.Clamp(onlyLen, 0, DataTableEdit.StringMaxChars));
                else s = vals;
            }
            if (s.Length > DataTableEdit.StringMaxChars) return null;
            var tmp = new DataFile("ST", 0, new int[42]);
            var err = DataTableEdit.SetString(tmp, 0, s);
            if (err is not null) return null;
            words.AddRange(tmp.Words);
        }
        return words;
    }

    static IEnumerable<string> BodyValues(List<string> body)
    {
        foreach (var l0 in body)
        {
            var line = l0.Trim();
            if (line.StartsWith("% .", StringComparison.Ordinal)) continue;
            string vals;
            if (line.StartsWith('%'))
            {
                var parts = line.Split('%');
                if (parts.Length < 3) continue;
                vals = parts[2];
            }
            else vals = line.Split('%')[0];
            foreach (var v in vals.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                yield return v;
        }
    }

    // ---------------- writer ----------------

    public sealed class WriteOptions
    {
        /// <summary>Write rung comments as embedded blocks (format from PV_ML1200dh.SLC). RSLogix import of these with the ML1100 is not tested.</summary>
        public bool EmbedRungComments { get; set; }
    }

    /// <summary>Serialize to SLC text. Throws InvalidOperationException when something cannot be written faithfully
    /// (no header, unknown timer time base).</summary>
    public static string Write(LadderProgram p, WriteOptions? opt = null)
    {
        var gen = Generate(p, opt);
        return p.SlcOriginalText is { } orig && p.SlcLoadFingerprints is { } fp ? SlcSections.Merge(p, orig, fp, gen) : gen;
    }

    /// <summary>The writer proper: the whole program from the model (no original text).</summary>
    internal static string Generate(LadderProgram p, WriteOptions? opt)
    {
        opt ??= new WriteOptions();
        if (p.SlcHeaderText is null) throw new InvalidOperationException("no SLC header (START/SLOT lines); choose a header template .SLC");
        const string NL = "\r\n";
        var sb = new StringBuilder(p.SlcHeaderText);
        sb.Append("PROJECT \"").Append(p.Name).Append('"').Append(NL);
        foreach (var kv in p.ProjectNames)
            sb.Append("     ").Append(kv.Key.ToString(CultureInfo.InvariantCulture)).Append(" \"").Append(kv.Value).Append('"').Append(NL);   // 5 spaces, any width (station program lines 13-25)
        sb.Append(NL);
        foreach (var f in p.Files)
        {
            sb.Append("LADDER ").Append(f.Number).Append(NL);
            foreach (var r in f.Rungs)
            {
                var missing = MissingTimeBase(r.Elements);
                if (missing is not null)
                    throw new InvalidOperationException($"LAD {f.Number} rung {r.Number}: time base of {missing} is unknown (binary uploads do not carry it); set it before saving");
                sb.Append("% Rung: ").Append(r.Number).Append(" %").Append(NL);
                // An empty rung is written as "SOR EOR" (no instructions between the rung markers).
                var rungTokens = Canon.Tokens(r.Elements, p);
                // A rung whose instructions are unchanged keeps its SOR line exactly as read (RSLogix formatting such as
                // I:0.0/15), also when inserting or deleting other rungs has changed its number.
                if (r.SlcSorLine is not null && r.SlcTokensAtLoad == string.Join(" ", rungTokens)) sb.Append(r.SlcSorLine);
                else sb.Append(rungTokens.Count == 0 ? "SOR EOR " : "SOR " + string.Join(" ", rungTokens) + " EOR ").Append(NL);
                // F2: the comment blocks belong to the rung object. Unchanged comment and title: the
                // blocks exactly as read. Changed (or a new rung given a comment): the OUTPUT block as read and a RUNG
                // block written from the model, in the / RSLogix export form.
                bool rungHasText = !string.IsNullOrWhiteSpace(r.Comment) || !string.IsNullOrWhiteSpace(r.Title);
                bool forceEmbed = opt.EmbedRungComments && rungHasText && !r.SlcHadRungBlock;
                if (r.SlcTrailer is not null && !r.CommentChanged && !forceEmbed)
                    sb.Append(r.SlcTrailer);
                else
                {
                    // The OUTPUT block is only ever the rung's own (never looked up by rung number, which shifts).
                    if (r.SlcOutputBlock is not null) sb.Append(r.SlcOutputBlock);
                    bool embed = rungHasText && (r.SlcHadRungBlock || r.CommentChanged || opt.EmbedRungComments);
                    if (embed) sb.Append(RungBlock(r.Title, r.Comment));
                }
            }
        }
        sb.Append(NL).Append(NL);
        var unparsed = p.UnparsedDataSections.ToDictionary(u => u.Name, u => u.RawBody);
        foreach (var name in p.DataOrder)
        {
            sb.Append("DATA ").Append(name).Append(' ').Append(NL);
            if (unparsed.TryGetValue(name, out var rb)) sb.Append(rb).Append(NL);
            else sb.Append(DataBody(p, name)).Append(NL);
            sb.Append(NL);
        }
        foreach (var fs in p.ForceSections)
        {
            sb.Append("FORCE ").Append(fs.Name).Append(NL).Append("% ON     OFF  %").Append(NL);
            foreach (var (w, on, off) in fs.Words)
                sb.Append("0X").Append(on.ToString("X4", CultureInfo.InvariantCulture)).Append(" 0X").Append(off.ToString("X4", CultureInfo.InvariantCulture))
                  .Append(" % FORCE ").Append(fs.Io).Append(':').Append(fs.Slot).Append('.').Append(w).Append(" %").Append(NL);
            sb.Append(NL).Append(NL);
        }
        sb.Append(NL);
        return sb.ToString();
    }

    public static string? MissingTimeBase(IEnumerable<LadderElement> els)
    {
        foreach (var e in els)
        {
            if (e is Branch b) { foreach (var leg in b.Legs) { var m = MissingTimeBase(leg); if (m is not null) return m; } continue; }
            var i = (Instruction)e;
            if (InstructionTable.Get(i.Mnemonic).IsTimer && (!i.Params.TryGetValue("time_base", out var tb) || tb is null))
                return i.Operands[0].Text();
        }
        return null;
    }

    private static string DataBody(LadderProgram p, string name)
    {
        var m = DataNameRx().Match(name);
        string typeName = m.Groups[1].Value;
        int fn = m.Groups[2].Value.Length > 0 ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)
            : FileTypes.ImpliedFileNumber[typeName[0]];
        DataFile? df = null;
        List<int>? ioWords = null;
        if (IoConfiguration.TryParseIoName(name, out var bodyDir, out var bodySlot) && bodySlot != 0
            && p.IoSlotImages.TryGetValue(name, out ioWords))
        {
            // Expansion slot image: not stored under I1/O0.
        }
        else
        {
            df = p.Data[typeName + fn.ToString(CultureInfo.InvariantCulture)];
            ioWords = df.Words;
        }
        var words = ioWords ?? df!.Words;
        if (p.DataRaw.TryGetValue(name, out var orig) && orig.Words.SequenceEqual(words) && typeName is not "B" and not "N" and not "T" and not "C")
            return orig.RawBody;   // O, I, S, R, F, ...: re-emit as found when unchanged
        string prefix = typeName is "O" or "I" or "S" ? $"{typeName}:" : $"{typeName}{fn}:";
        if (IoConfiguration.TryParseIoName(name, out _, out var slotName) && typeName is "O" or "I")
            prefix = $"{typeName}:{slotName}.";
        var lines = new List<string>();
        if (typeName is "T" or "C" or "R")
        {
            lines.Add(typeName == "R" ? "% .CTL   .LEN   .POS    %" : "% .CTL   .PRE   .ACC    %");
            int width = Math.Max(2, (df.ElementCount - 1).ToString(CultureInfo.InvariantCulture).Length + 1);
            for (int e = 0; e < df.ElementCount; e++)
            {
                var w = df.ElementWords(e);
                lines.Add($"0X{w[0]:X4}{FileTypes.S16(w[1]),7}{FileTypes.S16(w[2]),7} % {prefix}{e.ToString(CultureInfo.InvariantCulture).PadRight(width)} %");
            }
        }
        else if (typeName == "F")
        {
            const int per = 5;
            int lastStart = Math.Max(0, (df.ElementCount - 1) / per * per);
            int width = Math.Max(2, lastStart.ToString(CultureInfo.InvariantCulture).Length);
            for (int s = 0; s < df.ElementCount; s += per)
            {
                var lb = new StringBuilder("% ").Append(prefix).Append(s.ToString(CultureInfo.InvariantCulture).PadRight(width)).Append(" %");
                foreach (var e in Enumerable.Range(s, Math.Min(per, df.ElementCount - s)))
                    lb.Append(' ').Append(DataTableEdit.GetFloat(df.ElementWords(e)).ToString("0.0000000e+000", CultureInfo.InvariantCulture));
                lb.Append(' ');
                lines.Add(lb.ToString());
            }
        }
        else if (typeName == "L")
        {
            const int per = 5;
            int lastStart = Math.Max(0, (df.ElementCount - 1) / per * per);
            int width = Math.Max(2, lastStart.ToString(CultureInfo.InvariantCulture).Length);
            for (int s = 0; s < df.ElementCount; s += per)
            {
                var lb = new StringBuilder("% ").Append(prefix).Append(s.ToString(CultureInfo.InvariantCulture).PadRight(width)).Append(" %");
                foreach (var e in Enumerable.Range(s, Math.Min(per, df.ElementCount - s)))
                    lb.Append(DataTableEdit.GetLong(df.ElementWords(e)).ToString(CultureInfo.InvariantCulture).PadLeft(12));
                lb.Append(' ');
                lines.Add(lb.ToString());
            }
        }
        else if (typeName == "ST")
        {
            int width = Math.Max(2, (df.ElementCount - 1).ToString(CultureInfo.InvariantCulture).Length);
            for (int e = 0; e < df.ElementCount; e++)
            {
                var w = df.ElementWords(e);
                var s = DataTableEdit.GetString(w);
                int len = w.Length > 0 ? w[0] : 0;
                string shown = s.Any(ch => ch is ' ' or '"' or '%' or '\t') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
                lines.Add($"% {prefix}{e.ToString(CultureInfo.InvariantCulture).PadRight(width)} % {len,4} {shown}");
            }
        }
        else
        {
            if (words.Count == 0) return "";
            int lastStart = (words.Count - 1) / 10 * 10;
            int width = Math.Max(2, lastStart.ToString(CultureInfo.InvariantCulture).Length);
            for (int s = 0; s < words.Count; s += 10)
            {
                var lb = new StringBuilder("% ").Append(prefix).Append(s.ToString(CultureInfo.InvariantCulture).PadRight(width)).Append(" %");
                foreach (var v in words.Skip(s).Take(10)) lb.Append(FileTypes.S16(v).ToString(CultureInfo.InvariantCulture).PadLeft(7));
                lb.Append(' ');
                lines.Add(lb.ToString());
            }
        }
        return string.Join("\r\n", lines);
    }

    /// <summary>Copy the SLC header and PROJECT names from a template program (used when saving a program loaded from a binary upload).</summary>
    public static void AdoptHeader(LadderProgram target, LadderProgram template)
    {
        target.SlcHeaderText = template.SlcHeaderText;
        target.Processor = template.Processor;
        target.Name ??= template.Name;
        target.ProjectNames.Clear();
        foreach (var kv in template.ProjectNames) target.ProjectNames[kv.Key] = kv.Value;
        if (target.DataOrder.Count == 0)
        {
            // Data sections in the template's order, for files that exist in the target.
            foreach (var n in template.DataOrder)
            {
                var m = DataNameRx().Match(n);
                if (!m.Success) continue;
                char t = m.Groups[1].Value[0];
                int fn = m.Groups[2].Value.Length > 0 ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : (FileTypes.ImpliedFileNumber.TryGetValue(t, out var x) ? x : -1);
                if (target.Data.ContainsKey($"{t}{fn}")) target.DataOrder.Add(n);
            }
        }
        target.Notes.Add($"SLC header and DATA section list taken from template {template.Source}");
    }
}
