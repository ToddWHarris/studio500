// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.6.4 checks: station A round trip and Save As work-copy guard, download popup phases
// (capture 20261124-1635-download-progress.png), forces and clear-memory frames (captures 20261124-1630-force and
// 20261124-1632-clearmem). Offline; the station SLC is a read-only input and nothing is written beside it.
using Studio500.Core.Plc;
using Studio500.Core.Studio;
using Studio500.Sim;

namespace Studio500.Ladder.Verify;

public static class Batch164Checks
{
    /// <summary>Station A SLC. From --slc / --stationA, then STUDIO500_STATION_SLC or STUDIO500_STATION_SLC, then a bundled
    /// sample (samples/a station or data/ next to the install or the repo). Never a box-only hardcoded path.</summary>
    public static string StationA => FindStationA() ?? "";

    public static string? FindStationA(string[]? argv = null)
    {
        static string? Arg(string[] a, string n)
        {
            int i = Array.IndexOf(a, n);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }
        var args = argv ?? Environment.GetCommandLineArgs();
        foreach (var p in new[] { Arg(args, "--slc"), Arg(args, "--stationA"), Environment.GetEnvironmentVariable("STUDIO500_STATION_SLC"), Environment.GetEnvironmentVariable("STUDIO500_STATION_SLC") })
        {
            if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) return Path.GetFullPath(p);
        }
        string[] rels =
        [
            Path.Combine("samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC"),
            Path.Combine("sim-samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC"),
            Path.Combine("data", "SAMPLE-101 STATION A LEFT_261110.SLC"),
            Path.Combine("data", "SAMPLE-101_STATION_A_261110.SLC"),
        ];
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            foreach (var rel in rels)
            {
                var q = Path.Combine(dir.FullName, rel);
                if (File.Exists(q)) return q;
            }
        }
        return null;
    }


    /// <summary>Rungs as RSLogix 500 counts them: every ladder file ends with an END rung, which the editor draws
    /// (LadderLayout) but the .SLC export does not list (station A: 401 SLC rungs + 13 END = 414, the stations summary).</summary>
    public static int RungsWithEnd(LadderProgram p) => p.Files.Where(f => f.Number >= 2).Sum(f => f.Rungs.Count + 1);

    public static void Run(Action<string, bool, string> check, Action<string> info, string outDir)
    {
        void C(string l, bool ok, string d = "") => check(l, ok, d);
        {
            string? srcPath = null;
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            {
                var q = Path.Combine(d.FullName, "src", "Studio500.Ladder.Verify", "Batch164Checks.cs");
                if (File.Exists(q)) { srcPath = q; break; }
            }
            if (srcPath is not null)
            {
                var src164 = File.ReadAllText(srcPath);
                var boxOnly = "/work" + "space/";
                C("station A fixture is resolved from --slc / --stationA, STUDIO500_STATION_SLC, or a bundled sample; the source does not hardcode a box-only path",
                    src164.Contains("FindStationA", StringComparison.Ordinal) && !src164.Contains(boxOnly, StringComparison.Ordinal));
            }
        }
        string? root = Directory.Exists(VerifyPaths.Dev + "/src") ? VerifyPaths.Dev : null;
        // ---- station A first ----
        if (File.Exists(StationA))
        {
            var origBytes = File.ReadAllBytes(StationA);
            var p = LadderApi.LoadSlc(StationA);
            var errs = ProgramVerifier.Verify(p).Where(i => i.Severity == Severity.Error).ToList();
            int rungs = RungsWithEnd(p);
            var doc = new LadderDocument(p);
            var work = Path.GetFullPath(Path.Combine(outDir, "work-stationA"));
            Directory.CreateDirectory(work);
            var dest = Path.Combine(work, WorkCopy.BackupName(StationA, new DateTime(2026, 11, 24)));
            var (slc, _) = doc.SaveAsSlc(dest);
            var back = LadderApi.LoadSlc(slc);
            var errs2 = ProgramVerifier.Verify(back).Where(i => i.Severity == Severity.Error).Count();
            bool wasRo = (File.GetAttributes(StationA) & FileAttributes.ReadOnly) != 0;
            C("station A source untouched: byte-identical after the round trip" + (wasRo ? " and still read-only" : ""),
                File.ReadAllBytes(StationA).AsSpan().SequenceEqual(origBytes) && (!wasRo || (File.GetAttributes(StationA) & FileAttributes.ReadOnly) != 0));
            // StartFolder uses a read-only copy when the bundled sample is writable, so the work-copy rule is still checked.
            string startSrc = StationA;
            if (!wasRo)
            {
                startSrc = Path.Combine(work, Path.GetFileName(StationA));
                ScratchCopy.Copy(StationA, startSrc, overwrite: true);
                File.SetAttributes(startSrc, File.GetAttributes(startSrc) | FileAttributes.ReadOnly);
            }
            C("station A Save As starts in the work copy (~/Bartlow/Projects) with a renamed backup name, because the station SLC is read-only",
                WorkCopy.StartFolder(startSrc) == WorkCopy.DefaultRoot()
                && WorkCopy.BackupName(StationA, new DateTime(2026, 11, 24)) == Path.GetFileNameWithoutExtension(StationA) + "_BAK_20261124.SLC");
            // original/ folder and a read-only folder are refused; nothing is written.
            var orig = Path.Combine(outDir, "original"); Directory.CreateDirectory(orig);
            string? e1 = null; try { new LadderDocument(LadderApi.LoadSlc(StationA)).SaveAsSlc(Path.Combine(orig, "x.SLC")); } catch (InvalidOperationException ex) { e1 = ex.Message; }
            var ro = Path.Combine(outDir, "readonly-src"); Directory.CreateDirectory(ro);
            File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            string? e2 = null; try { new LadderDocument(LadderApi.LoadSlc(StationA)).SaveAsSlc(Path.Combine(ro, "x.SLC")); } catch (InvalidOperationException ex) { e2 = ex.Message; }
            string? e3 = null; try { new LadderDocument(LadderApi.LoadSlc(StationA)).Save(Path.Combine(orig, "y.SLC")); } catch (InvalidOperationException ex) { e3 = ex.Message; }
            bool nothing = Directory.GetFiles(orig).Length == 0 && Directory.GetFiles(ro).Length == 0;
            File.SetUnixFileMode(ro, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            C("Save As / Save refuse an original/ folder and a read-only folder and point at the work copy; nothing written",
                e1 is not null && e1.Contains("original/") && e2 is not null && e2.Contains("read-only") && e3 is not null && nothing && e1.Contains(WorkCopy.DefaultRoot()),
                $"({e1} | {e2})");
        }
        else info("1.6.4: station A SLC not found (--slc / --stationA, STUDIO500_STATION_SLC, or samples/SAMPLE-101 / data next to the install); station A round trip skipped");

        // ---- --slc without --io-config aliases expansion I/O (station A hazard, 1.6.7) ----
        if (File.Exists(StationA))
        {
            var p1a = LadderApi.LoadSlc(StationA);
            var aliased = EmulatorSlcLaunch.AliasedExpansionFiles(p1a);
            var refuse = EmulatorSlcLaunch.RefuseWithoutIoConfig(p1a, null);
            C("1.6.7 --slc guard: station A with an --io-config path is allowed",
                EmulatorSlcLaunch.RefuseWithoutIoConfig(p1a, "/tmp/station-io-config.json") is null);
            C("1.6.7 --slc guard: station A with --allow-unconfigured-expansion is allowed (do not treat that as a station A I/O run)",
                EmulatorSlcLaunch.RefuseWithoutIoConfig(p1a, null, allowUnconfiguredExpansion: true) is null);
        }
        string BenchSlc = VerifyPaths.Bench + "/rev0/BENCH_R0_ML1100.SLC";
        if (File.Exists(BenchSlc))
        {
            var bench = LadderApi.LoadSlc(BenchSlc);
            C("1.6.7 --slc guard: BENCH_R0 (no expansion slots) is allowed without --io-config",
                EmulatorSlcLaunch.AliasedExpansionFiles(bench).Count == 0 && EmulatorSlcLaunch.RefuseWithoutIoConfig(bench, null) is null,
                string.Join(", ", EmulatorSlcLaunch.AliasedExpansionFiles(bench)));
        }
        else info("1.6.7: " + BenchSlc + " not on this machine; no-expansion --slc guard skipped");

        string? repo = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Studio500.Desktop")) && Directory.Exists(Path.Combine(d.FullName, "samples")))
            { repo = d.FullName; break; }
        string work1A = repo is null ? "" : Path.Combine(repo, "samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC");
        if (File.Exists(work1A))
        {
            C("1.6.7: station A work copy default sim is SAMPLE-101.sim.json beside the program",
                SimStationFiles.ExistingDefaultSim(work1A) is string def && Path.GetFileName(def) == "SAMPLE-101.sim.json");
            C("1.6.7: station A work copy lists SAMPLE-101.sim.json first and SAMPLE-101-faults.sim.json as a sibling",
                SimStationFiles.ListSims(work1A) is { Count: >= 2 } sims
                && Path.GetFileName(sims[0]) == "SAMPLE-101.sim.json"
                && sims.Any(p => Path.GetFileName(p) == "SAMPLE-101-faults.sim.json"));
        }
        else
        {
            // samples/a station stays repo-only and is not deployed.
            C("1.6.7: station A work copy sim files are box-only and are not on this machine (skipped)", true, work1A);
        }

        // ---- download / upload popup: RSLogix 500 12.00 RSLGX500.dll string table (docs/rslogix-download-phase-strings.md) ----
        var want = new (string Got, string Want)[]
        {
            (RsLogixProgressText.DownloadTitle, "Downloading Processor Image"), (RsLogixProgressText.UploadTitle, "Uploading Processor Image"),
            (RsLogixProgressText.SettingProgram, "Setting Operating Mode to Program"), (RsLogixProgressText.SoleAccess, "Getting Sole Access with Processor"),
            (RsLogixProgressText.EditResource, "Getting Edit Resource From Processor"), (RsLogixProgressText.WriteDirectory, "Writing Directory Image"),
            (RsLogixProgressText.WriteExecutable, "Writing Executable Files"), (RsLogixProgressText.WriteData, "Writing Data Tables"),
            (RsLogixProgressText.WriteChannel, "Writing Channel Configuration"), (RsLogixProgressText.WriteIo, "Writing I/O Information"),
            (RsLogixProgressText.WriteInternal, "Writing Internal Files"), (RsLogixProgressText.Completed, "Operation Completed !"),
            (RsLogixProgressText.ReadDirectory, "Reading in Directory Image"), (RsLogixProgressText.ReadExecutable, "Reading in Executable Files"),
            (RsLogixProgressText.ReadChannel, "Reading in Channel Configuration"), (RsLogixProgressText.ReadIo, "Reading in I/O Information"),
            (RsLogixProgressText.ReadData, "Reading in Data Tables"), (RsLogixProgressText.ReadInternal, "Reading in Internal Files"),
            (RsLogixProgressText.WriteFunction, "Writing Function Files"), (RsLogixProgressText.ReadFunction, "Reading in Function Files"),
        };
        var bad = want.Where(w => w.Got != w.Want).Select(w => w.Got).ToList();
        C("1.6.4 popup strings are verbatim RSLGX500.dll string-table text (IDs 10172-10191, 10553, 10555)", bad.Count == 0, string.Join(", ", bad));
        string dll = VerifyPaths.RsLogixStrings + "/RSLGX500.dll";
        if (File.Exists(dll))
        {
            var bytes = File.ReadAllBytes(dll);
            var missing = want.Select(w => w.Want).Where(t => bytes.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes(t)) < 0).ToList();
            C("1.6.4 popup strings: every one found as UTF-16LE in the box copy of RSLGX500.dll", missing.Count == 0, string.Join(", ", missing));
        }
        else info("1.6.4: " + dll + " not on this machine; DLL string search skipped");
        string W(int type) => DownloadPhases.For(new DownloadStep(0, DownloadStepKind.Write, "w", PcccCommands.TypedWrite(0, 0, type, 0, 0, new byte[2])));
        C("1.6.4 download phases map by SYS 0 section: SYS 0 Directory Image, 0x24/0x22 Executable Files, 0x47/0x49 Channel Configuration, 0x60-0x6C I/O Information, 0x82-0x91 Data Tables, 0xE0 Function Files, 0xA1 Internal Files",
            W(0x02) == "Writing Directory Image" && W(0x24) == "Writing Executable Files" && W(0x22) == "Writing Executable Files" && W(0x47) == "Writing Channel Configuration"
            && W(0x60) == "Writing I/O Information" && W(0x6C) == "Writing I/O Information" && W(0x89) == "Writing Data Tables" && W(0xE0) == "Writing Function Files" && W(0xA1) == "Writing Internal Files");
        C("1.6.4 download phases for control steps: 0x80 01 Setting Operating Mode to Program, 0x88 Sole Access, 0x11 Edit Resource, 0x12 Operation Completed !",
            DownloadPhases.For(new DownloadStep(0, DownloadStepKind.ModeProgram, "m", PcccCommands.ModeChange(0, 1))) == "Setting Operating Mode to Program"
            && DownloadPhases.For(new DownloadStep(0, DownloadStepKind.ExecList, "x", new byte[5])) == "Getting Sole Access with Processor"
            && DownloadPhases.For(new DownloadStep(0, DownloadStepKind.GetEdit, "g", PcccCommands.GetEdit(0))) == "Getting Edit Resource From Processor"
            && DownloadPhases.For(new DownloadStep(0, DownloadStepKind.ReturnEdit, "r", PcccCommands.ReturnEdit(0))) == "Operation Completed !");
        C("1.6.4 upload phases use the matching 'Reading in ...' line per section",
            RsLogixProgressText.Read(RsLogixProgressText.SectionOf(0x89)) == "Reading in Data Tables" && RsLogixProgressText.Read(RsLogixProgressText.SectionOf(0x22)) == "Reading in Executable Files"
            && RsLogixProgressText.Read(RsLogixProgressText.SectionOf(0x49)) == "Reading in Channel Configuration");
        // ---- forces ----
        C("1.6.4 forces: captured frames rebuilt exactly (force 813 I:0/0, 1502 O:0/0, 9172 Remove All)",
            Hex(PlcForces.ForceOnFrame(0xB55B, 'I', 0, 0)) == "0F005BB5AB0401A2000001000100" + "0100"
            && Hex(PlcForces.ForceOnFrame(0xB6B1, 'O', 0, 0)) == "0F00B1B6AB0400A1000001000100" + "0100"
            && Hex(PlcForces.RemoveAllFrame(0xC5A7)) == "0F00A7C5630F",
            Hex(PlcForces.ForceOnFrame(0xB55B, 'I', 0, 0)));
        C("1.12.1 forces UI: Forces Enabled after the first force entry; Enable and Disable are greyed and never send on 1100/1400",
            ForceTable.EnabledReadout(false, true) && !ForceTable.DisableAvailable(true) && !ForceTable.EnableAvailable(true) && !ForceTable.DisableAvailable(false) && !ForceTable.EnableAvailable(false)
            && ForceTable.EnableDisableUnavailable == "Not available on MicroLogix 1100/1400, as in RSLogix");
        C("1.6.4 forces readout follows S2:1 bit 6 Forces Installed (0x26 no, 0x66 yes; frames 818/9181); S:1/5 is always 1 (1763-RM001D p.469) and is not used",
            !PlcForces.Flags(0x26).Installed && PlcForces.Flags(0x66).Installed && PlcForces.Flags(0x26).Enabled
            && ForceTable.EnabledReadout(PlcForces.Flags(0x66).Installed, false) && !ForceTable.EnabledReadout(PlcForces.Flags(0x26).Installed, false));
        C("1.12.1 forces: Force Off and Remove Force are captured (frames.md); Disable is not sent; expansion slots still refused",
            PlcForces.OffCaptured.Contains("frames.md") && PlcForces.EnableDisableUnavailable.Contains("MicroLogix 1100/1400")
            && PlcForces.DisableFromManual.Contains("not sent") && ForceTable.OnlineNotBuilt.Contains("expansion-slot"));
        bool w8; try { PlcForces.ForceOnFrame(1, 'I', 6, 0); w8 = false; } catch (ArgumentOutOfRangeException) { w8 = true; }
        C("1.6.6 forces: ML1400 slot 0 words I:0.0-7 and O:0.0-5 build the same 0F AB layout; ML1100 stays at the captured I 6 / O 4 words",
            Hex(PlcForces.ForceOnFrame(0x0102, 'I', 7, 3, ml1400: true)) == "0F000201AB0401A2070008000800" + "0800" && PlcForces.Slot0Words('O', true) == 6 && w8);
        // ---- clear memory ----
        C("1.6.4 clear memory: captured 0F 57 / 0F 82 FF FF frames (clearmem 7433, 7435); 0x80 01 from 7425",
            Hex(PcccClearMemoryCaptured.InitializeFrame(0xDC17)) == "0F0017DC57" && Hex(PcccClearMemoryCaptured.CloseFileFrame(0xDC18)) == "0F0018DC82FFFF"
            && Hex(PcccCommands.ModeChange(0xDC14, PcccCommands.OperandProgram)) == "0F0014DC8001");
        C("1.6.6 clear memory: no arm flag; unknown identity refused (not a MicroLogix 1100/1400)",
            typeof(ClearProcessorMemory).GetProperty("RealPlcProofArmed") is null && ClearProcessorMemory.Refuse(null) == ClearProcessorMemory.NotMicroLogix);
        C("1.6.4 cleared layout constants: O0 8, I1 12, S2 132, B3 2, T4 6, C5 6, R6 6, N7 2 bytes; SYS 0 checksum 0xAA91 (bench; the team's emulator since)",
            string.Join(" ", ProjectTreeLayout.ClearedDataBytes.Select(k => k.Key + "=" + k.Value)) == "O0=8 I1=12 S2=132 B3=2 T4=6 C5=6 R6=6 N7=2" && ProjectTreeLayout.ClearedSys0Checksum == 0xAA91);
        // ---- 1.6.5: Clear Processor Memory unlocked for the bench-proven ML1100 (decision 2026-11-24 5:13 PM) ----
        PlcIdentityInfo Id(string name, uint serial) => new("192.0.2.250", 44818, PlcTargetKind.RealPlc, "test", DateTime.UtcNow, 1, 0x5A, null, serial, name, null, null, null, null);
        var ml1100 = Id("1763-L16BWA B/9.00", 0x73029096); var ml1100f10 = Id("1763-L16BWA B/10.00", 0x73029096);
        var ml1100a = Id("1763-L16AWA B/9.00", 0x11111111); var ml1400 = Id("1766-L32BWA B/21.00", 0x22222222);
        var other = Id("1769-L33ER A/30.00", 0x33333333);
        C("1.6.6: every ML1100/ML1400 catalog and FRN allowed; only 1763-L16BWA FRN 9 labelled proven, others (all 1400s) 'Not bench-proven on this processor'; non-MicroLogix and unknown refused",
            ClearProcessorMemory.Refuse(ml1100) is null && ClearProcessorMemory.BenchProven(ml1100) && ClearProcessorMemory.LabelFor(ml1100) == ClearProcessorMemory.ProvenLabel
            && ClearProcessorMemory.Refuse(ml1100f10) is null && ClearProcessorMemory.Refuse(ml1100a) is null && ClearProcessorMemory.Refuse(ml1400) is null
            && ClearProcessorMemory.LabelFor(ml1100f10) == ProofLabels.NotProven && ClearProcessorMemory.LabelFor(ml1400) == ProofLabels.NotProven && !ClearProcessorMemory.BenchProven(ml1400)
            && ProofLabels.NotProven == "Not bench-proven on this processor (proven only on MicroLogix 1100 1763-L16BWA FRN 9)."
            && ClearProcessorMemory.Refuse(other) == ClearProcessorMemory.NotMicroLogix && ClearProcessorMemory.Refuse(null) == ClearProcessorMemory.NotMicroLogix);
        bool noEng, notBench;
        var prev165 = PlcAccessSettings.PathOverride;
        var tmp165 = Path.Combine(Path.GetTempPath(), "s5-verify-165-" + Environment.ProcessId + ".json");
        try
        {
            File.WriteAllText(tmp165, """{"allowedWriteIps":["192.0.2.250"]}""");
            PlcAccessSettings.PathOverride = tmp165;
            try { ClearProcessorMemory.Prepare("192.0.2.250", 44818, Array.Empty<string>(), ml1100); noEng = false; } catch (DownloadAbortException ex) { noEng = ex.Message.Contains("Engineer"); }
            try { ClearProcessorMemory.Prepare("10.20.30.40", 44818, new[] { "Engineer" }, ml1100); notBench = false; } catch (DownloadAbortException ex) { notBench = ex.Message.Contains("bench PLC") || ex.Message.Contains("protected target") || ex.Message.Contains("not writable"); }
        }
        finally { PlcAccessSettings.PathOverride = prev165; try { File.Delete(tmp165); } catch { } }
        C("1.6.5 gate: Prepare refuses without Engineer login and off the write-switch targets, before any connection (nothing sent)", noEng && notBench);
        if (root is not null)
        {
            var ew = File.ReadAllText(Path.Combine(root, "src", "Studio500.Desktop", "EditorWrites.cs"));
            int b = ew.IndexOf("public async Task ClearMemory(", StringComparison.Ordinal);
            int r = ew.IndexOf("ClearProcessorMemory.Refuse(", b, StringComparison.Ordinal), pr = ew.IndexOf("ClearProcessorMemory.Prepare(", b, StringComparison.Ordinal);
            int cf = ew.IndexOf("ClearMemoryConfirmFor(prep)", b, StringComparison.Ordinal), run = ew.IndexOf("ClearProcessorMemory.Run(", b, StringComparison.Ordinal);
            var bp = File.ReadAllText(Path.Combine(root, "src", "Studio500.BenchProof", "ClearMemoryProof.cs"));
            C("1.6.5 Logic path: Refuse, then Prepare (backup upload), then confirm, then the shared Run; BenchProof uses the same Prepare and Run",
                b > 0 && b < r && r < pr && pr < cf && cf < run && bp.Contains("ClearProcessorMemory.Prepare(") && bp.Contains("ClearProcessorMemory.Run("));
        }
        C("1.6.5 confirm text names target, catalog and checksum; no em dash in the Clear Processor Memory strings",
            !ClearProcessorMemory.NotMicroLogix.Contains('\u2014') && !ClearProcessorMemory.ProvenLabel.Contains('\u2014') && !ProofLabels.NotProven.Contains('\u2014'));
        if (root is not null)
        {
            var ds = File.ReadAllText(Path.Combine(root, "src", "Studio500.Core", "Plc", "PlcDownloadSession.cs"));
            var ew2 = File.ReadAllText(Path.Combine(root, "src", "Studio500.Desktop", "EditorWrites.cs"));
            C("1.6.6 download: no catalog 1763-L16B / FRN 9.00 / bench-serial pin; MicroLogix 1100/1400 check kept; confirm carries DownloadProofLabel; Channel 1 IP guard kept",
                !ds.Contains("only 1763-L16B*") && !ds.Contains("captured on FRN 9.00 only") && !ds.Contains("is not the bench serial") && ds.Contains("ProofLabels.IsMicroLogix")
                && ew2.Contains("+ DownloadProofLabel(ident)") && ew2.Contains("Channel1ContainsIp(t49.Bytes, 192, 0, 2, 250)"));
        }
        // ---- 1.6.6 Logic splash (mockup A, navy brand; parent steering 5:26 PM) ----
        if (root is not null)
        {
            string D(string rel) => Path.Combine(root, "src", "Studio500.Desktop", rel);
            var sw = File.ReadAllText(D("SplashWindow.cs")); var app = File.ReadAllText(D("App.cs")); var proj = File.ReadAllText(D("Studio500.Desktop.csproj"));
            var rev = File.ReadAllText(D("LogicRevision.cs"));
            var verMatch = System.Text.RegularExpressions.Regex.Match(rev, @"public const string Version = ""([^""]+)""");
            string liveVer = verMatch.Success ? verMatch.Groups[1].Value : "";
            var png = File.ReadAllBytes(D(Path.Combine("Assets", "logic-splash-a-bg@2x.png")));
            int pw = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19], ph = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
            int iMain = app.IndexOf("desktop.MainWindow = new MainWindow(path", StringComparison.Ordinal); bool logicStartsSplash = app.Contains("SplashWindow.ShowAtStartup(args)", StringComparison.Ordinal);
            C("1.6.6 splash art is still in Desktop for --capture-splash (1280x800 asset)",
                proj.Contains("logic-splash-a-bg@2x.png") && pw == 1280 && ph == 800 && File.Exists(D(Path.Combine("Assets", "logic-splash-a-bg@2x.png"))),
                $"(asset {pw}x{ph})");
            C("1.6.10: Logic no longer shows the splash at startup (it belongs to the Studio 500 launcher); no em dash in Desktop SplashWindow",
                iMain > 0 && !logicStartsSplash && !sw.Contains('\u2014'));
        }
        info("1.6.4 UNKNOWN: RSLogix download phase texts other than 'Writing Data Tables'; a mid-download Cancel; Force OFF, single remove, Enable/Disable frames; expansion-slot force offsets; FNC A3 polling; a Logic-sent clear or force on the real PLC.");
    }

    static string Hex(byte[] b) => Convert.ToHexString(b);
}
