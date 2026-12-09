// Copyright (c) Bartlow Enterprises. All rights reserved.
// Sends approved PCCC writes/commands to an allowed host after CanSend succeeds.
// The UI layer must show a confirm dialog before calling these methods.
using Studio500.Core.Security;

namespace Studio500.Core.Plc;

public sealed class PlcCommandService
{
    public string? LastBackupDir { get; private set; }
    public bool BackupDone { get; private set; }

    public void RecordBackup(PlcBackupResult result)
    {
        LastBackupDir = result.Directory;
        BackupDone = true;
    }

    public PlcBackupResult EnsureBackup(string host, int port)
    {
        if (BackupDone && !string.IsNullOrWhiteSpace(LastBackupDir) && Directory.Exists(LastBackupDir))
            return new PlcBackupResult(LastBackupDir, 0, 0, "Backup already taken this session: " + LastBackupDir);
        var r = PlcImageBackup.Run(host, port);
        LastBackupDir = r.Directory;
        BackupDone = true;
        return r;
    }

    public byte[] SendMode(string host, int port, byte operand, IEnumerable<string>? roles)
    {
        if (!PlcWriteSwitch.CanSend(host, PlcWriteKind.ModeChange, roles, null, out var reason))
            throw new InvalidOperationException(reason);
        var req = PcccCommands.ModeChange(0, operand); // TNS filled after connect
        using var c = EnipPcccClient.Connect(host, port);
        req = PcccCommands.ModeChange(c.NextTns(), operand);
        return RequireOk(c.ExecutePccc(req, "mode", PcccCommands.ModeName(operand), logWrites: true), "mode");
    }

    public IReadOnlyList<byte[]> SendOnlineEditBurst(string host, int port, IEnumerable<string>? roles, IReadOnlyList<byte[]> frames, string detail)
    {
        if (!PlcWriteSwitch.CanSend(host, PlcWriteKind.OnlineEdit, roles, null, out var reason))
            throw new InvalidOperationException(reason);
        using var c = EnipPcccClient.Connect(host, port);
        var replies = new List<byte[]>();
        int i = 0;
        foreach (var raw in frames)
        {
            var req = WithTns(raw, c.NextTns());
            var rep = c.ExecutePccc(req, "online-edit", detail + " frame " + (++i), logWrites: true);
            replies.Add(RequireOk(rep, "online-edit"));
        }
        return replies;
    }

    public byte[] SendMaskedBit(string host, int port, PcccAddress addr, bool value, IEnumerable<string>? roles)
    {
        if (addr.Bit is null) throw new InvalidOperationException("0xAB is for bit addresses.");
        var tag = addr.ToString();
        if (!PlcWriteSwitch.CanSend(host, PlcWriteKind.DataWrite, roles, tag, out var reason))
            throw new InvalidOperationException(reason);
        var (mask, val) = PcccCommands.BitMasks(addr.Bit.Value, value);
        using var c = EnipPcccClient.Connect(host, port);
        var req = PcccCommands.MaskedBitWrite(c.NextTns(), addr.FileNumber, PcccCommands.FileTypeByte(addr.FileType), addr.Element, addr.IoWord ?? 0, mask, val);
        return RequireOk(c.ExecutePccc(req, "data-ab", tag + "=" + (value ? "1" : "0"), logWrites: true), "0xAB");
    }

    public byte[] SendWord(string host, int port, PcccAddress addr, short value, IEnumerable<string>? roles)
    {
        var tag = addr.ToString();
        if (!PlcWriteSwitch.CanSend(host, PlcWriteKind.DataWrite, roles, tag, out var reason))
            throw new InvalidOperationException(reason);
        var data = new byte[] { (byte)(value & 0xFF), (byte)(value >> 8) };
        using var c = EnipPcccClient.Connect(host, port);
        var a = new List<byte> { 0x0F, 0x00, 0, 0, PcccCommands.FncTypedWrite, 0x02 };
        var tns = c.NextTns();
        a[2] = (byte)(tns & 0xFF); a[3] = (byte)(tns >> 8);
        EnipPcccClient.WriteLogical(a, addr.FileNumber);
        EnipPcccClient.WriteLogical(a, PcccCommands.FileTypeByte(addr.FileType));
        EnipPcccClient.WriteLogical(a, addr.Element);
        int sub = addr.IoWord ?? (addr.HasSubElement ? addr.SubElementByteOffset / 2 : 0);
        EnipPcccClient.WriteLogical(a, sub);
        a.AddRange(data);
        return RequireOk(c.ExecutePccc(a.ToArray(), "data-aa", tag + "=" + value, logWrites: true), "0xAA");
    }

    static byte[] WithTns(byte[] pccc, ushort tns)
    {
        var c = (byte[])pccc.Clone();
        if (c.Length >= 4) { c[2] = (byte)(tns & 0xFF); c[3] = (byte)(tns >> 8); }
        return c;
    }

    static byte[] RequireOk(byte[] reply, string what)
    {
        if (reply.Length < 2 || reply[1] != 0)
            throw new InvalidDataException(what + " STS 0x" + (reply.Length > 1 ? reply[1].ToString("X2") : "??"));
        return reply;
    }
}
