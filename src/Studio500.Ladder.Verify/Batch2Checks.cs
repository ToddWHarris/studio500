// Copyright (c) Bartlow Enterprises. All rights reserved.
// Batch 2 (11/24/2026), offline checks with no network: identity and Controller Properties (item 1), download
// prompt order (item 4), EMULATOR detection rules (item 5), comms icon and 10 s loss (item 6). The live emulator
// proofs for the same items are in verify-extra/batch2-check (in-process copy of the team's emulator on 127.0.0.1).
using Studio500.Core.Plc;

namespace Studio500.Ladder.Verify;

public static class Batch2Checks
{
    public static void Run(Action<string, bool, string> check, Action<string> info, LadderProgram bench)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);

        // item 5
        var real = PlcIdentityProbe.Classify("192.0.2.250", 44818, new EnipIdentity(1, 0x0E, 90, 9, 0, 0, 0x40123456, "1763-L16BWA B/9.00"), null, null);
        var emu = PlcIdentityProbe.Classify("127.0.0.1", 44818, new EnipIdentity(1, 0x0E, 90, 9, 0, 0, 0x31554D45, "1763-L16BWA B/9.00"), null, null);
        var health = PlcIdentityProbe.Classify("127.0.0.1", 44818, null, "List Identity ENIP status 0x00000001", "{\"ok\":true,\"enip\":\"127.0.0.1:44818\",\"name\":\"Studio 500 Emulator\"}");
        var unk = PlcIdentityProbe.Classify("192.0.2.250", 44818, null, "timeout", "{\"ok\":true,\"enip\":\"192.0.2.250:44818\"}");
        C("item 5: List Identity serial \"EMU1\" (0x31554D45) is EMULATOR; another serial is a real PLC",
            emu.IsEmulator && real.Kind == PlcTargetKind.RealPlc && emu.TargetLabel == "EMULATOR 127.0.0.1:44818" && real.TargetLabel == "PLC 192.0.2.250:44818");
        C("item 5: no List Identity reply on loopback + matching emulator /health is EMULATOR; off loopback /health is ignored (Unknown)",
            health.IsEmulator && unk.Kind == PlcTargetKind.Unknown);
        C("item 5: /health for another port does not match", !PlcIdentityProbe.HealthMatches("{\"ok\":true,\"enip\":\"127.0.0.1:44819\"}", "127.0.0.1", 44818, out _));

        // item 1
        var (cat, ser, frn) = PlcIdentityProbe.ParseProductName("1763-L16BWA B/9.00");
        C("item 1: product name parses to catalog, series, FRN (no hard-coded expected string)", cat == "1763-L16BWA" && ser == "B" && frn == "9.00"
            && PlcIdentityProbe.ParseProductName("Studio 500 Emulator").Catalog is null);
        var p1766 = new LadderProgram("STA", "Bul.1766     MicroLogix 1400 Series A", new[] { new ProgramFile(2, "MAIN", new List<Rung>()) }, new Dictionary<string, DataFile>());
        var mm = ControllerIdentityCheck.Mismatches(p1766, "1763-L16BWA B/9.00", cat, ser);
        C("item 1: 1766 project vs 1763 identity is a mismatch (shown, not hidden); BENCH_R0 vs the same identity is not",
            mm.Count == 1 && mm[0].StartsWith("Processor:") && ControllerIdentityCheck.Mismatches(bench, "1763-L16BWA B/9.00", cat, ser).Count == 0, string.Join(" | ", mm));
        C("item 1: Use PLC identity is refused across bulletins and allowed within one",
            ControllerIdentityCheck.CanUsePlcCatalog(p1766, "1763-L16BWA") is not null && ControllerIdentityCheck.CanUsePlcCatalog(p1766, "1766-L32BWAA") is null);
        C("item 1: Bul.1763 is a fixed catalog (Machine Sim uses the 1100 layout); Bul.1766 is not",
            ControllerIdentityCheck.IsFixedCatalog(bench) && ControllerIdentityCheck.SimCatalog(bench) == "1763-L16BWA" && !ControllerIdentityCheck.IsFixedCatalog(p1766) && ControllerIdentityCheck.SimCatalog(p1766) is null);
        C("item 1: series is read from the .SLC line (Series A), never assumed", ControllerIdentityCheck.ProjectSeries(p1766) == "A" && ControllerIdentityCheck.ProjectSeries(bench) == "B");
        var root = Root();
        if (root is not null)
        {
            var cpw = File.ReadAllText(Path.Combine(root, "src", "Studio500.Desktop", "ControllerPropertiesWindow.cs"));
            var cc = File.ReadAllText(Path.Combine(root, "src", "Studio500.Ladder", "ControllerCatalog.cs"));
            C("item 1: Controller Properties has no \"(catalog not chosen)\" and no \"Series B\" help text; catalog types carry no series",
                !cpw.Contains("(catalog not chosen)") && !cpw.Contains("Series B") && !cc.Contains("MicroLogix 1400 Series B\";") && cpw.Contains("Use PLC identity"));
        }

        // item 4
        C("item 4: download prompts from Run follow RSLogix: confirm, to PROG, progress, Change Back to Run, go online",
            string.Join(",", DownloadPrompts.Sequence(0x06)) == "Confirm,SwitchToProgram,Progress,BackToRun,GoOnline");
        C("item 4: from Program: no to-PROG prompt; after the download 'Do you want to switch the PLC to Run mode?' (decision 3:55 PM, Logic improvement), then go online; no go-online prompt when already online",
            string.Join(",", DownloadPrompts.Sequence(0x01)) == "Confirm,Progress,SwitchToRun,GoOnline" && DownloadPrompts.RunQuestion(0x01) == "Do you want to switch the PLC to Run mode?" && DownloadPrompts.RunQuestion(0x06) == "Change Back to Run Mode?" && !DownloadPrompts.Sequence(0x01, alreadyOnline: true).Contains(DownloadPrompts.Step.GoOnline));
        C("item 4/5: prompts name the target and its IP", DownloadPrompts.Confirm(DownloadPrompts.TargetName(emu), "P").Contains("EMULATOR 127.0.0.1:44818 (1763-L16BWA B/9.00)")
            && DownloadPrompts.BackToRun("PLC 192.0.2.250:44818").StartsWith("Change Back to Run Mode?"));

        // item 6
        var t0 = new DateTime(2026, 11, 24, 20, 0, 0, DateTimeKind.Utc);
        C("item 6: icon steps per good poll, freezes on a failed poll and offline",
            CommsIndicator.ActiveCell(true, true, 5) == 1 && CommsIndicator.ActiveCell(true, true, 6) == 2 && CommsIndicator.ActiveCell(true, false, 7) == -1 && CommsIndicator.ActiveCell(false, true, 7) == -1);
        C("item 6: comms loss only after more than 10 s without a good reply, only while online",
            !CommsIndicator.Lost(true, t0, t0.AddSeconds(10)) && CommsIndicator.Lost(true, t0, t0.AddSeconds(10.1)) && !CommsIndicator.Lost(false, t0, t0.AddSeconds(60)));
        var msg = CommsIndicator.LostMessage(false, "192.0.2.250:44818", new DateTime(2026, 11, 24, 15, 0, 5));
        C("item 6: fault text names PLC, IP and last good reply; Offline, edits kept, nothing written",
            msg.Contains("PLC at 192.0.2.250:44818") && msg.Contains("3:00:05 PM") && msg.Contains("Offline") && msg.Contains("edits are kept") && msg.Contains("nothing was written"));
        if (root is not null)
        {
            var mw = File.ReadAllText(Path.Combine(root, "src", "Studio500.Desktop", "MainWindow.cs"));
            C("item 6: MainWindow drops Offline before showing the comms fault window (GoOffline then Ui.Message)",
                mw.IndexOf("GoOffline();\n            _status.Text = \"Communication lost", StringComparison.Ordinal) > 0 && mw.Contains("CommsIndicator.LostMessage"));
        }
    }

    /// <summary>Items 7 and 12: CLR, function file operands, the 8 station SLCs (read-only), 1400 rung header.</summary>
    public static void RunImport(Action<string, bool, string> check, Action<string> info, string outDir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var clr = InstructionTable.Get("CLR");
        C("item 12: CLR is an output box: 1 Dest operand, 1 SLC arg, title Clear, field Dest (1763-RM001D p.194, 1766-RM001J p.138)",
            clr.Kind == DrawKind.Box && clr.Side == InstructionSide.Output && clr.Roles.SequenceEqual(new[] { OperandRole.Dest }) && clr.SlcArgs == 1
            && clr.Title == "Clear" && clr.BoxFields.Single().Label == "Dest" && clr.RmPage == 194 && clr.InPalette);
        var hr = SlcFormat.ParseOperand("RTC:0.HR");
        var dn = SlcFormat.ParseOperand("HSC:0/DN");
        var cs = SlcFormat.ParseOperand("cs0:0.4/0");
        C("item 12: RTC:0.HR is a FunctionFile operand (Function RTC, Element 0, Member HR) and writes back as RTC:0.HR",
            hr.Kind == OperandKind.FunctionFile && hr.Function == "RTC" && hr.Element == 0 && hr.Member == "HR" && hr.Text() == "RTC:0.HR" && !hr.IsAddress);
        C("item 12: HSC:0/DN (bit name) and CS0:0.4/0 (word 4, bit 0) parse; text is upper case as written",
            dn.Function == "HSC" && dn.Member == "/DN" && dn.Text() == "HSC:0/DN" && cs.Function == "CS0" && cs.Word == 4 && cs.Bit == 0 && cs.Text() == "CS0:0.4/0");
        bool Throws(string t) { try { SlcFormat.ParseOperand(t); return false; } catch (FormatException) { return true; } }
        C("item 12: unparseable operands are errors, never a silent Constant (RTC:0.XX, FOO:1.X, abc, N7:0.0.0)",
            Throws("RTC:0.XX") && Throws("FOO:1.X") && Throws("abc") && Throws("N7:0.0.0"));
        C("item 12: numbers still parse: 15 Immediate, 1.5 and 0.01 Constant",
            SlcFormat.ParseOperand("15").Kind == OperandKind.Immediate && SlcFormat.ParseOperand("1.5").Kind == OperandKind.Constant && SlcFormat.ParseOperand("0.01").Kind == OperandKind.Constant);
        var p1100 = new LadderProgram("T", "Bul.1763     MicroLogix 1100 Series B", new[] { new ProgramFile(2, "MAIN", new List<Rung> {
            new(0, SlcFormat.ParseRungText("SOR EQU RTC:0.HR 6 MOV 5 RTC:0.DOW EOR")), new(1, SlcFormat.ParseRungText("SOR XIC HSC:0/DN MOV PTOX:0.OF N7:0 EOR")) }) },
            new Dictionary<string, DataFile> { ["N7"] = new DataFile("N", 7, new int[4]) });
        var vi = ProgramVerifier.Verify(p1100, null).Where(i => i.Severity == Severity.Error).Select(i => i.Message).ToList();
        C("item 12: Verify: RTC:0.HR as EQU source is fine; MOV to RTC:0.DOW is an error (read-only, 1766-RM001J Table 12); PTOX on an 1100 is an error",
            !vi.Any(m => m.Contains("RTC:0.HR")) && vi.Any(m => m.Contains("read-only")) && vi.Any(m => m.Contains("PTOX is not a function file on ML1100")), string.Join(" | ", vi));

        // 1400 binary rung header (item 7)
        var body = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x08, 0x00, 0x01, 0x02 };
        var body7 = (byte[])body.Clone(); body7[1] = 0x07;
        bool refused7; try { BinaryCodec.SplitRungs(body7); refused7 = false; } catch (FormatException) { refused7 = true; }
        C("item 7: the binary rung splitter accepts the 1400 header 00 00 as well as the 1100 header 00 06, and still refuses 00 07",
            BinaryCodec.SplitRungs(body).Count == 1 && refused7);

        var dir = VerifyPaths.Stations + "/slc-20261124";
        if (!Directory.Exists(dir)) { info("- SKIP: station SLCs not on this box (" + dir + ")"); return; }
        var files = Directory.GetFiles(dir, "*.SLC").OrderBy(f => f).ToList();
        int ok = 0, ident = 0, errs = 0; var failures = new List<string>();
        LadderProgram? first = null;
        foreach (var f in files)
        {
            try
            {
                var p = LadderApi.Load(f);
                ok++;
                errs += LadderApi.Verify(p).Count(i => i.Severity == Severity.Error);
                if (SlcFormat.Write(p) == File.ReadAllText(f, System.Text.Encoding.Latin1)) ident++;
                first ??= p;
            }
            catch (Exception ex) { failures.Add(Path.GetFileName(f) + ": " + ex.Message); }
        }
        C("item 12: all 8 station SLCs load through LadderApi.Load", ok == files.Count && files.Count == 8, string.Join(" | ", failures));
        C("item 12: the 8 station SLCs give 0 Verify errors", errs == 0, $"({errs})");
        C("item 7: all 8 station SLCs save byte-identical when nothing changed", ident == files.Count, $"({ident} of {files.Count})");
        if (first is null) return;
        var hsc = first.UnparsedDataSections.FirstOrDefault(u => u.Name == "HSC0:0").RawBody ?? "";
        C("item 7: multi-entry function file HSC0 keeps entries HSC0:0, HSC0:1 and HSC0:2 (blank lines between entries)",
            hsc.Contains("% HSC0:1  %") && hsc.Contains("% HSC0:2  %"));
        // writer alone (no original text): the reloaded program keeps forces, output comments and the HSC entries
        var bare = first.Clone(); bare.SlcOriginalText = null; bare.SlcLoadFingerprints = null;
        var re = SlcFormat.Parse(SlcFormat.Write(bare), "bare");
        C("item 7: a fresh write (no original text) reloads with the same rungs, forces, output comments and HSC0 entries",
            Canon.Logic(re) == Canon.Logic(first) && re.ForceSections.Count == first.ForceSections.Count && re.OutputComments.Count == first.OutputComments.Count
            && (re.UnparsedDataSections.FirstOrDefault(u => u.Name == "HSC0:0").RawBody ?? "").Contains("% HSC0:2  %"));
        // one edited rung: only that rung's section changes
        var ed = first.Clone();
        var r0 = ed.File(2).Rungs[1];
        ed.File(2).Rungs[1] = new Rung(r0.Number, SlcFormat.ParseRungText("SOR JSR 11 EOR")) { Comment = r0.Comment };
        var a = SlcSections.Split(SlcFormat.Write(first)); var b = SlcSections.Split(SlcFormat.Write(ed));
        var diff = a.Zip(b).Where(z => z.First.Text != z.Second.Text).Select(z => z.First.Key).ToList();
        C("item 7: editing one rung rewrites only that rung's section; the rest of the file stays as exported",
            a.Count == b.Count && diff.Count == 1 && diff[0] == "LADDER 2|% Rung: 1 %", string.Join(", ", diff));
    }

    static string? Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "Studio500.Desktop"))) d = d.Parent;
        return d?.FullName;
    }
}
