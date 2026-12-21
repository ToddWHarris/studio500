using System.Net;
using System.Net.Sockets;

namespace Studio500Emulator.Tests;

/// <summary>Minimal EtherNet/IP + PCCC client for loopback tests. Refuses the bench PLC.</summary>
public sealed class LoopbackClient : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private uint _session;
    private uint _otCid;
    private uint _toCid;
    private ushort _seq;
    private ushort _tns = 1;

    private LoopbackClient(TcpClient tcp)
    {
        _tcp = tcp;
        _stream = tcp.GetStream();
        _stream.ReadTimeout = 5000;
        _stream.WriteTimeout = 5000;
    }

    public static LoopbackClient Connect(string host, int port)
    {
        if (!IPAddress.TryParse(host, out var ip) || !IPAddress.IsLoopback(ip))
            throw new InvalidOperationException("Test client is loopback only.");
        var tcp = new TcpClient();
        tcp.Connect(ip, port);
        var c = new LoopbackClient(tcp);
        c.Register();
        return c;
    }

    public void Register()
    {
        var payload = new byte[] { 0x01, 0x00, 0x00, 0x00 };
        var reply = Transact(0x0065, 0, payload);
        _session = BitConverter.ToUInt32(reply, 4);
        if (_session == 0) throw new InvalidDataException("Register Session returned 0");
    }

    public void ForwardOpen()
    {
        using var ms = new MemoryStream();
        ms.WriteByte(0x54);
        ms.WriteByte(0x02); ms.WriteByte(0x20); ms.WriteByte(0x06); ms.WriteByte(0x24); ms.WriteByte(0x01);
        ms.WriteByte(0x07); ms.WriteByte(0x9B);
        _otCid = 0x11111111;
        _toCid = 0x22222222;
        WriteU32(ms, _otCid);
        WriteU32(ms, _toCid);
        WriteU16(ms, 1);
        WriteU16(ms, 1);
        WriteU32(ms, 1);
        ms.WriteByte(0x02);
        ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(0);
        WriteU32(ms, 0x001312D0);
        WriteU16(ms, 0x4312);
        WriteU32(ms, 0x001312D0);
        WriteU16(ms, 0x4312);
        ms.WriteByte(0xA3);
        ms.WriteByte(0x02);
        ms.WriteByte(0x20); ms.WriteByte(0x02); ms.WriteByte(0x24); ms.WriteByte(0x01);
        var reply = SendRR(ms.ToArray());
        // Find 0xD4 and read assigned CIDs if present.
        int i = IndexOf(reply, 0xD4);
        if (i >= 0 && i + 12 <= reply.Length)
        {
            // service, reserved, status, addsz, then O->T, T->O
            int d = i + 4;
            if (d + 8 <= reply.Length)
            {
                uint ot = BitConverter.ToUInt32(reply, d);
                uint to = BitConverter.ToUInt32(reply, d + 4);
                if (ot != 0) _otCid = ot;
                if (to != 0) _toCid = to;
            }
        }
        _seq = 0;
    }

    public byte[] ExecuteConnected(byte[] pccc)
    {
        _seq++;
        using var cip = new MemoryStream();
        cip.WriteByte(0x4B);
        cip.WriteByte(0x02);
        cip.WriteByte(0x20); cip.WriteByte(0x67); cip.WriteByte(0x24); cip.WriteByte(0x01);
        cip.WriteByte(0x07);
        WriteU16(cip, 1);
        WriteU32(cip, 1);
        cip.Write(pccc);

        using var body = new MemoryStream();
        WriteU32(body, 0);
        WriteU16(body, 0);
        WriteU16(body, 2);
        WriteU16(body, 0x00A1); WriteU16(body, 4); WriteU32(body, _otCid);
        var data = new byte[2 + cip.Length];
        BitConverter.TryWriteBytes(data.AsSpan(0, 2), _seq);
        cip.ToArray().CopyTo(data, 2);
        WriteU16(body, 0x00B1); WriteU16(body, (ushort)data.Length);
        body.Write(data);
        var reply = Transact(0x0070, _session, body.ToArray());
        return ExtractPcccFromConnectedReply(reply);
    }

    public byte[] ExecuteUnconnected(byte[] pccc)
    {
        using var cip = new MemoryStream();
        cip.WriteByte(0x4B);
        cip.WriteByte(0x02);
        cip.WriteByte(0x20); cip.WriteByte(0x67); cip.WriteByte(0x24); cip.WriteByte(0x01);
        cip.WriteByte(0x07);
        WriteU16(cip, 1);
        WriteU32(cip, 1);
        cip.Write(pccc);
        var reply = SendRR(cip.ToArray());
        return ExtractPcccFromUnconnectedReply(reply);
    }

    public byte[] ReadA2(int file, int type, int elem, int sub, byte size)
    {
        var req = PcccHandler.BuildA2(_tns++, size, file, type, elem, sub);
        var rep = ExecuteConnected(req);
        if (rep.Length < 4 || rep[1] != 0) throw new InvalidDataException($"A2 STS=0x{(rep.Length > 1 ? rep[1] : 0):X2}");
        return rep[4..];
    }

    public void WriteAA(int file, int type, int elem, int sub, byte[] data)
    {
        var req = PcccHandler.BuildAA(_tns++, (byte)data.Length, file, type, elem, sub, data);
        var rep = ExecuteConnected(req);
        if (rep.Length < 2 || rep[1] != 0) throw new InvalidDataException($"AA STS=0x{(rep.Length > 1 ? rep[1] : 0):X2}");
    }

    public void WriteAB(int file, int type, int elem, int sub, byte[] mask, byte[] value)
    {
        var req = PcccHandler.BuildAB(_tns++, (byte)mask.Length, file, type, elem, sub, mask, value);
        var rep = ExecuteConnected(req);
        if (rep.Length < 2 || rep[1] != 0) throw new InvalidDataException($"AB STS=0x{(rep.Length > 1 ? rep[1] : 0):X2}");
    }

    private byte[] SendRR(byte[] cip)
    {
        using var body = new MemoryStream();
        WriteU32(body, 0);
        WriteU16(body, 1);
        WriteU16(body, 2);
        WriteU16(body, 0); WriteU16(body, 0);
        WriteU16(body, 0x00B2); WriteU16(body, (ushort)cip.Length);
        body.Write(cip);
        return Transact(0x006F, _session, body.ToArray());
    }

    private byte[] Transact(ushort cmd, uint session, byte[] body)
    {
        var pkt = new byte[24 + body.Length];
        BitConverter.TryWriteBytes(pkt.AsSpan(0, 2), cmd);
        BitConverter.TryWriteBytes(pkt.AsSpan(2, 2), (ushort)body.Length);
        BitConverter.TryWriteBytes(pkt.AsSpan(4, 4), session);
        body.CopyTo(pkt, 24);
        _stream.Write(pkt, 0, pkt.Length);
        var hdr = ReadExact(24);
        ushort len = BitConverter.ToUInt16(hdr, 2);
        var rest = len > 0 ? ReadExact(len) : Array.Empty<byte>();
        var all = new byte[24 + rest.Length];
        hdr.CopyTo(all, 0);
        rest.CopyTo(all, 24);
        return all;
    }

    private byte[] ReadExact(int n)
    {
        var buf = new byte[n];
        int got = 0;
        while (got < n)
        {
            int r = _stream.Read(buf, got, n - got);
            if (r <= 0) throw new EndOfStreamException();
            got += r;
        }
        return buf;
    }

    private static int IndexOf(byte[] buf, byte b)
    {
        for (int i = 24; i < buf.Length; i++) if (buf[i] == b) return i;
        return -1;
    }

    private static byte[] ExtractPcccFromUnconnectedReply(byte[] reply)
    {
        // After ENIP + CPF, CIP starts with 0xCB, then request-id, then PCCC.
        int i = IndexOf(reply, 0xCB);
        if (i < 0) throw new InvalidDataException("no CIP 0xCB in unconnected reply");
        int d = i + 4; // service reserved status addsz
        if (d >= reply.Length) throw new InvalidDataException("short CIP");
        int reqLen = reply[d];
        d += reqLen;
        if (d > reply.Length) throw new InvalidDataException("short PCCC");
        return reply[d..];
    }

    private static byte[] ExtractPcccFromConnectedReply(byte[] reply)
    {
        // Find 0x00B1 item and skip seq + 0xCB header + request id.
        for (int i = 24; i + 4 < reply.Length; i++)
        {
            if (BitConverter.ToUInt16(reply, i) == 0x00B1)
            {
                int len = BitConverter.ToUInt16(reply, i + 2);
                int start = i + 4 + 2; // skip type,len, and CIP seq
                if (start + 4 > reply.Length) break;
                if (reply[start] != 0xCB) continue;
                int d = start + 4;
                int reqLen = reply[d];
                d += reqLen;
                return reply[d..(i + 4 + len)];
            }
        }
        throw new InvalidDataException("no connected PCCC reply");
    }

    private static void WriteU16(Stream s, ushort v)
    {
        s.WriteByte((byte)(v & 0xFF)); s.WriteByte((byte)(v >> 8));
    }
    private static void WriteU32(Stream s, uint v)
    {
        s.WriteByte((byte)(v & 0xFF));
        s.WriteByte((byte)((v >> 8) & 0xFF));
        s.WriteByte((byte)((v >> 16) & 0xFF));
        s.WriteByte((byte)((v >> 24) & 0xFF));
    }

    public void Dispose()
    {
        try
        {
            var pkt = new byte[24];
            BitConverter.TryWriteBytes(pkt.AsSpan(0, 2), (ushort)0x0066);
            BitConverter.TryWriteBytes(pkt.AsSpan(4, 4), _session);
            _stream.Write(pkt, 0, 24);
        }
        catch { /* ignore */ }
        _tcp.Dispose();
    }
}
