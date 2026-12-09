// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section 24 (Logic 1.17.0, ET "Get it done!"): online edit target policy (emulator or an
// allow-listed catalog/serial pair, empty by default) and, with --online-edit-e2e, the full RSLogix 500 flow against a
// running loopback Studio 500 Emulator: Start Rung Edits, Verify gate, Accept, Test, Untest, Assemble, Cancel, mode and
// mismatch refusals, upload compare, and the operation log. No PLC contact: the e2e target must be 127.0.0.1.
using Studio500.Core.Plc;
using Studio500.Ladder;

static class OnlineEditTargetChecks
{
    static PlcIdentityInfo Id(string host, int port, PlcTargetKind kind, uint serial, string name) =>
        new(host, port, kind, "test", DateTime.UtcNow, 1, 0x5A, "1.02", serial, name, null, null, null, null);

    static bool Refused(Action a, string? contains = null)
    {
        try { a(); return false; }
        catch (OnlineEditRefused ex) { return contains is null || ex.Message.Contains(contains, StringComparison.Ordinal); }
    }

    public static void Policy(Action<string, bool, string?> C, Action<string> Info)
    {
        Info("Policy: emulator yes; a real PLC only with its catalog and serial on the allow list (empty by default)");
        var saved = Environment.GetEnvironmentVariable(OnlineEditTargetPolicy.EnvName);
        Environment.SetEnvironmentVariable(OnlineEditTargetPolicy.EnvName, null);
        try
        {
            var none = Path.Combine(Path.GetTempPath(), "no-such-dir-" + Guid.NewGuid().ToString("N"), OnlineEditTargetPolicy.FileName);
            C("24 policy: the allow list is empty by default (no file, no environment value)", OnlineEditTargetPolicy.Load(none).Count == 0, "");
            var bench = Id("192.0.2.251", 44818, PlcTargetKind.RealPlc, 0x404F03C6, "1766-L32BWA A/2.00");
            var empty = Array.Empty<OnlineEditAllowEntry>();
            var r = OnlineEditTargetPolicy.Route(bench.Host, bench.Port, bench, out var why, empty);
            C("24 policy: a real PLC gets the plain \"not yet bench verified\" refusal", r == OnlineEditRoute.None && why!.StartsWith("Online editing to a real PLC is not yet bench verified", StringComparison.Ordinal), why ?? "");
            var allow = OnlineEditTargetPolicy.Parse("# the owner decides\n1766-L32BWA 404F03C6\n");
            C("24 policy: the same PLC on an allow list (catalog + serial) is allowed", OnlineEditTargetPolicy.Route(bench.Host, bench.Port, bench, out _, allow) == OnlineEditRoute.AllowListedPlc, "");
            var other = Id("192.0.2.251", 44818, PlcTargetKind.RealPlc, 0x404F03C7, "1766-L32BWA A/2.00");
            var otherCat = Id("192.0.2.251", 44818, PlcTargetKind.RealPlc, 0x404F03C6, "1763-L16BWA B/9.00");
            C("24 policy: a different serial, or the same serial with another catalog, is refused", OnlineEditTargetPolicy.Refuse(other.Host, 44818, other, allow) is not null
                && OnlineEditTargetPolicy.Refuse(otherCat.Host, 44818, otherCat, allow) is not null, "");
            C("24 policy: identity not read is refused", OnlineEditTargetPolicy.Refuse("192.0.2.251", 44818, null, allow) == OnlineEditTargetPolicy.IdentityNotRead, "");
            var emu1 = Id("127.0.0.1", 44893, PlcTargetKind.Emulator, BitConverter.ToUInt32("EMU1"u8), "1763-L16BWA B/9.00");
            uint gen = BitConverter.ToUInt32(new byte[] { (byte)'E', (byte)'M', 0x12, 0x34 });
            var emuGen = Id("127.0.0.1", 44893, PlcTargetKind.RealPlc, gen, "1766-L32BWA A/2.00");
            C("24 policy: the loopback emulator (EMU1, or a 1.4.1 generated EM serial) is the emulator route", OnlineEditTargetPolicy.Route("127.0.0.1", 44893, emu1, out _, empty) == OnlineEditRoute.Emulator
                && OnlineEditTargetPolicy.Route("127.0.0.1", 44893, emuGen, out _, empty) == OnlineEditRoute.Emulator, gen.ToString("X8"));
            var emuOnLan = Id("192.0.2.251", 44818, PlcTargetKind.RealPlc, gen, "1766-L32BWA A/2.00");
            var benchImageOnLoop = Id("127.0.0.1", 44893, PlcTargetKind.RealPlc, 0x404F03C6, "1766-L32BWA A/2.00");
            C("24 policy: an EM serial off loopback, and a loopback instance carrying the bench serial, are treated as real PLCs", OnlineEditTargetPolicy.Refuse(emuOnLan.Host, 44818, emuOnLan, empty) is not null
                && OnlineEditTargetPolicy.Refuse("127.0.0.1", 44893, benchImageOnLoop, empty) is not null, "");
            C("24 policy: the reserved ports 44819 / 17632 are never the emulator route", OnlineEditTargetPolicy.Route("127.0.0.1", 44819, emu1, out _, empty) != OnlineEditRoute.Emulator, "");
            var probs = new List<string>();
            var parsed = OnlineEditTargetPolicy.Parse("1766-L32BWA 404F03C;nonsense;1766-L32BWA 404f03c6", probs);
            C("24 policy: bad allow list lines are skipped and reported", parsed.Count == 1 && parsed[0].Serial == 0x404F03C6 && probs.Count == 2, string.Join(" / ", probs));
            Environment.SetEnvironmentVariable(OnlineEditTargetPolicy.EnvName, "1766-L32BWA 404F03C6");
            C("24 policy: STUDIO500_ONLINE_EDIT_ALLOW adds a pair for one process", OnlineEditTargetPolicy.Load(none).Count == 1, "");
        }
        finally { Environment.SetEnvironmentVariable(OnlineEditTargetPolicy.EnvName, saved); }
    }

    static Instruction Ins(string mn, params string[] ops) => new(mn, ops.Select(SlcFormat.ParseOperand));

    /// <summary>End to end against a running loopback emulator. slc is loaded into it (a read-only copy of station A).</summary>
    public static void EndToEnd(Action<string, bool, string?> C, Action<string> Info, string host, int enip, string slc, string outDir)
    {
        if (!EmulatorProgramLoad.IsLoopbackHost(host)) { C("24 e2e: target is loopback", false, host); return; }
        Info($"E2E against the Studio 500 Emulator at {host}:{enip} (admin {EmulatorProgramLoad.AdminPortForEnip(enip)}), program {Path.GetFileName(slc)}");
        var logPath = Path.Combine(outDir, "online-edit-e2e.log");
        if (File.Exists(logPath)) File.Delete(logPath);
        var log = new OnlineEditLog(logPath);
        string sha0 = EmulatorProgramLoad.FileSha256(slc);
        EmulatorProgramLoad.Load(host, enip, slc, catalog: "1766-L32BWA");
        EmulatorProgramLoad.SetMode(host, enip, "Remote Run");
        var project = SlcFormat.Parse(File.ReadAllText(slc), "station A");
        var target = new EmulatorOnlineEditTarget(host, enip);
        var oe = OnlineEditor.Connect(target, project, "Verify 24", out var mm, log);
        C("24 e2e: station A loaded into the emulator matches the project (online editing may start)", mm is null && !oe.Proc.HasEdits && oe.Editing == "runtime", mm ?? oe.Editing);
        C("24 e2e: the station A program is a MicroLogix 1400 project", oe.Ml1400, "");

        // mismatch blocks
        var changed = project.Clone();
        changed.File(2).Rungs[0].Elements.Insert(0, Ins("XIC", "S:1/15"));
        OnlineEditor.Connect(target, changed, "Verify 24 mismatch", out var mm2, log);
        C("24 e2e: a project that differs from the controller is reported as a mismatch (Logic blocks online editing)", mm2 is not null, mm2 ?? "");

        int n2 = project.File(2).Rungs.Count;
        string sig0 = OnlineEditZones.Signature(project.File(2).Rungs[0]);

        // Verify gate
        var ed = oe.StartModify(2, 0);
        var marks = oe.Markers(2);
        C("24 e2e: Start Rung Edits shows e above r (computer memory only)", marks.GetValueOrDefault(0) == 'e' && marks.GetValueOrDefault(1) == 'r' && !target.State().EditsPresent, string.Join("", marks.Select(k => k.Key + ":" + k.Value)));
        ed.Rung.Elements.Clear(); ed.Rung.Elements.Add(Ins("XIC", "S:1/15"));
        C("24 e2e: Verify must pass: a rung with no output is not accepted and nothing reaches the processor",
            Refused(() => oe.AcceptRung(), "Verify") && !target.State().EditsPresent, "");
        oe.CancelRungEdits();
        C("24 e2e: Cancel Rung Edits sends nothing", !target.State().EditsPresent && !oe.HasLocalEdit, "");

        // modify, accept, test, untest, test, assemble
        ed = oe.StartModify(2, 0);
        ed.Rung.Elements.Insert(0, Ins("XIC", "S:1/15"));
        oe.AcceptRung();
        var z = target.State().Zones[2];
        C("24 e2e: Accept Rung in REM Run: the processor holds I above R (help 199373)", z.StartsWith("IR", StringComparison.Ordinal) && oe.Markers(2).GetValueOrDefault(0) == 'I' && oe.Markers(2).GetValueOrDefault(1) == 'R', z[..Math.Min(4, z.Length)]);
        C("24 e2e: a second Start Rung Edits on the R rung is refused", Refused(() => oe.StartModify(2, 1), "marked R"), "");
        oe.Test();
        C("24 e2e: Test Edits: testing in the processor", target.State().Testing && oe.Proc.Testing, "");
        oe.Untest();
        C("24 e2e: Untest Edits: back to R operating, edits still present", !target.State().Testing && target.State().EditsPresent, "");
        oe.Test();
        oe.Assemble();
        var up = target.Upload();
        C("24 e2e: Assemble Edits: no edits left, same rung count, rung 0 now starts with the XIC", !target.State().EditsPresent && up.Program.File(2).Rungs.Count == n2
            && OnlineEditZones.Signature(up.Program.File(2).Rungs[0]).StartsWith("XIC[S:1/15]", StringComparison.Ordinal), "");
        C("24 e2e: upload after Assemble matches Logic's copy", oe.LastUploadCompare is null && oe.UploadCompares >= 1, oe.LastUploadCompare ?? "");
        var proj2 = project.Clone(); oe.ApplyToProject(proj2);
        C("24 e2e: the project updated from the processor equals a fresh upload", OnlineEditor.Difference(proj2, target.Upload().Program) is null, "");

        // reload original, cancel path
        EmulatorProgramLoad.Load(host, enip, slc, catalog: "1766-L32BWA");
        EmulatorProgramLoad.SetMode(host, enip, "Remote Run");
        C("24 e2e: after another download Logic's next step is refused (program changed in the controller)", Refused(() => oe.StartModify(2, 0), "changed since Logic read it") && !oe.HasLocalEdit, "");
        oe = OnlineEditor.Connect(target, project, "Verify 24", out mm, log);
        ed = oe.StartModify(2, 0);
        ed.Rung.Elements.Insert(0, Ins("XIC", "S:1/15"));
        oe.AcceptRung();
        oe.StartInsert(2, 5);
        oe.Local!.Rung.Elements.AddRange(project.File(2).Rungs[0].Elements.Select(e => e.Clone()));
        oe.AcceptRung();
        oe.StartDelete(2, 8);
        oe.AcceptRung();
        z = target.State().Zones[2];
        C("24 e2e: three pending edits (modify, insert, delete) in LAD 2", z.Count(c => c == 'I') == 2 && z.Count(c => c == 'R') == 1 && z.Count(c => c == 'D') == 1, z);
        oe.Test();
        oe.CancelEdits();
        up = target.Upload();
        C("24 e2e: Cancel Edits restores the original program (upload equals the station A project, no edits)", !target.State().EditsPresent && OnlineEditor.Difference(project, up.Program) is null && oe.LastUploadCompare is null,
            OnlineEditor.Difference(project, up.Program) ?? oe.LastUploadCompare ?? "");
        C("24 e2e: rung 0 is the original again", OnlineEditZones.Signature(up.Program.File(2).Rungs[0]) == sig0, "");
        C("24 e2e: Test / Untest / Assemble / Cancel with no edits are refused", Refused(() => oe.Test()) && Refused(() => oe.Untest()) && Refused(() => oe.Assemble()) && Refused(() => oe.CancelEdits()), "");

        // modes
        EmulatorProgramLoad.SetMode(host, enip, "Run");
        C("24 e2e: RUN (LCD mode switch) refuses Start Rung Edits (1766-UM001P p.125)", Refused(() => oe.StartModify(2, 0), "not available"), oe.NotAvailable ?? "");
        EmulatorProgramLoad.SetMode(host, enip, "Fault");
        C("24 e2e: a faulted processor refuses Start Rung Edits", Refused(() => oe.StartModify(2, 0)), oe.NotAvailable ?? "");
        EmulatorProgramLoad.Load(host, enip, slc, catalog: "1766-L32BWA");
        EmulatorProgramLoad.SetMode(host, enip, "Remote Program");
        oe = OnlineEditor.Connect(target, project, "Verify 24", out mm, log);
        ed = oe.StartModify(2, 0);
        ed.Rung.Elements.Insert(0, Ins("XIC", "S:1/15"));
        oe.AcceptRung();
        C("24 e2e: REM Program: Accept takes effect at once, no zone markers (1766-UM001P p.126)", !target.State().EditsPresent
            && OnlineEditZones.Signature(target.Upload().Program.File(2).Rungs[0]).StartsWith("XIC[S:1/15]", StringComparison.Ordinal), "");
        EmulatorProgramLoad.SetMode(host, enip, "Remote Test");
        oe = OnlineEditor.Connect(target, target.Upload().Program, "Verify 24", out mm, log);
        C("24 e2e: REM Test is runtime online editing", mm is null && oe.Editing == "runtime", oe.Editing);
        // ML1400 RUN-mode MSG rule (1766-UM001P ch. 7)
        EmulatorProgramLoad.SetMode(host, enip, "Remote Run");
        oe.StartInsert(2, 0);
        oe.Local!.Rung.Elements.AddRange(new LadderElement[] { Ins("XIC", "S:1/15"), Ins("PWM", "PWM:0") });
        // The 1766-UM001P RUN-mode MSG/PTO/PWM rule itself is covered offline in section 21 (OnlineEditChecks); here PWM is
        // stopped earlier, by Verify, because PWM is not in Logic's instruction table yet.
        C("24 e2e: a PWM rung in REM Run is not accepted (Verify: PWM is not in the instruction table yet), nothing reaches the processor",
            Refused(() => oe.AcceptRung(), "PWM") && !target.State().EditsPresent, "");
        oe.CancelRungEdits();

        // restore the emulator to the unmodified station A and log check
        EmulatorProgramLoad.Load(host, enip, slc, catalog: "1766-L32BWA");
        C("24 e2e: the station A copy file is unchanged by the run", EmulatorProgramLoad.FileSha256(slc) == sha0, sha0);
        var lines = File.Exists(logPath) ? File.ReadAllLines(logPath) : Array.Empty<string>();
        string[] ops = ["connect", "Start Rung Edits", "Accept Rung REFUSED", "Cancel Rung Edits", "Accept Rung", "Test Edits", "Untest Edits", "Assemble Edits", "Cancel Edits", "Insert Rung", "Delete Rung", "upload compare", "Start Rung Edits REFUSED", "Test Edits REFUSED"];
        var missing = ops.Where(o => !lines.Any(l => l.Contains(" | " + o + " | ", StringComparison.Ordinal))).ToList();
        C("24 e2e: every operation and refusal is in the online edit log", missing.Count == 0, "missing: " + string.Join(", ", missing) + " (" + lines.Length + " lines)");
        Info("Log: " + logPath + " (" + lines.Length + " lines)");
    }
}
