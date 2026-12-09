// Copyright (c) Bartlow Enterprises. All rights reserved.
// I/O force table entry (item 9). RSLogix 500 help: 215217/215220 Force Table dialog ("Double-click a position in this
// grid to install a force (enter a 0 or a 1). Installing forces on inputs or outputs only affects the I/O force table."),
// 199549 Force an I/O bit on or off ("You can enter and enable or disable forces while you are monitoring your file
// offline"), 204756 Remove a force (right-click, Remove Force), 215220 Remove All. Logic: each bit position takes a typed
// character, 1 = Force ON, 0 = Force OFF,. = no force (; the "." to remove is the owner's, RSLogix removes with
// Remove Force / Remove All). Offline, entries change the project's force table (FORCE sections of the .SLC).
// Online, Force On, Force Off, Remove Force and Remove All are sent as captured from RSLogix 500 on the bench
// (24 Nov 2026 frames 813, 1502, 9172; 1 Dec 2026 frames.md frames 12287, 13299, 14276, 20780, 28280, 29995, 30313, 33750).
// Enable and Disable Forces are greyed for the MicroLogix 1100 and 1400, as in RSLogix, and 0F 41 is never sent
// (offline, emulator, and real PLC). UI: I1 window buttons Disable (greyed), Remove All, Data File, Help;
// status bar shows Forces Installed and Forces Enabled (green) in REMOTE RUN with forces present.
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public static class ForceTable
{
    /// <summary>Help 215220 and 199549 Important text, quoted.</summary>
    public const string HelpWarning = "All force functions can result in sudden machine movement, possibly injuring personnel or equipment. Use extreme caution when using forces.";

    /// <summary>RSLogix 500 Remove All confirm. Yes sends 0F 63 0F; No sends nothing.</summary>
    public const string RemoveAllConfirm = "Are you sure you want to remove all FORCES in the processor?";


    /// <summary>What Logic sends online (1.6.4).</summary>
    public const string OnlineNotBuilt = "Online, forces go to the bench PLC and the emulator. Only slot 0 can be forced; expansion-slot forces are not mapped yet.";

    /// <summary>Forces Enabled readout: on once a force is entered (RSLogix bench 4:30 PM UI fact). Driven by S:1/6 Forces
    /// Installed (PLC S2:1 bit 6, or the project's force table), NOT by S:1/5: S:1/5 "is always set (1) by the controller"
    /// on the ML1100 (1763-RM001D p.469, txt lines 26519-26534), so it cannot show the change. Force capture
    /// 20261124-1630-force: S2:1 0x26 -> 0x66 at frame 818 after the 0F AB at 813, back to 0x26 at 9181 after 0F 63 0F at
    /// 9172. What RSLogix shows after Remove All is UNCONFIRMED (not screen-captured).</summary>
    public static bool EnabledReadout(bool? s16Installed, bool anyForce) => s16Installed == true || anyForce;

    /// <summary>Enable and Disable Forces are greyed on the MicroLogix 1100 and 1400 (RSLogix the same).
    /// 0F 41 is never sent. Same string as PlcForces.EnableDisableUnavailable.</summary>
    public const string EnableDisableUnavailable = PlcForces.EnableDisableUnavailable;
    public const string NoCaptureEnableDisable = EnableDisableUnavailable;
    public const string OffCaptured = PlcForces.OffCaptured;

    /// <summary>Chrome labels from S2:1 bits. 1 Dec 2026 capture (frames.md): S2:1 0x26 means
    /// none installed (bit 6 clear); 0x66 means installed and enabled (bits 6 and 5 set). Bit 5
    /// is Forces Enabled (always 1 on FRN 9). "Forces Disabled" is shown only when forces are
    /// installed and bit 5 is clear. When none are installed, the Enabled/Disabled text is omitted
    ///. enabled is null when S2:1 is not known (offline with no status file).</summary>
    public static (string InstalledText, string? EnabledText) ChromeTexts(bool? enabled, bool installed)
    {
        if (!installed) return ("No Forces", null);
        if (enabled is null) return ("Forces Installed", null);
        return ("Forces Installed", enabled.Value ? "Forces Enabled" : "Forces Disabled");
    }

    /// <summary>Bar readout: "No Forces", or "Forces Installed / Forces Enabled" (RSLogix order
    /// when both apply). 0x26 -> "No Forces"; 0x66 -> "Forces Installed / Forces Enabled".</summary>
    public static string FormatReadout(string installedText, string? enabledText)
        => string.IsNullOrEmpty(enabledText) ? installedText : installedText + " / " + enabledText;

    /// <summary>Logic 1.12.2: Force Table status line. When no forces are installed,
    /// only "No Forces" (not "Forces Disabled"), including FRN 9 where S2:1 is 0x26 and bit 5 is set.</summary>
    public static string StatusLine(bool enabled, bool installed, bool online)
    {
        var (inst, en) = ChromeTexts(installed ? enabled : null, installed);
        string prefix = online ? "Online. " : "Offline. ";
        return prefix + FormatReadout(inst, en);
    }

    /// <summary>Help 199549 / 204756 right-click items on an I/O bit (exact words). Menu position in RSLogix is UNCONFIRMED.</summary>
    public const string MenuForceOn = "Force On", MenuForceOff = "Force Off", MenuRemoveForce = "Remove Force";

    /// <summary>I:/O: bit operand to (io, slot, word, bit), or null when it is not a direct I/O bit.</summary>
    public static (char Io, int Slot, int Word, int Bit)? IoBit(Operand? op)
    {
        if (op is null || !op.IsAddress || op.IsIndirect || op.HashPrefix || op.FileType is not ('I' or 'O') || op.Bit is not int b) return null;
        return (op.FileType, op.Element, op.Word + b / 16, b % 16);
    }

    /// <summary>What a cell shows: online the processor's table (when read), else the project's.</summary>
    public static char Cell(LadderProgram p, ForceSnapshot? live, char io, int slot, int word, int bit)
        => live is not null && slot == 0 && live.Has(io) ? live.Cell(io, word, bit) : Cell(p, io, slot, word, bit);
    /// <summary>Always false on the MicroLogix 1100 and 1400, including offline and the emulator.</summary>
    public static bool DisableAvailable(bool enabledReadout) => false;
    public static bool EnableAvailable(bool enabledReadout) => false;

    static string SectionName(char io, int slot) => io + ":" + slot.ToString("00");

    public static SlcForceSection? Section(LadderProgram p, char io, int slot)
        => p.ForceSections.FirstOrDefault(s => s.Io == io && s.Slot == slot);

    /// <summary>'1' forced on, '0' forced off, '.' no force.</summary>
    public static char Cell(LadderProgram p, char io, int slot, int word, int bit)
    {
        var s = Section(p, io, slot);
        if (s is null) return '.';
        if (((s.ForcedOn(word) >> bit) & 1) == 1) return '1';
        if (((s.ForcedOff(word) >> bit) & 1) == 1) return '0';
        return '.';
    }

    /// <summary>Set one bit from a typed character. Null when applied; else the reason (nothing changed).</summary>
    public static string? Set(LadderProgram p, char io, int slot, int word, int bit, string typed, int wordsInSlot)
    {
        var t = (typed ?? "").Trim();
        if (t is not ("1" or "0" or ".")) return "Type 1 (Force ON), 0 (Force OFF) or . (no force).";
        if (io is not ('I' or 'O')) return "Only I and O files have force tables.";
        if (bit < 0 || bit > 15 || word < 0 || word >= Math.Max(1, wordsInSlot)) return $"{io}:{slot}.{word}/{bit} is outside the {io} file.";
        var s = Section(p, io, slot);
        if (s is null)
        {
            if (t == ".") return null;
            s = new SlcForceSection(SectionName(io, slot), io, slot, Enumerable.Range(0, Math.Max(1, wordsInSlot)).Select(w => (w, 0, 0xFFFF)).ToList());
            p.ForceSections.Add(s);
            p.ForceSections.Sort((a, b) => a.Io != b.Io ? (a.Io == 'O' ? -1 : 1) : a.Slot.CompareTo(b.Slot));   // O before I, by slot (station program order)
        }
        int idx = s.Words.FindIndex(w => w.Word == word);
        if (idx < 0) { s.Words.Add((word, 0, 0xFFFF)); s.Words.Sort((a, b) => a.Word.CompareTo(b.Word)); idx = s.Words.FindIndex(w => w.Word == word); }
        var (wn, on, off) = s.Words[idx];
        int m = 1 << bit;
        on &= ~m; off |= m;                 // clear: no force
        if (t == "1") on |= m;
        if (t == "0") off &= ~m;            // OFF column is the inverted forced-off mask (UNCONFIRMED reading, see SlcForceSection)
        s.Words[idx] = (wn, on & 0xFFFF, off & 0xFFFF);
        return null;
    }

    /// <summary>Remove All (help 215220): every force in the I and O tables is cleared; sections stay (as RSLogix exports them).</summary>
    public static void RemoveAll(LadderProgram p)
    {
        foreach (var s in p.ForceSections)
            for (int i = 0; i < s.Words.Count; i++) s.Words[i] = (s.Words[i].Word, 0, 0xFFFF);
    }

    public static bool AnyInstalled(LadderProgram p) => p.ForceSections.Any(s => s.AnyForce);
}

/// <summary>Logic 1.9.0: the processor's slot 0 force tables as last read over 0F A2 (read-only view; never edits
/// the project).</summary>
public sealed class ForceSnapshot
{
    readonly Dictionary<char, (ushort[] On, ushort[] Off)> _t = new();
    public DateTime ReadAt { get; private set; }
    public void Set(char io, ushort[] on, ushort[] off) { _t[io] = (on, off); ReadAt = DateTime.Now; }
    public bool Has(char io) => _t.ContainsKey(io);
    public int Words(char io) => _t.TryGetValue(io, out var t) ? t.On.Length : 0;
    public char Cell(char io, int word, int bit)
    {
        if (!_t.TryGetValue(io, out var t) || word < 0 || word >= t.On.Length) return '.';
        return ((t.On[word] >> bit) & 1) == 1 ? '1' : ((t.Off[word] >> bit) & 1) == 1 ? '0' : '.';
    }
    public bool Any => _t.Values.Any(t => t.On.Any(w => w != 0) || t.Off.Any(w => w != 0));
    public int Count(char io) => _t.TryGetValue(io, out var t) ? t.On.Zip(t.Off).Sum(x => System.Numerics.BitOperations.PopCount((uint)(x.First | x.Second))) : 0;
}

/// <summary>Toggle Bit (RSLogix help 210708) and the change-value flow (199543) for the data file window.</summary>
public static class DataTableToggle
{
    /// <summary>Help 210708 Important text, quoted exactly.</summary>
    public const string IoWarning = "If you toggle an I/O address that is not under program control, real I/O is affected by the switch. This may result in unexpected machine movement causing damage to equipment or injury to personnel.";

    /// <summary>Toggle Bit is offered only in Binary radix on a bit cell (help 210708: "Verify that the Binary radix is selected").</summary>
    public static bool CanToggle(DataColumn col, DataRadix radix) => radix == DataRadix.Binary && col.Kind == DataColumnKind.Bit;

    /// <summary>The text to commit for a toggle of the cell as shown ("1" becomes "0"); null when the cell is not a bit.</summary>
    public static string? Toggled(DataFile view, int row, DataColumn col, DataRadix radix)
    {
        if (!CanToggle(col, radix)) return null;
        return DataTableEdit.FormatCell(view, row, col, radix).Trim() == "1" ? "0" : "1";
    }

    public static bool IsIo(DataFile f) => f.TypeName is "I" or "O";
}
