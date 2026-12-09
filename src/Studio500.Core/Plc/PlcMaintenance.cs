// Copyright (c) Bartlow Enterprises. All rights reserved.
// Comms > Clear Fault and Comms > Clear Processor Memory (Logic 1.6.3).
//
// Clear Fault reuses the team's bench-proven recovery (bench/download-spec.md section 16 and 16.1; PcccDownload
// --recover-fault,): on 11/23 12:06 ET the bench ML1100 holding S2:1 = 0x2021, S2:6 = 0x0012 after a refused 0x52
// (STS 0xF0 EXT 0x0E) was recovered by the ordinary capture-i download with the leading 0x80 01 skipped and no explicit
// fault-clear write: the fault clears when the known-good image's S2 (S:1/13 clear, S2:6 = 0) is committed at 0x52.
// RSLogix's own 11:55 ET recovery (captures/20261123-rslogix-recover-after-fault-checksum.pcapng) used the same commands.
// Manual: S:1/13 Major Error Halted (1763-RM001D lines 26676-26703; 1766-RM001J lines 25920-25934); S:6 Major Error Code
// (1763-RM001D p.479, lines 27048-27056); 0012 LADDER PROGRAM ERROR, Non-User, "Reload the program" (1763-RM001D
// lines 27764-27768; 1766-RM001J line 26758). Only 0x0012 is proven; since 1.6.6 other codes are allowed with a "Not bench-proven" label (UNCONFIRMED).
//
// Clear Processor Memory (Logic 1.6.4): captured from RSLogix 500 on the bench ML1100 FRN 9, file
// bench/captures/20261124-1632-clearmem.pcapng, decode docs/bench-capture-decode-20261124-force-clearmem.md:
//   frame 7425 (4:33:40.352 PM ET)  0F 00 TNS 80 01      change mode to Remote Program -> 7427 STS 00
//   frames 7429/7431               06 00 TNS 03         diagnostic status (x2); byte 19 = 0x21 (remote PROG, forces enabled (always 1))
//   frame 7433 (4:33:40.427 PM ET)  0F 00 TNS 57         initialize memory, no data -> 7434 STS 00 (74 ms)
//   frame 7435 (4:33:40.507 PM ET)  0F 00 TNS 82 FF FF   close file, tag FFFF -> 7436 STS 10 (RSLogix goes on)
// 0F 57 is DF1 "initialize memory" (1770-6.5.16 p.7-12; that table has no ML1100 column, the capture confirms it here).
// the team cross-checked the same frames 4:35-4:41 PM. A Logic-sent clear was bench-proven on the ML1100 1763-L16BWA FRN 9
// (2026-11-24 5:08 PM ET, Studio500.BenchProof; frames byte-identical to 7425/7433/7435 except TNS, 0F 82 STS 0x10). Since
// Logic 1.6.5 (decision 2026-11-24 5:13 PM, "unlock") that processor is allowed behind Engineer login + write switch.
// Since 1.6.6 (decision 2026-11-24 5:19 PM) every ML1100 and ML1400 catalog/FRN is allowed, with the label
// "Not bench-proven on this processor ..." in the confirm; a 1400 is never labelled proven. EMU1 targets send the captured sequence first; if the emulator answers 0F 57
// with STS 0x10 (the team's source before his 0F 57 handler) Logic falls back to his host action (admin POST /memory/clear,
// docs/machine-sim-host-api-notes.md section 12, 4:24 PM ET). Logic replaces RSLogix's two 06 03 reads with its own
// S2:1 read (A2), which is read only.
namespace Studio500.Core.Plc;

/// <summary>Logic 1.6.6 (decision 2026-11-24 5:19 PM, "remove any holds"): writes that were refused only because they were
/// not bench-proven on a processor are allowed for every MicroLogix 1100 (1763-*) and 1400 (1766-*) catalog and FRN, and the
/// confirm carries a visible label instead. Only the ML1100 1763-L16BWA FRN 9 at the bench is ever called proven; a 1400 never is.</summary>
public static class ProofLabels
{
    public const string NotProven = "Not bench-proven on this processor (proven only on MicroLogix 1100 1763-L16BWA FRN 9).";
    public const string NotMicroLogix = "Logic writes only to a MicroLogix 1100 (1763-*) or 1400 (1766-*) identified by EtherNet/IP List Identity, or the Studio 500 emulator (EMU1).";

    public static string? Catalog(PlcIdentityInfo? id) => PlcIdentityProbe.ParseProductName(id?.ProductName).Catalog ?? id?.Catalog;
    public static string? Catalog(string? productName) => PlcIdentityProbe.ParseProductName(productName).Catalog;
    public static bool IsMl1100(string? cat) => cat is not null && cat.StartsWith("1763-", StringComparison.Ordinal);
    public static bool IsMl1400(string? cat) => cat is not null && cat.StartsWith("1766-", StringComparison.Ordinal);
    public static bool IsMicroLogix(string? cat) => IsMl1100(cat) || IsMl1400(cat);

    /// <summary>The bench processor every Logic-sent proof ran on: 1763-L16BWA FRN 9.x.</summary>
    public static bool IsBenchProcessor(string? productName)
    {
        var (cat, _, frn) = PlcIdentityProbe.ParseProductName(productName);
        return cat == "1763-L16BWA" && frn is not null && (frn == "9" || frn.StartsWith("9.", StringComparison.Ordinal));
    }

    /// <summary>Logic 1.6.7: the 1400 emulator model (EMU1 serial, 1766 catalog or product name) cannot take the
    /// captured 1763 type 0x02 download, upload, online edit, or clear path. The 1400 type 0x03 image is not captured.</summary>
    public const string Unverified1400Emulator =
        "Download, upload, online edit, and Clear Processor Memory are not available on the 1400 emulator model (UNVERIFIED). The emulator does not accept the 1763 type 0x02 download path, and the 1400 type 0x03 image has not been captured. Nothing was sent.";

    public static bool LooksLike1400(string? text) =>
        text is not null && (text.StartsWith("1766-", StringComparison.Ordinal)
            || text.StartsWith("Bul.1766", StringComparison.OrdinalIgnoreCase)
            || text.Contains("1766-", StringComparison.Ordinal));

    public static bool IsUnverified1400Emulator(PlcIdentityInfo? id)
    {
        if (id is not { Serial: uint s } || !PlcIdentityProbe.SerialIsEmulator(s)) return false;
        return IsMl1400(Catalog(id)) || LooksLike1400(id.ProductName) || LooksLike1400(id.Catalog);
    }

    public static bool IsUnverified1400Emulator(string? productName, uint serial, string? catalog = null) =>
        PlcIdentityProbe.SerialIsEmulator(serial) && (IsMl1400(Catalog(productName) ?? catalog) || LooksLike1400(productName) || LooksLike1400(catalog));

    public static string? RefuseUnverified1400(PlcIdentityInfo? id) => IsUnverified1400Emulator(id) ? Unverified1400Emulator : null;
    public static string? RefuseUnverified1400(string? productName, uint serial, string? catalog = null) =>
        IsUnverified1400Emulator(productName, serial, catalog) ? Unverified1400Emulator : null;
}

public static class PlcFault
{
    public const int RecoverableCode = 0x0012;
    public const int MajorErrorHalted = 0x2000;   // S:1/13

    public static string Describe(int code) => code switch
    {
        0 => "no major fault",
        0x0012 => "LADDER PROGRAM ERROR: the ladder program has a memory integrity problem (Non-User; 1763-RM001D)",
        _ => "code not in Logic's table; see the RM fault code list",
    };

    /// <summary>Null when Clear Fault may run: S2:6 nonzero, S:1/13 set, Remote Program. Logic 1.6.6: any fault code
    /// (only 0x0012 is bench-proven; others get NotProvenLabel in the confirm).</summary>
    public static string? CheckRecoverable(int s21, int s26)
    {
        if (s26 == 0) return "the processor has no major fault (S2:6 = 0)";
        if ((s21 & MajorErrorHalted) == 0) return $"S:1/13 (Major Error Halted) is not set (S2:1 = 0x{s21:X4}). Nothing was written.";
        if ((s21 & 0x1F) != 0x01) return $"the processor is not in Remote Program (S2:1 = 0x{s21:X4}). Nothing was written.";
        return null;
    }

    /// <summary>Null when an image's S2 words are a healthy Run image: S2:1 low bits 06, S:1/13 clear, S2:6 = 0.</summary>
    public static string? CheckKnownGoodS2(byte[] s2)
    {
        if (s2.Length < 14) return "the known-good image has no S2 file";
        int w1 = s2[2] | (s2[3] << 8), w6 = s2[12] | (s2[13] << 8);
        if ((w1 & 0x1F) != 0x06) return $"the known-good image S2:1 = 0x{w1:X4} is not Remote Run";
        if ((w1 & MajorErrorHalted) != 0 || w6 != 0) return $"the known-good image itself holds a fault (S2:1 = 0x{w1:X4}, S2:6 = 0x{w6:X4})";
        return null;
    }

    /// <summary>Confirm label: null for the proven case (0x0012 on the bench processor), else the visible warning.</summary>
    public static string? NotProvenLabel(int s26, string? productName) =>
        s26 == RecoverableCode && ProofLabels.IsBenchProcessor(productName) ? null
        : $"Not bench-proven for this fault or processor (Clear Fault is proven only for fault 0x{RecoverableCode:X4} on MicroLogix 1100 1763-L16BWA FRN 9).";

    public static (int S21, int S26) Read(string host, int port)
    {
        using var c = EnipPcccClient.Connect(host, port);
        var w1 = c.ReadA2(2, 0x84, 1, 0, 2);
        var w6 = c.ReadA2(2, 0x84, 6, 0, 2);
        return (w1.Length >= 2 ? w1[0] | (w1[1] << 8) : 0, w6.Length >= 2 ? w6[0] | (w6[1] << 8) : 0);
    }
}

/// <summary>How "clear processor memory" reaches the processor. Pluggable until a sourced ML1100 frame or the team's
/// emulator action is confirmed.</summary>
public interface IClearMemoryTransport
{
    string Name { get; }
    /// <summary>Where the frame or call comes from, for the write log and the report.</summary>
    string Source { get; }
    void Clear(EnipPcccClient c, string host, int port);
}

/// <summary>Captured RSLogix clear (20261124-1632-clearmem.pcapng frames 7433 and 7435): 0F 57 initialize memory, no data,
/// STS 00 required; then 0F 82 FF FF close file (1770-6.5.16 p.7-5), whose captured reply STS 0x10 is the only one
/// accepted. The Program step and the mode check come first in ClearProcessorMemory.Run.</summary>
public sealed class ClearMemoryRefusedException(int sts, string message) : DownloadAbortException(message)
{
    public int Sts { get; } = sts;
}

/// <summary>EMU1: the captured sequence, falling back to the team's admin action when the emulator answers 0F 57 with STS 0x10.</summary>
public sealed class Emu1ClearMemory(int? adminPort = null) : IClearMemoryTransport
{
    public string Name { get; private set; } = "EMU1: captured 0F 57 sequence, admin /memory/clear fallback";
    public string Source => "20261124-1632-clearmem.pcapng frames 7425-7436; fallback the team's AdminServer /memory/clear";
    public bool UsedFallback { get; private set; }
    public void Clear(EnipPcccClient c, string host, int port)
    {
        try { new PcccClearMemoryCaptured().Clear(c, host, port); Name = "EMU1: captured 0F 57 + 0F 82 FFFF"; }
        catch (ClearMemoryRefusedException ex) when (ex.Sts == 0x10)
        {
            UsedFallback = true;
            new EmulatorAdminClear(adminPort).Clear(c, host, port);
            Name = "EMU1: 0F 57 answered STS 0x10, fell back to emulator admin POST /memory/clear";
        }
    }
}

public sealed class PcccClearMemoryCaptured : IClearMemoryTransport
{
    public const byte FncInitializeMemory = 0x57, FncCloseFile = 0x82, ExpectedCloseFileSts = 0x10;
    public string Name => "PCCC 0F 57 initialize memory + 0F 82 FFFF (RSLogix capture)";
    public string Source => "RSLogix bench capture 20261124-1632-clearmem.pcapng (not shipped) frames 7425-7436; 1770-6.5.16 p.7-12";
    public static byte[] InitializeFrame(ushort tns) => [PcccCommands.CmdUnprotected, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), FncInitializeMemory];
    public static byte[] CloseFileFrame(ushort tns) => [PcccCommands.CmdUnprotected, 0x00, (byte)(tns & 0xFF), (byte)(tns >> 8), FncCloseFile, 0xFF, 0xFF];
    public void Clear(EnipPcccClient c, string host, int port)
    {
        var rep = c.ExecutePccc(InitializeFrame(c.NextTns()), "clear-memory", "0x57 initialize memory (capture frame 7433)", logWrites: true);
        if (rep.Length < 2 || rep[1] != 0)
            throw new ClearMemoryRefusedException(rep.Length > 1 ? rep[1] : -1, "initialize memory (0F 57) STS 0x" + (rep.Length > 1 ? rep[1].ToString("X2") : "??") + ": the processor refused it. Memory was not cleared.");
        var cl = c.ExecutePccc(CloseFileFrame(c.NextTns()), "clear-memory", "0x82 close file FFFF (capture frame 7435)", logWrites: true);
        // Decision 2026-11-24 4:44 PM: STS 0x10 is the expected captured reply (frame 7436); anything else aborts.
        if (cl.Length < 2 || cl[1] != ExpectedCloseFileSts)
            throw new DownloadAbortException("memory was cleared, but close file (0F 82 FFFF) replied STS 0x" + (cl.Length > 1 ? cl[1].ToString("X2") : "??") + " (captured reply is 0x10); stopped");
    }
}

/// <summary>the team's emulator host action (AdminServer POST /memory/clear, alias /processor/clear-memory; docs/machine-sim-
/// host-api-notes.md section 12 follow-up 4:24 PM ET). Refused by the emulator unless Program / Remote Program
/// (1763-RM001D p.468). Loopback only; the admin port is the one whose /health names exactly this host:port.</summary>
public sealed class EmulatorAdminClear(int? adminPort = null) : IClearMemoryTransport
{
    public string Name => "emulator admin POST /memory/clear";
    public string Source => "the team's emulator host action (AdminServer.cs, /memory/clear); ML1100 PCCC frame UNKNOWN";
    public int? AdminPort { get; } = adminPort;
    public void Clear(EnipPcccClient c, string host, int port)
    {
        if (!PlcIdentityProbe.IsLoopbackHost(host)) throw new DownloadAbortException("the emulator admin action is loopback only; nothing was sent");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        int? ap = AdminPort;
        if (ap is null)
            foreach (var p in PlcIdentityProbe.AdminPorts)
            {
                try { if (PlcIdentityProbe.HealthMatches(http.GetStringAsync("http://127.0.0.1:" + p + "/health").GetAwaiter().GetResult(), host, port, out _)) { ap = p; break; } }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
            }
        if (ap is null) throw new DownloadAbortException("no emulator admin port answers /health for " + host + ":" + port + "; nothing was sent");
        var health = http.GetStringAsync("http://127.0.0.1:" + ap + "/health").GetAwaiter().GetResult();
        if (!PlcIdentityProbe.HealthMatches(health, host, port, out _)) throw new DownloadAbortException("admin port " + ap + " is not the emulator at " + host + ":" + port + "; nothing was sent");
        var rep = http.PostAsync("http://127.0.0.1:" + ap + "/memory/clear", new StringContent("")).GetAwaiter().GetResult();
        var body = rep.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!rep.IsSuccessStatusCode || !body.Contains("\"ok\":true", StringComparison.Ordinal))
            throw new DownloadAbortException("emulator /memory/clear refused (HTTP " + (int)rep.StatusCode + "): " + body);
    }
}

public sealed record ClearMemoryPrep(PlcBackupResult Backup, int Checksum, int S21, int S26, string Catalog, string Label, string ConfirmText);

public static class ClearProcessorMemory
{
    /// <summary>Refusal only for targets that are not a MicroLogix 1100/1400 or EMU1 (identity unknown). Since 1.6.6 no
    /// processor is refused for not being bench-proven.</summary>
    public const string NotMicroLogix = "Clear Processor Memory: the target did not identify as a MicroLogix 1100 (1763-*) or 1400 (1766-*) by EtherNet/IP List Identity. Nothing was sent.";

    /// <summary>Label shown in the confirm for the proven processor.</summary>
    public const string ProvenLabel = "Bench-proven on MicroLogix 1100 1763-L16BWA FRN 9 (2026-11-24 5:08 PM, Studio500-sent clear, R4 restored 10/10).";
    public const string EmulatorLabel = "Studio 500 emulator (EMU1).";

    /// <summary>Test override; null = TransportFor(identity).</summary>
    public static IClearMemoryTransport? Transport { get; set; }

    public static bool IsEmu1(PlcIdentityInfo? id) => id is { Serial: uint s } && PlcIdentityProbe.SerialIsEmulator(s);

    /// <summary>True for the processor the Logic-sent clear was bench-proven on: List Identity "1763-L16BWA" FRN 9.x
    /// (bench 2026-11-24 5:08 PM ET, docs/bench-capture-decode-20261124-force-clearmem.md).</summary>
    public static bool BenchProven(PlcIdentityInfo? id) => id is not null && !IsEmu1(id) && ProofLabels.IsBenchProcessor(id.ProductName);

    /// <summary>Confirm label: proven, emulator, or "Not bench-proven on this processor ..." (all other 1100s and every 1400).</summary>
    public static string LabelFor(PlcIdentityInfo? id) => IsEmu1(id) ? EmulatorLabel : BenchProven(id) ? ProvenLabel : ProofLabels.NotProven;

    /// <summary>EMU1: captured sequence with admin fallback. Real PLCs: the captured PCCC sequence.</summary>
    public static IClearMemoryTransport TransportFor(PlcIdentityInfo? id) => Transport ?? (IsEmu1(id) ? new Emu1ClearMemory() : new PcccClearMemoryCaptured());

    /// <summary>Null for a 1763 EMU1 and every real MicroLogix 1100/1400. The 1400 emulator model (UNVERIFIED) is refused
    /// (ProofLabels.Unverified1400Emulator). NotMicroLogix when the identity is unknown or another family.</summary>
    public static string? Refuse(PlcIdentityInfo? id) =>
        ProofLabels.RefuseUnverified1400(id)
        ?? (IsEmu1(id) || ProofLabels.IsMicroLogix(ProofLabels.Catalog(id)) ? null : NotMicroLogix);

    public static int Sys0Checksum(string folder)
    {
        var f = Directory.GetFiles(folder).First(n => Path.GetFileName(n).StartsWith("file00_type02", StringComparison.OrdinalIgnoreCase));
        var b = File.ReadAllBytes(f);
        return b[0x2A] | (b[0x2B] << 8);
    }

    /// <summary>Shared first half (Logic and Studio500.BenchProof): target refusal, Engineer login + write switch, then the
    /// read-only backup upload, S2:1/S2:6 and the checksum for the confirm. Nothing is written. Throws DownloadAbortException
    /// when refused.</summary>
    public static ClearMemoryPrep Prepare(string host, int port, IEnumerable<string>? roles, PlcIdentityInfo? id, string? backupRoot = null)
    {
        if (!PlcWriteSwitch.CanSend(host, PlcWriteKind.ClearMemory, roles, null, out var reason)) throw new DownloadAbortException(reason + " Nothing was sent.");
        if (Refuse(id) is string no) throw new DownloadAbortException(no);
        var bak = PlcImageBackup.Run(host, port, backupRoot);
        int ck = Sys0Checksum(bak.Directory);
        var (s21, s26) = PlcFault.Read(host, port);
        var (cat, ser, frn) = PlcIdentityProbe.ParseProductName(id?.ProductName);
        string catalog = cat is null ? (id?.ProductName ?? "catalog not read") : cat + " Series " + ser + " FRN " + frn;
        string label = LabelFor(id);
        string confirm = "Clear Online Processor Memory?\n\nTarget: " + host + ":" + port + "\nCatalog: " + catalog
            + $"\nCurrent program checksum: 0x{ck:X4}\nBackup: {bak.Directory}\n" + label
            + "\n\nSelect OK to initialize/clear memory\nand close project";
        return new ClearMemoryPrep(bak, ck, s21, s26, catalog, label, confirm);
    }

    /// <summary>RSLogix order after the confirms (capture 4:06-4:07 PM): to Program if in Run (captured 0x80 01),
    /// then clear. Engineer login and the write switch are checked first. Returns the log lines.</summary>
    public static List<string> Run(string host, int port, IEnumerable<string>? roles, PlcIdentityInfo? id)
    {
        if (Refuse(id) is string no) throw new DownloadAbortException(no);
        if (!PlcWriteSwitch.CanSend(host, PlcWriteKind.ClearMemory, roles, null, out var reason)) throw new DownloadAbortException(reason);
        var transport = TransportFor(id);
        var log = new List<string>();
        using var c = EnipPcccClient.Connect(host, port);
        int Mode() { var w = c.ReadA2(2, 0x84, 1, 0, 2); return (w[0] | (w[1] << 8)) & 0x1F; }
        int mode = Mode();
        log.Add($"Before: mode 0x{mode:X2}");
        if (mode != 0x01)
        {
            // capture frame 7425: 0F 00 TNS 80 01
            var rep = c.ExecutePccc(PcccCommands.ModeChange(c.NextTns(), PcccCommands.OperandProgram), "mode", "0x80 01 Remote Program (capture frame 7425)", logWrites: true);
            if (rep.Length < 2 || rep[1] != 0) throw new DownloadAbortException("0x80 01 refused; memory not cleared");
            log.Add("sent 0x80 01 (Remote Program)");
            // RSLogix polls diagnostic status until Remote Program (frames 7429/7431); Logic polls S2:1 (4:44 PM: use S2:1).
            var until = DateTime.UtcNow.AddSeconds(5);
            while ((mode = Mode()) != 0x01 && DateTime.UtcNow < until) Thread.Sleep(100);
            if (mode != 0x01) throw new DownloadAbortException($"the processor is not in Remote Program after 0x80 01 (mode 0x{mode:X2}); memory not cleared");
            var w1 = c.ReadA2(2, 0x84, 1, 0, 2);
            log.Add($"S2:1 0x{w1[0] | (w1[1] << 8):X4} (Remote Program)");
        }
        transport.Clear(c, host, port);
        log.Add("cleared via " + transport.Name + " [" + transport.Source + "]");
        return log;
    }
}
