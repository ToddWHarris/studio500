// Copyright (c) Bartlow Enterprises. All rights reserved.
// Builders for PCCC command frames (mode, online edit, masked bit write).
// 0x80 operands from 1770-6.5.16 p. 7-5 (SLC 500 table, confirmed on this ML1100).
// 0xA9 layout is the 2-address-field form in 1756-PM020J, which is also what
// the loopback emulator expects.
namespace Studio500.Core.Plc;

public static class PcccCommands
{
    public const byte CmdUnprotected = 0x0F;
    public const byte FncMode = 0x80;
    public const byte FncOnlineEdit = 0xA9;
    public const byte FncMaskedWrite = 0xAB;
    public const byte FncTypedWrite = 0xAA;
    public const byte FncTypedRead = 0xA2;
    public const byte OperandProgram = 0x01;
    public const byte OperandRun = 0x06;
    public const byte OperandTestContinuous = 0x07;
    public const byte OperandTestSingleScan = 0x08;
    public const byte FileTypeOnlineEdit = 0x65;

    public static string ModeName(byte operand) => operand switch
    {
        OperandProgram => "Program (REM program)",
        OperandRun => "Run (REM Run)",
        OperandTestContinuous => "Test Continuous Scan",
        OperandTestSingleScan => "Test Single Scan",
        _ => "mode 0x" + operand.ToString("X2"),
    };

    public static byte[] ModeChange(ushort tns, byte operand) =>
        [CmdUnprotected, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), FncMode, operand];

    /// <summary>CMD 0x0F FNC 0xA9, 2 address fields: [size][file=0][type=0x65][elem=0][data]. Size is data.Length.</summary>
    public static byte[] OnlineEditA9(ushort tns, byte[] data)
    {
        if (data.Length > 255) throw new InvalidOperationException("0xA9 data longer than 255 bytes");
        var a = new List<byte> { CmdUnprotected, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), FncOnlineEdit, (byte)data.Length };
        EnipPcccClient.WriteLogical(a, 0);
        EnipPcccClient.WriteLogical(a, FileTypeOnlineEdit);
        EnipPcccClient.WriteLogical(a, 0);
        a.AddRange(data);
        return a.ToArray();
    }

    /// <summary>CMD 0x0F FNC 0xAB masked bit write, 3 address fields, 2-byte mask then 2-byte value (libplctag 2.7 / emulator layout).</summary>
    public static byte[] MaskedBitWrite(ushort tns, int file, int type, int elem, int sub, ushort andMask, ushort orMask)
    {
        var a = new List<byte> { CmdUnprotected, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), FncMaskedWrite, 0x02 };
        EnipPcccClient.WriteLogical(a, file);
        EnipPcccClient.WriteLogical(a, type);
        EnipPcccClient.WriteLogical(a, elem);
        EnipPcccClient.WriteLogical(a, sub);
        a.Add((byte)(andMask & 0xFF)); a.Add((byte)(andMask >> 8));
        a.Add((byte)(orMask & 0xFF)); a.Add((byte)(orMask >> 8));
        return a.ToArray();
    }

    /// <summary>0xAB mask/value pair used by libplctag and the emulator: new = (old &amp; ~mask) | (value &amp; mask).</summary>
    public static byte FileTypeByte(string fileType) => fileType.ToUpperInvariant() switch
    {
        "O" => 0x82, "I" => 0x83, "S" => 0x84, "B" => 0x85,
        "T" => 0x86, "C" => 0x87, "R" => 0x88, "N" => 0x89, "F" => 0x8A,
        "ST" => 0x8D, "A" => 0x8E, "L" => 0x91,
        _ => throw new ArgumentOutOfRangeException(nameof(fileType), fileType, "unknown PCCC file type"),
    };

    public static (ushort Mask, ushort Value) BitMasks(int bit, bool value)
    {
        if (bit is < 0 or > 15) throw new ArgumentOutOfRangeException(nameof(bit));
        ushort flag = (ushort)(1 << bit);
        return (flag, value ? flag : (ushort)0);
    }

    public const byte CmdDiag = 0x06;
    public const byte FncDiagStatus = 0x03;
    public const byte FncExecList = 0x88;
    public const byte FncGetEdit = 0x11;
    public const byte FncReturnEdit = 0x12;
    public const byte FncDownloadDone = 0x52;
    public const byte FncApplyPort = 0x8F;

    public static byte[] Header(byte cmd, ushort tns, byte fnc, IEnumerable<byte>? after = null)
    {
        var b = new List<byte> { cmd, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), fnc };
        if (after != null) b.AddRange(after);
        return b.ToArray();
    }

    static List<byte> Address(byte size, int file, int type, int elem, int sub)
    {
        var a = new List<byte> { size };
        EnipPcccClient.WriteLogical(a, file);
        EnipPcccClient.WriteLogical(a, type);
        EnipPcccClient.WriteLogical(a, elem);
        EnipPcccClient.WriteLogical(a, sub);
        return a;
    }

    public static byte[] DiagStatus(ushort tns) => Header(CmdDiag, tns, FncDiagStatus);

    public static byte[] TypedRead(ushort tns, byte size, int file, int type, int elem, int sub)
        => Header(CmdUnprotected, tns, FncTypedRead, Address(size, file, type, elem, sub));

    /// <summary>Typed logical write, 3 address fields. Chunks are 1 to 80 bytes as in capture i.</summary>
    public static byte[] TypedWrite(ushort tns, int file, int type, int elem, int sub, ReadOnlySpan<byte> data)
    {
        if (data.Length == 0 || data.Length > 0x50)
            throw new ArgumentOutOfRangeException(nameof(data), "0xAA chunks are 1 to 80 bytes (capture i)");
        var a = Address((byte)data.Length, file, type, elem, sub);
        a.AddRange(data.ToArray());
        return Header(CmdUnprotected, tns, FncTypedWrite, a);
    }

    /// <summary>
    /// Capture i frame 25: two subcommands, a 6-byte write to file 0 type 0x63 (type 0x24 bytes [2..8))
    /// then FNC 0x56 with no data (meaning unknown; replayed verbatim). Documented as 0x88 execute command list
    /// (1770-6.5.16 p. 12-12).
    /// </summary>
    public static byte[] ExecList(ushort tns, ReadOnlySpan<byte> type63Data)
    {
        if (type63Data.Length != 6) throw new ArgumentException("type 0x63 data must be 6 bytes (type 0x24 bytes [2..8)).");
        var a = new List<byte> { 0x02, 0x0C, 0xAA, 0x06, 0x00, 0x63, 0x00, 0x00 };
        a.AddRange(type63Data.ToArray());
        a.Add(0x01); a.Add(0x56);
        return Header(CmdUnprotected, tns, FncExecList, a);
    }

    public static byte[] GetEdit(ushort tns) => Header(CmdUnprotected, tns, FncGetEdit);
    public static byte[] ReturnEdit(ushort tns) => Header(CmdUnprotected, tns, FncReturnEdit);
    public static byte[] DownloadDone(ushort tns) => Header(CmdUnprotected, tns, FncDownloadDone);
    /// <summary>Capture i frame 141: 8F 00 00 00 (A = 00, all ports; trailing 00 00 unassigned).</summary>
    public static byte[] ApplyPort(ushort tns) => Header(CmdUnprotected, tns, FncApplyPort, new byte[] { 0, 0, 0 });

    public static byte[] WithTns(byte[] pccc, ushort tns)
    {
        var c = (byte[])pccc.Clone();
        if (c.Length >= 4) { c[2] = (byte)(tns & 0xFF); c[3] = (byte)(tns >> 8); }
        return c;
    }
}
