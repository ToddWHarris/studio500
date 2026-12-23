// Copyright (c) Bartlow Enterprises. All rights reserved.
// SYS 0 directory parse for MicroLogix 1100 (type 0x02) and MicroLogix 1400
// (type 0x03). The 1400 layout and file-number map come from the 2 Dec 2026
// live upload of the bench PLC (run-1): 10-byte entries start at +0x66 as
// lead, type, size u16, addr u16, tail 4. File numbers follow the 1100
// PlcImageBackup assignment for types that accepted 0xA2 on that unit.
// File numbers for the second 0x47 (file 2), 0x4D (file 3), 0xED (file 1) and
// 0xEE (file 2) come from the cap1 RSLogix 500 download (2 Dec 2026). Types
// still without a captured file number are returned with File = -1 and a SkipReason.
namespace Studio500.Core.Plc;

public sealed record Sys0DirEntry(
    int Type, int File, int Size, int Addr, int Lead, string Tail, int Offset, string Name, string? SkipReason);

public static class Sys0Directory
{
    public const int Type1100 = 0x02;
    public const int Type1400 = 0x03;
    /// <summary>Byte offset of the first 10-byte directory entry on a 1400 SYS 0 (type byte at +0x67). Live capture 2 Dec 2026.</summary>
    public const int EntryStart1400 = 0x66;

    public static readonly Dictionary<int, int> FunctionFileMap = new()
    {
        [0xA1] = 0, [0xA2] = 1, [0xE0] = 0, [0xE1] = 1,
        [0xE9] = 2, [0xE2] = 3, [0xE3] = 4, [0xEC] = 5,
        [0xED] = 1, [0xEE] = 2,
    };
    public static readonly Dictionary<int, int> OtherFileMap = new()
    {
        [0x47] = 0, [0x49] = 1, [0x60] = 0, [0x69] = 1,
        [0x61] = 2, [0x6C] = 3, [0x4A] = 0, [0x48] = 0, [0x4D] = 3,
    };

    /// <summary>True when SYS 0 has a type 0x03 entry at +0x67 (1400). A 1100 SYS 0 has type 0x24 there.</summary>
    public static bool Is1400(ReadOnlySpan<byte> sys0)
        => sys0.Length >= EntryStart1400 + 10
           && sys0[EntryStart1400 + 1] == Type1400
           && SizeAt(sys0, EntryStart1400 + 2) is int z and >= 0x70 and <= 0x2000
           && z <= sys0.Length;

    static int SizeAt(ReadOnlySpan<byte> s, int off) => s[off] | (s[off + 1] << 8);

    public static string TypeName(int typ) => typ switch
    {
        Type1100 or Type1400 => "sys",
        0x22 => "lad",
        0x24 => "type24",
        0x82 => "O", 0x83 => "I", 0x84 => "S", 0x85 => "B",
        0x86 => "T", 0x87 => "C", 0x88 => "R", 0x89 => "N", 0x8A => "F", 0x8D => "ST",
        0x47 => "t47", 0x49 => "t49", 0x4D => "t4d",
        0x60 => "t60", 0x61 => "t61", 0x69 => "t69", 0x6C => "t6c",
        0x4A => "t4a", 0xA1 => "tA1", 0xA2 => "tA2",
        _ => "t" + typ.ToString("x2"),
    };

    /// <summary>Parse a 1400 SYS 0. Callers must pass a buffer that Is1400 accepts.</summary>
    public static List<Sys0DirEntry> Parse1400(ReadOnlySpan<byte> sys0)
    {
        if (!Is1400(sys0)) throw new InvalidDataException("not a 1400 SYS 0 directory (no type 0x03 entry at +0x67)");
        int self = SizeAt(sys0, EntryStart1400 + 2);
        var list = new List<Sys0DirEntry>();
        int ladN = 2, dataN = 0;
        var used = new HashSet<(int Type, int File)>();
        var end = Math.Min(sys0.Length, self);
        for (int off = EntryStart1400; off + 10 <= end; off += 10)
        {
            int lead = sys0[off];
            int typ = sys0[off + 1];
            int size = SizeAt(sys0, off + 2);
            int addr = SizeAt(sys0, off + 4);
            string tail = Convert.ToHexString(sys0.Slice(off + 6, 4).ToArray()).ToLowerInvariant();
            // ml1400-upload-20261205: a type 0x21 entry (size 0) is an unused program file that still takes its file number.
            // Proven by a station: its .RSS COMPILER directory has 0x22 x12, then 0x21, then 0x22 x5, and RSLogix's .SLC
            // export of the same project lists LADDER 2-13 and 15-19 (no 14), with every rung matching by file number.
            if (typ == 0x21 && size == 0)
            {
                list.Add(new Sys0DirEntry(typ, -1, size, addr, lead, tail, off, "unused" + ladN, "unused program file " + ladN + " (type 0x21, size 0)"));
                ladN++;
                continue;
            }
            var (file, name, skip) = Assign(typ, size, ref ladN, ref dataN, used);
            list.Add(new Sys0DirEntry(typ, file, size, addr, lead, tail, off, name, skip));
        }
        return list;
    }

    /// <summary>1100 parse used by PlcImageBackup: 10-byte entries from +0x5D as typ, size, ... (lead is the previous byte).</summary>
    public static List<Sys0DirEntry> Parse1100BackupStyle(ReadOnlySpan<byte> sys0)
    {
        var list = new List<Sys0DirEntry>();
        int ladN = 2, dataN = 0;
        var used = new HashSet<(int Type, int File)>();
        for (int off = 0x5D; off + 5 <= sys0.Length; off += 10)
        {
            int typ = sys0[off];
            int size = SizeAt(sys0, off + 1);
            int addr = off + 3 < sys0.Length ? SizeAt(sys0, off + 3) : 0;
            int lead = off > 0 ? sys0[off - 1] : 0;
            string tail = off + 9 < sys0.Length
                ? Convert.ToHexString(sys0.Slice(off + 5, Math.Min(4, sys0.Length - (off + 5))).ToArray()).ToLowerInvariant()
                : "";
            var (file, name, skip) = Assign(typ, size, ref ladN, ref dataN, used);
            list.Add(new Sys0DirEntry(typ, file, size, addr, lead, tail, off, name, skip));
        }
        return list;
    }

    static (int File, string Name, string? Skip) Assign(int typ, int size, ref int ladN, ref int dataN, HashSet<(int Type, int File)> used)
    {
        int file;
        string name;
        if (typ is Type1100 or Type1400) { file = 0; name = "sys0"; }
        else if (typ == 0x24) { file = 0; name = "type24"; }
        else if (typ == 0x22) { file = ladN; name = "lad" + ladN; ladN++; }
        else if (typ is >= 0x81 and <= 0x91)
        {
            file = dataN;
            name = typ == 0x81 ? "empty" : TypeName(typ);
            dataN++;
        }
        else if (FunctionFileMap.TryGetValue(typ, out int fn)) { file = fn; name = TypeName(typ); }
        else if (OtherFileMap.TryGetValue(typ, out int ofn)) { file = ofn; name = TypeName(typ); }
        else
        {
            name = TypeName(typ);
            return (-1, name, "no proven PCCC file number for type 0x" + typ.ToString("X2") + " in the 2 Dec 2026 run-1 upload or the 1100 backup map");
        }
        if (size > 0 && !used.Add((typ, file)))
        {
            // cap1: the second type 0x47 is file 2 (run-1 file 1 returned STS 0x10).
            if (typ == 0x47 && file == 0)
            {
                file = 2;
                name = TypeName(typ);
                if (!used.Add((typ, file)))
                    return (-1, name, "duplicate type 0x47 file 2 has no third proven PCCC file number");
                return (file, name, null);
            }
            return (-1, name, "duplicate type 0x" + typ.ToString("X2") + " file " + file + " has no second proven PCCC file number");
        }
        return (file, name, null);
    }
}
