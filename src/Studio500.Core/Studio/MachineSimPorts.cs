// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
using Studio500.Core.Plc;

namespace Studio500.Core.Studio;

/// <summary>A loopback emulator the Launcher found: its EtherNet/IP port and, when its command line named one, its real
/// admin port (the emulator's own default is 17631 whatever --port says).</summary>
public readonly record struct LiveEmulator(int EnipPort, int? AdminPort);

/// <summary>What the Launcher passes to Machine Sim as --admin-port, or why it will not start it. Refuse = true: do not
/// start, show Notice. Otherwise AdminPort is always set (never left to Machine Sim's built-in 17631) and Notice, when
/// present, is shown to the user.</summary>
public readonly record struct MachineSimPortDecision(int? AdminPort, string? Notice, bool Refuse);

/// <summary>
/// Which emulator admin port Machine Sim's Operator Station should use (Launcher fix, 8 Dec 2026). Before, no matching
/// emulator meant Machine Sim silently used 17631, and a running emulator on its own port pair was given a guessed port.
/// Now: the running emulator's actual admin port; with none running, the port the Emulator tile will start on; a
/// MicroLogix 1400 program with no station emulator, or several emulators and no clear pick, says so.
/// </summary>
public static class MachineSimPorts
{
    public const int DefaultAdminPort = 17631;

    public static MachineSimPortDecision Decide(IReadOnlyList<LiveEmulator> live, int? lastStartedEnip, bool is1766)
    {
        if (is1766)
        {
            int stationAdmin = EmulatorProgramLoad.AdminPortForEnip(HmiLaunch.Station1400EnipPort) ?? 17651;
            foreach (var e in live)
                if (e.EnipPort == HmiLaunch.Station1400EnipPort)
                    return Actual(e);
            if (live.Count == 0) return new(stationAdmin, null, false);
            return new(stationAdmin,
                "This is a MicroLogix 1400 program, but no station emulator is running on 127.0.0.1:" + HmiLaunch.Station1400EnipPort
                + ". The emulator that is running is a different one, so Operator Station is pointed at 127.0.0.1:" + stationAdmin
                + ", where the station emulator starts (Start Station in Logic, or the Emulator tile).", false);
        }
        if (live.Count == 0) return new(DefaultAdminPort, null, false);
        int? picked = HmiLaunch.PickLiveEmulatorEnipPort(live.Select(e => e.EnipPort), lastStartedEnip);
        if (picked is not int p)
            return new(null, HmiLaunch.AmbiguousEmulatorMessage + " Machine Sim was not started.", true);
        foreach (var e in live)
            if (e.EnipPort == p) return Actual(e);
        return new(null, "The running emulator could not be identified. Machine Sim was not started.", true);
    }

    static MachineSimPortDecision Actual(LiveEmulator e)
    {
        int? admin = e.AdminPort ?? EmulatorProgramLoad.AdminPortForEnip(e.EnipPort);
        if (admin is not int a || a is < 1 or > 65535 || a == HmiLaunch.ForbiddenAdminPort || a == HmiLaunch.ForbiddenEnipPort)
            return new(null, "The emulator on 127.0.0.1:" + e.EnipPort + " has no usable admin port (17632 and 44819 are never used). Machine Sim was not started.", true);
        return new(a, null, false);
    }
}
