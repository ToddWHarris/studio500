// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 23 Dec 2026: ladder operand right-click menu Toggle Bit.
using Studio500.Core.Plc;
using Studio500.Core.Security;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

public static class ToggleBitMenuChecks
{
    public static void Run(Action<string, bool, string> check, Action<string> info, string? stationSlc)
    {
        info(""); info("## Ladder operand menu: Toggle Bit (23 Dec 2026)"); info("");
        foreach (var a in new[] { "B3:19/2", "I:0/3", "I:0.0/3", "O:2/9", "O:2.0/9", "N7:0/3", "S:1/5", "T4:0/DN", "C5:0/DN", "R6:0/DN" })
            check("Toggle Bit: " + a + " is a bit address", LadderToggleBit.IsBitAddress(a), "");
        foreach (var a in new[] { "N7:0", "T4:0", "T4:0.ACC", "B3:19", "T4:0.PRE", "B3:[N7:0]/2", "#N7:0", "5", "" })
            check("Toggle Bit: '" + a + "' is not a bit address (not offered)", !LadderToggleBit.IsBitAddress(a), "");

        string? root = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Studio500.Desktop"))) { root = d.FullName; break; }
        string Src(string rel) => root is null ? "" : File.ReadAllText(Path.Combine(root, "src", rel));
        var menu = Src("Studio500.Desktop/MainWindow.RungMenu.cs");
        var tb = Src("Studio500.Desktop/MainWindow.ToggleBit.cs");
        check("ladder operand menu adds Toggle Bit (after Goto DataTable, before the force items)",
            menu.Contains("ToggleBitMenuItem(addr)", StringComparison.Ordinal)
            && menu.IndexOf("ToggleBitMenuItem(addr)", StringComparison.Ordinal) < menu.IndexOf("var forceItems = ForceMenuItems(addr)", StringComparison.Ordinal), root ?? "");
        check("ladder Toggle Bit online uses the existing data write path (EditorWrites.WriteData)",
            tb.Contains("_writes.WriteData(this, _monitor, addr, next", StringComparison.Ordinal), "");
        check("ladder Toggle Bit is offered only for bit addresses",
            tb.Contains("if (LadderToggleBit.BitOperand(addr) is null) return null;", StringComparison.Ordinal), "");

        if (stationSlc is not null && File.Exists(stationSlc))
        {
            var p = SlcFormat.Load(stationSlc);
            var op = LadderToggleBit.BitOperand("B3:19/2")!;
            bool b0 = LadderToggleBit.ProjectBit(p, op)!.Value;
            var s1 = LadderToggleBit.FlipOffline(p, op, out var e1);
            bool b1 = LadderToggleBit.ProjectBit(p, op)!.Value;
            var s2 = LadderToggleBit.FlipOffline(p, op, out _);
            bool b2 = LadderToggleBit.ProjectBit(p, op)!.Value;
            check("offline Toggle Bit flips B3:19/2 in the project data table and back", b1 != b0 && b2 == b0 && s1 == (b1 ? "1" : "0") && s2 == (b2 ? "1" : "0"), e1 ?? "");
            foreach (var a in new[] { "T4:0/DN", "O:2/9", "I:1/8", "N7:0/3" })
            {
                if (LadderToggleBit.BitOperand(a) is not { } o) { check("offline flip " + a, false, "not a bit"); continue; }
                var before = LadderToggleBit.ProjectBit(p, o);
                if (before is null) { info("INFO: " + a + " is not in this project's data table; offline flip not checked"); continue; }
                LadderToggleBit.FlipOffline(p, o, out var e);
                var after = LadderToggleBit.ProjectBit(p, o);
                LadderToggleBit.FlipOffline(p, o, out _);
                check("offline Toggle Bit flips " + a + " and back", after == !before && LadderToggleBit.ProjectBit(p, o) == before, e ?? "");
            }
        }
        else info("INFO: station .SLC not given (STUDIO500_TOGGLE_SLC); offline flip checks skipped");

        // Loopback-only internal B-bit policy check: real PLCs (allowlisted or not) stay blocked.
        var opRoles = new[] { UserStore.OperatorRole };
        check("PlcWriteSwitch: loopback allows internal B-file bit B3:19/2 for online Toggle Bit",
            PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, opRoles, "B3:19/2", out _), "");
        check("PlcWriteSwitch: loopback still blocks B3:19 word, I:0/0, O:0/0, S:1/5, N7:0, F8:0",
            !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, opRoles, "B3:19", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, opRoles, "I:0/0", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, opRoles, "O:0/0", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, opRoles, "S:1/5", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, opRoles, "N7:0", out _)
            && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, opRoles, "F8:0", out _), "");
        check("PlcWriteSwitch: non-loopback real PLC still blocks B3:19/2",
            !PlcWriteSwitch.CanSend("192.0.2.10", PlcWriteKind.DataWrite, opRoles, "B3:19/2", out _), "");
        {
            var prevAccess = PlcAccessSettings.PathOverride;
            var tmpAccess = Path.Combine(Path.GetTempPath(), "s5-tb-allow-" + Environment.ProcessId + ".json");
            try
            {
                File.WriteAllText(tmpAccess, """{"allowedWriteIps":["192.0.2.250"]}""");
                PlcAccessSettings.PathOverride = tmpAccess;
                check("PlcWriteSwitch: allowlisted bench PLC still blocks B3:19/2 (T/C .PRE writable set unchanged)",
                    !PlcWriteSwitch.CanSend("192.0.2.250", PlcWriteKind.DataWrite, opRoles, "B3:19/2", out _), "");
            }
            finally { PlcAccessSettings.PathOverride = prevAccess; try { File.Delete(tmpAccess); } catch { } }
        }
    }
}
