// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Offline checks for Logic 1.7.1 Download to a loopback emulator. No network, no PLC contact.

using Studio500.Core.Plc;

namespace Studio500.Ladder.Verify;

static class EmulatorDownloadChecks
{
    public static void Run(Action<string, bool, string?> C, Action<string> Info, string? repoRoot = null)
    {
        Info("Logic 1.7.1 Download-to-emulator policy (offline)");
        void Cc(string l, bool c) => C(l, c, "");


        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            var rev = Path.Combine(repoRoot, "src", "Studio500.Desktop", "LogicRevision.cs");
            C("1.7.4+: LogicRevision.Version is 1.7.4 or later (now 1.8.0)",
                File.Exists(rev) && PunchListChecks.VersionAtLeast(File.ReadAllText(rev), "1.8.0"), rev);
        }

        Cc("1.7.1: official ENIP-admin offset is 27187",
            EmulatorProgramLoad.EnipAdminOffset == 27187
            && EmulatorProgramLoad.AdminPortForEnip(44818) == 17631
            && EmulatorProgramLoad.AdminPortForEnip(44838) == 17651
            && EmulatorProgramLoad.AdminPortForEnip(44858) == 17671
            && EmulatorProgramLoad.AdminPortForEnip(44868) == 17681);

        Cc("1.7.1: forbidden ports 44819 and 17632 have no admin mapping",
            EmulatorProgramLoad.AdminPortForEnip(44819) is null
            && EmulatorProgramLoad.AdminPortForEnip(17632) is null
            && EmulatorProgramLoad.AdminPortForEnip(44819 + EmulatorProgramLoad.EnipAdminOffset) is null);

        Cc("1.7.1: loopback hosts are 127.0.0.1, ::1, and localhost only",
            EmulatorProgramLoad.IsLoopbackHost("127.0.0.1")
            && EmulatorProgramLoad.IsLoopbackHost("::1")
            && EmulatorProgramLoad.IsLoopbackHost("localhost")
            && !EmulatorProgramLoad.IsLoopbackHost("192.0.2.250")
            && !EmulatorProgramLoad.IsLoopbackHost("192.0.2.251")
            && !EmulatorProgramLoad.IsLoopbackHost("192.0.2.70")
            && !EmulatorProgramLoad.IsLoopbackHost("0.0.0.0"));

        uint emu1 = BitConverter.ToUInt32(System.Text.Encoding.ASCII.GetBytes("EMU1"));
        var emu = new PlcIdentityInfo("127.0.0.1", 44868, PlcTargetKind.Emulator, "test", DateTime.UtcNow,
            1, 14, "1.0", emu1, "1766-L32BWA B/21.00", "1766-L32BWA", "B", "21.00", null);
        var real250 = new PlcIdentityInfo("192.0.2.250", 44818, PlcTargetKind.RealPlc, "test", DateTime.UtcNow,
            1, 14, "9.00", 0x12345678, "1763-L16BWA B/9.00", "1763-L16BWA", "B", "9.00", null);
        var real251 = new PlcIdentityInfo("192.0.2.251", 44818, PlcTargetKind.RealPlc, "test", DateTime.UtcNow,
            1, 14, "21.00", 0x11111111, "1766-L32BWA B/21.00", "1766-L32BWA", "B", "21.00", null);

        Cc("1.7.1: admin load is used for a loopback emulator, including 1766",
            EmulatorProgramLoad.ShouldUseAdminLoad("127.0.0.1", 44868, emu)
            && EmulatorProgramLoad.ShouldUseAdminLoad("localhost", 44818, emu with { Port = 44818 }));

        Cc("1.7.1: admin load is refused for a real PLC (.250 and .251) and for non-loopback",
            !EmulatorProgramLoad.ShouldUseAdminLoad("192.0.2.250", 44818, real250)
            && !EmulatorProgramLoad.ShouldUseAdminLoad("192.0.2.251", 44818, real251)
            && !EmulatorProgramLoad.ShouldUseAdminLoad("192.0.2.70", 44818, emu with { Host = "192.0.2.70" })
            && EmulatorProgramLoad.RefusalForAdminLoad("192.0.2.250", 44818, real250) is not null);

        Cc("1.7.1: admin load is not used without an emulator identity",
            !EmulatorProgramLoad.ShouldUseAdminLoad("127.0.0.1", 44818, real250 with { Host = "127.0.0.1" })
            && !EmulatorProgramLoad.ShouldUseAdminLoad("127.0.0.1", 44818, null));

        Cc("1.7.1: the load progress phase is Logic wording, not an RSLogix library string",
            EmulatorProgramLoad.LoadingPhase == "Loading the program into the emulator"
            && !DownloadPrompts.DownloadConfirm("P", "T", null, "E", "C", null).Contains(EmulatorProgramLoad.LoadingPhase, StringComparison.Ordinal)
            && SourceFlagsThePhaseAsLogicWording(repoRoot));

        Cc("1.7.1: unverified 1400 PCCC refusal is unchanged for a 1766 emulator identity (PCCC path stays closed)",
            ProofLabels.RefuseUnverified1400(emu) is not null);
    }

    static bool SourceFlagsThePhaseAsLogicWording(string? repoRoot)
    {
        if (string.IsNullOrWhiteSpace(repoRoot)) return true; // constant check above still applies
        var path = Path.Combine(repoRoot, "src", "Studio500.Core", "Plc", "EmulatorProgramLoad.cs");
        if (!File.Exists(path)) return false;
        var s = File.ReadAllText(path);
        return s.Contains("not in the RSLogix 500", StringComparison.Ordinal)
            && s.Contains("Flagged: Logic wording", StringComparison.Ordinal);
    }
}
