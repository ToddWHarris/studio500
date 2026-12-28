using Studio500Emulator.MachineSim;
namespace Studio500Emulator;

/// <summary>
/// PCCC functions implemented in v1:
///   0x0F/0xA2 typed protected logical read, 3 address fields (1756-PM020J p. 90; capture d2)
///   0x0F/0xAB protected typed logical write with mask (1747-RM001G App. H name;
/// layout from libplctag 2.7.2 pccc.c, the suite memo). Force-table writes
///              (type 0xA1 / 0xA2) use the captured layout (2-byte mask, 4-byte data).
///   0x0F/0x63 0x0F Remove All Forces (not in 1770-6.5.16; capture frame 9172)
///   0x0F/0xA9 typed protected logical write, 2 address fields (1756-PM020J p. 91):
///              byte size, file, type, element (sub-element 0), data. Used by HMI word writes.
///              Online-edit records (file 0, type 0x65) are routed to OnlineEditController when
///              enabled and refused otherwise.
///   0x0F/0xAA typed protected logical write, 3 address fields (1756-PM020J p. 90)
///              for Studio500 word writes (B10:0, N7:0). This is not the download
///              sequence (0x80, 0x88, 0x11, 0x52, 0x8F, 0x12 are refused).
///   0x06/0x03 diagnostic status (minimal success; body is a stub, not a byte-perfect
///              capture replay).
/// </summary>
public static class PcccHandler
{
    public const byte CmdTyped = 0x0F;
    public const byte CmdTypedReply = 0x4F;
    public const byte CmdDiag = 0x06;
    public const byte CmdDiagReply = 0x46;
    public const byte FncA2 = 0xA2;
    public const byte FncA9 = 0xA9;
    public const byte FncAA = 0xAA;
    public const byte FncAB = 0xAB;
    public const byte FncRemoveAllForces = 0x63;
    public const byte FncDiagStatus = 0x03;

    public static byte[] Handle(ReadOnlySpan<byte> request, DataTableImage data, IPcccController? download = null, IoImage? io = null)
    {
        if (request.Length < 4)
            return Error(0, CmdTyped, 0x10);
        byte cmd = request[0];
        ushort tns = (ushort)(request[2] | (request[3] << 8));
        byte? fnc = request.Length >= 5 ? request[4] : null;

        // Opt-in download emulation (--allow-download). Returns null for anything it does not own.
        if (download?.TryHandle(request, tns) is byte[] dl)
            return dl;

        io ??= download?.Io;

        if (cmd == CmdDiag && fnc == FncDiagStatus)
            return DiagReply(tns);

        if (cmd != CmdTyped || fnc is null)
            return Error(tns, cmd, 0x10);

        if (io is not null && fnc.Value is FncA2 or FncAB or FncRemoveAllForces
            && TryHandleForce(request, tns, fnc.Value, io, out var forceReply))
            return forceReply;

        // Emulator 1.2.1: S:1/6 Forces Installed in the S2 data file follows the force tables, the same as the
        // diag reply (1763-RM001D p.469; bench force capture 0x0026 -> 0x0066), so a monitor reading S2:1 sees it too.
        if (io is not null && fnc.Value == FncA2)
        {
            ushort s21 = data.GetWord(2, BenchFiles.TypeS, 1, 0);
            bool forced = io.AnyInputForce || io.AnyOutputForce;
            ushort want = (ushort)((s21 & ~0x0040) | (forced ? 0x0040 : 0));
            if (want != s21) data.SetWord(2, BenchFiles.TypeS, 1, 0, want);
        }

        return fnc.Value switch
        {
            FncA2 => HandleA2(request, tns, data),
            FncA9 => HandleA9(request, tns, data),
            FncAA => HandleAA(request, tns, data),
            FncAB => HandleAB(request, tns, data),
            // Download / mode: refused in v1 (plan and memo).
            0x80 or 0x88 or 0x11 or 0x12 or 0x52 or 0x8F or 0xA3 or 0xA1
                => Error(tns, cmd, 0x10),
            _ => Error(tns, cmd, 0x10),
        };
    }

    /// <summary>
    /// Force-table PCCC from bench/captures/20261124-1630-force.pcapng.
    /// Returns true when the request addresses a force file (0xA1/0xA2) or is 0F 63.
    /// Replies match the bench: 4F 00 TNS with no data for AB and 63; 4F 00 TNS plus the
    /// table bytes for A2. Mode/permission refusals were not captured (UNKNOWN).
    /// </summary>
    static bool TryHandleForce(ReadOnlySpan<byte> request, ushort tns, byte fnc, IoImage io, out byte[] reply)
    {
        reply = Array.Empty<byte>();
        if (fnc == FncRemoveAllForces)
        {
            // Frame 9172: 0F 00 TNS 63 0F. The meaning of 0x0F is UNKNOWN; emulate only
            // that byte and refuse anything else (decode).
            if (request.Length != 6 || request[5] != 0x0F)
            {
                reply = Error(tns, CmdTyped, 0x10);
                return true;
            }
            io.RemoveAllForces();
            reply = Reply(CmdTypedReply, tns, ReadOnlySpan<byte>.Empty);
            return true;
        }

        if (!TryParseAddress(request, out byte size, out int file, out int type, out int elem, out int sub, out int dataOff))
            return false;
        if (!IoImage.IsForceFile(file, type))
            return false;

        if (fnc == FncA2)
        {
            var buf = new byte[size];
            if (!io.TryReadForceTable(file, type, elem, sub, buf))
            {
                reply = Error(tns, CmdTyped, 0x10);
                return true;
            }
            reply = Reply(CmdTypedReply, tns, buf);
            return true;
        }

        // 0F AB, frames 813 and 1502: size 4, 2-byte mask, 4-byte data (A then B).
        // This is not the libplctag word layout (mask length = value length = size).
        if (size != 4 || sub != 0 || dataOff + 6 > request.Length)
        {
            reply = Error(tns, CmdTyped, 0x10);
            return true;
        }
        ushort mask = (ushort)(request[dataOff] | (request[dataOff + 1] << 8));
        ushort dataA = (ushort)(request[dataOff + 2] | (request[dataOff + 3] << 8));
        ushort dataB = (ushort)(request[dataOff + 4] | (request[dataOff + 5] << 8));
        if (!io.TryMaskedWriteForcePair(file, type, elem, sub, mask, dataA, dataB))
        {
            reply = Error(tns, CmdTyped, 0x10);
            return true;
        }
        EmulatorLog.NoteWrite("", FormatAddr(file, type, elem, sub),
            $"force mask=0x{mask:X4} A=0x{dataA:X4} B=0x{dataB:X4}");
        reply = Reply(CmdTypedReply, tns, ReadOnlySpan<byte>.Empty);
        return true;
    }

    private static byte[] HandleA2(ReadOnlySpan<byte> request, ushort tns, DataTableImage data)
    {
        if (!TryParseAddress(request, out byte size, out int file, out int type, out int elem, out int sub, out _))
            return Error(tns, CmdTyped, 0x10);
        var buf = new byte[size];
        if (!data.TryReadPccc(file, type, elem, sub, size, buf))
            return Error(tns, CmdTyped, 0x10);
        return Reply(CmdTypedReply, tns, buf);
    }

    private static byte[] HandleA9(ReadOnlySpan<byte> request, ushort tns, DataTableImage data)
    {
        if (!TryParseAddress2(request, out byte size, out int file, out int type, out int elem, out int dataOff))
            return Error(tns, CmdTyped, 0x10);
        if (size == 0 || dataOff + size != request.Length)
            return Error(tns, CmdTyped, 0x10);
        return WriteDataTable(request, tns, data, size, file, type, elem, 0, dataOff);
    }

    private static byte[] HandleAA(ReadOnlySpan<byte> request, ushort tns, DataTableImage data)
    {
        if (!TryParseAddress(request, out byte size, out int file, out int type, out int elem, out int sub, out int dataOff))
            return Error(tns, CmdTyped, 0x10);
        return WriteDataTable(request, tns, data, size, file, type, elem, sub, dataOff);
    }

    private static byte[] WriteDataTable(ReadOnlySpan<byte> request, ushort tns, DataTableImage data, byte size, int file, int type, int elem, int sub, int dataOff)
    {
        if (dataOff + size > request.Length)
            return Error(tns, CmdTyped, 0x10);
        var payload = request.Slice(dataOff, size);
        if (!data.TryWritePccc(file, type, elem, sub, payload))
            return Error(tns, CmdTyped, 0x10);
        EmulatorLog.NoteWrite("", FormatAddr(file, type, elem, sub), FormatBytes(payload));
        return Reply(CmdTypedReply, tns, ReadOnlySpan<byte>.Empty);
    }

    private static byte[] HandleAB(ReadOnlySpan<byte> request, ushort tns, DataTableImage data)
    {
        // Layout (libplctag 2.7.2 slc_tag_write_bit_start): after FNC,
        // [byte size][file][type][element][sub][mask bytes][value bytes],
        // mask length = value length = byte size (2 for a 16-bit word).
        if (!TryParseAddress(request, out byte size, out int file, out int type, out int elem, out int sub, out int dataOff))
            return Error(tns, CmdTyped, 0x10);
        if (dataOff + size * 2 > request.Length)
            return Error(tns, CmdTyped, 0x10);
        var mask = request.Slice(dataOff, size);
        var value = request.Slice(dataOff + size, size);
        if (!data.TryMaskedWritePccc(file, type, elem, sub, mask, value))
            return Error(tns, CmdTyped, 0x10);
        EmulatorLog.NoteWrite("", FormatAddr(file, type, elem, sub), "mask=" + FormatBytes(mask) + " value=" + FormatBytes(value));
        return Reply(CmdTypedReply, tns, ReadOnlySpan<byte>.Empty);
    }

    public static bool TryParseAddress2(ReadOnlySpan<byte> request, out byte size, out int file, out int type, out int elem, out int dataOffset)
    {
        size = 0; file = type = elem = 0; dataOffset = 0;
        // request: CMD STS TNS(2) FNC SIZE then logicals (file, type, element; sub-element is implicitly 0)
        if (request.Length < 6) return false;
        size = request[5];
        int off = 6;
        if (!TryLogical(request, ref off, out file)) return false;
        if (!TryLogical(request, ref off, out type)) return false;
        if (!TryLogical(request, ref off, out elem)) return false;
        dataOffset = off;
        return true;
    }

    public static bool TryParseAddress(ReadOnlySpan<byte> request, out byte size, out int file, out int type, out int elem, out int sub, out int dataOffset)
    {
        size = 0; file = type = elem = sub = 0; dataOffset = 0;
        // request: CMD STS TNS(2) FNC SIZE then logicals
        if (request.Length < 6) return false;
        size = request[5];
        int off = 6;
        if (!TryLogical(request, ref off, out file)) return false;
        if (!TryLogical(request, ref off, out type)) return false;
        if (!TryLogical(request, ref off, out elem)) return false;
        if (!TryLogical(request, ref off, out sub)) return false;
        dataOffset = off;
        return true;
    }

    public static bool TryLogical(ReadOnlySpan<byte> buf, ref int offset, out int value)
    {
        value = 0;
        if (offset >= buf.Length) return false;
        byte b = buf[offset++];
        if (b != 0xFF)
        {
            value = b;
            return true;
        }
        if (offset + 1 >= buf.Length) return false;
        value = buf[offset] | (buf[offset + 1] << 8);
        offset += 2;
        return true;
    }

    public static void WriteLogical(List<byte> dst, int value)
    {
        if (value < 0xFF) dst.Add((byte)value);
        else
        {
            dst.Add(0xFF);
            dst.Add((byte)(value & 0xFF));
            dst.Add((byte)(value >> 8));
        }
    }

    public static byte[] BuildA2(ushort tns, byte size, int file, int type, int elem, int sub)
    {
        var body = new List<byte> { size };
        WriteLogical(body, file);
        WriteLogical(body, type);
        WriteLogical(body, elem);
        WriteLogical(body, sub);
        return BuildReq(CmdTyped, tns, FncA2, body);
    }

    public static byte[] BuildA9(ushort tns, byte size, int file, int type, int elem, ReadOnlySpan<byte> data)
    {
        var body = new List<byte> { size };
        WriteLogical(body, file);
        WriteLogical(body, type);
        WriteLogical(body, elem);
        body.AddRange(data.ToArray());
        return BuildReq(CmdTyped, tns, FncA9, body);
    }

    public static byte[] BuildAA(ushort tns, byte size, int file, int type, int elem, int sub, ReadOnlySpan<byte> data)
    {
        var body = new List<byte> { size };
        WriteLogical(body, file);
        WriteLogical(body, type);
        WriteLogical(body, elem);
        WriteLogical(body, sub);
        body.AddRange(data.ToArray());
        return BuildReq(CmdTyped, tns, FncAA, body);
    }

    public static byte[] BuildAB(ushort tns, byte size, int file, int type, int elem, int sub, ReadOnlySpan<byte> mask, ReadOnlySpan<byte> value)
    {
        var body = new List<byte> { size };
        WriteLogical(body, file);
        WriteLogical(body, type);
        WriteLogical(body, elem);
        WriteLogical(body, sub);
        body.AddRange(mask.ToArray());
        body.AddRange(value.ToArray());
        return BuildReq(CmdTyped, tns, FncAB, body);
    }

    public static byte[] BuildReq(byte cmd, ushort tns, byte fnc, List<byte> after)
    {
        var buf = new byte[5 + after.Count];
        buf[0] = cmd; buf[1] = 0;
        buf[2] = (byte)(tns & 0xFF); buf[3] = (byte)(tns >> 8);
        buf[4] = fnc;
        after.CopyTo(buf, 5);
        return buf;
    }

    public static byte[] Reply(byte cmd, ushort tns, ReadOnlySpan<byte> data)
    {
        var buf = new byte[4 + data.Length];
        buf[0] = cmd; buf[1] = 0;
        buf[2] = (byte)(tns & 0xFF); buf[3] = (byte)(tns >> 8);
        data.CopyTo(buf.AsSpan(4));
        return buf;
    }

    public static byte[] Error(ushort tns, byte requestCmd, byte sts)
    {
        var buf = new byte[4];
        buf[0] = (byte)(requestCmd | 0x40);
        buf[1] = sts;
        buf[2] = (byte)(tns & 0xFF);
        buf[3] = (byte)(tns >> 8);
        return buf;
    }

    // Stub diagnostic body. Not a replay of a capture; enough for a Success STS.
    private static byte[] DiagReply(ushort tns)
    {
        // Keep it short and obviously stubby: STS 0 only (no invented processor identity string).
        return Reply(CmdDiagReply, tns, ReadOnlySpan<byte>.Empty);
    }
    static string FormatAddr(int file, int type, int elem, int sub)
    {
        char t = type switch
        {
            BenchFiles.TypeO => 'O', BenchFiles.TypeI => 'I', BenchFiles.TypeS => 'S',
            BenchFiles.TypeB => 'B', BenchFiles.TypeT => 'T', BenchFiles.TypeC => 'C',
            BenchFiles.TypeR => 'R', BenchFiles.TypeN => 'N', BenchFiles.TypeF => 'F',
            IoImage.OutputForceType => 'o', IoImage.InputForceType => 'i',
            _ => '?'
        };
        string s = t is 'O' or 'I' or 'S' ? $"{t}:{elem}"
            : t is 'o' ? $"O-force:{elem}"
            : t is 'i' ? $"I-force:{elem}"
            : $"{t}{file}:{elem}";
        if (sub != 0) s += "." + sub;
        return s;
    }

    static string FormatBytes(ReadOnlySpan<byte> data)
    {
        if (data.Length == 2)
        {
            short v = (short)(data[0] | (data[1] << 8));
            return v.ToString();
        }
        return Convert.ToHexString(data);
    }


}
