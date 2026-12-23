// Copyright (c) Bartlow Enterprises. All rights reserved.
// 1766 / MicroLogix 1400 SYS 0 (type 0x03) directory tails, type 0x24 end-of-image words,
// and program checksum (SYS 0 +0x34), rebuilt offline.
//
// Evidence (offline, verified against rss-0904.RSS / compiler.bin / live3.pcapng and
// the 4 Dec 2026 bench .251 cap2 as-found upload):
// - Directory entries start at SYS 0 +0x66 (10 bytes each; Sys0Directory.Parse1400).
// - LAD (type 0x22) tail word = Sys0Image.LadderTail (CRC-16/ARC word-swapped over 6-byte rung headers).
// - Type 0x24 tail word = Sys0Image.ArcWordSwapped(t24).
// - Type 0x24 u32 LE at byte 16 = image end (max addr + size); u32 LE at byte 20 = 0x00030600 - end.
// - Program checksum (SYS 0 +0x34, u16 LE) = ArcWordSwapped over SYS 0 with +0x34 zeroed, from a project seed.
//   Observed seeds: 0x3770 (rss-0904.RSS / ST_IND26, stored 0x8467), 0x1EEE (cap2 as-found .251, stored 0x8595).
//   Seed origin from scratch is unsolved; DeriveSeed extracts it from the base SYS 0 and reuses it on rebuild.
using System.Buffers.Binary;
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public static class Sys0Image1766
{
    public const int ChecksumOffset = 0x34;
    /// <summary>Empirical 32-bit memory ceiling in type 0x24: u32@16 (end) + u32@20 (remaining) = 0x00030600.</summary>
    public const uint MemoryCeiling = 0x00030600u;

    /// <summary>Program checksum over a 1400 SYS 0 (+0x34 treated as zero) from <paramref name="seed"/>.</summary>
    public static int ProgramChecksum(ReadOnlySpan<byte> sys0, int seed)
    {
        if (sys0.Length < ChecksumOffset + 2) throw new FormatException("1400 SYS 0 shorter than checksum offset 0x34");
        var b = sys0.ToArray();
        b[ChecksumOffset] = 0;
        b[ChecksumOffset + 1] = 0;
        return Sys0Image.ArcWordSwapped(b, seed);
    }

    /// <summary>Derive the unique CRC-16/ARC register seed that produces the stored +0x34 checksum of <paramref name="sys0"/>.</summary>
    public static int DeriveSeed(ReadOnlySpan<byte> sys0)
    {
        if (sys0.Length < ChecksumOffset + 2) throw new FormatException("1400 SYS 0 shorter than checksum offset 0x34");
        int stored = BinaryPrimitives.ReadUInt16LittleEndian(sys0[ChecksumOffset..]);
        int k = ProgramChecksum(sys0, 0) ^ stored;
        int c = k;
        int bits = (sys0.Length + (sys0.Length & 1)) * 8;
        for (int bit = 0; bit < bits; bit++)
            c = (c & 0x8000) != 0 ? (((c ^ 0xA001) << 1) | 1) & 0xFFFF : (c << 1) & 0xFFFF;
        return c;
    }

    static int TailWord2(Sys0DirEntry e) => Convert.ToInt32(e.Tail[6..8] + e.Tail[4..6], 16);

    /// <summary>Verify that a 1400 SYS 0, type 0x24 file, and ladder files obey every proven 1766 rule.
    /// Returns a list of problems (empty = consistent).</summary>
    public static List<string> CheckConsistent(
        byte[] sys0,
        byte[] t24,
        IReadOnlyDictionary<int, byte[]> ladders,
        int? expectedSeed = null)
    {
        var p = new List<string>();
        if (!Sys0Directory.Is1400(sys0))
        {
            p.Add("SYS 0 is not a 1400 type 0x03 directory");
            return p;
        }
        var ents = Sys0Directory.Parse1400(sys0);
        int seed = DeriveSeed(sys0);
        if (expectedSeed.HasValue && seed != (expectedSeed.Value & 0xFFFF))
            p.Add($"program checksum seed 0x{seed:X4} != expected 0x{expectedSeed.Value & 0xFFFF:X4}");

        foreach (var e in ents.Where(x => x.Type == 0x22 && x.Size > 0))
        {
            if (!ladders.TryGetValue(e.File, out var lad))
            {
                p.Add($"no ladder bytes for LAD {e.File}");
                continue;
            }
            if (lad.Length != e.Size)
                p.Add($"LAD {e.File} is {lad.Length} B, SYS 0 says {e.Size} B");
            else if (Sys0Image.LadderTail(lad) != TailWord2(e))
                p.Add($"LAD {e.File} tail 0x{TailWord2(e):X4} != rung-header CRC 0x{Sys0Image.LadderTail(lad):X4}");
        }

        var e24 = ents.FirstOrDefault(x => x.Type == 0x24);
        if (e24 is null || t24.Length != 64)
        {
            p.Add("no 64-byte type 0x24 entry");
        }
        else
        {
            int crc24 = Sys0Image.ArcWordSwapped(t24);
            if (crc24 != TailWord2(e24))
                p.Add($"type 0x24 tail 0x{TailWord2(e24):X4} != CRC 0x{crc24:X4}");
            uint end = (uint)ents.Where(x => x.Size > 0).Max(x => x.Addr + x.Size);
            uint storedEnd = BinaryPrimitives.ReadUInt32LittleEndian(t24.AsSpan(16));
            uint storedRem = BinaryPrimitives.ReadUInt32LittleEndian(t24.AsSpan(20));
            if (storedEnd != end)
                p.Add($"0x24 u32@16 (0x{storedEnd:X8}) != image end 0x{end:X8}");
            if (storedRem != MemoryCeiling - end)
                p.Add($"0x24 u32@20 (0x{storedRem:X8}) != 0x{MemoryCeiling:X8} - end (0x{MemoryCeiling - end:X8})");
        }

        // Layout invariant needed to rebuild ladder files in place: ladders are the last files in memory, back to back.
        var used = ents.Where(x => x.Size > 0).OrderBy(x => x.Addr).ToList();
        var lads = ents.Where(x => x.Type == 0x22 && x.Size > 0).OrderBy(x => x.File).ToList();
        if (lads.Count == 0
            || !used.Skip(used.Count - lads.Count).Select(x => x.File).SequenceEqual(lads.Select(x => x.File))
            || used.Skip(used.Count - lads.Count).Any(x => x.Type != 0x22))
        {
            p.Add("ladder files are not the last files in memory in file order (layout not proven)");
        }
        for (int i = 1; i < lads.Count; i++)
        {
            if (lads[i].Addr != lads[i - 1].Addr + lads[i - 1].Size)
                p.Add($"LAD {lads[i].File} (0x{lads[i].Addr:X4}) does not follow LAD {lads[i - 1].File} directly");
        }
        return p;
    }

    /// <summary>Rebuild a 1400 SYS 0 and type 0x24 for new ladder bytes (same ladder file numbers, updated sizes/tails).
    /// Returns (sys0, t24, checksum, seed).</summary>
    public static (byte[] Sys0, byte[] T24, int Checksum, int Seed) Rebuild(
        byte[] baseSys0,
        byte[] baseT24,
        IReadOnlyDictionary<int, byte[]> newLadders,
        int? seedOverride = null)
    {
        if (!Sys0Directory.Is1400(baseSys0)) throw new InvalidDataException("base SYS 0 is not a 1400 type 0x03 directory");
        if (baseT24.Length != 64) throw new InvalidDataException($"base type 0x24 must be 64 B (got {baseT24.Length} B)");

        var s = (byte[])baseSys0.Clone();
        var t = (byte[])baseT24.Clone();
        int seed = (seedOverride ?? DeriveSeed(baseSys0)) & 0xFFFF;
        var ents = Sys0Directory.Parse1400(s);
        var lads = ents.Where(x => x.Type == 0x22 && x.Size > 0).OrderBy(x => x.File).ToList();
        if (lads.Count == 0) throw new InvalidDataException("base SYS 0 has no active ladder files");

        int addr = lads[0].Addr;
        foreach (var e in lads)
        {
            if (!newLadders.TryGetValue(e.File, out var b))
                throw new InvalidDataException($"missing new ladder bytes for LAD {e.File}");
            if ((b.Length & 1) != 0)
                throw new FormatException($"LAD {e.File} has odd length {b.Length}");
            if (addr + b.Length > 0xFFFF)
                throw new InvalidDataException($"LAD {e.File} end 0x{addr + b.Length:X} exceeds 16-bit SYS 0 address space");
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(e.Offset + 2), (ushort)b.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(e.Offset + 4), (ushort)addr);
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(e.Offset + 8), (ushort)Sys0Image.LadderTail(b));
            addr += b.Length;
        }

        uint end = (uint)addr;
        if (end > MemoryCeiling)
            throw new InvalidDataException($"image end 0x{end:X8} exceeds 1400 memory ceiling 0x{MemoryCeiling:X8}");
        BinaryPrimitives.WriteUInt32LittleEndian(t.AsSpan(16), end);
        BinaryPrimitives.WriteUInt32LittleEndian(t.AsSpan(20), MemoryCeiling - end);

        var e24 = ents.FirstOrDefault(x => x.Type == 0x24)
            ?? throw new InvalidDataException("base SYS 0 has no type 0x24 entry");
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(e24.Offset + 8), (ushort)Sys0Image.ArcWordSwapped(t));

        int ck = ProgramChecksum(s, seed);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(ChecksumOffset), (ushort)ck);
        return (s, t, ck, seed);
    }
}
