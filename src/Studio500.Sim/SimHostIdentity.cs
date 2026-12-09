// Copyright (c) Bartlow Enterprises. All rights reserved.
// Host identity guard (ML1400 job, 11/24/2026): a sim written for one controller family must not load into an emulator
// that reports the other family. the team's emulator today is a MicroLogix 1100 (ListIdentity "1763-L16BWA B/9.00",
// DownloadController.cs; /sim/status "catalog"). A 1766 sim needs his 1766 processor model.
namespace Studio500.Sim;

/// <summary>Capability flags for the Sim side. Static so the emulator host, the editor and Verify share one switch.</summary>
public static class SimCapabilities
{
    /// <summary>
    /// When true (default), a sim whose processor family differs from the identity the emulator reports is refused
    /// before load (a 1766 sim against an emulator that reports 1100 identity, and the other way round). Turning it off
    /// only skips this early check; the I/O layout and validator still refuse a controller mismatch.
    /// </summary>
    public static bool IdentityGuard { get; set; } = true;
}

public static class SimHostIdentity
{
    /// <summary>
    /// Null when the sim may load, else a user-facing reason. hostIdentity is what the emulator reports: a catalog
    /// ("1763-L16BWA"), a PCCC / ENIP product name ("1763-L16BWA B/9.00") or a processor type ("Bul.1763").
    /// When the host reports nothing recognisable the guard does not refuse (the layout check still runs).
    /// </summary>
    public static string? Check(string? simProcessor, string? hostIdentity, bool? guard = null)
    {
        if (!(guard ?? SimCapabilities.IdentityGuard)) return null;
        string? simFam = SimIoLayout.FamilyOf(simProcessor);
        string? hostFam = SimIoLayout.FamilyOf(hostIdentity);
        if (simFam is null || hostFam is null || simFam == hostFam) return null;
        string want = simFam == "1766" ? "the team's 1766 (MicroLogix 1400) emulator model" : "a MicroLogix 1100 (1763) emulator";
        return $"this sim is for {SimIoLayout.FamilyName(simFam)} {simProcessor?.Trim()} but the emulator reports {SimIoLayout.FamilyName(hostFam)} identity ({hostIdentity?.Trim()}); "
             + $"load it on {want}. Nothing was loaded.";
    }
}
