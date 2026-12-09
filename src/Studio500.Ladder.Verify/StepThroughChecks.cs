// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.6.8: step-through enablement, menu text, extras labels, and sequence blocking
// from a recorded data-table snapshot. Offline, no network.
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

public static class StepThroughChecks
{
    const uint Emu1 = 0x31554D45;

    public static void Run(Action<string, bool, string> check, Action<string> info, string? outDir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);

        // ---- menu text (RSLogix capture) and extra labels ----
        var mode = string.Join(" | ", RsLogixMenus.ModeChanges.Select(x => x.Text));
        C("1.6.8: Comms > Mode text stays the RSLogix capture: Program, Run, 'Test Single ...', Test Continuous",
            mode == "Program | Run | Test Single ... | Test Continuous", mode);
        C("1.6.8: StepThroughAccess names for Test Continuous and Test Single Scan match the capture and the ModeDrop list",
            StepThroughAccess.MenuTestContinuous == "Test Continuous"
            && StepThroughAccess.MenuTestSingleEllipsis == "Test Single ..."
            && StepThroughAccess.MenuTestSingleScan == "Test Single Scan"
            && StepThroughAccess.MenuTestSingleDot == "Test Single..."
            && RsLogixMenus.ModeDrop.Any(x => x.Text == "Test Continuous")
            && RsLogixMenus.ModeDrop.Any(x => x.Text == "Test Single Scan"));
        C("1.6.8: extras are labeled 'Studio 500 extra (emulator only)' with tooltip 'Studio 500 extra: emulator only'",
            StepThroughAccess.ExtraLabel == "Studio 500 extra (emulator only)"
            && StepThroughAccess.ExtraTooltip == "Studio 500 extra: emulator only"
            && StepThroughAccess.ExtraRungStep == "Rung Step"
            && StepThroughAccess.ExtraRunToBreakpoint == "Run to Breakpoint"
            && StepThroughAccess.ExtraBreakWhenBitChanges == "Break when this bit changes");
        C("1.6.8: real-PLC test-mode tooltip is 'No capture yet'",
            StepThroughAccess.TestModeNoCaptureTooltip == "No capture yet");
        C("1.6.8: IsRsLogixTestModeItem covers the four captured Test labels",
            StepThroughAccess.IsRsLogixTestModeItem("Test Continuous")
            && StepThroughAccess.IsRsLogixTestModeItem("Test Single ...")
            && StepThroughAccess.IsRsLogixTestModeItem("Test Single Scan")
            && StepThroughAccess.IsRsLogixTestModeItem("Test Single...")
            && !StepThroughAccess.IsRsLogixTestModeItem("Run"));
        C("1.6.8: IsStudioExtraItem covers Rung Step, Run to Breakpoint, and bit-change",
            StepThroughAccess.IsStudioExtraItem("Rung Step")
            && StepThroughAccess.IsStudioExtraItem("Run to Breakpoint")
            && StepThroughAccess.IsStudioExtraItem("Break when this bit changes"));

        // ---- identity: serial EMU1 / product name, never IP ----
        var offline = (PlcIdentityInfo?)null;
        var real = Info("192.0.2.250", PlcTargetKind.RealPlc, 0x40123456, "1763-L16BWA B/9.00");
        var emuSerial = Info("10.0.0.5", PlcTargetKind.Emulator, Emu1, "1763-L16BWA B/9.00");
        var emuName = Info("10.0.0.5", PlcTargetKind.Unknown, null, "1766-L32BWA EMU UNVERIFIED");
        var loopNoId = Info("127.0.0.1", PlcTargetKind.Emulator, null, "1763-L16BWA B/9.00");
        C("1.6.8: serial EMU1 is an emulator even on a non-loopback IP",
            StepThroughAccess.IdentityIsEmulator(emuSerial) && PlcIdentityProbe.SerialIsEmulator(Emu1));
        C("1.6.8: product name token EMU marks the 1400 placeholder as emulator, without using the serial",
            StepThroughAccess.IdentityIsEmulator(emuName)
            && StepThroughAccess.ProductNameMarksEmulator("1766-L32BWA EMU UNVERIFIED")
            && !StepThroughAccess.ProductNameMarksEmulator("1763-L16BWA B/9.00"));
        C("1.6.8: a real ML1100 product name and non-EMU1 serial is not the emulator",
            !StepThroughAccess.IdentityIsEmulator(real));
        C("1.6.8: loopback plus Kind=Emulator without EMU1 or an EMU name token is not enough (identity, not IP)",
            !StepThroughAccess.IdentityIsEmulator(loopNoId));
        C("1.6.8: a product name is not treated as emulator just because it contains the letters e-m-u inside another word",
            !StepThroughAccess.ProductNameMarksEmulator("REMOTE"));

        // ---- greyed: offline, real PLC, emulator ----
        C("1.6.8: extras are greyed when offline, tooltip 'Studio 500 extra: emulator only'",
            !StepThroughAccess.ExtrasEnabled(false, offline)
            && !StepThroughAccess.ExtrasEnabled(false, emuSerial)
            && StepThroughAccess.ExtrasDisabledTooltip(false, offline) == StepThroughAccess.ExtraTooltip
            && StepThroughAccess.ExtrasDisabledTooltip(false, emuSerial) == StepThroughAccess.ExtraTooltip);
        C("1.6.8: extras are greyed when online to a real PLC, same tooltip",
            !StepThroughAccess.ExtrasEnabled(true, real)
            && StepThroughAccess.ExtrasDisabledTooltip(true, real) == StepThroughAccess.ExtraTooltip);
        C("1.6.8: extras are enabled when online to the emulator (serial EMU1 or EMU product name)",
            StepThroughAccess.ExtrasEnabled(true, emuSerial)
            && StepThroughAccess.ExtrasEnabled(true, emuName)
            && StepThroughAccess.ExtrasDisabledTooltip(true, emuSerial) is null);
        C("1.6.8: extras stay greyed on loopback without identity (not detected by IP)",
            !StepThroughAccess.ExtrasEnabled(true, loopNoId)
            && StepThroughAccess.ExtrasDisabledTooltip(true, loopNoId) == StepThroughAccess.ExtraTooltip);
        C("1.6.8: RSLogix Test modes are disabled offline and on a real PLC with tooltip 'No capture yet'",
            !StepThroughAccess.RsLogixTestModeEnabled(false, offline)
            && !StepThroughAccess.RsLogixTestModeEnabled(true, real)
            && StepThroughAccess.RsLogixTestModeTooltip(false, offline) == StepThroughAccess.TestModeNoCaptureTooltip
            && StepThroughAccess.RsLogixTestModeTooltip(true, real) == StepThroughAccess.TestModeNoCaptureTooltip);
        C("1.6.8: RSLogix Test modes are enabled only when online to the emulator",
            StepThroughAccess.RsLogixTestModeEnabled(true, emuSerial)
            && StepThroughAccess.RsLogixTestModeTooltip(true, emuSerial) is null
            && !StepThroughAccess.RsLogixTestModeEnabled(true, loopNoId));

        // ---- adapter is published against s14; bodies and parsers only use documented fields ----
        var api = new EmulatorTestModeAdapter();
        C("1.6.8: EmulatorTestModeAdapter.EndpointsPublished is true ",
            api.EndpointsPublished);
        var set = api.SetMode(EmulatorTestModeKind.TestContinuous).GetAwaiter().GetResult();
        var step = api.RungStep().GetAwaiter().GetResult();
        C("1.6.8: with no HTTP client, SetMode and RungStep fail as published (no invented /sim/test path, no NotPublished)",
            !set.Ok && set.Published && set.Message.Contains("No emulator admin HTTP client", StringComparison.Ordinal)
            && !step.Ok && step.Published && !set.Message.Contains("/sim/test", StringComparison.Ordinal));
        C("1.6.8: POST /mode bodies use the documented mode names (Remote Run / Remote Program, not local 30 / 17)",
            EmulatorTestModeAdapter.ModeBody(EmulatorTestModeKind.TestContinuous) == "{\"mode\":\"Test Continuous\"}"
            && EmulatorTestModeAdapter.ModeBody(EmulatorTestModeKind.TestSingleScan) == "{\"mode\":\"Test Single Scan\"}"
            && EmulatorTestModeAdapter.ModeBody(EmulatorTestModeKind.Run) == "{\"mode\":\"Remote Run\"}"
            && EmulatorTestModeAdapter.ModeBody(EmulatorTestModeKind.Program) == "{\"mode\":\"Remote Program\"}");
        C("1.6.8: POST /debug/breakpoints body replaces the list with {file,rung} and {address}; clear uses {action:'clear'}",
            EmulatorTestModeAdapter.BreakpointsBody(new[] { (2, 1) }, new[] { "B3:0/5" })
                == "{\"breakpoints\":[{\"file\":2,\"rung\":1},{\"address\":\"B3:0/5\"}]}"
            && EmulatorTestModeAdapter.ClearBreakpointsBody == "{\"action\":\"clear\"}"
            && EmulatorTestModeAdapter.RunToBreakpointBody(null) == "{}"
            && EmulatorTestModeAdapter.RunToBreakpointBody(10000) == "{\"scans\":10000}"
            && EmulatorTestModeAdapter.RunToBreakpointBody(99999) == "{\"scans\":10000}"
            && EmulatorTestModeAdapter.HmiWriteBody("B3:0/2", 1) == "{\"address\":\"B3:0/2\",\"value\":1}");
        C("1.6.8: documented path constants are s14 only (no /sim/test)",
            EmulatorTestModeAdapter.PathMode == "mode"
            && EmulatorTestModeAdapter.PathGoSingleScan == "debug/go-single-scan"
            && EmulatorTestModeAdapter.PathStepRung == "debug/step-rung"
            && EmulatorTestModeAdapter.PathRunToBreakpoint == "debug/run-to-breakpoint"
            && EmulatorTestModeAdapter.PathBreakpoints == "debug/breakpoints"
            && EmulatorTestModeAdapter.PathSimStatus == "sim/status"
            && EmulatorTestModeAdapter.PathDebugState == "debug/state"
            && EmulatorTestModeAdapter.PathHmiWrite == "hmi/write"
            && !File.ReadAllText(Path.Combine(Root()!, "src", "Studio500.Ladder", "EmulatorTestModeAdapter.cs")).Contains("/sim/test"));
        C("1.6.8: 44819 and 17632 stay forbidden; PreferredAdminPort maps 44838 to 17651",
            EmulatorTestModeAdapter.IsForbiddenEnipPort(44819)
            && EmulatorTestModeAdapter.IsForbiddenAdminPort(17632)
            && EmulatorTestModeAdapter.PreferredAdminPort(44838) == 17651
            && EmulatorTestModeAdapter.PreferredAdminPort(44818) == 17631
            && EmulatorTestModeAdapter.PreferredAdminPort(44819) is null
            && !EmulatorTestModeAdapter.SafeAdminPorts.Contains(17632)
            && EmulatorTestModeAdapter.SafeAdminPorts.Contains(17651));
        var parsed = EmulatorTestModeAdapter.ParseStatus("{\"ok\":true,\"mode\":\"Run\",\"testModeNote\":null}");
        C("1.6.8: ParseStatus reads the documented GET /sim/status fields mode and testModeNote",
            parsed is { Mode: "Run", TestModeNote: null });
        var testStatus = EmulatorTestModeAdapter.ParseStatus("{\"ok\":true,\"mode\":\"Test\",\"testModeNote\":\"Physical outputs are off in Remote Test Continuous and Remote Test Single Scan (RSLogix 500 help 215781; 1747-UM011G pp. 129-130). 1763 and 1766 manuals list the modes but do not state terminal behavior. The O: file still updates.\",\"currentFile\":2,\"currentRung\":1,\"breakpointHit\":true}");
        C("1.6.8: GET /sim/status mode=Test does not split Continuous from Single Scan; currentFile/currentRung/breakpointHit are read",
            testStatus is { Mode: "Test", CurrentFile: 2, CurrentRung: 1, BreakpointHit: true }
            && testStatus.TestModeNote is { Length: > 0 }
            && testStatus.DebugMode is null);
        var merged = EmulatorTestModeAdapter.MergeDebugState(testStatus!, "{\"ok\":true,\"mode\":\"Remote Test Single Scan\",\"s21\":40,\"run\":false}");
        C("1.6.8: GET /debug/state mode and s21 distinguish Test Single Scan (s21=40) from Test Continuous (s21=39)",
            merged is { DebugMode: "Remote Test Single Scan", S21: 40, Run: false, Mode: "Test" }
            && EmulatorTestModeAdapter.ParseDebugState("{\"mode\":\"Remote Test Continuous\",\"s21\":39,\"run\":true}") is ("Remote Test Continuous", 39, true));
        C("1.6.8: ForLoopback refuses admin port 17632",
            Throws17632());
        C("1.6.8: Go Single Scan menu text is the RSLogix wording and is not a Studio 500 extra label",
            StepThroughAccess.MenuGoSingleScan == "Go Single Scan"
            && !StepThroughAccess.IsStudioExtraItem(StepThroughAccess.MenuGoSingleScan)
            && !StepThroughAccess.IsRsLogixTestModeItem(StepThroughAccess.MenuGoSingleScan));

        // ---- sequence blocking from a recorded snapshot ----
        var insB = new Instruction("XIC", new[] { SlcFormat.ParseOperand("B3:0/0") });
        var insI = new Instruction("XIC", new[] { SlcFormat.ParseOperand("I:0/1") });
        var insO = new Instruction("OTE", new[] { SlcFormat.ParseOperand("B3:0/1") });
        var rung = new Rung(0, new LadderElement[] { insB, insI, insO });
        var program = new LadderProgram("SNAP", "Bul.1763     MicroLogix 1100 Series B",
            new[] { new ProgramFile(2, "MAIN", new[] { rung }) },
            new Dictionary<string, DataFile>());
        var def = new SequenceDefinition
        {
            Station = "SNAP",
            Title = "Snapshot sequence",
            Sequences =
            {
                new SequenceEntry
                {
                    Id = "main", Name = "MAIN", Role = "main", File = 2,
                    Steps =
                    {
                        new SequenceStep
                        {
                            Id = "s1", Name = "Wait for I:0/1", Flag = "INFERRED",
                            ActiveWhen = { "B3:0/0" },
                            AdvanceFile = 2, AdvanceRung = 0,
                        }
                    }
                }
            }
        };

        var live = new LiveTable();
        string snapPath = Fixture("step-through-snapshot.json");
        C("1.6.8: recorded snapshot fixture is present", File.Exists(snapPath), snapPath);
        if (File.Exists(snapPath))
            SequenceSnapshotIo.Apply(live, File.ReadAllText(snapPath));
        else
            live.SetFile("B3", new[] { 1 });

        var ev = SequenceBlocking.Evaluate(def, program, live, a => a == "I:0/1" ? "start input" : null);
        C("1.6.8: snapshot B3:0/0 on and I:0/1 off selects the INFERRED step as active",
            ev.Primary is { Active: true, Step.Id: "s1", Step.IsInferred: true },
            ev.Primary is null ? "no primary" : ev.Primary.Step.Id + " active=" + ev.Primary.Active);
        C("1.6.8: blocking condition is the first false instruction XIC I:0/1, with address and description",
            ev.Primary?.Blocking is { Mnemonic: "XIC", Address: "I:0/1", Description: "start input", ValueKnown: true } b
            && b.Text.Contains("I:0/1", StringComparison.Ordinal)
            && b.Text.Contains("start input", StringComparison.Ordinal)
            && b.Text.Contains("INFERRED", StringComparison.Ordinal),
            ev.Primary?.Blocking?.Text ?? "none");

        live.SetFile("I1", new[] { 2 }); // I:0/1 on
        var ev2 = SequenceBlocking.Evaluate(def, program, live, a => a == "I:0/1" ? "start input" : null);
        C("1.6.8: when I:0/1 is also on, the advance rung has no blocking condition",
            ev2.Primary is { Active: true, Blocking: null });

        var evOff = SequenceBlocking.Evaluate(def, program, null, null);
        C("1.6.8: without a live table the view still lists the INFERRED step and does not invent an active step",
            evOff.Primary is null && evOff.Steps.Count == 1 && evOff.Steps[0].Step.IsInferred
            && evOff.LiveNote is not null);

        // branch: first false on the only remaining path
        var xicA = new Instruction("XIC", new[] { SlcFormat.ParseOperand("B3:0/0") });
        var xicB = new Instruction("XIC", new[] { SlcFormat.ParseOperand("B3:0/1") });
        var xicC = new Instruction("XIC", new[] { SlcFormat.ParseOperand("B3:0/2") });
        var branch = new Branch(new[]
        {
            new List<LadderElement> { xicB },
            new List<LadderElement> { xicC },
        });
        var liveBr = new LiveTable();
        liveBr.SetFile("B3", new[] { 1 }); // bit 0 on, bits 1 and 2 off
        var blk = SequenceBlocking.FirstBlocking(2, 0, new List<LadderElement> { xicA, branch }, liveBr);
        C("1.6.8: a parallel branch with both legs false reports the first false instruction of the first leg (XIC B3:0/1)",
            blk is { Mnemonic: "XIC", Address: "B3:0/1" }, blk?.Address ?? "none");
        liveBr.SetFile("B3", new[] { 1 | (1 << 2) }); // bit 0 and bit 2 on
        var blk2 = SequenceBlocking.FirstBlocking(2, 0, new List<LadderElement> { xicA, branch }, liveBr);
        C("1.6.8: a parallel branch conducts when the second leg is true, so there is no blocking condition",
            blk2 is null);

        // JOB-A definition file loads and keeps INFERRED / UNKNOWN labels
        string? root = Root();
        string seqPath = root is null ? "" : Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101.seq.json");
        if (File.Exists(seqPath))
        {
            var seq = SequenceDefinition.Load(seqPath, out var err);
            C("1.6.8: SAMPLE-101.seq.json loads as a draft JOB-A definition",
                seq is { Draft: true, Station: "SAMPLE-101" } && err is null, err ?? "");
            C("1.6.8: JOB-A definition has one main, three INFERRED subs, and a Red Rabbit section",
                seq is not null
                && seq.Sequences.Count(s => s.Role == "main") == 1
                && seq.Sequences.Count(s => s.Role == "sub") == 3
                && seq.Sequences.Count(s => s.Role == "red-rabbit") == 1
                && seq.Sequences.Where(s => s.Role == "sub").All(s => string.Equals(s.Flag, "INFERRED", StringComparison.Ordinal)));
            C("1.6.8: FindBeside picks SAMPLE-101.seq.json next to the station program name",
                SequenceDefinition.FindBeside(Path.Combine(Path.GetDirectoryName(seqPath)!, "SAMPLE-101 STATION A LEFT_261110.SLC")) == seqPath);
        }
        else
        {
            // samples/a station stays repo-only and is not deployed.
            C("1.6.8: SAMPLE-101.seq.json is box-only and is not on this machine (skipped)", true, seqPath);
        }

        // session toggles
        var ses = new StepThroughSession();
        C("1.6.8: rung breakpoint toggle on and off",
            ses.ToggleRungBreakpoint(3, 9) && ses.HasRungBreakpoint(3, 9)
            && !ses.ToggleRungBreakpoint(3, 9) && !ses.HasRungBreakpoint(3, 9));
        C("1.6.8: bit-change breakpoint toggle uses the address text",
            ses.ToggleBitBreakpoint("I:0/1") && ses.HasBitBreakpoint("i:0/1")
            && !ses.ToggleBitBreakpoint("I:0/1"));

        info("1.6.8 step-through checks done.");
    }

    static PlcIdentityInfo Info(string host, PlcTargetKind kind, uint? serial, string? product) =>
        new(host, 44818, kind, "verify", DateTime.UtcNow, null, null, null, serial, product, null, null, null, null);

    static string Fixture(string name)
    {
        var root = Root();
        if (root is not null)
        {
            var p = Path.Combine(root, "src", "Studio500.Ladder.Verify", "fixtures", name);
            if (File.Exists(p)) return p;
        }
        var alt = Path.Combine(AppContext.BaseDirectory, "fixtures", name);
        return alt;
    }


    static bool Throws17632()
    {
        try { EmulatorTestModeAdapter.ForLoopback(17632); return false; }
        catch (ArgumentOutOfRangeException) { return true; }
    }

    static string? Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "Studio500.Desktop"))) d = d.Parent;
        return d?.FullName;
    }
}
