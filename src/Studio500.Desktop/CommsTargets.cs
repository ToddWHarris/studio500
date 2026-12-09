// Copyright (c) Bartlow Enterprises. All rights reserved.
// Shared access to the local RSLinx-style station list for the editor and Setup.
using Studio500.Core.Plc;

namespace Studio500.Desktop;

static class CommsTargets
{
    public static string ConnectionsPath => PlcConnectionStore.ResolvePath();

    public static PlcConnectionFile Load() => PlcConnectionStore.LoadOrSeed(ConnectionsPath);

    public static PlcStation? Selected() => PlcConnectionStore.Selected(Load());

    /// <summary>The comms path of the selected station (our own stack unless the station says RSLinx).</summary>
    public static Studio500.Core.Plc.CommsRoute Route => Studio500.Core.Plc.CommsRoute.Of(Selected());

    public static string Ip => Selected()?.Ip ?? OnlineMonitor.DefaultIp;

    public static int Port
    {
        get
        {
            var s = Selected();
            return s is { Port: > 0 } ? s.Port : OnlineMonitor.DefaultPort;
        }
    }

    public static string StatusLine()
    {
        var s = Selected();
        if (s is null) return "No communications target selected. Open Communications > Configure Drivers.";
        return "Target: " + s.Name + "  " + (s.IsRsLinx ? "RSLinx Classic [" + s.RsLinxTopic + "] " + s.Ip : s.Ip + ":" + s.Port) + "  " + s.ProcessorType + "  -  " + PlcConnectionStore.WritePolicyText(s);
    }
}
