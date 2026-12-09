// Copyright (c) Bartlow Enterprises. All rights reserved.
// Live I/O forces from the owner's RSLogix 500 bench captures on the ML1100 FRN 9.
// 24 Nov 2026: bench/captures/20261124-1630-force.pcapng, docs/bench-capture-decode-20261124-force-clearmem.md.
//   frame 316  0F A2 18 01 A2 00 00              read input force file (file 1, type 0xA2), 24 bytes = 6 word pairs
//   frame 813  0F AB 04 01 A2 00 00 0100 0100 0100  Force I:0/0 ON -> STS 00; read-back pair 0 = 0001 FFFF
//   frame 1295 0F A2 10 00 A1 00 00              read output force file (file 0, type 0xA1), 16 bytes = 4 word pairs
//   frame 1502 0F AB 04 00 A1 00 00 0100 0100 0100  Force O:0/0 ON -> STS 00; read-back pair 0 = 0001 FFFF
//   frame 9172 0F 63 0F                          Remove All -> STS 00; S2:1 0x66 -> 0x26
// 1 Dec 2026: lab/rslogix-force-capture-20261201/frames.md
//   (pcap force-frames-20261201-145839.pcapng). Force On, Force Off, single Remove Force and Remove All
//   were captured from RSLogix 500. Bytes are unchanged from Logic 1.12.0; Force Off and Remove Force
//   were previously inferred and are now confirmed:
//   frame 12287 0F AB 04 00 A1 00 00 1000 1000 1000  Force On O:0/4
//   frame 13299 0F AB 04 00 A1 00 00 1000 0000 0000  Force Off O:0/4
//   frame 14276 0F AB 04 00 A1 00 00 1000 0000 1000  Remove Force O:0/4
//   frame 20780 0F AB 04 01 A2 00 00 0100 0100 0100  Force On I:0/0
//   frame 28280 0F AB 04 01 A2 00 00 0100 0000 0000  Force Off I:0/0
//   frame 29995 0F AB 04 01 A2 00 00 0400 0400 0400  Force On I:0/2
//   frame 30313 0F AB 04 01 A2 00 00 0200 0200 0200  Force On I:0/1
//   frame 33750 0F 63 0F                             Remove All (S2:1 0x66 -> 0x26)
// Disable and Enable Forces were not sent. they are greyed in RSLogix for the 1100 and the 1400.
// Logic 1.12.1 never sends 0F 41. S2:1 bit 5 (forces enabled) is always 1 on FRN 9 (1763-RM001D p.469);
// bit 6 (forces installed) is what changes (0x26 / 0x66). Slot 0 forces also go to ML1400 targets
// (I:0 8 words, O:0 6 words) with the not-proven label; expansion slots stay refused.
namespace Studio500.Core.Plc;

public static class PlcForces
{
    public const byte FncRemoveAll = 0x63;
    public const string NotRealPlcVerified = "Not real-PLC verified: a force sent by Logic has not been proven on a real PLC yet.";
    /// <summary>FNC 0x41 is the DF1 manual disable-forces encoding (1770-6.5.16 p.7-6). It is not sent: RSLogix greys
    /// Disable and Enable on the MicroLogix 1100 and 1400, and the 1 Dec 2026 capture has no 0F 41 frame (frames.md).</summary>
    public const byte FncDisableForces = 0x41;
    /// <summary>Logic 1.12.1: Force Off and Remove Force match the 1 Dec 2026 RSLogix capture (frames.md, frames 13299, 14276, 28280).</summary>
    public const string OffCaptured = "Force Off and Remove Force match the RSLogix 500 capture of 1 Dec 2026 (frames.md, frames 13299, 14276 and 28280).";
    /// <summary>Kept so older comments still compile. Enable and Disable are not sent on the 1100 or 1400.</summary>
    public const string EnableDisableUnavailable = "Not available on MicroLogix 1100/1400, as in RSLogix";
    public const string DisableFromManual = "Disable Forces is not sent on the MicroLogix 1100 or 1400 (RSLogix greys it; no 0F 41 frame in the 1 Dec 2026 capture, frames.md). The 0F 41 encoding in DisableForcesFrame is from 1770-6.5.16 p.7-6 only.";
    public const string DisableOffline = "Disable Forces is not available on the MicroLogix 1100 or 1400, as in RSLogix.";
    /// <summary>S:1/5 "is always set (1) by the controller" (1763-RM001D p.469); RSLogix help 215044 says forces are always enabled.</summary>
    public const string AlwaysEnabled = "Forces are always enabled on the MicroLogix 1100 (S:1/5 is always 1). To force a bit, right-click it in the ladder and choose Force On or Force Off, or type 1 or 0 in the Force Table.";
    public const string SlotNotMapped = "Only slot 0 (embedded I/O) can be forced. Expansion slots are not mapped yet. Nothing was sent.";

    /// <summary>Force file per I/O type (capture frames 316 and 1295): O = file 0 type 0xA1, I = file 1 type 0xA2.</summary>
    public static (int File, int Type, int Bytes) ForceFile(char io) => io switch
    {
        'O' => (0, 0xA1, 0x10),
        'I' => (1, 0xA2, 0x18),
        _ => throw new ArgumentOutOfRangeException(nameof(io), "only I and O have force files"),
    };

    /// <summary>Slot 0 (embedded) word count per force file. ML1100 from the capture reads (I 6 pairs, O 4 pairs); ML1400
    /// from its I:0 8 / O:0 6 words (both ML1400 Series B exports, SLOT 0 SCAN_IN 8 SCAN_OUT 6; from RSLogix exports, not
    /// real-PLC verified). Same 0F AB layout (word offset = element) assumed for the 1400: not bench-proven.</summary>
    public static int Slot0Words(char io, bool ml1400) => ml1400 ? (io == 'I' ? 8 : 6) : ForceFile(io).Bytes / 4;

    /// <summary>Force ON one bit (24 Nov frames 813 and 1502 for bit 0; 1 Dec frames 12287, 20780, 29995, 30313 in frames.md).</summary>
    public static byte[] ForceOnFrame(ushort tns, char io, int word, int bit, bool ml1400 = false)
    {
        if (bit is < 0 or > 15) throw new ArgumentOutOfRangeException(nameof(bit));
        var (file, type, _) = ForceFile(io);
        if (word < 0 || word >= Slot0Words(io, ml1400)) throw new ArgumentOutOfRangeException(nameof(word), "word outside the slot 0 force file size");
        ushort m = (ushort)(1 << bit);
        var a = new List<byte> { PcccCommands.CmdUnprotected, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), PcccCommands.FncMaskedWrite, 0x04 };
        EnipPcccClient.WriteLogical(a, file); EnipPcccClient.WriteLogical(a, type); EnipPcccClient.WriteLogical(a, word); EnipPcccClient.WriteLogical(a, 0);
        a.Add((byte)m); a.Add((byte)(m >> 8));        // mask
        a.Add((byte)m); a.Add((byte)(m >> 8));        // word A: force ON bits
        a.Add((byte)m); a.Add((byte)(m >> 8));        // word B: as captured
        return a.ToArray();
    }

    /// <summary>One bit of the force file. '1' Force ON is the captured layout (24 Nov frames 813/1502 and 1 Dec
    /// frames 12287, 20780, 29995, 30313: mask, A, B all = bit). '0' Force OFF (A 0, B 0) is frames 13299 and 28280.
    /// '.' Remove Force (A 0, B = mask) is frame 14276. See frames.md. Bytes are unchanged from the 1.11.1 builders.</summary>
    public static byte[] ForceFrame(ushort tns, char io, int word, int bit, char value, bool ml1400 = false)
    {
        if (value == '1') return ForceOnFrame(tns, io, word, bit, ml1400);
        if (value is not ('0' or '.')) throw new ArgumentOutOfRangeException(nameof(value), "1, 0 or .");
        var a = ForceOnFrame(tns, io, word, bit, ml1400);
        ushort m = (ushort)(1 << bit);
        int n = a.Length;
        a[n - 4] = 0; a[n - 3] = 0;                                                  // A: not forced ON
        a[n - 2] = value == '.' ? (byte)m : (byte)0; a[n - 1] = value == '.' ? (byte)(m >> 8) : (byte)0;   // B
        return a;
    }

    /// <summary>A force file read: pairs of (A = ON bits, B = 0 where forced OFF). Returns ON and OFF masks per word.</summary>
    public static (ushort[] On, ushort[] Off) ParseTable(byte[] data)
    {
        int n = data.Length / 4;
        var on = new ushort[n]; var off = new ushort[n];
        for (int i = 0; i < n; i++)
        {
            ushort a = (ushort)(data[i * 4] | (data[i * 4 + 1] << 8));
            ushort b = (ushort)(data[i * 4 + 2] | (data[i * 4 + 3] << 8));
            on[i] = a; off[i] = (ushort)(~b & ~a & 0xFFFF);
        }
        return (on, off);
    }

    /// <summary>Remove All Forces (24 Nov frame 9172; 1 Dec frame 33750 in frames.md): 0F 00 TNS 63 0F.</summary>
    public static byte[] RemoveAllFrame(ushort tns) => [PcccCommands.CmdUnprotected, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), FncRemoveAll, 0x0F];

    /// <summary>DF1 manual disable-forces encoding only (0F 00 TNS 41, 1770-6.5.16 p.7-6). Logic 1.12.1 does not send this
    /// frame on a MicroLogix 1100 or 1400 (no 0F 41 in the 1 Dec 2026 capture; RSLogix greys Disable).</summary>
    public static byte[] DisableForcesFrame(ushort tns) => [PcccCommands.CmdUnprotected, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), FncDisableForces];

    /// <summary>Force-ON bits per word from a force file read (word A of each pair).</summary>
    public static ushort[] ForcedOnWords(byte[] reply)
    {
        var r = new ushort[reply.Length / 4];
        for (int i = 0; i < r.Length; i++) r[i] = (ushort)(reply[i * 4] | (reply[i * 4 + 1] << 8));
        return r;
    }

    /// <summary>S2:1 bits (diag byte 19, 1770-6.5.16 txt lines 8370-8400; bench values 0x26 / 0x66 / 0x21): 5 = forces enabled (always 1 on FRN 9, 1763-RM001D p.469), 6 = forces installed (use this).</summary>
    public static (bool Enabled, bool Installed) Flags(int s1) => (((s1 >> 5) & 1) == 1, ((s1 >> 6) & 1) == 1);
}

/// <summary>How a force reaches the processor. Both EMU1 and a real PLC use the PCCC force file
/// (0F AB / 0F A2 / 0F 63 0F). Force On, Force Off, Remove Force and Remove All use the 1 Dec 2026 capture
/// (frames.md). Enable and Disable Forces are not sent on the MicroLogix 1100 or 1400.</summary>
public interface IForceTransport
{
    string Name { get; }
    /// <summary>value '1' Force ON, '0' Force OFF, '.' remove the force on that bit.</summary>
    void Force(string host, int port, char io, int word, int bit, char value, bool ml1400 = false);
    void RemoveAll(string host, int port);
    /// <summary>Do not call for a MicroLogix 1100 or 1400. PlcForceService.DisableForces refuses before any send.</summary>
    byte DisableForces(string host, int port);
    /// <summary>Read the slot 0 force table: per word, the forced-ON bits and the forced-OFF bits.</summary>
    (ushort[] On, ushort[] Off) Read(string host, int port, char io, bool ml1400 = false);
}

public sealed class PcccForceCaptured(bool emulator = false) : IForceTransport
{
    public bool Emulator => emulator;
    public string Name => emulator ? "emulator PCCC force file" : "PCCC force file (RSLogix capture 20261124-1630-force)";
    public void Force(string host, int port, char io, int word, int bit, char value, bool ml1400 = false)
    {
        using var c = EnipPcccClient.Connect(host, port);
        var what = value == '1' ? "ON" : value == '0' ? "OFF" : "removed";
        var rep = c.ExecutePccc(PlcForces.ForceFrame(c.NextTns(), io, word, bit, value, ml1400), "force", $"Force {io}:0.{word}/{bit} {what}", logWrites: true);
        if (rep.Length < 2 || rep[1] != 0) throw new DownloadAbortException($"the processor refused the force (STS 0x{(rep.Length > 1 ? rep[1] : 0):X2})");
    }
    public void ForceOn(string host, int port, char io, int word, int bit, bool ml1400 = false) => Force(host, port, io, word, bit, '1', ml1400);
    public void RemoveAll(string host, int port)
    {
        using var c = EnipPcccClient.Connect(host, port);
        var rep = c.ExecutePccc(PlcForces.RemoveAllFrame(c.NextTns()), "force", "Remove All Forces 0F 63 0F (capture frame 9172)", logWrites: true);
        if (rep.Length < 2 || rep[1] != 0) throw new DownloadAbortException($"the processor refused Remove All (STS 0x{(rep.Length > 1 ? rep[1] : 0):X2})");
    }
    public byte DisableForces(string host, int port)
    {
        _ = (host, port);
        throw new DownloadAbortException(PlcForces.EnableDisableUnavailable);
    }
    public (ushort[] On, ushort[] Off) Read(string host, int port, char io, bool ml1400 = false)
    {
        using var c = EnipPcccClient.Connect(host, port);
        var (file, type, _) = PlcForces.ForceFile(io);
        int words = PlcForces.Slot0Words(io, ml1400);
        return PlcForces.ParseTable(c.ReadA2(file, type, 0, 0, (byte)(words * 4)));
    }
}

/// <summary>the team's emulator admin force API (AdminServer /force/input, /force/output, /force/input/clear,
/// /force/output/clear). Kept for tests and tools; Logic 1.9.0 talks to EMU1 over the PCCC force file instead.</summary>
public sealed class EmulatorAdminForce(int? adminPort = null)
{
    public string Name => "emulator admin /force";
    int Port(HttpClient http, string host, int port)
    {
        if (!PlcIdentityProbe.IsLoopbackHost(host)) throw new DownloadAbortException("the emulator admin API is loopback only; nothing was sent");
        foreach (var p in adminPort is int ap ? new[] { ap } : PlcIdentityProbe.AdminPorts)
        {
            try { if (PlcIdentityProbe.HealthMatches(http.GetStringAsync("http://127.0.0.1:" + p + "/health").GetAwaiter().GetResult(), host, port, out _)) return p; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        }
        throw new DownloadAbortException("no emulator admin port answers /health for " + host + ":" + port + "; nothing was sent");
    }
    static void Post(HttpClient http, string url, string body)
    {
        var r = http.PostAsync(url, new StringContent(body)).GetAwaiter().GetResult();
        var t = r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!r.IsSuccessStatusCode || !t.Contains("\"ok\":true", StringComparison.Ordinal)) throw new DownloadAbortException("emulator force refused (HTTP " + (int)r.StatusCode + "): " + t);
    }
    public void ForceOn(string host, int port, char io, int word, int bit, bool ml1400 = false)
    {
        if (io == 'I' && word != 0) throw new DownloadAbortException("the emulator's /force/input bit form covers I:0 word 0 only; nothing was sent");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        int p = Port(http, host, port);
        Post(http, "http://127.0.0.1:" + p + (io == 'I' ? "/force/input" : "/force/output"), $"{{\"word\":{word},\"bit\":{bit},\"value\":true}}");
    }
    public void RemoveAll(string host, int port)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        int p = Port(http, host, port);
        Post(http, "http://127.0.0.1:" + p + "/force/input/clear", "");
        Post(http, "http://127.0.0.1:" + p + "/force/output/clear", "");
    }
}

public static class PlcForceService
{
    public static IForceTransport? Transport { get; set; }
    public static IForceTransport TransportFor(PlcIdentityInfo? id) => Transport ?? new PcccForceCaptured(ClearProcessorMemory.IsEmu1(id));
    /// <summary>Force Off and Remove Force go to the bench PLC and EMU1 (captured 1 Dec 2026, frames.md).</summary>
    public static bool CanForceOffOrRemove(PlcIdentityInfo? id) => true;

    /// <summary>True when Enable/Disable Forces may be sent. Always false: Logic only targets MicroLogix 1100 and 1400,
    /// and RSLogix does not offer those commands on this family (1 Dec 2026 capture has no 0F 41; frames.md).</summary>
    public static bool EnableDisableAvailable(PlcIdentityInfo? id) => false;

    /// <summary>Logic 1.12.1: never sends 0F 41 to a MicroLogix 1100 or 1400 (including the emulator). Throws before any
    /// connection. The 0F 41 encoding remains in DisableForcesFrame for the DF1 manual only.</summary>
    public static byte DisableForces(string host, int port, IEnumerable<string>? roles, PlcIdentityInfo? id)
    {
        _ = (host, port, roles, id);
        throw new DownloadAbortException(PlcForces.EnableDisableUnavailable);
    }

    public static void Force(string host, int port, IEnumerable<string>? roles, PlcIdentityInfo? id, char io, int slot, int word, int bit, char value)
    {
        if (!PlcWriteSwitch.CanSend(host, PlcWriteKind.Forces, roles, null, out var why)) throw new DownloadAbortException(why);
        if (slot != 0) throw new DownloadAbortException(PlcForces.SlotNotMapped);
        TransportFor(id).Force(host, port, io, word, bit, value, ProofLabels.IsMl1400(ProofLabels.Catalog(id)));
    }

    public static void ForceOn(string host, int port, IEnumerable<string>? roles, PlcIdentityInfo? id, char io, int slot, int word, int bit)
        => Force(host, port, roles, id, io, slot, word, bit, '1');

    public static void RemoveAll(string host, int port, IEnumerable<string>? roles, PlcIdentityInfo? id)
    {
        if (!PlcWriteSwitch.CanSend(host, PlcWriteKind.Forces, roles, null, out var why)) throw new DownloadAbortException(why);
        TransportFor(id).RemoveAll(host, port);
    }

    /// <summary>Read-only: the processor's slot 0 force table (0F A2, capture frames 316 and 1295).</summary>
    public static (ushort[] On, ushort[] Off) Read(string host, int port, PlcIdentityInfo? id, char io)
        => TransportFor(id).Read(host, port, io, ProofLabels.IsMl1400(ProofLabels.Catalog(id)));
}
