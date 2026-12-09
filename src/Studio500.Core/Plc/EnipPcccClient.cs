// Copyright (c) Bartlow Enterprises. All rights reserved.
// EtherNet/IP connected session + CIP Execute PCCC (0x4B) for command and
// online-edit writes. Connects only to a specific host (never 0.0.0.0). The
// caller must already have passed PlcWriteSwitch.CanSend and a confirm dialog.
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Studio500.Core.Plc;

public sealed class EnipPcccClient : IDisposable
{
    public const int DefaultPort = 44818;
    const ushort CmdRegister = 0x0065, CmdUnregister = 0x0066, CmdSendRR = 0x006F, CmdSendUnit = 0x0070;

    readonly TcpClient _tcp;
    readonly NetworkStream _s;
    uint _session, _otCid, _toCid;
    ushort _cipSeq, _tns = 0x0100;
    readonly ushort _vendor = 0x0001, _connSerial;
    readonly uint _origSerial;
    public string Host { get; }
    public int Port { get; }

    EnipPcccClient(TcpClient tcp, string host, int port)
    {
        _tcp = tcp;
        _s = tcp.GetStream();
        _s.ReadTimeout = 5000;
        _s.WriteTimeout = 5000;
        _origSerial = (uint)Random.Shared.Next();
        _connSerial = (ushort)Random.Shared.Next(1, 0x7FFF);
        Host = host;
        Port = port;
    }

    public static EnipPcccClient Connect(string host, int port = DefaultPort)
    {
        if (string.IsNullOrWhiteSpace(host) || host is "0.0.0.0" or "::" or "[::]")
            throw new InvalidOperationException("PLC address must be a specific host, not 0.0.0.0.");
        PlcContactGuard.Check(host);
        var tcp = new TcpClient();
        tcp.Connect(host, port);
        var c = new EnipPcccClient(tcp, host, port);
        c.Register();
        c.ForwardOpen();
        return c;
    }

    void Register()
    {
        var r = Transact(CmdRegister, 0, new byte[] { 0x01, 0x00, 0x00, 0x00 });
        if (r.Length < 28) throw new InvalidDataException("short Register Session reply");
        _session = BitConverter.ToUInt32(r, 4);
        if (_session == 0) throw new InvalidDataException("Register Session returned 0");
    }

    void ForwardOpen()
    {
        var otCid = (uint)Random.Shared.Next() | 0x80000000;
        var toCid = (uint)Random.Shared.Next() | 0x80000000;
        using var ms = new MemoryStream();
        ms.WriteByte(0x54);
        ms.WriteByte(0x02); ms.WriteByte(0x20); ms.WriteByte(0x06); ms.WriteByte(0x24); ms.WriteByte(0x01);
        ms.WriteByte(0x07); ms.WriteByte(0x9B);
        U32(ms, otCid); U32(ms, toCid); U16(ms, _connSerial); U16(ms, _vendor); U32(ms, _origSerial);
        ms.WriteByte(0x02); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0);
        U32(ms, 0x001312D0); U16(ms, 0x4312); U32(ms, 0x001312D0); U16(ms, 0x4312);
        ms.WriteByte(0xA3); ms.WriteByte(0x02); ms.WriteByte(0x20); ms.WriteByte(0x02); ms.WriteByte(0x24); ms.WriteByte(0x01);
        var reply = SendRR(ms.ToArray());
        int off = FindFoData(reply);
        if (off < 0 || off + 4 > reply.Length) throw new InvalidDataException("Forward Open reply not parsed");
        _otCid = BitConverter.ToUInt32(reply, off);
        _toCid = toCid;
        _cipSeq = 0;
    }

    public ushort NextTns() => _tns++;

    /// <summary>Send a full PCCC request (CMD/STS/TNS already filled). Logs writes/commands only when logWrites is true.</summary>
    public byte[] ExecutePccc(byte[] req, string kind, string detail, bool logWrites)
    {
        _cipSeq++;
        using var ms = new MemoryStream();
        U32(ms, 0); U16(ms, 1); U16(ms, 2);
        U16(ms, 0x00A1); U16(ms, 4); U32(ms, _otCid);
        using var data = new MemoryStream();
        U16(data, _cipSeq);
        data.WriteByte(0x4B);
        data.WriteByte(0x02); data.WriteByte(0x20); data.WriteByte(0x67); data.WriteByte(0x24); data.WriteByte(0x01);
        data.WriteByte(0x07); U16(data, _vendor); U32(data, _origSerial);
        data.Write(req);
        var db = data.ToArray();
        U16(ms, 0x00B1); U16(ms, (ushort)db.Length); ms.Write(db);
        var reply = Transact(CmdSendUnit, _session, ms.ToArray());
        var pccc = ExtractPccc(reply);
        if (logWrites)
            WriteCommandLog.Write(Host, kind, detail, req, Convert.ToHexString(pccc).ToLowerInvariant(), sent: true);
        return pccc;
    }

    public byte[] ReadA2(int file, int type, int elem, int sub, byte size)
    {
        var a = new List<byte> { 0x0F, 0x00, (byte)(_tns & 0xFF), (byte)(_tns >> 8), 0xA2, size };
        _tns++;
        WriteLogical(a, file); WriteLogical(a, type); WriteLogical(a, elem); WriteLogical(a, sub);
        // Reads and polls are not written to the write log.
        var r = ExecutePccc(a.ToArray(), "read-a2", "", logWrites: false);
        if (r.Length < 4 || r[1] != 0)
            throw new InvalidDataException($"A2 STS 0x{(r.Length > 1 ? r[1] : 0):X2}");
        return r[4..];
    }

    public static void WriteLogical(List<byte> d, int v)
    {
        if (v < 0xFF) d.Add((byte)v);
        else { d.Add(0xFF); d.Add((byte)(v & 0xFF)); d.Add((byte)(v >> 8)); }
    }

    int FindFoData(byte[] enip)
    {
        if (enip.Length < 24) return -1;
        var body = enip.AsSpan(24);
        if (body.Length < 8) return -1;
        int count = BitConverter.ToUInt16(body.Slice(6)); int off = 8;
        for (int i = 0; i < count && off + 4 <= body.Length; i++)
        {
            ushort typ = BitConverter.ToUInt16(body.Slice(off)); ushort len = BitConverter.ToUInt16(body.Slice(off + 2)); off += 4;
            if (typ is 0x00B2 or 0x00B1)
            {
                var d2 = body.Slice(off, Math.Min(len, body.Length - off));
                int d = typ == 0x00B1 ? 2 : 0;
                if (d < d2.Length && d2[d] == 0xD4)
                {
                    d++; if (d < d2.Length && d2[d] != 0) throw new InvalidDataException($"Forward Open status 0x{d2[d]:X2}");
                    d++; int add = d2[d++]; d += add * 2;
                    int remain = d2.Length - d; if (remain >= 27 && d2[d] == 0x00) d++;
                    return 24 + off + d;
                }
            }
            off += len;
        }
        return -1;
    }

    byte[] ExtractPccc(byte[] enip)
    {
        if (enip.Length < 24) throw new InvalidDataException("short ENIP");
        var body = enip.AsSpan(24); int off = 6;
        int count = BitConverter.ToUInt16(body.Slice(off)); off += 2;
        for (int i = 0; i < count && off + 4 <= body.Length; i++)
        {
            ushort typ = BitConverter.ToUInt16(body.Slice(off)); ushort len = BitConverter.ToUInt16(body.Slice(off + 2)); off += 4;
            if (typ == 0x00B1)
            {
                var data = body.Slice(off, Math.Min(len, body.Length - off)).ToArray();
                int d = 2;
                if (d >= data.Length || data[d] != 0xCB) throw new InvalidDataException("not an Execute PCCC reply");
                d++; byte sts = data[d++]; if (sts != 0) throw new InvalidDataException($"CIP status 0x{sts:X2}");
                int add = data[d++]; d += add * 2;
                if (d < data.Length && data[d] == 0x00 && d + 1 < data.Length && data[d + 1] is 0x07 or 0x05 or 0x06 or 0x08) d++;
                if (d >= data.Length) throw new InvalidDataException("missing requestor ID");
                int reqLen = data[d]; d += reqLen;
                if (d > data.Length) throw new InvalidDataException("truncated requestor ID");
                return data[d..];
            }
            off += len;
        }
        throw new InvalidDataException("no connected data item");
    }

    byte[] SendRR(byte[] cip)
    {
        using var ms = new MemoryStream();
        U32(ms, 0); U16(ms, 0x0014); U16(ms, 2); U16(ms, 0x0000); U16(ms, 0);
        U16(ms, 0x00B2); U16(ms, (ushort)cip.Length); ms.Write(cip);
        return Transact(CmdSendRR, _session, ms.ToArray());
    }

    byte[] Transact(ushort cmd, uint session, ReadOnlySpan<byte> payload) { Send(cmd, session, payload); return ReadOne(); }

    void Send(ushort cmd, uint session, ReadOnlySpan<byte> payload)
    {
        var pkt = new byte[24 + payload.Length];
        BitConverter.TryWriteBytes(pkt.AsSpan(0, 2), cmd);
        BitConverter.TryWriteBytes(pkt.AsSpan(2, 2), (ushort)payload.Length);
        BitConverter.TryWriteBytes(pkt.AsSpan(4, 4), session);
        payload.CopyTo(pkt.AsSpan(24));
        _s.Write(pkt);
    }

    byte[] ReadOne()
    {
        var hdr = ReadExact(24);
        ushort len = BitConverter.ToUInt16(hdr, 2);
        uint status = BitConverter.ToUInt32(hdr, 8);
        var b = len > 0 ? ReadExact(len) : Array.Empty<byte>();
        var all = new byte[24 + b.Length]; hdr.CopyTo(all, 0); b.CopyTo(all, 24);
        if (status != 0) throw new InvalidDataException($"ENIP status 0x{status:X8}");
        return all;
    }

    byte[] ReadExact(int n)
    {
        var buf = new byte[n]; int got = 0;
        while (got < n)
        {
            int r = _s.Read(buf, got, n - got);
            if (r <= 0) throw new EndOfStreamException();
            got += r;
        }
        return buf;
    }

    static void U16(Stream s, ushort v) { s.WriteByte((byte)(v & 0xFF)); s.WriteByte((byte)(v >> 8)); }
    static void U32(Stream s, uint v)
    {
        s.WriteByte((byte)(v & 0xFF));
        s.WriteByte((byte)((v >> 8) & 0xFF));
        s.WriteByte((byte)((v >> 16) & 0xFF));
        s.WriteByte((byte)((v >> 24) & 0xFF));
    }

    /// <summary>Unconnected List Identity (ENIP 0x0063). Read-only; no PCCC write. Used to confirm 1763-L16B FRN 9.00 before a download.</summary>
    public static EnipIdentity ListIdentity(string host, int port = DefaultPort)
    {
        if (string.IsNullOrWhiteSpace(host) || host is "0.0.0.0" or "::" or "[::]")
            throw new InvalidOperationException("PLC address must be a specific host, not 0.0.0.0.");
        PlcContactGuard.Check(host);
        using var tcp = new TcpClient();
        tcp.Connect(host, port);
        using var s = tcp.GetStream();
        s.ReadTimeout = 5000;
        s.WriteTimeout = 5000;
        var pkt = new byte[24];
        BitConverter.TryWriteBytes(pkt.AsSpan(0, 2), (ushort)0x0063);
        s.Write(pkt);
        var hdr = ReadExact(s, 24);
        ushort len = BitConverter.ToUInt16(hdr, 2);
        uint status = BitConverter.ToUInt32(hdr, 8);
        var body = len > 0 ? ReadExact(s, len) : Array.Empty<byte>();
        if (status != 0) throw new InvalidDataException($"List Identity ENIP status 0x{status:X8}");
        var b = body.AsSpan();
        if (b.Length < 2) throw new InvalidDataException("short List Identity reply");
        int count = BitConverter.ToUInt16(b);
        int off = 2;
        for (int i = 0; i < count && off + 4 <= b.Length; i++)
        {
            ushort typ = BitConverter.ToUInt16(b.Slice(off));
            ushort ilen = BitConverter.ToUInt16(b.Slice(off + 2));
            off += 4;
            if (typ == 0x000C && off + ilen <= b.Length)
            {
                var d = b.Slice(off, ilen);
                int p = 2 + 16;
                ushort vendor = BitConverter.ToUInt16(d.Slice(p)); p += 2;
                ushort devType = BitConverter.ToUInt16(d.Slice(p)); p += 2;
                ushort product = BitConverter.ToUInt16(d.Slice(p)); p += 2;
                byte major = d[p++], minor = d[p++];
                ushort st = BitConverter.ToUInt16(d.Slice(p)); p += 2;
                uint serial = BitConverter.ToUInt32(d.Slice(p)); p += 4;
                int nlen = d[p++];
                string name = Encoding.ASCII.GetString(d.Slice(p, Math.Min(nlen, d.Length - p)));
                return new EnipIdentity(vendor, devType, product, major, minor, st, serial, name);
            }
            off += ilen;
        }
        throw new InvalidDataException("List Identity reply had no identity item");
    }

    static byte[] ReadExact(NetworkStream s, int n)
    {
        var buf = new byte[n]; int got = 0;
        while (got < n)
        {
            int r = s.Read(buf, got, n - got);
            if (r <= 0) throw new EndOfStreamException();
            got += r;
        }
        return buf;
    }

    public void Dispose()
    {
        try { Send(CmdUnregister, _session, ReadOnlySpan<byte>.Empty); } catch { }
        _s.Dispose();
        _tcp.Dispose();
    }
}

public readonly record struct EnipIdentity(ushort Vendor, ushort DeviceType, ushort ProductCode, byte RevMajor, byte RevMinor, ushort Status, uint Serial, string ProductName);
