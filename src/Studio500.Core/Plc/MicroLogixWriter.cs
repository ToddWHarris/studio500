// Copyright (c) Bartlow Enterprises. All rights reserved.
// Minimal, whitelisted PLC writes (bench write test approved by 2026-11-22).
//
// Writable forms (enforced here and in ConfigStore.Validate). The tag must be
// in the machine's tag map with "writable": true AND be one of:
//   - INT16 word in an N file          N7:0
//   - INT16 word in a B file           B10:0
//   - BOOL bit in a B file             B11:0/0, B10:0/3
// Everything else is refused, including I, O, S, T, C and F files, N-file bits,
// timer/counter sub-elements and arrays. Which B or N words are writable is
// decided only by the writable flag in the config, never by file number here.
// Callers: the console client's plc-write command (needs --confirm-write) and
// the OPC UA server's write path, which adds its own hard whitelist
// (WritePolicy: B10:0 and B11:0/0 only), an Operator role check, a PLC
// permissive check and an audit log. The setup app stays read-only.
//
// Bit writes, default method Native: the tag is created with the bit address
// (B11:0/0) and written with libplctag's own single-bit write. In libplctag
// v2.7.2 (src/libplctag/protocols/ab/pccc.c) a write on a bit tag for
// plc=micrologix goes to slc_tag_write_bit_start(), which sends one PCCC
// "protected typed logical masked write" (function 0xAB,
// AB_EIP_SLC_RANGE_WRITE_MASK_FUNC in defs.h) with a mask holding only that bit.
// The PLC changes only the masked bit, so this is not a read-modify-write on
// our side and cannot clobber other bits written by someone else between our
// read and write. Ladder logic can still overwrite the bit on its next scan.
// History: MicroLogix bit writes were broken before 2.6.11 (libplctag issues
// #572 and #578, fixed in 2.6.11 and tested by the reporter on an ML1400), and
// 2.6.13 reworked PCCC bit writes (PR #603). The bit address uses '/', so the
// '.' sub-element parsing bug (#688) does not apply. Verified on the bench
// ML1100 (FRN 9) 2026-11-22: B11:0/0 writes left B11:0/1 intact.
//
// Bit writes, fallback method ReadModifyWrite: read the whole word, change one
// bit with a mask, write the whole word back. RACY: if the PLC program or
// another client changes any other bit of the same word between the read and
// the write, that change is lost. Use only if the native write fails.
//
// libplctag shares one EtherNet/IP session per gateway, path and PLC type in a
// process, so a write made next to a MicroLogixReader in the same process uses
// the reader's session, not a second connection.

using libplctag;
using Studio500.Core.Config;

namespace Studio500.Core.Plc;

public enum BitWriteMethod
{
    /// <summary>libplctag single-bit masked write (PCCC 0xAB). Default.</summary>
    Native,
    /// <summary>Read word, set or clear one bit, write word. Racy; fallback only.</summary>
    ReadModifyWrite,
}

public static class MicroLogixWriter
{
    // Native library in place before the first libplctag call, never rewritten in place (PlctagNative).
    static MicroLogixWriter() { PlctagNative.Prepare(); }

    /// <summary>Returns null when the tag may be written, otherwise the reason.</summary>
    public static string? CheckWritable(TagConfig tag)
    {
        if (!tag.Writable) return $"tag '{tag.BrowseName}' is not marked writable in the config.";
        if (!PcccAddress.TryParse(tag.Address, out PcccAddress? a, out string? err)) return err;
        bool ok = (tag.DataType, a!.FileType, a.Bit != null, a.HasSubElement) switch
        {
            (TagDataType.INT16, "N", false, false) => true,
            (TagDataType.INT16, "B", false, false) => true,
            (TagDataType.BOOL, "B", true, false) => true,
            _ => false,
        };
        return ok ? null
            : $"tag '{tag.BrowseName}': {a} as {tag.DataType} may not be writable. Writable forms are INT16 words in N or B files (N7:0, B10:0) and BOOL bits in B files (B11:0/0).";
    }

    // Exclude List first (no contact), then the owner's writable set (25 Nov 2026 5:56 PM ET): T and C .PRE only.
    // This writer handles N/B forms, so every write stops here for now, before any tag exists.
    private static Tag NewTag(MachineConfig m, string name, TagConfig tag)
    {
        PlcContactGuard.Check(m.PlcIp);
        if (PlcWriteSwitch.WritableSetRefusal(tag.Address) is string outside) throw new InvalidOperationException("Write refused: " + outside);
        return NewTagUnchecked(m, name);
    }

    private static Tag NewTagUnchecked(MachineConfig m, string name) => new()
    {
        Name = name,
        Gateway = m.Port == 44818 ? m.PlcIp : $"{m.PlcIp}:{m.Port}",
        Path = string.IsNullOrWhiteSpace(m.Path) ? null : m.Path,
        PlcType = PlcType.MicroLogix,
        Protocol = Protocol.ab_eip,
        ElementCount = 1,
        Timeout = TimeSpan.FromMilliseconds(m.TimeoutMs),
    };

    private static PcccAddress Checked(TagConfig tag, TagDataType expected)
    {
        if (CheckWritable(tag) is string reason) throw new InvalidOperationException("Write refused: " + reason);
        if (tag.DataType != expected) throw new InvalidOperationException($"Write refused: tag '{tag.BrowseName}' is {tag.DataType}, not {expected}.");
        PcccAddress.TryParse(tag.Address, out PcccAddress? a, out _);
        return a!;
    }

    /// <summary>Writes one INT16 value to a writable N or B word. Throws on any failure.</summary>
    public static async Task WriteInt16Async(MachineConfig m, TagConfig tag, short value, CancellationToken ct)
    {
        PlcContactGuard.Check(m.PlcIp);
        PcccAddress a = Checked(tag, TagDataType.INT16);
        using Tag t = NewTag(m, a.WordAddress, tag);
        await t.InitializeAsync(ct).ConfigureAwait(false);
        t.SetInt16(0, value);
        await t.WriteAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Writes one bit of a writable B-file BOOL tag. Throws on any failure.</summary>
    public static async Task WriteBitAsync(MachineConfig m, TagConfig tag, bool value, BitWriteMethod method, CancellationToken ct)
    {
        PcccAddress a = Checked(tag, TagDataType.BOOL);
        int bit = a.Bit!.Value;
        if (method == BitWriteMethod.Native)
        {
            // Bit tag: libplctag maps offset 0 to the tag's own bit (lib.c
            // plc_tag_set_bit_impl uses tag->bit when tag->is_bit) and the write
            // sends a masked write of only that bit.
            using Tag t = NewTag(m, $"{a.WordAddress}/{bit}", tag);
            await t.InitializeAsync(ct).ConfigureAwait(false);
            t.SetBit(0, value);
            await t.WriteAsync(ct).ConfigureAwait(false);
        }
        else
        {
            // RACY read-modify-write of the whole word. See the header note.
            using Tag t = NewTag(m, a.WordAddress, tag);
            await t.InitializeAsync(ct).ConfigureAwait(false);
            await t.ReadAsync(ct).ConfigureAwait(false);
            ushort word = unchecked((ushort)t.GetInt16(0));
            ushort mask = (ushort)(1 << bit);
            word = value ? (ushort)(word | mask) : (ushort)(word & ~mask);
            t.SetInt16(0, unchecked((short)word));
            await t.WriteAsync(ct).ConfigureAwait(false);
        }
    }
}
