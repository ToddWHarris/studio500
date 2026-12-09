using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Studio500.View.Comms;

public class CommsException(string message) : Exception(message);
public sealed class EndpointRefusedException(string message) : CommsException(message);
public sealed class PcccStatusException(string message) : CommsException(message);

/// <summary>Where the HMI talks to. Only this record changes between the emulator, the Sim and a real 1400.</summary>
public sealed record PlcEndpoint(string Name, string Host, int Port = 44818, int TimeoutMs = 2000, bool AllowRealPlc = false, bool ReadOnly = false);

/// <summary>
/// Managed PCCC over EtherNet/IP client. No native library.
/// Wire path matches libplctag 2.7.2 for plc=micrologix (unconnected; ab_common.c line 266 sets
/// use_connected_msg = 0), which is what the Studio 500 suite uses against a MicroLogix:
/// RegisterSession 0x65, SendRRData 0x6F with a null address item and an 0x00B2 unconnected data item,
/// CIP Execute PCCC 0x4B to class 0x67 instance 1 (path 20 67 24 01), requester id length 7,
/// then PCCC CMD 0x0F with FNC 0xA2 (typed read), 0xAA (typed write) or 0xAB (masked bit write).
/// </summary>
public sealed class PcccClient : IDisposable
{
    public const byte FncRead = 0xA2, FncWrite = 0xAA, FncMaskedWrite = 0xAB;
    const int MaxChunk = 200;
    const ushort VendorId = 0xF33D;
    const uint VendorSerial = 0x4A414348; // requester serial; wire bytes unchanged since 0.1

    /// <summary>Never contacted, even when AllowRealPlc is true: blockIps and hmiBlockedRealPlcHosts from plc-access.json
    /// (PlcAccess). Empty by default; nothing is built into the code.</summary>
    public static HashSet<string> ProtectedHosts => PlcAccess.NeverContact;

    readonly PlcEndpoint _ep;
    readonly SemaphoreSlim _lock = new(1, 1);
    TcpClient? _tcp;
    NetworkStream? _stream;
    uint _session;
    ushort _tns = 1;

    public long Requests, Errors, Connects;
    public double LastMs;
    public string? LastError;

    public PcccClient(PlcEndpoint ep) => _ep = ep;
    public PlcEndpoint Endpoint => _ep;
    public bool Connected => _stream is not null;

    public static IPAddress CheckEndpoint(PlcEndpoint ep)
    {
        if (!IPAddress.TryParse(ep.Host, out var ip))
            ip = Dns.GetHostAddresses(ep.Host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                 ?? throw new EndpointRefusedException("cannot resolve " + ep.Host);
        if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
            throw new EndpointRefusedException("refusing 0.0.0.0");
        // Always refuse the plc-access.json blocked addresses, even when allowRealPlc is true (0.2.3 tightening).
        if (ProtectedHosts.Contains(ip.ToString()))
            throw new EndpointRefusedException("refusing protected host " + ip);
        if (!ep.AllowRealPlc && !IPAddress.IsLoopback(ip))
            throw new EndpointRefusedException($"endpoint {ep.Host} is not loopback and allowRealPlc is false; refusing to connect");
        return ip;
    }

    void Connect()
    {
        var ip = CheckEndpoint(_ep);
        var tcp = new TcpClient { NoDelay = true, ReceiveTimeout = _ep.TimeoutMs, SendTimeout = _ep.TimeoutMs };
        if (!tcp.ConnectAsync(ip, _ep.Port).Wait(_ep.TimeoutMs))
        {
            tcp.Dispose();
            throw new CommsException($"connect timeout {ip}:{_ep.Port}");
        }
        _tcp = tcp;
        _stream = tcp.GetStream();
        var (ses, _) = Enip(0x65, [1, 0, 0, 0], 0);
        if (ses == 0) { Close(); throw new CommsException("RegisterSession returned session 0"); }
        _session = ses;
        Connects++;
    }

    public void Close()
    {
        try
        {
            if (_stream is not null && _session != 0)
            {
                var h = new byte[24];
                BinaryPrimitives.WriteUInt16LittleEndian(h, 0x66);
                BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), _session);
                _stream.Write(h);
            }
        }
        catch { /* closing */ }
        _stream?.Dispose(); _tcp?.Dispose();
        _stream = null; _tcp = null; _session = 0;
    }

    public void Dispose() => Close();

    byte[] ReadExact(int n)
    {
        var buf = new byte[n];
        int got = 0;
        while (got < n)
        {
            int r = _stream!.Read(buf, got, n - got);
            if (r == 0) throw new CommsException("connection closed by peer");
            got += r;
        }
        return buf;
    }

    (uint Session, byte[] Data) Enip(ushort cmd, byte[] body, uint? session = null)
    {
        var pkt = new byte[24 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(pkt, cmd);
        BinaryPrimitives.WriteUInt16LittleEndian(pkt.AsSpan(2), (ushort)body.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(4), session ?? _session);
        body.CopyTo(pkt, 24);
        _stream!.Write(pkt);
        var rh = ReadExact(24);
        ushort rcmd = BinaryPrimitives.ReadUInt16LittleEndian(rh);
        ushort rlen = BinaryPrimitives.ReadUInt16LittleEndian(rh.AsSpan(2));
        uint rses = BinaryPrimitives.ReadUInt32LittleEndian(rh.AsSpan(4));
        uint status = BinaryPrimitives.ReadUInt32LittleEndian(rh.AsSpan(8));
        var data = rlen > 0 ? ReadExact(rlen) : [];
        if (status != 0) throw new CommsException($"ENIP 0x{cmd:X4} status 0x{status:X8}");
        if (rcmd != cmd) throw new CommsException($"ENIP reply 0x{rcmd:X4} for 0x{cmd:X4}");
        return (rses, data);
    }

    static void AddrField(List<byte> b, int v)
    {
        if (v < 0xFF) b.Add((byte)v);
        else { b.Add(0xFF); b.Add((byte)(v & 0xFF)); b.Add((byte)(v >> 8)); }
    }

    static List<byte> AddrBlock(int nbytes, int file, byte type, int elem, int sub)
    {
        var b = new List<byte> { (byte)nbytes };
        AddrField(b, file); b.Add(type); AddrField(b, elem); AddrField(b, sub);
        return b;
    }

    byte[] Pccc(byte fnc, List<byte> payload)
    {
        ushort tns = _tns;
        _tns = (ushort)(_tns == ushort.MaxValue ? 1 : _tns + 1);
        var cip = new List<byte> { 0x4B, 2, 0x20, 0x67, 0x24, 0x01, 7,
            (byte)(VendorId & 0xFF), (byte)(VendorId >> 8),
            0x48, 0x43, 0x41, 0x4A, // VendorSerial little-endian
            0x0F, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), fnc };
        cip.AddRange(payload);
        var cpf = new List<byte> { 0, 0, 0, 0, 5, 0, 2, 0, 0, 0, 0, 0, 0xB2, 0, (byte)(cip.Count & 0xFF), (byte)(cip.Count >> 8) };
        cpf.AddRange(cip);
        var (_, data) = Enip(0x6F, cpf.ToArray());
        int off = 6;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(off)); off += 2;
        byte[]? rc = null;
        for (int i = 0; i < count; i++)
        {
            ushort typ = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(off));
            ushort len = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(off + 2));
            off += 4;
            if (typ == 0xB2) rc = data.AsSpan(off, len).ToArray();
            off += len;
        }
        if (rc is null || rc.Length < 4) throw new CommsException("no unconnected data item in reply");
        if (rc[0] != 0xCB) throw new CommsException($"unexpected CIP reply service 0x{rc[0]:X2}");
        if (rc[2] != 0) throw new PcccStatusException($"CIP general status 0x{rc[2]:X2}");
        int p = 4 + rc[3] * 2;
        p += rc[p];
        var r = rc.AsSpan(p);
        if (r.Length < 4) throw new CommsException("short PCCC reply");
        if (BinaryPrimitives.ReadUInt16LittleEndian(r[2..]) != tns) throw new CommsException("PCCC TNS mismatch");
        if (r[1] != 0)
        {
            string ext = r[1] == 0xF0 && r.Length > 4 ? $" EXT 0x{r[4]:X2}" : "";
            throw new PcccStatusException($"PCCC STS 0x{r[1]:X2}{ext}");
        }
        return r[4..].ToArray();
    }

    byte[] Call(byte fnc, List<byte> payload)
    {
        if ((fnc == FncWrite || fnc == FncMaskedWrite) && _ep.ReadOnly)
            throw new EndpointRefusedException("endpoint is readOnly; refusing PCCC write");
        if ((fnc == FncWrite || fnc == FncMaskedWrite) && !PlcAccess.WriteAllowed(_ep.Host))
            throw new EndpointRefusedException(PlcAccess.WriteRefusedText(_ep.Host));
        _lock.Wait();
        try
        {
            var sw = Stopwatch.StartNew();
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!Connected) Connect();
                    var r = Pccc(fnc, payload);
                    Requests++;
                    LastMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                    LastError = null;
                    return r;
                }
                catch (Exception e) when (e is IOException or SocketException or CommsException or AggregateException)
                {
                    Errors++;
                    LastError = e.Message;
                    if (e is EndpointRefusedException or PcccStatusException) throw;
                    Close();
                    if (attempt >= 1) throw new CommsException(e.Message);
                }
            }
        }
        finally { _lock.Release(); }
    }

    public byte[] ReadRaw(int file, byte type, int elem, int sub, int nbytes)
    {
        var outp = new List<byte>(nbytes);
        int elemBytes = type == 0x8A ? 4 : (type is 0x86 or 0x87 or 0x88 && sub == 0 ? 6 : 2);
        while (outp.Count < nbytes)
        {
            int n = Math.Min(MaxChunk - MaxChunk % elemBytes, nbytes - outp.Count);
            int e = elem + outp.Count / elemBytes;
            var d = Call(FncRead, AddrBlock(n, file, type, e, sub));
            if (d.Length < n) throw new CommsException($"short read {d.Length} < {n}");
            outp.AddRange(d.AsSpan(0, n).ToArray());
        }
        return outp.ToArray();
    }

    public void WriteRaw(int file, byte type, int elem, int sub, byte[] data)
    {
        var p = AddrBlock(data.Length, file, type, elem, sub);
        p.AddRange(data);
        Call(FncWrite, p);
    }

    public void WriteBit(int file, byte type, int elem, int sub, int bit, bool value)
    {
        ushort mask = (ushort)(1 << bit);
        var p = AddrBlock(2, file, type, elem, sub);
        p.AddRange([(byte)mask, (byte)(mask >> 8), (byte)(value ? mask : 0), (byte)((value ? mask : 0) >> 8)]);
        Call(FncMaskedWrite, p);
    }

    /// <summary>Read one tag value: bool for bits, short for words, float for F.</summary>
    public object Read(SlcAddress a)
    {
        if (a.IsFloat) return BinaryPrimitives.ReadSingleLittleEndian(ReadRaw(a.File, a.FileType, a.Element, 0, 4));
        short w = BinaryPrimitives.ReadInt16LittleEndian(ReadRaw(a.File, a.FileType, a.Element, a.Sub, 2));
        return a.IsBit ? ((w >> a.Bit) & 1) == 1 : w;
    }

    /// <summary>Raw write. Tag policy is WritePolicy's job. A readOnly endpoint is refused here, before any socket.</summary>
    public void Write(SlcAddress a, object value)
    {
        if (a.IsFloat)
        {
            var b = new byte[4];
            BinaryPrimitives.WriteSingleLittleEndian(b, Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture));
            WriteRaw(a.File, a.FileType, a.Element, 0, b);
        }
        else if (a.IsBit) WriteBit(a.File, a.FileType, a.Element, a.Sub, a.Bit, Convert.ToBoolean(value));
        else
        {
            var b = new byte[2];
            BinaryPrimitives.WriteInt16LittleEndian(b, checked(Convert.ToInt16(value)));
            WriteRaw(a.File, a.FileType, a.Element, a.Sub, b);
        }
    }
}
