using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

/// <summary>
/// RSLogix 500 data-table address (N7:11, B3:0/11, F8:0, T4:38.PRE, T4:38/DN, C5:3.ACC, I:0.0/3, O:2.0/14, S:1).
/// PCCC reaches I/O as element = slot, sub-element = word, as the Studio 500 emulator models it
/// (the Studio 500 emulator, emulator/src/Studio500Emulator/DataTableImage.cs). That I/O form is
/// UNVERIFIED on a real 1400 (no hardware capture yet).
/// RSLogix short I/O form (I:0/16, as the .EAS writes it) is accepted and canonicalized to slot.word/bit (I:0.1/0).
/// L (long, 0x91) and ST (string, 0x8D) files parse for the Address Browser. ST has two letters, so Letter is '$'
/// for ST; use <see cref="FilePrefix"/> for display. The runtime does not read L or ST yet (no test data, no capture).
/// </summary>
public sealed record SlcAddress(string Text, char Letter, int File, byte FileType, int Element, int Sub, int Bit)
{
    public bool IsBit => Bit >= 0;
    public bool IsFloat => Letter == 'F';
    public bool IsIo => Letter is 'I' or 'O';
    public string Canonical => Text.Trim().ToUpperInvariant();
    public bool IsLong => FileType == 0x91;
    public bool IsString => FileType == 0x8D;
    /// <summary>File letters as written: "ST" for strings, else the single letter.</summary>
    public string FilePrefix => IsString ? "ST" : Letter.ToString();
    /// <summary>Timer/Counter/Control element or sub-element (not a bit).</summary>
    public bool IsRecord => FileType is 0x86 or 0x87 or 0x88;

    static readonly Dictionary<char, byte> Types = new()
    { ['O'] = 0x82, ['I'] = 0x83, ['S'] = 0x84, ['B'] = 0x85, ['T'] = 0x86, ['C'] = 0x87, ['R'] = 0x88, ['N'] = 0x89, ['F'] = 0x8A, ['L'] = 0x91, ['$'] = 0x8D };
    static readonly Dictionary<char, int> DefaultFile = new()
    { ['O'] = 0, ['I'] = 1, ['S'] = 2, ['B'] = 3, ['T'] = 4, ['C'] = 5, ['R'] = 6, ['N'] = 7, ['F'] = 8 };
    static readonly Dictionary<string, int> SubNames = new() { ["PRE"] = 1, ["ACC"] = 2, ["LEN"] = 1, ["POS"] = 2 };
    static readonly Dictionary<char, Dictionary<string, int>> StatusBits = new()
    {
        ['T'] = new() { ["EN"] = 15, ["TT"] = 14, ["DN"] = 13 },
        ['C'] = new() { ["CU"] = 15, ["CD"] = 14, ["DN"] = 13, ["OV"] = 12, ["UN"] = 11, ["UA"] = 10 },
        ['R'] = new() { ["EN"] = 15, ["EU"] = 14, ["DN"] = 13, ["EM"] = 12, ["ER"] = 11, ["UL"] = 10, ["IN"] = 9, ["FD"] = 8 },
    };
    static readonly Regex RxData = new(@"^(ST|[NBFTCRSL])(\d+)?(?::(\d+))?(?:\.(PRE|ACC|LEN|POS))?(?:/(\w+))?$", RegexOptions.Compiled);
    static readonly Regex RxIo = new(@"^([IO]):(\d+)(?:\.(\d+))?(?:/(\d+))?$", RegexOptions.Compiled);

    /// <param name="ioLayout">Words per slot from the station's SLC SLOT lines, e.g. I [8,1,0,1], O [6,0,1,0].</param>
    public static SlcAddress Parse(string text, IoLayout? ioLayout = null)
    {
        var t = text.Trim().ToUpperInvariant();
        var m = RxIo.Match(t);
        if (m.Success)
        {
            char l = m.Groups[1].Value[0];
            int slot = int.Parse(m.Groups[2].Value);
            int word = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
            int bit = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : -1;
            if (!m.Groups[3].Success && bit > 15)
            {
                // RSLogix short form: I:0/16 is slot 0, word 1, bit 0.
                word = bit / 16; bit %= 16;
            }
            if (bit > 15) throw new FormatException("bit out of range: " + text);
            ioLayout?.Check(l, slot, word, text);
            // Canonical I/O text is always slot.word[/bit] (I:0/3 -> I:0.0/3, I:0/16 -> I:0.1/0), the form tags.json uses.
            var canon = $"{l}:{slot}.{word}" + (bit >= 0 ? "/" + bit : "");
            return new SlcAddress(canon, l, DefaultFile[l], Types[l], slot, word, bit);
        }
        m = RxData.Match(t);
        if (!m.Success)
        {
            var bad = System.Text.RegularExpressions.Regex.Match(t, @"^(ST|[NBFTCRL])(\d+)?:(\d+)\.([A-Za-z]+)");
            if (bad.Success)
            {
                var kind = bad.Groups[1].Value[0] switch { 'C' => "counter", 'T' => "timer", 'R' => "control", _ => "element" };
                throw new FormatException($"invalid {kind} subfield .{bad.Groups[4].Value}: " + text);
            }
            throw new FormatException("unsupported address: " + text);
        }

        char letter = m.Groups[1].Value == "ST" ? '$' : m.Groups[1].Value[0];
        if (!m.Groups[2].Success && !DefaultFile.ContainsKey(letter)) throw new FormatException("file number required: " + text);
        int file = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : DefaultFile[letter];
        if (letter == 'S' && file != 2) throw new FormatException("status file is S2: " + text);
        string? bitPart = m.Groups[5].Success ? m.Groups[5].Value : null;
        if (!m.Groups[3].Success)
        {
            if (letter == 'B' && bitPart is not null && int.TryParse(bitPart, out var n))
                return new SlcAddress(t, letter, file, Types[letter], n / 16, 0, n % 16);
            throw new FormatException("element required: " + text);
        }
        int elem = int.Parse(m.Groups[3].Value);
        int sub = 0;
        if (m.Groups[4].Success)
        {
            var sn = m.Groups[4].Value;
            bool ok = letter switch { 'T' or 'C' => sn is "PRE" or "ACC", 'R' => sn is "LEN" or "POS", _ => false };
            if (!ok) throw new FormatException($".{sn} is not an element of file type {(letter == '$' ? "ST" : letter.ToString())}: " + text);
            sub = SubNames[sn];
        }
        int b = -1;
        if (bitPart is not null)
        {
            if (int.TryParse(bitPart, out var bn)) b = bn;
            else if (StatusBits.TryGetValue(letter, out var names) && names.TryGetValue(bitPart, out var sb)) { b = sb; sub = 0; }
            else throw new FormatException("unknown bit name: " + text);
        }
        if (b > (letter == 'L' ? 31 : 15)) throw new FormatException("bit out of range: " + text);
        if (letter == 'F' && b >= 0) throw new FormatException("bit of a float: " + text);
        if (letter == '$' && (b >= 0 || sub != 0)) throw new FormatException("string elements have no bits in the Address Browser: " + text);
        return new SlcAddress(t, letter, file, Types[letter], elem, sub, b);
    }

    public override string ToString() => Canonical;
}

public sealed class IoLayout
{
    public int[] InputWords { get; init; } = Array.Empty<int>();
    public int[] OutputWords { get; init; } = Array.Empty<int>();

    public void Check(char letter, int slot, int word, string text)
    {
        var counts = letter == 'I' ? InputWords : OutputWords;
        if (slot >= counts.Length || word >= counts[slot])
            throw new FormatException($"{text} is not in the station I/O layout");
    }
}
