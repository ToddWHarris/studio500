// Copyright (c) Bartlow Enterprises. All rights reserved.
// SYS 0 directory tails, type 0x24 end-of-image words, and the program checksum (SYS 0 0x2A), rebuilt offline.
// Added 2026-11-23 (additive; nothing existing changed shape).
//
// Evidence (offline, bench/checksum, test_checksum.py and Studio500.Ladder.Verify section 11):
// - LAD (type 0x22) tail word = CRC-16/ARC, word-swapped, over the concatenated 6-byte rung headers of the file
//   (00 06, rung CRC, length). Matches all 8 distinct ladder files in the r0, r1-autosave, r2, r3, r4 compiled RSS
//   images, both PLC uploads (r0, r4) and ML1100.RSS.
// - Type 0x24 tail = CRC-16/ARC, word-swapped, over the 64-byte file (already in pccc-decode.md); 0x24 word 8 (byte 16)
//   is the end address of the image (last file end) and word 10 (byte 20) is (0x2E00 - end) mod 0x10000 (empirical, all
//   samples; meaning unknown).
// - Program checksum (SYS 0 0x2A) = CRC-16/ARC, word-swapped, over the whole SYS 0 with 0x2A zeroed, with a register
//   seed that is 0x04EC for every BENCH_R0 revision (r0 0x0CD8, r1-autosave 0x5931, r2 0x55DB, r3 0x6F8D, r4 0xBAD3)
//   and 0x3D3F for ML1100.RSS (another project). The seed's origin is NOT known (HYPOTHESIS: it is the CRC register
//   after some project/processor-constant data processed before SYS 0). It did not change across ladder edits,
//   data-table resizes, address moves or channel-config edits, so the builder derives it from the base SYS 0 and its
//   stored checksum and reuses it for the new SYS 0.
using System.Buffers.Binary;

namespace Studio500.Ladder;

public static class Sys0Image
{
    public const int ChecksumOffset = 0x2A;
    /// <summary>Seed observed for the BENCH_R0 project family (all five revisions).</summary>
    public const int BenchSeed = 0x04EC;

    static byte[] WordSwap(ReadOnlySpan<byte> d)
    {
        var s = new byte[d.Length + (d.Length & 1)];
        d.CopyTo(s);
        for (int i = 0; i < s.Length; i += 2) (s[i], s[i + 1]) = (s[i + 1], s[i]);
        return s;
    }

    /// <summary>CRC-16/ARC (reflected 0x8005 = 0xA001, no xorout) over word-swapped bytes, from register <paramref name="seed"/>.</summary>
    public static int ArcWordSwapped(ReadOnlySpan<byte> data, int seed = 0)
    {
        int crc = seed & 0xFFFF;
        foreach (var b in WordSwap(data))
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
        }
        return crc;
    }

    /// <summary>SYS 0 directory tail word for a type 0x22 ladder file.</summary>
    public static int LadderTail(ReadOnlySpan<byte> lad)
    {
        var hdrs = new List<byte>();
        int i = 0;
        while (i < lad.Length)
        {
            if (i + 6 > lad.Length) throw new FormatException("ladder file ends inside a rung header");
            int n = BinaryPrimitives.ReadUInt16LittleEndian(lad[(i + 4)..]);
            if (n < 6 || i + n > lad.Length) throw new FormatException($"bad rung length {n} at byte {i}");
            hdrs.AddRange(lad.Slice(i, 6).ToArray());
            i += n;
        }
        return ArcWordSwapped(hdrs.ToArray());
    }

    /// <summary>Program checksum over SYS 0 (0x2A treated as zero) from <paramref name="seed"/>.</summary>
    public static int ProgramChecksum(ReadOnlySpan<byte> sys0, int seed)
    {
        var b = sys0.ToArray(); b[ChecksumOffset] = 0; b[ChecksumOffset + 1] = 0;
        return ArcWordSwapped(b, seed);
    }

    /// <summary>The seed that makes <see cref="ProgramChecksum"/> of <paramref name="sys0"/> equal its stored 0x2A word
    /// (unique: the zero-input register step is invertible).</summary>
    public static int DeriveSeed(ReadOnlySpan<byte> sys0)
    {
        int stored = BinaryPrimitives.ReadUInt16LittleEndian(sys0[ChecksumOffset..]);
        int k = ProgramChecksum(sys0, 0) ^ stored;           // = seed advanced over len*8 zero bits
        int c = k;
        for (int bit = 0; bit < (sys0.Length + (sys0.Length & 1)) * 8; bit++)
            c = (c & 0x8000) != 0 ? (((c ^ 0xA001) << 1) | 1) & 0xFFFF : (c << 1) & 0xFFFF;
        return c;
    }

    /// <summary>Byte offset in SYS 0 of each directory entry (same walk as BinaryCodec.ParseDirectory).</summary>
    public static List<(int Offset, DirectoryEntry Entry)> EntryOffsets(byte[] sys0)
    {
        var o = new List<(int, DirectoryEntry)>();
        var all = BinaryCodec.ParseDirectory(sys0);
        int k = 0;
        for (int sec = 0; sec < 8; sec++)
        {
            int n = BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x2C + 2 * sec));
            long p = BinaryPrimitives.ReadUInt32LittleEndian(sys0.AsSpan(0x3C + 4 * sec));
            if (n == 0) continue;
            int off = (int)(p - BinaryCodec.Sys0Base);
            for (int i = 0; i < n; i++) o.Add((off + 10 * i, all[k++]));
        }
        return o;
    }

    static int Tail2(DirectoryEntry e) => Convert.ToInt32(e.Tail[6..8] + e.Tail[4..6], 16);

    /// <summary>Checks that <paramref name="sys0"/>/<paramref name="t24"/>/ladder files obey every rule above.
    /// Returns the problems (empty = consistent).</summary>
    public static List<string> CheckConsistent(byte[] sys0, byte[] t24, IReadOnlyDictionary<int, byte[]> ladders)
    {
        var p = new List<string>();
        var ents = EntryOffsets(sys0);
        int seed = DeriveSeed(sys0);
        if (seed != BenchSeed) p.Add($"program checksum seed 0x{seed:X4} is not the BENCH_R0 seed 0x{BenchSeed:X4} (seed origin unknown; only BENCH_R0 is proven)");
        foreach (var (off, e) in ents.Where(x => x.Entry.Type == 0x22 && x.Entry.Size > 0))
        {
            if (!ladders.TryGetValue(e.File, out var lad)) { p.Add($"no ladder bytes for LAD {e.File}"); continue; }
            if (lad.Length != e.Size) p.Add($"LAD {e.File} is {lad.Length} B, SYS 0 says {e.Size}");
            else if (LadderTail(lad) != Tail2(e)) p.Add($"LAD {e.File} tail 0x{Tail2(e):X4} != rung-header CRC 0x{LadderTail(lad):X4}");
        }
        var e24 = ents.FirstOrDefault(x => x.Entry.Type == 0x24).Entry;
        if (e24 is null || t24.Length != 64) p.Add("no 64-byte type 0x24 entry");
        else
        {
            if (ArcWordSwapped(t24) != Tail2(e24)) p.Add($"type 0x24 tail 0x{Tail2(e24):X4} != CRC 0x{ArcWordSwapped(t24):X4}");
            int end = ents.Where(x => x.Entry.Size > 0).Max(x => x.Entry.Addr + x.Entry.Size);
            if (BinaryPrimitives.ReadUInt16LittleEndian(t24.AsSpan(16)) != end) p.Add($"0x24 word 8 is not the image end 0x{end:X4}");
            if (BinaryPrimitives.ReadUInt16LittleEndian(t24.AsSpan(20)) != ((0x2E00 - end) & 0xFFFF)) p.Add("0x24 word 10 is not 0x2E00 - end");
        }
        // Layout rule needed to move files: the ladder files are the last files in memory, back to back in file order.
        var used = ents.Where(x => x.Entry.Size > 0).Select(x => x.Entry).OrderBy(x => x.Addr).ToList();
        var lads = ents.Where(x => x.Entry.Type == 0x22 && x.Entry.Size > 0).Select(x => x.Entry).OrderBy(x => x.File).ToList();
        if (lads.Count == 0 || !used.Skip(used.Count - lads.Count).Select(x => x.File).SequenceEqual(lads.Select(x => x.File)) ||
            used.Skip(used.Count - lads.Count).Any(x => x.Type != 0x22))
            p.Add("ladder files are not the last files in memory in file order (layout not proven)");
        for (int i = 1; i < lads.Count; i++)
            if (lads[i].Addr != lads[i - 1].Addr + lads[i - 1].Size) p.Add($"LAD {lads[i].File} does not follow LAD {lads[i - 1].File} directly");
        return p;
    }

    /// <summary>Rebuild SYS 0 and type 0x24 for new ladder bytes (same files, any sizes). The base must pass
    /// <see cref="CheckConsistent"/>. Returns (sys0, t24, checksum, seed).</summary>
    public static (byte[] Sys0, byte[] T24, int Checksum, int Seed) Rebuild(byte[] baseSys0, byte[] baseT24, IReadOnlyDictionary<int, byte[]> newLadders)
    {
        var s = (byte[])baseSys0.Clone(); var t = (byte[])baseT24.Clone();
        int seed = DeriveSeed(baseSys0);
        var ents = EntryOffsets(s);
        var lads = ents.Where(x => x.Entry.Type == 0x22 && x.Entry.Size > 0).OrderBy(x => x.Entry.File).ToList();
        int addr = lads[0].Entry.Addr;
        foreach (var (off, e) in lads)
        {
            var b = newLadders[e.File];
            if (b.Length % 2 != 0) throw new FormatException($"LAD {e.File} has odd length {b.Length}");
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(off + 2), (ushort)b.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(off + 4), (ushort)addr);
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(off + 8), (ushort)LadderTail(b));
            addr += b.Length;
        }
        BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(16), (ushort)addr);
        BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(20), (ushort)((0x2E00 - addr) & 0xFFFF));
        var (o24, _) = ents.First(x => x.Entry.Type == 0x24);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(o24 + 8), (ushort)ArcWordSwapped(t));
        int ck = ProgramChecksum(s, seed);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(ChecksumOffset), (ushort)ck);
        return (s, t, ck, seed);
    }
}
