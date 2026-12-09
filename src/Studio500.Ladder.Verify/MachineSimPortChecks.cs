// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Launcher fix (8 Dec 2026): Machine Sim's Operator Station gets the running emulator's actual admin port, or the
// Launcher says why not. Pure rule checks (MachineSimPorts.Decide) plus source checks on the tile. Offline, no sockets.
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

public static class MachineSimPortChecks
{
    public static void Run(Action<string, bool, string> check, Action<string> info, string? repoRoot)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        {
            var none = new List<LiveEmulator>();
            var d0 = MachineSimPorts.Decide(none, null, false);
            C("Machine Sim port: no emulator running, 1100 program -> explicit 17631 (the Emulator tile's port), no refusal",
                d0 is { AdminPort: 17631, Refuse: false, Notice: null }, d0.ToString());
            var d1 = MachineSimPorts.Decide([new LiveEmulator(44818, null)], null, false);
            C("Machine Sim port: standard emulator 44818 -> 17631", d1 is { AdminPort: 17631, Refuse: false }, d1.ToString());
            var d2 = MachineSimPorts.Decide([new LiveEmulator(47911, 47912)], null, false);
            C("Machine Sim port: emulator on its own pair 47911 / 47912 -> its real admin port 47912 (not a guessed offset)",
                d2 is { AdminPort: 47912, Refuse: false, Notice: null }, d2.ToString());
            var d3 = MachineSimPorts.Decide([new LiveEmulator(47911, null)], null, false);
            C("Machine Sim port: emulator with no known admin port falls back to the standard rule for its ENIP port, never to 17631 blindly",
                d3.Refuse == (Studio500.Core.Plc.EmulatorProgramLoad.AdminPortForEnip(47911) is null) && (d3.Refuse || d3.AdminPort == 47911 - Studio500.Core.Plc.EmulatorProgramLoad.EnipAdminOffset), d3.ToString());
            var d4 = MachineSimPorts.Decide([new LiveEmulator(47911, 47912), new LiveEmulator(47921, 47922)], null, false);
            C("Machine Sim port: two non-standard emulators and no pick -> refused with the ambiguity message, nothing guessed",
                d4.Refuse && d4.AdminPort is null && d4.Notice!.Contains("More than one", StringComparison.Ordinal), d4.ToString());
            var d5 = MachineSimPorts.Decide([new LiveEmulator(47911, 47912), new LiveEmulator(47921, 47922)], 47921, false);
            C("Machine Sim port: the one the Emulator tile started last wins -> 47922", d5 is { AdminPort: 47922, Refuse: false }, d5.ToString());
            var d6 = MachineSimPorts.Decide([new LiveEmulator(47911, 17632)], null, false);
            C("Machine Sim port: an emulator whose admin port is 17632 is refused (that port is never used)", d6.Refuse && d6.AdminPort is null, d6.ToString());
            var d7 = MachineSimPorts.Decide(none, null, true);
            C("Machine Sim port: 1400 program, nothing running -> 17651 (where the station emulator starts), no notice", d7 is { AdminPort: 17651, Refuse: false, Notice: null }, d7.ToString());
            var d8 = MachineSimPorts.Decide([new LiveEmulator(44818, null)], null, true);
            C("Machine Sim port: 1400 program, only the 1100 emulator running -> 17651 plus a notice, not the 1100's 17631",
                d8.AdminPort == 17651 && !d8.Refuse && d8.Notice is { } n8 && n8.Contains("44838", StringComparison.Ordinal), d8.ToString());
            var d9 = MachineSimPorts.Decide([new LiveEmulator(44818, null), new LiveEmulator(44838, 17651)], null, true);
            C("Machine Sim port: 1400 program with the station emulator running -> 17651, no notice", d9 is { AdminPort: 17651, Notice: null, Refuse: false }, d9.ToString());
            if (repoRoot is not null)
            {
                var suiteSrc = Path.Combine(repoRoot, "src", "Studio500.Launcher", "SuiteLaunch.cs");
                if (File.Exists(suiteSrc))
                {
                    var su = File.ReadAllText(suiteSrc);
                    C("Machine Sim tile: StartMachineSim uses MachineSimPorts.Decide, refuses on Refuse, and always passes --admin-port when it has one; the silent 'Machine Sim uses 17631' fallback is gone",
                        su.Contains("MachineSimPorts.Decide(", StringComparison.Ordinal) && su.Contains("portPlan.Refuse", StringComparison.Ordinal)
                        && su.Contains("args.Add(\"--admin-port\")", StringComparison.Ordinal) && !su.Contains("Without --admin-port Machine Sim uses 17631", StringComparison.Ordinal), suiteSrc);
                    C("Machine Sim tile: the Launcher reads --admin-port from a running emulator's command line (ListLiveLoopbackEmulators)",
                        su.Contains("NamedPortArg(cmd, \"--admin-port\")", StringComparison.Ordinal) && su.Contains("ListLiveLoopbackEmulators()", StringComparison.Ordinal), suiteSrc);
                }
            }
        }

    }
}
