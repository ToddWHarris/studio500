using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Studio500Emulator;

/// <summary>
/// EtherNet/IP TCP server bound to a loopback address only (default 127.0.0.1:44818).
/// Never binds 0.0.0.0. Never connects to a real PLC.
/// Encapsulation: Register Session, Unregister Session, SendRRData (unconnected
/// Execute PCCC 0x4B, Forward Open 0x54, Forward Close 0x4E; Forward Open Ex 0x5B
/// returns unsupported so libplctag can fall back), SendUnitData (connected 0x4B).
/// Session shapes follow captures c/d2 and PcccUpload/MockPlcServer.cs.
/// </summary>
public sealed class EnipServer : IDisposable
{
    public const ushort CmdNop = 0x0000;
    public const ushort CmdRegisterSession = 0x0065;
    public const ushort CmdUnregisterSession = 0x0066;
    public const ushort CmdListIdentity = 0x0063;
    public const ushort CmdSendRRData = 0x006F;
    public const ushort CmdSendUnitData = 0x0070;

    public const byte CipExecutePccc = 0x4B;
    public const byte CipForwardClose = 0x4E;
    public const byte CipForwardOpen = 0x54;
    public const byte CipForwardOpenEx = 0x5B;


    private readonly TcpListener _listener;
    private readonly Func<ReadOnlyMemory<byte>, byte[]> _pccc;
    private readonly object _gate;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private uint _nextSession = 1;
    private readonly ConcurrentDictionary<TcpClient, byte> _clients = new();
    private int _requestedPort;

    /// <summary>Optional ENIP List Identity (0x63) reply on TCP; null keeps the v1 'unsupported' status.</summary>
    public Func<byte[], byte[]>? ListIdentityReply { get; set; }

    public IPAddress BindAddress { get; }
    public int Port { get; private set; }
    public bool IsListening { get; private set; }
    public string? LastClient { get; private set; }
    public DateTime? LastClientUtc { get; private set; }
    public long Packets { get; private set; }

    public EnipServer(IPAddress bind, int port, Func<ReadOnlyMemory<byte>, byte[]> pccc, object gate)
    {
        if (!IPAddress.IsLoopback(bind))
            throw new InvalidOperationException(
                "The emulator may bind only a loopback address (127.0.0.1 or ::1), never 0.0.0.0, " +
                "unless the owner says so. Refusing bind " + bind + ".");
        if (bind.Equals(IPAddress.Any) || bind.Equals(IPAddress.IPv6Any))
            throw new InvalidOperationException("Refusing bind 0.0.0.0 / :: .");
        BindAddress = bind;
        _pccc = pccc;
        _gate = gate;
        _requestedPort = port;
        Port = port;
        _listener = new TcpListener(bind, port);
        // No ReuseAddress: on Linux .NET it sets SO_REUSEADDR and SO_REUSEPORT, so a second emulator bound the same
        // port silently and the kernel split connections between the two. EmulatorInstanceLock
        // refuses a second instance before it binds.
    }

    public void Start() => StartListening();

    public void StartListening()
    {
        if (IsListening) return;
        _cts = new CancellationTokenSource();
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        var token = _cts.Token;
        _loop = Task.Run(() => AcceptLoop(token), token);
        IsListening = true;
        EmulatorLog.Write("ENIP online at " + BindAddress + ":" + Port);
    }

    /// <summary>Stop answering on the ENIP port, as if the cable were pulled. Does not dispose the server; StartListening can resume.</summary>
    public void StopListening()
    {
        if (!IsListening) return;
        try { _cts?.Cancel(); } catch { /* ignore */ }
        foreach (var c in _clients.Keys)
        {
            try { c.Close(); } catch { /* ignore */ }
        }
        _clients.Clear();
        try { _listener.Stop(); } catch { /* ignore */ }
        try { _loop?.Wait(500); } catch { /* ignore */ }
        _cts?.Dispose();
        _cts = null;
        _loop = null;
        IsListening = false;
        EmulatorLog.Write("ENIP offline (not answering on " + BindAddress + ":" + Port + ")");
    }

    private async Task AcceptLoop(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = Task.Run(() => HandleClient(client, token), token);
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
    }

    private void HandleClient(TcpClient client, CancellationToken token)
    {
        _clients[client] = 0;
        try {
        using (client)
        using (var stream = client.GetStream())
        {
            try { LastClient = (client.Client.RemoteEndPoint as IPEndPoint)?.ToString(); } catch { /* ignore */ }
            stream.ReadTimeout = 15000;
            stream.WriteTimeout = 5000;
            uint session = 0;
            uint otCid = 0;
            uint toCid = 0;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var hdr = ReadExact(stream, 24, token);
                    if (hdr is null) return;
                    ushort cmd = BitConverter.ToUInt16(hdr, 0);
                    ushort len = BitConverter.ToUInt16(hdr, 2);
                    uint ses = BitConverter.ToUInt32(hdr, 4);
                    var body = len > 0 ? ReadExact(stream, len, token) : Array.Empty<byte>();
                    if (body is null) return;
                    Packets++;
                    LastClientUtc = DateTime.UtcNow;
                    byte[] reply = cmd switch
                    {
                        CmdRegisterSession => Register(hdr, body, ref session),
                        CmdUnregisterSession => Unregister(hdr, session),
                        CmdSendRRData => SendRR(hdr, session, body, ref otCid, ref toCid),
                        CmdSendUnitData => SendUnit(hdr, session, body, toCid),
                        CmdListIdentity => ListIdentityReply is { } li ? li(hdr) : Status(hdr, session, 0x0001),
                        _ => Status(hdr, session, 0x0001),
                    };
                    stream.Write(reply, 0, reply.Length);
                    if (cmd == CmdUnregisterSession) return;
                }
            }
            catch (EndOfStreamException) { }
            catch (IOException) { }
        }
        }
        finally { _clients.TryRemove(client, out _); }
    }

    private byte[] Register(byte[] hdr, byte[] body, ref uint session)
    {
        session = Interlocked.Increment(ref _nextSession);
        if (session == 0) session = Interlocked.Increment(ref _nextSession);
        var pkt = new byte[24 + 4];
        BitConverter.TryWriteBytes(pkt.AsSpan(0, 2), CmdRegisterSession);
        BitConverter.TryWriteBytes(pkt.AsSpan(2, 2), (ushort)4);
        BitConverter.TryWriteBytes(pkt.AsSpan(4, 4), session);
        if (body.Length >= 4) Buffer.BlockCopy(body, 0, pkt, 24, 4);
        else { pkt[24] = 1; }
        return pkt;
    }

    private static byte[] Unregister(byte[] hdr, uint session)
    {
        var pkt = new byte[24];
        BitConverter.TryWriteBytes(pkt.AsSpan(0, 2), CmdUnregisterSession);
        BitConverter.TryWriteBytes(pkt.AsSpan(4, 4), session);
        return pkt;
    }

    private static byte[] Status(byte[] hdr, uint session, uint status)
    {
        var pkt = new byte[24];
        Buffer.BlockCopy(hdr, 0, pkt, 0, 24);
        BitConverter.TryWriteBytes(pkt.AsSpan(2, 2), (ushort)0);
        BitConverter.TryWriteBytes(pkt.AsSpan(4, 4), session);
        BitConverter.TryWriteBytes(pkt.AsSpan(8, 4), status);
        return pkt;
    }

    private byte[] SendRR(byte[] hdr, uint session, byte[] body, ref uint otCid, ref uint toCid)
    {
        byte service = FindUnconnectedService(body, out var cip);
        byte[] cipReply;
        if (service == CipForwardOpen)
        {
            otCid = 0xB5213F59;
            toCid = (uint)Random.Shared.Next() | 0x80000000u;
            ParseForwardOpenCids(cip, ref otCid, ref toCid);
            cipReply = WrapUnconnected(BuildForwardOpenReply(otCid, toCid, extended: false));
        }
        else if (service == CipForwardOpenEx)
        {
            // libplctag tries Ex first, then falls back to 0x54 (session.c).
            cipReply = WrapUnconnected(new byte[] { 0xDB, 0x00, 0x08, 0x00 }); // unsupported service
        }
        else if (service == CipForwardClose)
        {
            cipReply = WrapUnconnected(new byte[] { 0xCE, 0x00, 0x00, 0x00 });
        }
        else if (service == CipExecutePccc)
        {
            var pcccRep = ExecutePcccFromCip(cip, connected: false, out var vendor, out var serial);
            cipReply = WrapUnconnected(BuildPcccCipReply(connected: false, pcccRep, vendor, serial, seq: 0));
        }
        else
        {
            cipReply = WrapUnconnected(new byte[] { (byte)(service | 0x80), 0x00, 0x08, 0x00 });
        }
        return EnipWrap(CmdSendRRData, session, cipReply, hdr);
    }

    private byte[] SendUnit(byte[] hdr, uint session, byte[] body, uint toCid)
    {
        if (!TryExtractConnectedPccc(body, out var pccc, out var vendor, out var serial, out var seq))
        {
            var err = WrapConnected(toCid, new byte[] { 0xCB, 0x00, 0x08, 0x00 }, seq: 0);
            return EnipWrap(CmdSendUnitData, session, err, hdr);
        }
        byte[] pcccRep;
        lock (_gate) pcccRep = _pccc(pccc);
        var cip = BuildPcccCipReply(connected: true, pcccRep, vendor, serial, seq);
        // BuildPcccCipReply for connected returns service..pccc without the CIP sequence.
        // WrapConnected adds the sequence in the 0x00B1 item.
        var wrapped = WrapConnected(toCid, cip, seq);
        return EnipWrap(CmdSendUnitData, session, wrapped, hdr);
    }

    private byte[] ExecutePcccFromCip(byte[] cip, bool connected, out ushort vendor, out uint serial)
    {
        vendor = 0; serial = 0;
        int d = 0;
        if (cip.Length < 2) return PcccHandler.Error(0, PcccHandler.CmdTyped, 0x10);
        byte service = cip[d++];
        int pathWords = cip[d++];
        d += pathWords * 2;
        if (d >= cip.Length) return PcccHandler.Error(0, PcccHandler.CmdTyped, 0x10);
        // PCCC request id: size, vendor u16, serial u32 (size is typically 7).
        int reqLen = cip[d];
        if (reqLen >= 7 && d + reqLen <= cip.Length)
        {
            vendor = BitConverter.ToUInt16(cip, d + 1);
            serial = BitConverter.ToUInt32(cip, d + 3);
        }
        d += Math.Max(reqLen, 1);
        if (d > cip.Length) d = cip.Length;
        var pccc = cip.AsSpan(d).ToArray();
        lock (_gate) return _pccc(pccc);
    }

    private static byte[] BuildPcccCipReply(bool connected, byte[] pcccRep, ushort vendor, uint serial, ushort seq)
    {
        // CIP: service, reserved, status, addsz, then request-id, then PCCC (no FNC in reply).
        using var ms = new MemoryStream();
        ms.WriteByte(0xCB);
        ms.WriteByte(0);
        ms.WriteByte(0);
        ms.WriteByte(0);
        ms.WriteByte(0x07);
        ms.WriteByte((byte)(vendor & 0xFF));
        ms.WriteByte((byte)(vendor >> 8));
        ms.WriteByte((byte)(serial & 0xFF));
        ms.WriteByte((byte)((serial >> 8) & 0xFF));
        ms.WriteByte((byte)((serial >> 16) & 0xFF));
        ms.WriteByte((byte)((serial >> 24) & 0xFF));
        ms.Write(pcccRep);
        return ms.ToArray();
    }

    private static void ParseForwardOpenCids(byte[] cip, ref uint otCid, ref uint toCid)
    {
        // After service + path, skip tick/timeout (2), then O->T CID, T->O CID.
        if (cip.Length < 6) return;
        int d = 1;
        int pathWords = cip[d++];
        d += pathWords * 2;
        d += 2; // priority / timeout ticks
        if (d + 8 <= cip.Length)
        {
            uint origOt = BitConverter.ToUInt32(cip, d);
            uint origTo = BitConverter.ToUInt32(cip, d + 4);
            if (origOt != 0) otCid = origOt;
            if (origTo != 0) toCid = origTo;
        }
    }

    private static byte[] BuildForwardOpenReply(uint otCid, uint toCid, bool extended)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(0xD4);
        ms.WriteByte(0); // reserved
        ms.WriteByte(0); // status
        ms.WriteByte(0); // addsz
        WriteU32(ms, otCid);
        WriteU32(ms, toCid);
        WriteU16(ms, 1);      // connection serial (placeholder if we did not parse)
        WriteU16(ms, 1);      // vendor
        WriteU32(ms, 1);      // originator serial
        WriteU32(ms, 0x001312D0); // O->T API (from capture d2 / MockPlcServer)
        WriteU32(ms, 0x001312D0);
        WriteU16(ms, 0);      // application reply size
        return ms.ToArray();
    }

    private static byte FindUnconnectedService(byte[] body, out byte[] cip)
    {
        cip = Array.Empty<byte>();
        if (body.Length < 10) return 0;
        int off = 6; // skip interface handle (4) + timeout (2)
        int count = BitConverter.ToUInt16(body, off); off += 2;
        for (int i = 0; i < count && off + 4 <= body.Length; i++)
        {
            ushort typ = BitConverter.ToUInt16(body, off);
            ushort len = BitConverter.ToUInt16(body, off + 2);
            off += 4;
            if (typ == 0x00B2 && off + len <= body.Length)
            {
                cip = body.AsSpan(off, len).ToArray();
                return cip.Length > 0 ? cip[0] : (byte)0;
            }
            off += len;
        }
        return 0;
    }

    private static bool TryExtractConnectedPccc(byte[] body, out byte[] pccc, out ushort vendor, out uint serial, out ushort seq)
    {
        pccc = Array.Empty<byte>(); vendor = 0; serial = 0; seq = 0;
        if (body.Length < 10) return false;
        int off = 6;
        int count = BitConverter.ToUInt16(body, off); off += 2;
        for (int i = 0; i < count && off + 4 <= body.Length; i++)
        {
            ushort typ = BitConverter.ToUInt16(body, off);
            ushort len = BitConverter.ToUInt16(body, off + 2);
            off += 4;
            if (typ == 0x00B1 && off + len <= body.Length)
            {
                var data = body.AsSpan(off, len);
                if (data.Length < 4) return false;
                seq = BitConverter.ToUInt16(data);
                int d = 2; // after CIP sequence
                if (d >= data.Length || data[d] != CipExecutePccc) return false;
                d++;
                int pathWords = data[d++];
                d += pathWords * 2;
                if (d >= data.Length) return false;
                int reqLen = data[d];
                if (reqLen >= 7 && d + reqLen <= data.Length)
                {
                    vendor = BitConverter.ToUInt16(data.Slice(d + 1));
                    serial = BitConverter.ToUInt32(data.Slice(d + 3));
                }
                d += reqLen;
                pccc = data[d..].ToArray();
                return pccc.Length >= 4;
            }
            off += len;
        }
        return false;
    }

    private static byte[] WrapUnconnected(byte[] cip)
    {
        using var ms = new MemoryStream();
        WriteU32(ms, 0);
        WriteU16(ms, 0);
        WriteU16(ms, 2);
        WriteU16(ms, 0); WriteU16(ms, 0); // null address item
        WriteU16(ms, 0x00B2); WriteU16(ms, (ushort)cip.Length);
        ms.Write(cip);
        return ms.ToArray();
    }

    private static byte[] WrapConnected(uint connId, byte[] cipAfterSeq, ushort seq)
    {
        using var ms = new MemoryStream();
        WriteU32(ms, 0);
        WriteU16(ms, 0);
        WriteU16(ms, 2);
        WriteU16(ms, 0x00A1); WriteU16(ms, 4); WriteU32(ms, connId);
        var data = new byte[2 + cipAfterSeq.Length];
        BitConverter.TryWriteBytes(data.AsSpan(0, 2), seq);
        cipAfterSeq.CopyTo(data, 2);
        WriteU16(ms, 0x00B1); WriteU16(ms, (ushort)data.Length);
        ms.Write(data);
        return ms.ToArray();
    }

    private static byte[] EnipWrap(ushort cmd, uint session, byte[] body, byte[] requestHdr)
    {
        var pkt = new byte[24 + body.Length];
        BitConverter.TryWriteBytes(pkt.AsSpan(0, 2), cmd);
        BitConverter.TryWriteBytes(pkt.AsSpan(2, 2), (ushort)body.Length);
        BitConverter.TryWriteBytes(pkt.AsSpan(4, 4), session);
        // copy sender context from the request (bytes 12-19)
        if (requestHdr.Length >= 24)
            Buffer.BlockCopy(requestHdr, 12, pkt, 12, 8);
        body.CopyTo(pkt, 24);
        return pkt;
    }

    private static void WriteU16(Stream s, ushort v)
    {
        s.WriteByte((byte)(v & 0xFF));
        s.WriteByte((byte)(v >> 8));
    }

    private static void WriteU32(Stream s, uint v)
    {
        s.WriteByte((byte)(v & 0xFF));
        s.WriteByte((byte)((v >> 8) & 0xFF));
        s.WriteByte((byte)((v >> 16) & 0xFF));
        s.WriteByte((byte)((v >> 24) & 0xFF));
    }

    private static byte[]? ReadExact(NetworkStream s, int n, CancellationToken token)
    {
        var buf = new byte[n];
        int got = 0;
        while (got < n)
        {
            int r;
            try { r = s.Read(buf, got, n - got); }
            catch (IOException) { return null; }
            if (r <= 0) return null;
            got += r;
        }
        return buf;
    }

    public void Dispose()
    {
        StopListening();
    }
}
