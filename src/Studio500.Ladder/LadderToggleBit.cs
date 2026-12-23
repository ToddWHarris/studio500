// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Toggle Bit from the ladder operand right-click menu (23 Dec 2026). Same effect as the data file Toggle Bit
// (RSLogix help 210708): flips one bit of the data table, never the force table.

namespace Studio500.Ladder;

public static class LadderToggleBit
{
    public const string MenuText = "Toggle Bit";

    /// <summary>The operand when <paramref name="addr"/> is a direct bit address that Toggle Bit can act on
    /// (B3:19/2, I:0/3, O:2/9, N7:0/3, S:1/5, T4:0/DN, C5:0/DN, R6:0/DN). Null for word operands, immediates,
    /// indirect or indexed addresses, and anything that does not parse.</summary>
    public static Operand? BitOperand(string? addr)
    {
        if (string.IsNullOrWhiteSpace(addr)) return null;
        Operand op;
        try { op = SlcFormat.ParseOperand(addr.Trim()); } catch (FormatException) { return null; }
        if (!op.IsAddress || op.IsIndirect || op.HashPrefix || op.BitPtr is not null) return null;
        if (op.Bit is not int b || b < 0 || b > 15) return null;
        if (op.FileType is 'I' or 'O') return op;
        if (op.FileType is 'B' or 'N' or 'S' or 'A') return op;
        if (op.FileType is 'T' or 'C' or 'R' && op.Word == 0
            && FileTypes.BitNames.TryGetValue(op.FileType, out var names) && names.ContainsKey(b)) return op;
        return null;
    }

    public static bool IsBitAddress(string? addr) => BitOperand(addr) is not null;

    /// <summary>True for an input or output bit (the help 210708 Important warning applies online, except on the local emulator).</summary>
    public static bool IsIo(Operand op) => op.FileType is 'I' or 'O';

    /// <summary>Where the bit lives: the word list, the word index in it, and the bit number.</summary>
    static (List<int> Words, int Index, int Bit)? Locate(LadderProgram p, Operand op)
    {
        int bit = op.Bit!.Value;
        if (op.FileType is 'I' or 'O')
        {
            int slot = op.Element;
            var img = p.GetIoImage(op.FileType, slot);
            if (img is null) return null;
            int w = op.Word + bit / 16;
            return w < img.Count ? (img, w, bit % 16) : null;
        }
        if (!p.Data.TryGetValue(op.DataKey, out var f)) return null;
        int per = Math.Max(1, f.WordsPerElement);
        int idx = op.FileType is 'T' or 'C' or 'R' ? op.Element * per : op.Element;
        return idx < f.Words.Count ? (f.Words, idx, bit) : null;
    }

    /// <summary>The bit as stored in the project data table; null when the address is not in the project.</summary>
    public static bool? ProjectBit(LadderProgram p, Operand op)
        => Locate(p, op) is { } l ? ((l.Words[l.Index] >> l.Bit) & 1) == 1 : null;

    /// <summary>The bit as the data file window would show it: online the live PLC word when it was read, else the project.
    /// Expansion I/O slots (I:n, O:n, n &gt; 0) are not in the live table, so their project image is used.</summary>
    public static bool? CurrentBit(LadderProgram p, LiveTable? live, Operand op)
    {
        bool expansion = op.FileType is 'I' or 'O' && op.Element != 0;
        if (live is { Online: true } && !expansion)
        {
            int per = op.FileType is 'T' or 'C' or 'R' ? FileTypes.WordsOf(op.FileType.ToString()) : 1;
            int idx = op.FileType is 'I' or 'O' ? op.Word : op.FileType is 'T' or 'C' or 'R' ? op.Element * per : op.Element;
            if (live.GetWord(op.DataKey, idx) is int w) return ((w >> op.Bit!.Value) & 1) == 1;
        }
        return ProjectBit(p, op);
    }

    /// <summary>Offline: flip the bit in the project data table. Returns the new value ("0" or "1"), or null with
    /// <paramref name="error"/> set when the address is not in the project.</summary>
    public static string? FlipOffline(LadderProgram p, Operand op, out string? error)
    {
        error = null;
        if (Locate(p, op) is not { } l) { error = op.Text() + " is not in the project data table."; return null; }
        bool now = ((l.Words[l.Index] >> l.Bit) & 1) == 1;
        if (now) l.Words[l.Index] &= ~(1 << l.Bit); else l.Words[l.Index] |= 1 << l.Bit;
        l.Words[l.Index] &= 0xFFFF;
        return now ? "0" : "1";
    }

}
