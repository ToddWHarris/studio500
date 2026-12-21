using Studio500.Ladder;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Studio500Emulator;

/// <summary>
/// Studio 500 addition (HMI simulation): a whitelist of data-file addresses the Sim may write as if an HMI
/// had sent a PCCC typed logical write. Not PLC behavior. Writes use DataTableImage.TryWrite (0F/AA
/// word path) and TryMaskedWrite (0F/AB bit path) under EmulatorHost.Gate, the same lock the ENIP
/// server takes around PcccHandler, so they land between scans the way a PCCC write from an HMI does.
/// </summary>
public sealed class HmiSimulation
{
    public const string Note =
        "Studio 500 addition (HMI simulation), not PLC behavior. Writes are limited to the whitelist and use the same DataTableImage.TryWrite / TryMaskedWrite path as PCCC 0F/AA and 0F/AB, under Gate, so they land between scans.";

    readonly List<HmiAllow> _allow = new();
    public IReadOnlyList<HmiAllow> Allow => _allow;
    public string? Source { get; private set; }

    public void Clear()
    {
        _allow.Clear();
        Source = null;
    }

    /// <summary>Replace the list from parsed address strings. Throws on a bad entry; the list is unchanged.</summary>
    public void Replace(IEnumerable<string> addresses, string source)
    {
        var next = new List<HmiAllow>();
        foreach (var raw in addresses)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            next.Add(HmiAllow.Parse(raw.Trim()));
        }
        _allow.Clear();
        _allow.AddRange(next);
        Source = source;
    }

    public void Add(IEnumerable<string> addresses, string source)
    {
        foreach (var raw in addresses)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var a = HmiAllow.Parse(raw.Trim());
            if (_allow.Any(x => x.Text == a.Text)) continue;
            _allow.Add(a);
        }
        Source = source;
    }

    /// <summary>After a successful /sim/load: if the sim JSON has hmiWhitelist or hmiSimulation.whitelist, replace; otherwise clear.</summary>
    public void ApplyFromSimFile(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            JsonElement list;
            if (root.TryGetProperty("hmiWhitelist", out list) && list.ValueKind == JsonValueKind.Array)
            {
                Replace(ReadStringList(list), "sim-file " + path);
                return;
            }
            if (root.TryGetProperty("hmiSimulation", out var sim) && sim.ValueKind == JsonValueKind.Object
                && sim.TryGetProperty("whitelist", out list) && list.ValueKind == JsonValueKind.Array)
            {
                Replace(ReadStringList(list), "sim-file " + path);
                return;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException)
        {
            throw new InvalidDataException("hmiWhitelist in " + path + ": " + ex.Message);
        }
        Clear();
    }

    static IEnumerable<string> ReadStringList(JsonElement list)
    {
        foreach (var e in list.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String || e.GetString() is not string s)
                throw new InvalidDataException("hmiWhitelist entries must be address strings");
            yield return s;
        }
    }

    public bool IsAllowed(Operand addr)
    {
        foreach (var a in _allow)
            if (a.Covers(addr)) return true;
        return false;
    }

    public bool IsAllowed(string address, out Operand addr)
    {
        addr = ParseWriteAddress(address);
        return IsAllowed(addr);
    }

    public (string Address, int Value, bool Bit) ApplyWrite(DataTableImage data, string address, JsonElement value)
    {
        if (!IsAllowed(address, out var addr))
            throw new InvalidDataException(address + " is not on the HMI simulation whitelist");
        if (!addr.IsAddress)
            throw new InvalidDataException("not a data-file address: " + address);
        int type = ProgramLoader.PcccType(addr.FileType);
        if (addr.IsBit && addr.Bit is int bit)
        {
            bool on = ReadBool(value);
            ushort mask = (ushort)(1 << bit);
            ushort val = on ? mask : (ushort)0;
            byte[] m = { (byte)mask, (byte)(mask >> 8) };
            byte[] v = { (byte)val, (byte)(val >> 8) };
            if (!data.TryMaskedWrite(addr.FileNumber, type, addr.Element, addr.Word, m, v))
                throw new InvalidDataException("write failed (address out of range): " + address);
            EmulatorLog.NoteWrite("hmi-sim", addr.Text(), on ? "1" : "0");
            return (addr.Text(), on ? 1 : 0, true);
        }
        int word = ReadInt(value);
        ushort u = unchecked((ushort)(short)word);
        byte[] bytes = { (byte)u, (byte)(u >> 8) };
        if (!data.TryWrite(addr.FileNumber, type, addr.Element, addr.Word, bytes))
            throw new InvalidDataException("write failed (address out of range): " + address);
        EmulatorLog.NoteWrite("hmi-sim", addr.Text(), word.ToString());
        return (addr.Text(), word, false);
    }

    static bool ReadBool(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => v.TryGetInt32(out int n) ? n != 0 : v.GetDouble() != 0,
        JsonValueKind.String => v.GetString() is "1" or "true" or "True" or "on" or "ON",
        _ => throw new InvalidDataException("value must be a boolean or 0/1"),
    };

    static int ReadInt(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => v.TryGetInt32(out int n) ? n : (int)v.GetDouble(),
        JsonValueKind.True => 1,
        JsonValueKind.False => 0,
        JsonValueKind.String when int.TryParse(v.GetString(), out int n) => n,
        _ => throw new InvalidDataException("value must be an integer"),
    };

    public static Operand ParseWriteAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            throw new InvalidDataException("address is required");
        if (address.Contains('-', StringComparison.Ordinal) && address.Contains('/', StringComparison.Ordinal))
            throw new InvalidDataException("bit ranges belong on the whitelist, not on a write address: " + address);
        return SlcFormat.ParseOperand(address.Trim());
    }
}

/// <summary>One whitelist entry: a word, a single bit, or a bit range on one word (B3:70/0-15).</summary>
public sealed class HmiAllow
{
    static readonly Regex Range = new(@"^(?<head>.+)/(?<lo>\d+)-(?<hi>\d+)$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public string Text { get; }
    public Operand Addr { get; }
    public int? BitLo { get; }
    public int? BitHi { get; }

    HmiAllow(string text, Operand addr, int? bitLo, int? bitHi)
    {
        Text = text;
        Addr = addr;
        BitLo = bitLo;
        BitHi = bitHi;
    }

    public static HmiAllow Parse(string text)
    {
        var m = Range.Match(text.Trim());
        if (m.Success)
        {
            int lo = int.Parse(m.Groups["lo"].Value);
            int hi = int.Parse(m.Groups["hi"].Value);
            if (lo < 0 || hi > 15 || lo > hi)
                throw new InvalidDataException("bit range must be lo-hi within 0-15: " + text);
            var addr = SlcFormat.ParseOperand(m.Groups["head"].Value + "/" + lo);
            if (!addr.IsAddress)
                throw new InvalidDataException("whitelist entry is not a data-file address: " + text);
            return new HmiAllow(text, addr, lo, hi);
        }
        var one = SlcFormat.ParseOperand(text);
        if (!one.IsAddress)
            throw new InvalidDataException("whitelist entry is not a data-file address: " + text);
        int? bit = one.IsBit ? one.Bit : null;
        return new HmiAllow(text, one, bit, bit);
    }

    public bool Covers(Operand write)
    {
        if (!write.IsAddress) return false;
        if (write.FileType != Addr.FileType || write.FileNumber != Addr.FileNumber
            || write.Element != Addr.Element || write.Word != Addr.Word)
            return false;
        if (BitLo is null && BitHi is null)
            return true; // whole word covers a word write or any bit on that word
        if (write.Bit is int b)
            return b >= BitLo && b <= BitHi;
        // word write is allowed only when the entry covers the whole word (0-15)
        return BitLo == 0 && BitHi == 15;
    }
}
