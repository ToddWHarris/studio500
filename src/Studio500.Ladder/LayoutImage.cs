// Copyright (c) Bartlow Enterprises. All rights reserved.
// Layout changes for a download image (opt-in allowLayoutChanges): add a ladder file, add a data file, grow or shrink a
// data table. Added 2026-11-23 ~10:05 AM ET, additive. OFFLINE ONLY: builds bytes, sends nothing.
//
// Ground truth (RSLogix 500 12.00 offline saves, checksum/seedtest/RESULTS.md; compiled streams extracted to
// checksum/rss-images/rss-r4-lad4 and rss-r4-n9):
// - R4_LAD4.RSS: an empty LAD 4 (END rung only) is a new entry appended to SYS 0 directory section 1 (program files;
//   entry index = file number). SYS 0 grows 412 -> 422 B, section 1 count 4 -> 5, every later section pointer +10.
// - R4_N10.RSS (N9, 1 element): the empty section-4 slot 9 (type 0x81, size 0, addr 0) becomes type 0x89, size 2.
//   SYS 0 length unchanged.
// - Memory after SYS 0 is packed in the base image's address order (data section 4, section 5 A1/A2, a 20-byte gap,
//   sections 2 and 3, then the ladder files). A new file goes right after the file of the same section with the next
//   lower index. Files below SYS 0 (0x24, S2, E*) keep their addresses.
// - Ladder bytes hold absolute data-table addresses, so every ladder file is re-encoded with the new address map
//   (rung CRCs and LAD tails change even when the logic does not).
// - Type 0x24 words (all samples r0..r4, LAD4, N9): w3 = CRC-16/ARC word-swapped over the 8 SYS 0 section counts
//   (0x2C..0x3B) from a seed (0 for BENCH_R0; 0xE223 for ML1100.RSS, so seed-from-base like 0x2A); w4 = end of the last
//   section-5 file; w6 = w12 = first address after SYS 0; w7 = address of the last non-empty section-4 file;
//   w8 = image end; w10 = 0x2E00 - end; w13 = w4 - 2. Other words are copied.
// - Program checksum 0x2A: seed from the base (proven constant for BENCH_R0 across SYS 0 length and file-count changes).
// R4_NEWSLOT.RSS (N13, 1 element): appending the next section-4 slot past the 13 slots is proven (capture 20261123-rslogix-download-newslot).
// R4_N7GROW.RSS (N7 1 -> 5 elements): resizing a data table above SYS 0 is proven (capture 20261123-rslogix-download-n7grow).
// NOT proven (refused): removing a file, filling an empty program slot (type 0x20), appending more than the next data slot past the
// section-4 count, resizing a file below SYS 0 (S2), and a section going from 0 entries to some.
using System.Buffers.Binary;

namespace Studio500.Ladder;

public static class Sys0Layout
{
    public sealed class Entry
    {
        public int Section, Index, Lead, Type, Size, Addr;
        public byte[] Tail = new byte[4];
        public bool IsNew;
        public Entry Clone() => new() { Section = Section, Index = Index, Lead = Lead, Type = Type, Size = Size, Addr = Addr, Tail = (byte[])Tail.Clone(), IsNew = IsNew };
        public override string ToString() => $"sec {Section} #{Index} type 0x{Type:X2} {Size} B @0x{Addr:X4}";
    }

    public static int[] Counts(byte[] sys0) => Enumerable.Range(0, 8).Select(k => (int)BinaryPrimitives.ReadUInt16LittleEndian(sys0.AsSpan(0x2C + 2 * k))).ToArray();

    public static List<Entry> Parse(byte[] sys0)
    {
        var o = new List<Entry>();
        var c = Counts(sys0);
        for (int sec = 0; sec < 8; sec++)
        {
            if (c[sec] == 0) continue;
            int off = (int)(BinaryPrimitives.ReadUInt32LittleEndian(sys0.AsSpan(0x3C + 4 * sec)) - BinaryCodec.Sys0Base);
            for (int i = 0; i < c[sec]; i++)
            {
                var e = sys0.AsSpan(off + 10 * i, 10);
                o.Add(new Entry { Section = sec, Index = i, Lead = e[0], Type = e[1], Size = BinaryPrimitives.ReadUInt16LittleEndian(e[2..]),
                                  Addr = BinaryPrimitives.ReadUInt16LittleEndian(e[4..]), Tail = e[6..10].ToArray() });
            }
        }
        return o;
    }

    static int W(byte[] b, int word) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(2 * word));
    static void SetW(byte[] b, int word, int v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2 * word), (ushort)(v & 0xFFFF));

    /// <summary>Seed for 0x24 word 3 (CRC over the section counts), derived like the program-checksum seed.</summary>
    public static int CountsSeed(byte[] sys0, byte[] t24)
    {
        var counts = sys0.AsSpan(0x2C, 16);
        int k = Sys0Image.ArcWordSwapped(counts, 0) ^ W(t24, 3);
        int c = k;
        for (int bit = 0; bit < 16 * 8; bit++) c = (c & 0x8000) != 0 ? (((c ^ 0xA001) << 1) | 1) & 0xFFFF : (c << 1) & 0xFFFF;
        return c;
    }

    /// <summary>The 0x24 words this module rewrites, computed from a SYS 0 directory (expected values).</summary>
    public static Dictionary<int, int> Expected24(byte[] sys0, int countsSeed)
    {
        var ents = Parse(sys0).Where(e => e.Size > 0).ToList();
        int dataStart = BinaryCodec.Sys0Base + sys0.Length;
        int end = ents.Max(e => e.Addr + e.Size);
        var s5 = ents.Where(e => e.Section == 5).OrderBy(e => e.Index).LastOrDefault();
        var s4 = ents.Where(e => e.Section == 4).OrderBy(e => e.Index).LastOrDefault();
        var d = new Dictionary<int, int>
        {
            [3] = Sys0Image.ArcWordSwapped(sys0.AsSpan(0x2C, 16), countsSeed), [6] = dataStart, [12] = dataStart,
            [8] = end, [10] = (0x2E00 - end) & 0xFFFF,
        };
        if (s5 is not null) { d[4] = s5.Addr + s5.Size; d[13] = s5.Addr + s5.Size - 2; }
        if (s4 is not null) d[7] = s4.Addr;
        return d;
    }

    /// <summary>Problems with a base image for layout changes (empty = it obeys every rule above).</summary>
    public static List<string> CheckBase(byte[] sys0, byte[] t24)
    {
        var p = new List<string>();
        int seed = CountsSeed(sys0, t24);
        foreach (var (w, v) in Expected24(sys0, seed))
            if (W(t24, w) != v) p.Add($"0x24 word {w} = 0x{W(t24, w):X4}, rule gives 0x{v:X4}");
        var ents = Parse(sys0);
        int dataStart = BinaryCodec.Sys0Base + sys0.Length;
        var after = ents.Where(e => e.Size > 0 && e.Addr >= dataStart).OrderBy(e => e.Addr).ToList();
        if (after.Count == 0 || after[0].Addr != dataStart) p.Add("the first file after SYS 0 does not start right after SYS 0");
        foreach (var e in ents.Where(e => e.Size > 0 && e.Addr < dataStart && e.Type != 0x02))
            if (e.Addr + e.Size > BinaryCodec.Sys0Base) p.Add($"{e} overlaps SYS 0");
        // Order rule: data (4), 5, 2, 3, ladder (1) - LAD files last.
        var secOrder = after.Select(e => e.Section).ToList();
        int[] want = { 4, 5, 2, 3, 1 };
        var collapsed = secOrder.Where((s, i) => i == 0 || s != secOrder[i - 1]).ToList();
        if (!collapsed.SequenceEqual(want)) p.Add($"after-SYS 0 section order {string.Join(",", collapsed)} is not the observed 4,5,2,3,1");
        for (int i = 1; i < after.Count; i++)
        {
            int gap = after[i].Addr - (after[i - 1].Addr + after[i - 1].Size);
            if (gap < 0) p.Add($"{after[i]} overlaps {after[i - 1]}");
            else if (gap != 0 && !(after[i - 1].Section == 5 && after[i].Section == 2)) p.Add($"unexpected {gap}-byte gap before {after[i]}");
        }
        return p;
    }

    /// <summary>
    /// Lay out a new directory. <paramref name="entries"/> is the edited entry list (sizes set; new entries flagged IsNew,
    /// addresses of new/after-SYS 0 entries recomputed here). Returns the new SYS 0 (without tails/checksum) and sets Addr.
    /// </summary>
    public static byte[] Layout(byte[] baseSys0, List<Entry> baseEntries, List<Entry> entries)
    {
        int newLen = 0x5C + 10 * entries.Count;
        int baseStart = BinaryCodec.Sys0Base + baseSys0.Length, start = BinaryCodec.Sys0Base + newLen;
        // Base memory order after SYS 0, with the gap before each file.
        var baseAfter = baseEntries.Where(e => e.Size > 0 && e.Addr >= baseStart).OrderBy(e => e.Addr).ToList();
        var order = new List<(Entry E, int Gap)>();
        int prevEnd = baseStart;
        foreach (var b in baseAfter)
        {
            var n = entries.First(x => x.Section == b.Section && x.Index == b.Index && !x.IsNew);
            order.Add((n, b.Addr - prevEnd)); prevEnd = b.Addr + b.Size;
        }
        // A base file that becomes empty is not supported; new files go after the same-section file with the next lower index.
        foreach (var n in entries.Where(x => x.IsNew).OrderBy(x => x.Section).ThenBy(x => x.Index))
        {
            int at = -1;
            for (int i = 0; i < order.Count; i++) if (order[i].E.Section == n.Section && order[i].E.Index < n.Index) at = i;
            if (at < 0) throw new NotObservedException($"no file of section {n.Section} below index {n.Index} to place {n} after");
            order.Insert(at + 1, (n, 0));
        }
        int pos = start;
        foreach (var (e, gap) in order) { pos += gap; e.Addr = pos; pos += e.Size; }
        foreach (var e in entries.Where(e => e.Size == 0)) e.Addr = 0;
        var s = new byte[newLen];
        baseSys0.AsSpan(0, 0x5C).CopyTo(s);
        var c = new int[8];
        foreach (var e in entries) c[e.Section]++;
        var bc = Counts(baseSys0);
        int k = 0;
        for (int sec = 0; sec < 8; sec++)
        {
            if ((bc[sec] == 0) != (c[sec] == 0)) throw new NotObservedException($"SYS 0 section {sec} goes from {bc[sec]} to {c[sec]} entries");
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x2C + 2 * sec), (ushort)c[sec]);
            if (c[sec] > 0) BinaryPrimitives.WriteUInt32LittleEndian(s.AsSpan(0x3C + 4 * sec), (uint)(BinaryCodec.Sys0Base + 0x5C + 10 * k));
            k += c[sec];
        }
        int o = 0x5C;
        foreach (var e in entries.OrderBy(e => e.Section).ThenBy(e => e.Index))
        {
            if (e.Type == 0x02) { e.Size = newLen; e.Addr = BinaryCodec.Sys0Base; }
            s[o] = (byte)e.Lead; s[o + 1] = (byte)e.Type;
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(o + 2), (ushort)e.Size);
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(o + 4), (ushort)e.Addr);
            e.Tail.CopyTo(s, o + 6);
            o += 10;
        }
        return s;
    }

    /// <summary>Finish: LAD tails, 0x24 words and tail, program checksum (seeds from the base).</summary>
    public static (byte[] Sys0, byte[] T24, int Checksum) Finish(byte[] baseSys0, byte[] baseT24, byte[] sys0, IReadOnlyDictionary<int, byte[]> ladders)
    {
        var s = (byte[])sys0.Clone(); var t = (byte[])baseT24.Clone();
        int seed = Sys0Image.DeriveSeed(baseSys0), cseed = CountsSeed(baseSys0, baseT24);
        var offs = Sys0Image.EntryOffsets(s);
        foreach (var (off, e) in offs.Where(x => x.Entry.Type == 0x22 && x.Entry.Size > 0))
        {
            s[off + 6] = 0; s[off + 7] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(off + 8), (ushort)Sys0Image.LadderTail(ladders[e.File]));
        }
        foreach (var (w, v) in Expected24(s, cseed)) SetW(t, w, v);
        var (o24, _) = offs.First(x => x.Entry.Type == 0x24);
        s[o24 + 6] = 0; s[o24 + 7] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(o24 + 8), (ushort)Sys0Image.ArcWordSwapped(t));
        int ck = Sys0Image.ProgramChecksum(s, seed);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(Sys0Image.ChecksumOffset), (ushort)ck);
        return (s, t, ck);
    }
}
