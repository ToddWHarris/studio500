using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>
/// MicroLogix 1400 String (ST) data files, PCCC file type 0x8D, 42 words (84 bytes) per element:
/// word 0 = .LEN (0..82), words 1..41 = .DATA[0]..DATA[40], character 0 in the upper byte and
/// character 1 in the lower byte (1766-RM001J-EN-P p. 241, Tables 141 and 142). On the PCCC wire each
/// word is little endian, so the bytes of a character word arrive as character 1 then character 0.
///
/// The shared Studio500.Ladder SLC parser reads DATA STn sections (type name "ST") but does not parse
/// ST operands in rungs (ST9:0, #ST9:0, ST9:[N12:0], ST9:0.LEN, ST9:1.DATA[0]). This class keeps the
/// shared parser unchanged: before parsing it rewrites each ST rung operand to a placeholder
/// N254:&lt;k&gt; (keeping any # prefix), remembers the ST reference for k, and after parsing replaces the
/// placeholder operand with an operand whose FileType is <see cref="StChar"/>. Studio500.Ladder itself is
/// not edited.
///
/// Studio500.Ladder packs ST characters low byte first (DataTableEdit.SetString), the opposite of
/// Table 141, so <see cref="SwapCharacterBytes"/> swaps the two bytes of every character word when the
/// .SLC data is imported.
/// </summary>
public static partial class StFiles
{
    /// <summary>Operand.FileType marker for ST operands (Studio500.Ladder uses '\0' for the ST data file).</summary>
    public const char StChar = '\x02';
    public const int PlaceholderFile = 254;
    public const int WordsPerElement = 42;
    public const int MaxChars = 82;

    public static bool IsSt(Operand o) => o.Kind == OperandKind.Address && o.FileType == StChar;

    [GeneratedRegex(@"(?<![A-Za-z0-9_:.\]])(#?)ST(\d{1,3}):(\d{1,3}|\[(?:[^\[\]]|\[[^\[\]]*\])+\])(?:\.(LEN|\d{1,2}|DATA\[\d{1,2}\]))?(?![A-Za-z0-9_:])", RegexOptions.IgnoreCase)]
    private static partial Regex StOperandRx();

    public sealed record StRef(string Text, bool Hash, int File, int Element, Operand? ElementPtr, int Word);

    /// <summary>Rewrite ST rung operands to N254:k placeholders. Returns the rewritten text and the refs by k.</summary>
    public static (string Text, Dictionary<int, StRef> Refs) RewriteSlcText(string text)
    {
        var refs = new Dictionary<int, StRef>();
        var lines = text.Split('\n');
        bool inLadder = false;
        for (int li = 0; li < lines.Length; li++)
        {
            string line = lines[li];
            string t = line.TrimStart();
            if (t.StartsWith("LADDER ", StringComparison.Ordinal)) { inLadder = true; continue; }
            if (t.StartsWith("DATA ", StringComparison.Ordinal) || t.StartsWith("FORCE ", StringComparison.Ordinal)) { inLadder = false; continue; }
            if (!inLadder || !t.StartsWith("SOR", StringComparison.Ordinal) || !StOperandRx().IsMatch(line)) continue;
            lines[li] = StOperandRx().Replace(line, m =>
            {
                bool hash = m.Groups[1].Value == "#";
                int file = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                string el = m.Groups[3].Value;
                int elem = 0; Operand? ptr = null;
                string elText;
                if (el.StartsWith('['))
                {
                    string inner = el[1..^1].Trim();
                    ptr = SlcFormat.ParseOperand(inner);
                    elText = "[" + inner + "]";
                }
                else { elem = int.Parse(el, CultureInfo.InvariantCulture); elText = el; }
                int word = 0;
                if (m.Groups[4].Success)
                {
                    string sub = m.Groups[4].Value.ToUpperInvariant();
                    if (sub == "LEN") word = 0;
                    else if (sub.StartsWith("DATA[", StringComparison.Ordinal)) word = 1 + int.Parse(sub[5..^1], CultureInfo.InvariantCulture);
                    else word = int.Parse(sub, CultureInfo.InvariantCulture);
                    if (word < 0 || word >= WordsPerElement) throw new FormatException("ST sub-element out of range: " + m.Value);
                }
                int k = refs.Count;
                refs[k] = new StRef(m.Value, hash, file, elem, ptr, word);
                // Placeholder: direct ST9:e -> N254:k ; indirect ST9:[ptr] -> N254:[ptr].k (k in the sub-element).
                return ptr is null
                    ? (hash ? "#" : "") + "N" + PlaceholderFile + ":" + k + (word != 0 ? "." + word : "")
                    : (hash ? "#" : "") + "N" + PlaceholderFile + ":" + elText + "." + k;
            });
        }
        return (string.Join('\n', lines), refs);
    }

    /// <summary>Replace placeholder operands (including inside pointers) with ST operands.</summary>
    public static void RestoreOperands(LadderProgram p, Dictionary<int, StRef> refs)
    {
        if (refs.Count == 0) return;
        Operand Fix(Operand o)
        {
            if (o.Kind != OperandKind.Address) return o;
            var fp = o.FilePtr is null ? null : Fix(o.FilePtr);
            var ep = o.ElementPtr is null ? null : Fix(o.ElementPtr);
            var bp = o.BitPtr is null ? null : Fix(o.BitPtr);
            if (o.FileType == 'N' && o.FileNumber == PlaceholderFile && o.FilePtr is null)
            {
                int key = o.ElementPtr is null ? o.Element : o.Word;
                if (!refs.TryGetValue(key, out var r))
                    throw new InvalidOperationException($"N{PlaceholderFile} placeholder {key} missing");
                return o with { FileType = StChar, FileNumber = r.File, Element = r.Element, ElementPtr = ep, FilePtr = fp, BitPtr = bp, Word = r.Word };
            }
            if (fp != o.FilePtr || ep != o.ElementPtr || bp != o.BitPtr)
                return o with { FilePtr = fp, ElementPtr = ep, BitPtr = bp };
            return o;
        }
        List<LadderElement> FixList(List<LadderElement> els)
        {
            for (int i = 0; i < els.Count; i++)
            {
                if (els[i] is Branch b)
                {
                    foreach (var leg in b.Legs) FixList(leg);
                }
                else if (els[i] is Instruction ins)
                {
                    for (int k = 0; k < ins.Operands.Count; k++) ins.Operands[k] = Fix(ins.Operands[k]);
                }
            }
            return els;
        }
        foreach (var f in p.Files) foreach (var r in f.Rungs) FixList(r.Elements);
        // A real N254 file would be indistinguishable from the placeholders.
        foreach (var d in p.Data.Values)
            if (d.TypeName == "N" && d.FileNumber == PlaceholderFile)
                throw new InvalidOperationException($"N{PlaceholderFile} is reserved by the emulator for ST operand placeholders");
    }

    /// <summary>Swap the two bytes of character words 1..41 of every ST element (Studio500.Ladder low-byte-first to ML1400 upper-byte-first).</summary>
    public static ushort SwapCharacterBytes(ushort w) => (ushort)((w >> 8) | (w << 8));

    /// <summary>Decode an ST element (42 words, ML1400 byte order) to its text.</summary>
    public static string Decode(Func<int, ushort> word)
    {
        int len = Math.Clamp((int)word(0), 0, MaxChars);
        var sb = new StringBuilder();
        for (int i = 0; i < len; i++)
        {
            ushort w = word(1 + i / 2);
            sb.Append((char)(i % 2 == 0 ? w >> 8 : w & 0xFF));
        }
        return sb.ToString();
    }
}

