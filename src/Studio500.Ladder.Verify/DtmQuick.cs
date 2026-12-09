// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section 25 quick modes (was 24 on dtm-find; renumbered at release integration, online edit keeps 24) (5 Dec 2026):
//   --dtm [--out DIR]                 offline section 25 only (same checks as the full run).
//   --dtm-online PORT [--out DIR]     data monitor, data writes and forces against a LOOPBACK emulator on 127.0.0.1:PORT.
// The online mode connects ONLY to 127.0.0.1 (hard-coded). It writes one T4 .PRE word (inside the owner's writable set, restored
// to its read value after), forces I:0/0 and O:0/0, then Remove All, and confirms S2:1 bit 6 (Forces Installed) clears.
using Studio500.Core.Plc;
using Studio500.Core.Security;
using Studio500.Ladder;
using Microsoft.Extensions.Logging.Abstractions;

namespace Studio500.Ladder.Verify;

static class DtmQuick
{
    public static int Run(string[] argv)
    {
        string? Arg(string n) { int i = Array.IndexOf(argv, n); return i >= 0 && i + 1 < argv.Length ? argv[i + 1] : null; }
        var outDir = Path.GetFullPath(Arg("--out") ?? Path.Combine(Path.GetTempPath(), "studio500-verify-dtm"));
        Directory.CreateDirectory(outDir);
        var report = new List<string> { "# Verify section 25 quick run", "", $"Run {DateTime.Now:yyyy-MM-dd h:mm:ss tt} local time.", "" };
        int pass = 0, fail = 0;
        void Check(string l, bool c, string? d) { if (c) pass++; else fail++; var line = $"- {(c ? "PASS" : "FAIL")}: {l}{(string.IsNullOrEmpty(d) ? "" : " " + d)}"; report.Add(line); Console.WriteLine(line); }
        void Info(string s) { report.Add(s); Console.WriteLine(s); }
        string? root = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "Studio500.sln"))) { root = d.FullName; break; }
        if (argv.Contains("--dtm-online"))
        {
            if (!int.TryParse(Arg("--dtm-online"), out int port) || port <= 0) { Console.Error.WriteLine("--dtm-online PORT (127.0.0.1 only)"); return 2; }
            Info($"## 25-online. Data monitor, data writes and forces against the emulator at 127.0.0.1:{port} (loopback only)"); Info("");
            Online(Check, Info, port).GetAwaiter().GetResult();
        }
        else
        {
            Info("## 25. Data table monitor Columns / Usage, Force List, Search Find / Replace"); Info("");
            DtmFindChecks.Run(Check, Info, root);
        }
        Info(""); Info($"**{pass} PASS, {fail} FAIL**");
        File.WriteAllText(Path.Combine(outDir, "verify-report-dtm.md"), string.Join("\n", report) + "\n");
        return fail == 0 ? 0 : 1;
    }

    const string Host = "127.0.0.1";

    static async Task<LiveTable> Poll(LadderProgram p, int port)
    {
        var live = new LiveTable();
        live.ClearFiles();
        using var reader = new MicroLogixReader(Host, port, "", 3000, NullLogger<MicroLogixReader>.Instance);
        foreach (var item in OnlinePollPlan.For(p))
        {
            var r = item.Record ? await reader.ReadRecordWordsAsync(item.LibName, item.Count, CancellationToken.None)
                                : await reader.ReadWordsAsync(item.LibName, item.Count, CancellationToken.None);
            if (r.Ok && r.Words is not null) live.SetWords(item.Key, item.DestIndex, r.Words);
        }
        live.Online = true;
        live.RefreshStatusFields();
        return live;
    }

    static async Task Online(Action<string, bool, string?> C3, Action<string> Info, int port)
    {
        void C(string l, bool c, string? d = null) => C3(l, c, d);
        var sta = Batch164Checks.FindStationA() ?? "";
        if (!File.Exists(sta)) { Info("SKIP: station A fixture missing (--slc / --stationA, STUDIO500_STATION_SLC, or samples/SAMPLE-101 / data next to the install)"); return; }
        Info("station A fixture: " + sta);
        var p = LadderApi.LoadSlc(sta);
        var id = await PlcIdentityProbe.ProbeAsync(Host, port);
        Info($"Identity: {id.ProductName} serial {id.SerialText} kind {id.Kind} {id.Error}");
        // Safety is the hard-coded loopback host. Release integration (5 Dec 2026): the emulator identity uses release's Emulator 1.4.1
        // serial rule (OnlineEditTargetPolicy.IsEmulatorTarget: EMU1, or a generated serial starting "EM"; an instance carrying the
        // bench serial counts as a real PLC). Nothing below runs unless the target passes it.
        C("target is loopback 127.0.0.1 (never a PLC address)", id.Host == Host && PlcIdentityProbe.IsLoopbackHost(id.Host), id.TargetLabel);
        bool emu = OnlineEditTargetPolicy.IsEmulatorTarget(Host, port, id);
        C("identity: the target is the Studio 500 Emulator under the 1.4.1 serial rule (EMU1 or a generated EM serial, not the bench serial)", emu, id.SerialText);
        if (!emu) { Info("Stopped: the target is not recognised as the loopback emulator, so no writes or forces were sent."); return; }

        // Monitor
        var live = await Poll(p, port);
        int liveFiles = p.Data.Keys.Count(k => live.ReadCount(k) > 0);
        C($"monitor: live words read for {liveFiles} of {p.Data.Count} data files", liveFiles > 0);
        foreach (var k in new[] { "O0", "I1", "S2", "B3", "N7" }.Where(p.Data.ContainsKey))
        {
            var view = LiveView.Compose(p.Data[k], live, out int unread, out var src);
            C($"monitor: {k} shows live values ({src}, {unread} unread)", src is LiveSource.Live or LiveSource.PartlyLive);
        }
        var tKey = p.Data.Keys.FirstOrDefault(k => p.Data[k].TypeName == "T" && p.Data[k].ElementCount > 0);
        if (tKey is not null)
        {
            var tv = LiveView.Compose(p.Data[tKey], live, out _, out var tsrc);
            C($"monitor: {tKey} live in Hex radix with 1 per row formats PRE", tsrc != LiveSource.File && DataTableEdit.FormatCell(tv, 0, DataTableEdit.Columns("T", DataRadix.Hex).First(c => c.Id == "PRE"), DataRadix.Hex).Length > 0);
        }
        if (p.Data.TryGetValue("N7", out var n7f))
        {
            var nv = LiveView.Compose(n7f, live, out _, out _);
            C("monitor: N7 live at 10 per row matches one per row cell for cell", Enumerable.Range(0, nv.Words.Count).All(i => DataColumnsLayout.FormatCell(nv, DataRadix.Decimal, 10, i / 10, i % 10) == DataTableEdit.FormatCell(nv, i, DataTableEdit.Columns("N", DataRadix.Decimal)[1], DataRadix.Decimal)));
        }

        // Writes: refusals (no network for these; CanSend checks first)
        C("write refused with no role (monitor only)", !PlcWriteSwitch.CanSend(Host, PlcWriteKind.DataWrite, Array.Empty<string>(), tKey + ":0.PRE", out _));
        C("write refused outside the writable set (N7:0)", !PlcWriteSwitch.CanSend(Host, PlcWriteKind.DataWrite, new[] { UserStore.OperatorRole }, "N7:0", out var why1), why1);
        C("write refused to a host that is not the bench or loopback (no packet sent)", !PlcWriteSwitch.CanSend("10.0.0.9", PlcWriteKind.DataWrite, new[] { UserStore.OperatorRole }, tKey + ":0.PRE", out _));
        if (tKey is not null && PcccAddress.TryParse(tKey + ":0.PRE", out var pre, out _) && pre is not null)
        {
            int? before = live.GetWord(tKey, 1);
            C($"write: {tKey}:0.PRE read live ({before})", before is not null);
            if (before is int b0)
            {
                short nv = (short)(b0 == 32767 ? b0 - 1 : b0 + 1);
                var svc = new PlcCommandService();
                try
                {
                    svc.SendWord(Host, port, pre, nv, new[] { UserStore.OperatorRole });
                    var l2 = await Poll(p, port);
                    C($"write: Operator write {tKey}:0.PRE = {nv} reads back live", l2.GetWord(tKey, 1) is int v && (short)v == nv);
                }
                catch (Exception ex) { C("write: Operator write of .PRE", false, ex.Message); }
                finally
                {
                    try { svc.SendWord(Host, port, pre, (short)b0, new[] { UserStore.OperatorRole }); } catch { }
                    var l3 = await Poll(p, port);
                    C($"write: {tKey}:0.PRE restored to {(short)b0}", l3.GetWord(tKey, 1) is int v3 && (short)v3 == (short)b0);
                }
            }
        }

        // Forces
        var eng = new[] { UserStore.EngineerRole };
        bool ml1400 = ProofLabels.IsMl1400(ProofLabels.Catalog(id));
        try { PlcForceService.RemoveAll(Host, port, eng, id); } catch (Exception ex) { Info("pre-clean Remove All: " + ex.Message); }
        try
        {
            PlcForceService.Force(Host, port, eng, id, 'I', 0, 0, 0, '1');
            var snap = new ForceSnapshot();
            var (on, off) = PlcForceService.Read(Host, port, id, 'I'); snap.Set('I', on, off);
            var rows = ForceList.Processor(snap);
            C("force: I:0/0 Force On installed and listed in the Force List (processor)", rows.Any(r => r.Address == "I:0/0" && r.State == '1'), ForceList.Text(rows).Trim());
            var l = await Poll(p, port);
            C("force: S2:1 bit 6 Forces Installed is set (status readout 'Forces Installed')", l.ForcesInstalled == true, "S2:1=" + l.GetWord("S2", 1));
        }
        catch (Exception ex) { C("force: I:0/0 Force On", false, ex.Message); }
        try
        {
            PlcForceService.Force(Host, port, eng, id, 'O', 0, 0, 0, '1');
            var (on, off) = PlcForceService.Read(Host, port, id, 'O');
            var snap = new ForceSnapshot(); snap.Set('O', on, off);
            C("force: O:0/0 Force On accepted by the emulator (slot 0 output label: bench verified on the 1400)", ForceList.Processor(snap).Any(r => r.Address == "O:0/0" && r.Verification == ForceList.OutputSlot0));
            PlcForceService.Force(Host, port, eng, id, 'O', 0, 0, 0, '0');
            (on, off) = PlcForceService.Read(Host, port, id, 'O'); snap.Set('O', on, off);
            C("force: O:0/0 Force Off shows as Forced OFF", ForceList.Processor(snap).Any(r => r.Address == "O:0/0" && r.State == '0'));
        }
        catch (Exception ex) { C("force: O:0/0 Force On / Off on the emulator", false, ex.Message); }
        bool slotRefused = false;
        try { PlcForceService.Force(Host, port, eng, id, 'I', 1, 0, 0, '1'); } catch (Exception ex) { slotRefused = ex.Message.Contains("slot 0", StringComparison.OrdinalIgnoreCase); }
        C("force: expansion slot force is refused before sending (not mapped)", slotRefused);
        bool engOnly = false;
        try { PlcForceService.Force(Host, port, new[] { UserStore.OperatorRole }, id, 'I', 0, 0, 1, '1'); } catch (Exception) { engOnly = true; }
        C("force: refused without the Engineer role", engOnly);
        try
        {
            PlcForceService.RemoveAll(Host, port, eng, id);
            var snap = new ForceSnapshot();
            foreach (var io in new[] { 'I', 'O' }) { var (on, off) = PlcForceService.Read(Host, port, id, io); snap.Set(io, on, off); }
            var l = await Poll(p, port);
            C("force: Remove All leaves no forces (Force List empty) and S2:1 bit 6 clear", !snap.Any && ForceList.Processor(snap).Count == 0 && l.ForcesInstalled == false, "S2:1=" + l.GetWord("S2", 1));
        }
        catch (Exception ex) { C("force: Remove All", false, ex.Message); }
        Info("ML1400 identity: " + ml1400);
    }
}
