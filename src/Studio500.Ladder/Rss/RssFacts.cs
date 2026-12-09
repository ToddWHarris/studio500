// Copyright (c) Bartlow Enterprises. All rights reserved.
// Processor name, I/O slots and force table read from an RSLogix 500 .RSS, read-only (compare-gaps-20261205, second round).
// Nothing here writes a file. Each field below was checked against real files before it was read; a field that could not be
// proven stays null and the reason is kept in SourceFacts. Evidence is in docs/compare-gaps-20261205.md ("What was proven")
// and is re-checked by Verify (CompareSourceChecks). Offsets were found by lining up the 8 station .RSS files with
// RSLogix 500's own .SLC exports of the same projects (SLOT lines, PROJECT line, FORCE sections), then re-checked on every
// other .RSS on the box.
//
// IO CONFIGURATION (class CIOInfo, MFC archive): at 0x0D u16 file-version (0x3E station files, 0x3F UNTITLED and BENCH_R0_BAK001/2,
//   0x3D and 0x3C older bench files), at 0x0F u16 slot count.
//   Slot 0 (embedded I/O): u16 at 0x19 = SCAN_IN words, 0x1F = SCAN_OUT words (all versions; also equal to the force pair counts below),
//   0x2D = G_FILE words and 0x2F = card code (526 on every sample) (versions 0x3E and 0x3F only: the SLC lines of those match; 0x3C and
//   0x3D have no .SLC export, so those two are left unread for them).
//   Slots 1..n (versions 0x3E, 0x3F): 34-byte records from 0x51; u16 at +8 = slot number, +12 = SCAN_IN, +18 = SCAN_OUT,
//   +26 = card code (97 = 1762-IQ16, 121 = 1762-OW16, 103 = 1762-OB16, named by the SLC exports of the stations; no other code
//   has been seen). Total length = 0x51 + 34 * (slots - 1). The other bytes of a record (+4 grows by 13 per slot, +14) are not
//   decoded and are not used.
// DATA FILES: each of the OUTPUT and INPUT data files ends with its force words: n pairs of u16 (ON, OFF) (0 and 0xFFFF when nothing
//   is forced, the same form as an .SLC FORCE section), then u16 file number, one zero byte, then the file name as a length-prefixed
//   string ("\x06OUTPUT", "\x05INPUT"). The record header n (u16), 01 00 00 00, FF FF sits 6n + 11 bytes before the name. n equals the
//   total SCAN_OUT (O) or SCAN_IN (I) words of all slots on every sample (48 distinct .RSS), and the words of a slot are consecutive in
//   slot order, as the .SLC FORCE sections list them. Every sample holds only unforced words, so how an offline force is stored was never
//   seen: a pair that is not (0, 0xFFFF) makes the whole table "not read" rather than guessed.
// PROCESSOR: the processor name is the length-prefixed string after the long digit string that ends in "%" and one letter, then six zero
//   bytes. It equals the PROJECT line of the .SLC export on all 8 stations and BENCH_R0_ML1100.SLC.
using System.Text;
using System.Text.RegularExpressions;

namespace Studio500.Ladder.Rss;

public static class RssFacts
{
    /// <summary>Card codes an RSLogix .SLC export named (the 8 stations): code to catalog and description, copied from the SLOT lines.</summary>
    public static readonly IReadOnlyDictionary<int, (string Catalog, string Description)> ProvenCards = new Dictionary<int, (string, string)>
    {
        [97] = ("1762-IQ16", "16-Input 10/30 VDC"),
        [121] = ("1762-OW16", "16-Output (RLY) 240 VAC"),
        [103] = ("1762-OB16", "16-Output (TRANS-SRC) 10/50 VDC"),
    };

    public const string ProcessorTypeNote =
        "An .RSS holds the processor name, but no field was found that holds the processor type (bulletin, series, catalog): slot 0's card code is 526 in the "
        + "MicroLogix 1100 and the MicroLogix 1400 samples alike, and their PROCESSOR sections differ only in the name, the checksum, address text and file-version bytes. "
        + "Bulletin, series and catalog number are therefore not compared for an .RSS.";

    static readonly Regex NameRx = new(@"%[A-Za-z]\x00{6}([\x01-\x20])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static ushort U16(byte[] d, int o) => (ushort)(d[o] | (d[o + 1] << 8));

    /// <summary>section returns the unpacked bytes of a section, or null when the file has none.</summary>
    public static SourceFacts Read(Func<string, byte[]?> section)
    {
        var f = new SourceFacts { ProcessorTypeNote = ProcessorTypeNote };
        try { f.ProcessorName = ReadProcessorName(section("PROCESSOR")); } catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException) { }
        ReadIo(section("IO CONFIGURATION"), f);
        ReadForces(section("DATA FILES"), f);
        return f;
    }

    public static string? ReadProcessorName(byte[]? d)
    {
        if (d is null) return null;
        var ms = NameRx.Matches(Encoding.Latin1.GetString(d));
        if (ms.Count != 1) return null;
        int at = ms[0].Index + ms[0].Length, len = ms[0].Groups[1].Value[0];
        if (at + len > d.Length) return null;
        for (int i = 0; i < len; i++) if (d[at + i] < 0x20 || d[at + i] > 0x7E) return null;
        return Encoding.ASCII.GetString(d, at, len);
    }

    static void ReadIo(byte[]? io, SourceFacts f)
    {
        const string cls = "CIOInfo";
        if (io is null) { f.IoNote = "This .RSS has no IO CONFIGURATION section."; return; }
        if (io.Length < 0x33 || Encoding.ASCII.GetString(io, 6, cls.Length) != cls) { f.IoNote = "The IO CONFIGURATION section is not the layout seen in the samples (no CIOInfo header), so it was not read."; return; }
        int ver = U16(io, 0x0D), cnt = U16(io, 0x0F);
        if (ver is not (0x3C or 0x3D or 0x3E or 0x3F)) { f.IoNote = $"The IO CONFIGURATION section has file version 0x{ver:X2}, which no sample has, so it was not read."; return; }
        if (cnt < 1 || cnt > 16) { f.IoNote = $"The IO CONFIGURATION section lists {cnt} slots, outside what was seen, so it was not read."; return; }
        bool full = ver is 0x3E or 0x3F;
        int expect = full ? 0x51 + 34 * (cnt - 1) : ver == 0x3D ? 65 : 63;
        if (!full && cnt != 1) { f.IoNote = $"File version 0x{ver:X2} with {cnt} slots was never seen, so the slots were not read."; return; }
        if (io.Length != expect) { f.IoNote = $"The IO CONFIGURATION section is {io.Length} bytes, not the {expect} the samples of this version have, so it was not read."; return; }
        var slots = new List<IoSlotRead>
        {
            new(0, U16(io, 0x19), U16(io, 0x1F), full ? U16(io, 0x2D) : null, full ? U16(io, 0x2F) : null, null, null),
        };
        for (int k = 1; k < cnt; k++)
        {
            int o = 0x51 + 34 * (k - 1);
            int slot = U16(io, o + 8), code = U16(io, o + 26);
            if (slot != k) { f.IoNote = $"Expansion record {k} says slot {slot}; the samples number them in order, so the slots were not read."; return; }
            ProvenCards.TryGetValue(code, out var c);
            slots.Add(new IoSlotRead(k, U16(io, o + 12), U16(io, o + 18), null, code, c.Catalog, c.Description));
        }
        f.IoSlots = slots;
        if (!full) f.IoNote = $"Slot 0 G_FILE size and card code were not read: this file version (0x{ver:X2}) has no .SLC export to prove them against. Scan sizes were read.";
        else if (slots.Any(s => s.Slot > 0 && s.Catalog is null))
            f.IoNote = "Card codes " + string.Join(", ", slots.Where(s => s.Slot > 0 && s.Catalog is null).Select(s => s.CardCode)) + " were not named in any sample, so those cards are compared by code only.";
    }

    /// <summary>Position of the length byte of "name" as a length-prefixed string, and the one n whose record header fits; null when not exactly one.</summary>
    static (int Name, int N)? FindForceRecord(byte[] d, string name)
    {
        var key = new byte[name.Length + 1]; key[0] = (byte)name.Length; Encoding.ASCII.GetBytes(name, 0, name.Length, key, 1);
        (int, int)? found = null; int hits = 0;
        for (int p = 0; p + key.Length <= d.Length; p++)
        {
            if (!d.AsSpan(p, key.Length).SequenceEqual(key)) continue;
            for (int n = 1; n <= 256; n++)
            {
                int h = p - 6 * n - 11;
                if (h < 0) break;
                if (U16(d, h) == n && d[h + 2] == 1 && d[h + 3] == 0 && d[h + 4] == 0 && d[h + 5] == 0 && d[h + 6] == 0xFF && d[h + 7] == 0xFF) { found = (p, n); hits++; }
            }
        }
        return hits == 1 ? found : null;
    }

    static void ReadForces(byte[]? data, SourceFacts f)
    {
        if (data is null) { f.ForcesNote = "This .RSS has no DATA FILES section."; return; }
        if (f.IoSlots is null) { f.ForcesNote = "The force words of an .RSS belong to slots through the I/O configuration, which was not read, so the force table was not read."; return; }
        var sections = new List<SlcForceSection>();
        foreach (var (io, name) in new[] { ('O', "OUTPUT"), ('I', "INPUT") })
        {
            var rec = FindForceRecord(data, name);
            if (rec is null) { f.ForcesNote = $"The {name} data file's force words were not found in the one layout the samples have, so the force table was not read."; return; }
            var (p, n) = rec.Value;
            int total = f.IoSlots.Sum(s => io == 'O' ? s.ScanOut : s.ScanIn);
            if (n != total) { f.ForcesNote = $"The {name} data file has {n} force words but the I/O configuration has {total} {(io == 'O' ? "output" : "input")} words, so the words were not tied to slots and the force table was not read."; return; }
            int start = p - 3 - 4 * n;
            for (int i = 0; i < n; i++)
                if (U16(data, start + 4 * i) != 0 || U16(data, start + 4 * i + 2) != 0xFFFF)
                { f.ForcesNote = $"The {name} data file holds a force word that is not 0000/FFFF. No sample has a forced value, so how an .RSS stores a force was never proven; the force table was not read."; return; }
            foreach (var s in f.IoSlots)
            {
                int words = io == 'O' ? s.ScanOut : s.ScanIn;
                if (words == 0) continue;
                sections.Add(new SlcForceSection(io + ":" + s.Slot.ToString("00"), io, s.Slot, Enumerable.Range(0, words).Select(x => (x, 0, 0xFFFF)).ToList()));
            }
        }
        f.Forces = sections;   // every slot of the I/O configuration is covered (ForcesCovered stays null)
        f.ForcesNote = "Every force word in the file is 0000/FFFF (nothing forced). No sample holds a forced value, so a forced value would not be read.";
    }
}
