// Copyright (c) Bartlow Enterprises. All rights reserved.
// Offline data-table editing for every RSLogix 500 file type the editor shows.
// Shared by the Avalonia Linux/Windows UI and by Verify. This class never talks
// to a PLC and never issues PCCC 0xAA or 0xAB.
using System.Globalization;
using System.Text;

namespace Studio500.Ladder;

public enum DataRadix { Decimal, Binary, Octal, Hex, Ascii }

public enum DataColumnKind { Label, Bit, Signed16, TimeBase, Float32, Signed32, String }

public sealed record DataColumn(string Id, string Header, DataColumnKind Kind, int? Bit = null);

public static class DataTableEdit
{
    public const int StringMaxChars = 82;
    public const string OnlineWriteGate = "asks for confirmation and is recorded in the write log";

    public static readonly string[] RadixNames = { "Decimal", "Binary", "Octal", "Hex", "ASCII" };

    public static bool RadixApplies(string typeName)
        => typeName is "N" or "B" or "S" or "A" or "I" or "O" or "L";

    /// <summary>B, I and O show a bit grid in Binary radix; other radices show a word value.</summary>
    public static bool BitGrid(string typeName, DataRadix radix)
        => typeName is "B" or "I" or "O" && radix == DataRadix.Binary;

    public static IReadOnlyList<DataColumn> Columns(string typeName, DataRadix radix)
    {
        var cols = new List<DataColumn> { new("Offset", "Offset", DataColumnKind.Label) };
        if (BitGrid(typeName, radix))
        {
            for (int b = 15; b >= 0; b--)
                cols.Add(new("b" + b, b.ToString(CultureInfo.InvariantCulture), DataColumnKind.Bit, b));
            return cols;
        }
        switch (typeName)
        {
            case "T":
                foreach (var (id, bit) in new (string, int)[] { ("EN", 15), ("TT", 14), ("DN", 13) })
                    cols.Add(new(id, id, DataColumnKind.Bit, bit));
                cols.Add(new("PRE", "PRE", DataColumnKind.Signed16));
                cols.Add(new("ACC", "ACC", DataColumnKind.Signed16));
                cols.Add(new("Base", "Base", DataColumnKind.TimeBase));
                break;
            case "C":
                foreach (var (id, bit) in new (string, int)[] { ("CU", 15), ("CD", 14), ("DN", 13), ("OV", 12), ("UN", 11) })
                    cols.Add(new(id, id, DataColumnKind.Bit, bit));
                cols.Add(new("PRE", "PRE", DataColumnKind.Signed16));
                cols.Add(new("ACC", "ACC", DataColumnKind.Signed16));
                break;
            case "R":
                foreach (var (id, bit) in new (string, int)[] { ("EN", 15), ("EU", 14), ("DN", 13), ("EM", 12), ("ER", 11), ("UL", 10), ("IN", 9), ("FD", 8) })
                    cols.Add(new(id, id, DataColumnKind.Bit, bit));
                cols.Add(new("LEN", "LEN", DataColumnKind.Signed16));
                cols.Add(new("POS", "POS", DataColumnKind.Signed16));
                break;
            case "F":
                cols.Add(new("Value", "Value", DataColumnKind.Float32));
                break;
            case "L":
                cols.Add(new("Value", "Value", DataColumnKind.Signed32));
                break;
            case "ST":
                cols.Add(new("LEN", "LEN", DataColumnKind.Signed16));
                cols.Add(new("DATA", "DATA", DataColumnKind.String));
                break;
            default:
                cols.Add(new("Value", "Value", DataColumnKind.Signed16));
                break;
        }
        return cols;
    }

    public static int RowCount(DataFile f, DataRadix radix)
        => BitGrid(f.TypeName, radix) || f.TypeName is "N" or "S" or "A" ? f.Words.Count : f.ElementCount;

    public static string OffsetText(DataFile f, int row, DataRadix radix)
    {
        if (BitGrid(f.TypeName, radix) || f.TypeName is "N" or "S" or "A")
            return WordAddr(f, row);
        if (f.TypeName is "I" or "O") return $"{f.TypeName}:0.{row}";
        return $"{f.Key}:{row}";
    }

    public static string WordAddr(DataFile f, int w) => f.TypeName switch
    {
        "O" or "I" => $"{f.TypeName}:0.{w}",
        "S" => $"S:{w}",
        _ => $"{f.Key}:{w}",
    };

    public static string CellAddress(DataFile f, int row, DataColumn col, DataRadix radix)
    {
        if (col.Kind == DataColumnKind.Label) return OffsetText(f, row, radix);
        if (BitGrid(f.TypeName, radix))
            return $"{WordAddr(f, row)}/{col.Bit}";
        string el = $"{f.Key}:{row}";
        return col.Id switch
        {
            "PRE" or "ACC" or "LEN" or "POS" or "Base" => $"{el}.{col.Id}",
            "DATA" => el,
            "Value" when f.TypeName is "N" or "S" or "A" => WordAddr(f, row),
            "Value" => el,
            _ when col.Bit is int b => $"{el}/{col.Id}",
            _ => el,
        };
    }

    public static string FormatCell(DataFile f, int row, DataColumn col, DataRadix radix)
    {
        if (col.Kind == DataColumnKind.Label) return OffsetText(f, row, radix);
        if (BitGrid(f.TypeName, radix))
            return row < f.Words.Count ? (((f.Words[row] >> col.Bit!.Value) & 1).ToString(CultureInfo.InvariantCulture)) : "";
        int ebase = row * f.WordsPerElement;
        if (ebase < 0 || ebase >= f.Words.Count && col.Kind != DataColumnKind.Label) return "";
        var w = row < f.ElementCount || f.TypeName is "N" or "S" or "A" ? (f.TypeName is "N" or "S" or "A" ? new[] { f.Words[row] } : f.ElementWords(row)) : Array.Empty<int>();
        return col.Kind switch
        {
            DataColumnKind.Bit => w.Length > 0 ? ((w[0] >> col.Bit!.Value) & 1).ToString(CultureInfo.InvariantCulture) : "",
            DataColumnKind.Signed16 when col.Id is "PRE" or "LEN" => FormatSigned16(w.Length > 1 ? w[1] : 0, radix),
            DataColumnKind.Signed16 when col.Id is "ACC" or "POS" => FormatSigned16(w.Length > 2 ? w[2] : 0, radix),
            DataColumnKind.Signed16 when col.Id == "LEN" && f.TypeName == "ST" => FormatSigned16(w.Length > 0 ? w[0] : 0, DataRadix.Decimal),
            DataColumnKind.Signed16 => FormatSigned16(w.Length > 0 ? w[0] : 0, radix),
            DataColumnKind.TimeBase => FileTypes.TimeBaseFromTimerCtl(w.Length > 0 ? w[0] : 0) ?? "?",
            DataColumnKind.Float32 => FormatFloat(GetFloat(w)),
            DataColumnKind.Signed32 => FormatSigned32(GetLong(w), radix),
            DataColumnKind.String => GetString(w),
            _ => "",
        };
    }

    public static string FormatSigned16(int word, DataRadix radix) => radix switch
    {
        DataRadix.Binary => Convert.ToString(word & 0xFFFF, 2).PadLeft(16, '0'),
        DataRadix.Octal => Convert.ToString(word & 0xFFFF, 8).PadLeft(6, '0'),
        DataRadix.Hex => (word & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture),
        DataRadix.Ascii => AsciiOf(word),
        _ => FileTypes.S16(word).ToString(CultureInfo.InvariantCulture),
    };

    public static string FormatSigned32(int value, DataRadix radix) => radix switch
    {
        DataRadix.Binary => Convert.ToString((uint)value, 2).PadLeft(32, '0'),
        DataRadix.Octal => Convert.ToString((uint)value, 8).PadLeft(11, '0'),
        DataRadix.Hex => ((uint)value).ToString("X8", CultureInfo.InvariantCulture),
        DataRadix.Ascii => AsciiOf(value & 0xFFFF) + AsciiOf((value >> 16) & 0xFFFF),
        _ => value.ToString(CultureInfo.InvariantCulture),
    };

    public static string FormatFloat(float v)
        => v.ToString("0.#######", CultureInfo.InvariantCulture);

    public static string? TryApply(LadderProgram p, string key, int row, string columnId, string text, DataRadix radix)
    {
        if (!p.Data.TryGetValue(key, out var f)) return $"{key} is not in this program";
        var cols = Columns(f.TypeName, radix);
        var col = cols.FirstOrDefault(c => c.Id == columnId);
        if (col is null) return $"no column {columnId} on {key}";
        if (col.Kind == DataColumnKind.Label) return "the address column is not editable";
        var err = Apply(p, f, row, col, text ?? "", radix);
        return err;
    }

    static string? Apply(LadderProgram p, DataFile f, int row, DataColumn col, string text, DataRadix radix)
    {
        text = text.Trim();
        if (BitGrid(f.TypeName, radix))
        {
            if (row < 0 || row >= f.Words.Count) return "row is out of range";
            var b = ParseBit(text);
            return b is null ? "a bit must be 0 or 1" : SetBit(f, row, col.Bit!.Value, b.Value);
        }
        if (f.TypeName is "N" or "S" or "A")
        {
            if (row < 0 || row >= f.Words.Count) return "row is out of range";
            if (col.Kind != DataColumnKind.Signed16) return "this column is not editable";
            var w = ParseSigned16(text, radix, out var perr);
            if (perr is not null) return perr;
            f.Words[row] = w;
            return null;
        }
        if (row < 0 || row >= f.ElementCount) return "element is out of range";
        int b0 = row * f.WordsPerElement;
        switch (col.Kind)
        {
            case DataColumnKind.Bit:
                var bit = ParseBit(text);
                return bit is null ? "a bit must be 0 or 1" : SetBit(f, b0, col.Bit!.Value, bit.Value);
            case DataColumnKind.Signed16 when col.Id is "PRE" or "LEN" && f.TypeName is not "ST":
            {
                var w = ParseSigned16(text, radix, out var perr);
                if (perr is not null) return perr;
                f.Words[b0 + 1] = w;
                return null;
            }
            case DataColumnKind.Signed16 when col.Id is "ACC" or "POS":
            {
                var w = ParseSigned16(text, radix, out var perr);
                if (perr is not null) return perr;
                f.Words[b0 + 2] = w;
                return null;
            }
            case DataColumnKind.Signed16 when col.Id == "LEN" && f.TypeName == "ST":
            {
                var w = ParseSigned16(text, DataRadix.Decimal, out var perr);
                if (perr is not null) return perr;
                int n = FileTypes.S16(w);
                if (n is < 0 or > StringMaxChars) return $"LEN must be 0 to {StringMaxChars}";
                return SetStringLength(f, b0, n);
            }
            case DataColumnKind.Signed16 when col.Id == "Value":
            {
                var w = ParseSigned16(text, radix, out var perr);
                if (perr is not null) return perr;
                f.Words[b0] = w;
                return null;
            }
            case DataColumnKind.TimeBase:
            {
                var tb = ParseTimeBase(text);
                if (tb is null) return "Base must be 0.001, 0.01 or 1.0";
                f.Words[b0] = FileTypes.WithTimerCtlTimeBase(f.Words[b0], tb) & 0xFFFF;
                SyncTimerInstructions(p, f, row, tb);
                return null;
            }
            case DataColumnKind.Float32:
            {
                var v = ParseFloat(text, out var perr);
                if (perr is not null) return perr;
                SetFloat(f, b0, v);
                return null;
            }
            case DataColumnKind.Signed32:
            {
                var v = ParseSigned32(text, radix, out var perr);
                if (perr is not null) return perr;
                SetLong(f, b0, v);
                return null;
            }
            case DataColumnKind.String:
                return SetString(f, b0, text);
            default:
                return "this column is not editable";
        }
    }

    static void SyncTimerInstructions(LadderProgram p, DataFile f, int element, string timeBase)
    {
        foreach (var file in p.Files)
            foreach (var r in file.Rungs)
                foreach (var (ins, _) in ProgramVerifier.Walk(r.Elements))
                {
                    if (!InstructionTable.Get(ins.Mnemonic).IsTimer || ins.Operands.Count == 0) continue;
                    var op = ins.Operands[0];
                    if (op.IsAddress && op.DataKey == f.Key && op.Element == element)
                        ins.Params["time_base"] = timeBase;
                }
    }

    public static bool? ParseBit(string text)
    {
        if (text is "0" or "1") return text == "1";
        return null;
    }

    public static int ParseSigned16(string text, DataRadix radix, out string? error)
    {
        error = null;
        text = text.Trim();
        try
        {
            int v;
            switch (radix)
            {
                case DataRadix.Binary:
                    if (text.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) text = text[2..];
                    if (text.Length is 0 or > 16 || text.Any(c => c is not '0' and not '1')) { error = "binary must be 1 to 16 bits of 0 and 1"; return 0; }
                    v = Convert.ToInt32(text, 2);
                    break;
                case DataRadix.Octal:
                    if (text.StartsWith("0o", StringComparison.OrdinalIgnoreCase)) text = text[2..];
                    v = Convert.ToInt32(text, 8);
                    if (v is < 0 or > 0xFFFF) { error = "octal is out of 16-bit range (0 to 177777)"; return 0; }
                    break;
                case DataRadix.Hex:
                    if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
                    if (text.EndsWith("h", StringComparison.OrdinalIgnoreCase)) text = text[..^1];
                    v = int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    if (v is < 0 or > 0xFFFF) { error = "hex is out of 16-bit range (0 to FFFF)"; return 0; }
                    break;
                case DataRadix.Ascii:
                    v = ParseAsciiWord(text, out error);
                    if (error is not null) return 0;
                    break;
                default:
                    if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                    { error = "not a 16-bit signed integer"; return 0; }
                    if (v is < -32768 or > 32767) { error = "value is outside the 16-bit signed range (-32768 to 32767)"; return 0; }
                    v &= 0xFFFF;
                    break;
            }
            return v & 0xFFFF;
        }
        catch (Exception)
        {
            error = radix switch
            {
                DataRadix.Binary => "not a binary value",
                DataRadix.Octal => "not an octal value",
                DataRadix.Hex => "not a hex value",
                _ => "not a 16-bit signed integer",
            };
            return 0;
        }
    }

    public static int ParseSigned32(string text, DataRadix radix, out string? error)
    {
        error = null;
        text = text.Trim();
        try
        {
            long v;
            switch (radix)
            {
                case DataRadix.Binary:
                    if (text.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) text = text[2..];
                    if (text.Length is 0 or > 32 || text.Any(c => c is not '0' and not '1')) { error = "binary must be 1 to 32 bits of 0 and 1"; return 0; }
                    v = Convert.ToInt64(text, 2);
                    break;
                case DataRadix.Octal:
                    if (text.StartsWith("0o", StringComparison.OrdinalIgnoreCase)) text = text[2..];
                    v = Convert.ToInt64(text, 8);
                    break;
                case DataRadix.Hex:
                    if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
                    if (text.EndsWith("h", StringComparison.OrdinalIgnoreCase)) text = text[..^1];
                    v = long.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    break;
                case DataRadix.Ascii:
                    error = "ASCII radix on a long is not supported; use decimal or hex";
                    return 0;
                default:
                    if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                    { error = "not a 32-bit signed integer"; return 0; }
                    break;
            }
            if (v < int.MinValue || v > uint.MaxValue) { error = "value is outside the 32-bit range"; return 0; }
            if (radix == DataRadix.Decimal && (v < int.MinValue || v > int.MaxValue))
            { error = "value is outside the 32-bit signed range"; return 0; }
            return unchecked((int)(uint)v);
        }
        catch (Exception)
        {
            error = "not a 32-bit integer";
            return 0;
        }
    }

    public static float ParseFloat(string text, out string? error)
    {
        error = null;
        if (!float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            || float.IsNaN(v) || float.IsInfinity(v))
        {
            error = "not a finite 32-bit float";
            return 0;
        }
        return v;
    }

    public static string? ParseTimeBase(string text)
    {
        var t = text.Trim();
        if (t is "1") t = "1.0";
        if (t is ".001") t = "0.001";
        if (t is ".01") t = "0.01";
        return FileTypes.TimeBases.Contains(t) ? t : null;
    }

    static string? SetBit(DataFile f, int wordIndex, int bit, bool on)
    {
        if (wordIndex < 0 || wordIndex >= f.Words.Count) return "word is out of range";
        if (on) f.Words[wordIndex] |= 1 << bit;
        else f.Words[wordIndex] &= ~(1 << bit);
        f.Words[wordIndex] &= 0xFFFF;
        return null;
    }

    public static float GetFloat(IReadOnlyList<int> w)
    {
        if (w.Count < 2) return 0;
        int bits = (w[0] & 0xFFFF) | ((w[1] & 0xFFFF) << 16);
        return BitConverter.Int32BitsToSingle(bits);
    }

    public static void SetFloat(DataFile f, int word0, float v)
    {
        int bits = BitConverter.SingleToInt32Bits(v);
        f.Words[word0] = bits & 0xFFFF;
        f.Words[word0 + 1] = (bits >> 16) & 0xFFFF;
    }

    public static int GetLong(IReadOnlyList<int> w)
    {
        if (w.Count < 2) return 0;
        return (w[0] & 0xFFFF) | ((w[1] & 0xFFFF) << 16);
    }

    public static void SetLong(DataFile f, int word0, int v)
    {
        f.Words[word0] = v & 0xFFFF;
        f.Words[word0 + 1] = (v >> 16) & 0xFFFF;
    }

    public static string GetString(IReadOnlyList<int> w)
    {
        if (w.Count == 0) return "";
        int len = Math.Clamp(w[0], 0, StringMaxChars);
        var sb = new StringBuilder(len);
        for (int i = 0; i < len; i++)
        {
            int wi = 1 + i / 2;
            if (wi >= w.Count) break;
            int b = (i % 2 == 0) ? (w[wi] & 0xFF) : ((w[wi] >> 8) & 0xFF);
            if (b == 0) break;
            sb.Append((char)b);
        }
        return sb.ToString();
    }

    public static string? SetString(DataFile f, int word0, string text)
    {
        if (text.Length > 0 && text[0] == '"' && text.EndsWith('"') && text.Length >= 2)
            text = text[1..^1];
        if (text.Length > StringMaxChars) return $"string is longer than {StringMaxChars} characters";
        if (text.Any(c => c > 127 || c < 0)) return "string must be 7-bit ASCII";
        for (int i = 0; i < 42; i++) f.Words[word0 + i] = 0;
        f.Words[word0] = text.Length;
        for (int i = 0; i < text.Length; i++)
        {
            int wi = word0 + 1 + i / 2;
            int ch = text[i] & 0xFF;
            if (i % 2 == 0) f.Words[wi] = ch;
            else f.Words[wi] = (f.Words[wi] & 0xFF) | (ch << 8);
        }
        return null;
    }

    static string? SetStringLength(DataFile f, int word0, int len)
    {
        var prefix = GetString(f.Words.Skip(word0).Take(42).ToArray());
        if (prefix.Length > len) prefix = prefix[..len];
        else if (prefix.Length < len) prefix = prefix.PadRight(len, ' ');
        return SetString(f, word0, prefix);
    }

    static string AsciiOf(int word)
    {
        char lo = (char)(word & 0xFF), hi = (char)((word >> 8) & 0xFF);
        static char V(char c) => c >= 32 && c <= 126 ? c : '.';
        return $"{V(lo)}{V(hi)}";
    }

    static int ParseAsciiWord(string text, out string? error)
    {
        error = null;
        if (text.Length >= 2 && text[0] == '"' && text.EndsWith('"')) text = text[1..^1];
        if (text.Length is 0 or > 2) { error = "ASCII is 1 or 2 characters"; return 0; }
        if (text.Any(c => c > 127)) { error = "ASCII characters must be 7-bit"; return 0; }
        int lo = text[0] & 0xFF;
        int hi = text.Length > 1 ? (text[1] & 0xFF) : 0;
        return lo | (hi << 8);
    }
}
