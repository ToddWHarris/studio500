// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.12.1 / Verify 1.2.13: RSLogix 500 force frames from the 1 Dec 2026 bench capture
// (frames.md, pcap force-frames-20261201-145839.pcapng). Force On / Off / Remove / Remove All
// bytes stay the same; Disable and Enable Forces are never sent on the MicroLogix 1100 or 1400.
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

static class ForceCaptureChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel)
        {
            var p = Path.Combine(root, "src", rel);
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }
        static string Hx(byte[] b) => Convert.ToHexString(b);

        Info("Logic 1.12.1: 1 Dec 2026 RSLogix force capture (frames.md)");
        C("LogicRevision.Version is 1.12.1 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.12.1"));
        C("VerifyRevision.Version is 1.2.13 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Ladder.Verify/VerifyRevision.cs"), "1.2.13"));

        // The 8 request frames from frames.md, same TNS as on the wire.
        C("1 Dec frame 12287 Force On O:0/4 (TNS 0x363C)",
            Hx(PlcForces.ForceFrame(0x363C, 'O', 0, 4, '1')) == "0F003C36AB0400A10000100010001000",
            Hx(PlcForces.ForceFrame(0x363C, 'O', 0, 4, '1')));
        C("1 Dec frame 13299 Force Off O:0/4 (TNS 0x3834)",
            Hx(PlcForces.ForceFrame(0x3834, 'O', 0, 4, '0')) == "0F003438AB0400A10000100000000000",
            Hx(PlcForces.ForceFrame(0x3834, 'O', 0, 4, '0')));
        C("1 Dec frame 14276 Remove Force O:0/4 (TNS 0x3A1B)",
            Hx(PlcForces.ForceFrame(0x3A1B, 'O', 0, 4, '.')) == "0F001B3AAB0400A10000100000001000",
            Hx(PlcForces.ForceFrame(0x3A1B, 'O', 0, 4, '.')));
        C("1 Dec frame 20780 Force On I:0/0 (TNS 0x46C6)",
            Hx(PlcForces.ForceFrame(0x46C6, 'I', 0, 0, '1')) == "0F00C646AB0401A20000010001000100",
            Hx(PlcForces.ForceFrame(0x46C6, 'I', 0, 0, '1')));
        C("1 Dec frame 28280 Force Off I:0/0 (TNS 0x5560)",
            Hx(PlcForces.ForceFrame(0x5560, 'I', 0, 0, '0')) == "0F006055AB0401A20000010000000000",
            Hx(PlcForces.ForceFrame(0x5560, 'I', 0, 0, '0')));
        C("1 Dec frame 29995 Force On I:0/2 (TNS 0x58B9)",
            Hx(PlcForces.ForceFrame(0x58B9, 'I', 0, 2, '1')) == "0F00B958AB0401A20000040004000400",
            Hx(PlcForces.ForceFrame(0x58B9, 'I', 0, 2, '1')));
        C("1 Dec frame 30313 Force On I:0/1 (TNS 0x5955)",
            Hx(PlcForces.ForceFrame(0x5955, 'I', 0, 1, '1')) == "0F005559AB0401A20000020002000200",
            Hx(PlcForces.ForceFrame(0x5955, 'I', 0, 1, '1')));
        C("1 Dec frame 33750 Remove All (TNS 0x6003)",
            Hx(PlcForces.RemoveAllFrame(0x6003)) == "0F000360630F",
            Hx(PlcForces.RemoveAllFrame(0x6003)));

        C("Force On / Off / Remove / Remove All builders are unchanged from the captured bytes (ForceOnFrame matches ForceFrame '1')",
            Hx(PlcForces.ForceOnFrame(0x363C, 'O', 0, 4)) == Hx(PlcForces.ForceFrame(0x363C, 'O', 0, 4, '1')));

        C("EnableDisableAvailable is false for a bench 1100, a 1400, the emulator, and null",
            !PlcForceService.EnableDisableAvailable(null)
            && !PlcForceService.EnableDisableAvailable(Id("1763-L16BWA B/9.00", 0x73029096, emu: false))
            && !PlcForceService.EnableDisableAvailable(Id("1766-L32BWA B/21.00", 0x22222222, emu: false))
            && !PlcForceService.EnableDisableAvailable(Id("1763-L16BWA B/9.00", 0, emu: true))
            && !ForceTable.EnableAvailable(true) && !ForceTable.DisableAvailable(true)
            && ForceTable.EnableDisableUnavailable == "Not available on MicroLogix 1100/1400, as in RSLogix"
            && PlcForces.EnableDisableUnavailable == ForceTable.EnableDisableUnavailable);

        bool threw = false; string? why = null;
        try { PlcForceService.DisableForces("192.0.2.250", 44818, new[] { "Engineer" }, Id("1763-L16BWA B/9.00", 0x73029096, emu: false)); }
        catch (DownloadAbortException ex) { threw = ex.Message == PlcForces.EnableDisableUnavailable; why = ex.Message; }
        bool threwEmu = false;
        try { PlcForceService.DisableForces("127.0.0.1", 44818, new[] { "Engineer" }, Id("1763-L16BWA B/9.00", 0, emu: true)); }
        catch (DownloadAbortException ex) { threwEmu = ex.Message == PlcForces.EnableDisableUnavailable; }
        C("DisableForces never sends 0F 41: it throws EnableDisableUnavailable for the bench 1100 and the emulator, with no connection",
            threw && threwEmu, why ?? "no throw");

        var svc = Src("Studio500.Core/Plc/PlcForces.cs");
        int iDisable = svc.IndexOf("public static byte DisableForces(string host, int port, IEnumerable<string>? roles, PlcIdentityInfo? id)", StringComparison.Ordinal);
        int iNext = iDisable < 0 ? -1 : svc.IndexOf("public static void Force(", iDisable, StringComparison.Ordinal);
        var disableBody = iDisable >= 0 && iNext > iDisable ? svc[iDisable..iNext] : "";
        C("PlcForceService.DisableForces does not call Transport or ExecutePccc",
            disableBody.Contains("throw new DownloadAbortException(PlcForces.EnableDisableUnavailable)", StringComparison.Ordinal)
            && !disableBody.Contains("ExecutePccc", StringComparison.Ordinal)
            && !disableBody.Contains("TransportFor", StringComparison.Ordinal)
            && !disableBody.Contains("Connect(", StringComparison.Ordinal),
            disableBody.Length.ToString());

        var ew = Src("Studio500.Desktop/EditorWrites.cs");
        C("Remove All confirm is the RSLogix text with Yes and No",
            ForceTable.RemoveAllConfirm == "Are you sure you want to remove all FORCES in the processor?"
            && ew.Contains("Ui.IconAsk(owner, title, ForceTable.RemoveAllConfirm, Ui.Icon.Warning, \"Yes\", \"No\") != \"Yes\"", StringComparison.Ordinal));
        C("DisableForcesOnline does not send and does not ask to disable in the processor",
            ew.Contains("await Ui.Message(owner, \"Disable Forces\", PlcForces.EnableDisableUnavailable);", StringComparison.Ordinal)
            && ew.Contains("return false;", StringComparison.Ordinal)
            && !ew.Contains("Disable forces in the processor?", StringComparison.Ordinal)
            && !ew.Contains("PlcForceService.DisableForces(", StringComparison.Ordinal));
        C("Force On/Off/Remove prompts still include the RSLogix caution; they no longer say inferred or not real-PLC verified",
            ew.Contains("q + \"\\n\\nImportant: \" + ForceTable.HelpWarning, Ui.Icon.Warning, \"OK\", \"Cancel\")", StringComparison.Ordinal)
            && !ew.Contains("OffInferred", StringComparison.Ordinal)
            && !ew.Contains("NotRealPlcVerified", StringComparison.Ordinal));

        var chrome = Src("Studio500.Desktop/EditorChrome.cs");
        var dw = Src("Studio500.Desktop/DataWindows.cs");
        C("Online bar and Force Table grey Enable and Disable and set the 1100/1400 tooltip",
            chrome.Contains("ToolTip.SetTip(mi, ForceTable.EnableDisableUnavailable)", StringComparison.Ordinal)
            && chrome.Contains("bool ed = spec.Name is \"Enable Forces\" or \"Disable Forces\";", StringComparison.Ordinal)
            && dw.Contains("b.IsEnabled = false;", StringComparison.Ordinal)
            && dw.Contains("ToolTip.SetTip(b, ForceTable.EnableDisableUnavailable)", StringComparison.Ordinal)
            && dw.Contains("if (name is \"Enable\" or \"Disable\")", StringComparison.Ordinal)
            && !dw.Contains("await dis();", StringComparison.Ordinal));

        C("0F 41 encoding is still documented in DisableForcesFrame but is not the send path",
            Hx(PlcForces.DisableForcesFrame(0x0102)) == "0F00020141"
            && svc.Contains("Logic 1.12.1 does not send this", StringComparison.Ordinal));
        C("no em dash in the new force strings",
            !PlcForces.EnableDisableUnavailable.Contains('\u2014')
            && !ForceTable.RemoveAllConfirm.Contains('\u2014')
            && !PlcForces.OffCaptured.Contains('\u2014')
            && !PlcForces.DisableFromManual.Contains('\u2014'));
    }

    static PlcIdentityInfo Id(string name, uint serial, bool emu)
    {
        uint s = emu ? BitConverter.ToUInt32(System.Text.Encoding.ASCII.GetBytes("EMU1")) : serial;
        return new PlcIdentityInfo(emu ? "127.0.0.1" : "192.0.2.250", 44818, emu ? PlcTargetKind.Emulator : PlcTargetKind.RealPlc, "test", DateTime.UtcNow, 1, 0x5A, null, s, name, null, null, null, null);
    }
}
