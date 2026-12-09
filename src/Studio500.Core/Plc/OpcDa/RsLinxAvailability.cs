// Copyright (c) Bartlow Enterprises. All rights reserved.
// Plain-reason check that the RSLinx Classic comms path can be used here. Never throws; always returns text.
namespace Studio500.Core.Plc.OpcDa;

public sealed record RsLinxAvailabilityResult(bool Ok, string Text, string? ServerStatus = null);

public static class RsLinxAvailability
{
    public const string LiteHint = "RSLinx Classic Lite has no OPC or DDE server. Single Node, OEM and Gateway editions do.";

    /// <summary>Static checks only (no server is started): platform, registration, installed edition text.</summary>
    public static RsLinxAvailabilityResult CheckStatic(IOpcDaConnector c, RsLinxConfig cfg, string progId = RsLinxConfig.DefaultProgId)
    {
        if (c.PlatformRefusal is string p) return new(false, p);
        if (cfg.Unavailable is string u) return new(false, u);
        if (!c.IsRegistered(progId))
            return new(false, "The RSLinx OPC server '" + progId + "' is not registered on this computer. " + LiteHint);
        return new(true, "RSLinx Classic " + (cfg.InstalledVersion ?? "(version not read)") + ", edition text '" + (cfg.InstallationVersionText ?? "not read")
            + "', OPC server '" + progId + "' is registered. " + cfg.Topics.Count + " topic(s) configured.");
    }

    /// <summary>Static checks, then connects to the OPC server (this starts RSLinx Classic if it is not running) and reads its status.</summary>
    public static RsLinxAvailabilityResult CheckLive(IOpcDaConnector c, RsLinxConfig cfg, string progId = RsLinxConfig.DefaultProgId)
    {
        var s = CheckStatic(c, cfg, progId);
        if (!s.Ok) return s;
        try
        {
            using var session = c.Connect(progId);
            var st = session.GetStatus();
            string text = st.StateText + (st.Vendor.Length > 0 ? ", " + st.Vendor : "") + ", version " + st.Major + "." + st.Minor + "." + st.Build;
            return st.State == 1
                ? new(true, s.Text + " The OPC server answered: " + text + ".", text)
                : new(false, "The RSLinx OPC server answered but is not running: " + text + ".", text);
        }
        catch (OpcDaUnavailableException ex) { return new(false, ex.Message + " " + LiteHint); }
        catch (Exception ex) { return new(false, "The RSLinx OPC server could not be used: " + ex.Message + ". " + LiteHint); }
    }
}
