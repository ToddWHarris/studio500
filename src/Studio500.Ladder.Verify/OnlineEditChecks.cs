// Copyright (c) Bartlow Enterprises. All rights reserved.
// (Logic 1.12.0): online edit model checks. OnlineEditZones (processor side, shared with Emulator 1.3.0) and
// OnlineEditor (Logic side) against an in-memory processor. No network, no PLC. Behavior: RSLogix 500 help 199373 /
// 199375 / 199378 / 199379 / 199381 and 1766-UM001P ch. 7 p.123-126 (reference library).

using Studio500.Core.Plc;

namespace Studio500.Ladder.Verify;

static class OnlineEditChecks
{
    static string ResolveDemo1A(string? repoRoot)
    {
        var cands = new[]
        {
            VerifyPaths.Dev + "/docs/video1-demo/SAMPLE STATION A DEMO/SAMPLE STATION A DEMO.SLC",
            repoRoot is null ? null : Path.Combine(repoRoot, "samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC"),
            Directory.Exists(VerifyPaths.Stations + "/slc-20261124") ? Directory.GetFiles(VerifyPaths.Stations + "/slc-20261124", VerifyPaths.StationAPrefix + "*.SLC").FirstOrDefault() : null,
        };
        return cands.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && File.Exists(c)) ?? cands[0]!;
    }

    /// <summary>In-memory processor with edit zones: what the emulator admin API does, without HTTP.</summary>
    sealed class FakeProcessor : IOnlineEditTarget
    {
        public OnlineEditZones Z;
        public bool Runtime = true;
        public bool Ml1400;
        public int Rev = 1;
        public int Sent;
        public FakeProcessor(LadderProgram p, bool ml1400) { Z = new OnlineEditZones(p); Ml1400 = ml1400; }
        public string Name => "fake";
        OnlineTargetReply Reply(bool ok, string? msg, string? err) =>
            new(ok, msg, err, Z.HasEdits, Z.Testing, Runtime ? "runtime" : "program", Z.ZoneLetters(), null, Rev, "");
        public OnlineTargetReply State() => Reply(true, null, "");
        public OnlineTargetReply Accept(OnlineAcceptKind kind, int file, int rung, string? text, string? comment, string client)
        {
            Sent++;
            try
            {
                List<LadderElement>? els = null;
                List<SlcFormat.InlineParams>? ps = null;
                if (text is not null) ps = OnlineEditZones.ParseRung(text, out els);
                var m = Z.Accept(kind, file, rung, els, comment, Runtime, Ml1400);
                if (ps is not null) Z.ApplyInlineParams(ps);
                Rev++;
                return Reply(true, m, "");
            }
            catch (OnlineEditRefused ex) { return Reply(false, null, ex.Message); }
        }
        public OnlineTargetReply Command(string action, string client)
        {
            Sent++;
            try
            {
                var m = action switch { "test" => Z.Test(), "untest" => Z.Untest(), "assemble" => Z.Assemble(), _ => Z.Cancel() };
                Rev++;
                return Reply(true, m, "");
            }
            catch (OnlineEditRefused ex) { return Reply(false, null, ex.Message); }
        }
        public (LadderProgram Program, Dictionary<int, string> Zones, bool Testing) Upload() => (Z.Program.Clone(), Z.ZoneLetters(), Z.Testing);
    }

    static bool Refused(Action a, string? contains = null)
    {
        try { a(); return false; }
        catch (OnlineEditRefused ex) { return contains is null || ex.Message.Contains(contains, StringComparison.Ordinal); }
    }

    static Instruction Ins(string mn, params string[] ops) => new(mn, ops.Select(SlcFormat.ParseOperand));

    public static void Run(Action<string, bool, string?> C, Action<string> Info, string? repoRoot)
    {
        Info("online edits: processor edit zones and Logic's online editor (offline, in-memory processor)");
        var demoPath = ResolveDemo1A(repoRoot);
        if (!File.Exists(demoPath)) { Info("- SKIP: " + demoPath + " not present"); return; }
        var demoName = Path.GetFileNameWithoutExtension(demoPath);
        var src = SlcFormat.Parse(File.ReadAllText(demoPath), demoName);
        C($"{demoName} is a MicroLogix 1400 (Bul.1766) project", ControllerIdentityCheck.ProjectBulletin(src) == "1766", ControllerIdentityCheck.ProjectBulletin(src));
        var xic = Ins("XIC", "S:1/15");

        // ---- processor model (help 199373 / 199378 / 199381) ----
        {
            var z = new OnlineEditZones(src.Clone());
            var r0 = OnlineEditZones.Signature(z.Program.File(2).Rungs[0]);
            var els = z.Program.File(2).Rungs[0].Elements.Select(e => e.Clone()).ToList(); els.Insert(0, xic.Clone());
            z.Accept(OnlineAcceptKind.Modify, 2, 0, els, null, runtime: true, ml1400: true);
            C("zones: Accept of a modified rung in Run gives I above R (help 199373)", z.ZoneAt(2, 0) == EditZone.Insert && z.ZoneAt(2, 1) == EditZone.Replace, string.Join("", z.ZoneLetters()[2].Take(4)));
            var ex = z.Executing().File(2).Rungs;
            C("zones: before Test the R rung operates and the I rung does not", OnlineEditZones.Signature(ex[0]) == r0, "");
            z.Test();
            C("zones: Test Edits: the I rung operates and the R rung is ignored", z.Testing && OnlineEditZones.Signature(z.Executing().File(2).Rungs[0]).StartsWith("XIC[S:1/15]", StringComparison.Ordinal)
                && z.Executing().File(2).Rungs.Count == src.File(2).Rungs.Count, OnlineEditZones.Signature(z.Executing().File(2).Rungs[0]));
            z.Untest();
            C("zones: Untest Edits returns to before testing (help 199381)", !z.Testing && OnlineEditZones.Signature(z.Executing().File(2).Rungs[0]) == r0 && z.HasEdits, "");
            z.Assemble();
            C("zones: Assemble Edits removes R, keeps the I rung, no markers left", !z.HasEdits && z.Program.File(2).Rungs.Count == src.File(2).Rungs.Count
                && OnlineEditZones.Signature(z.Program.File(2).Rungs[0]).StartsWith("XIC[S:1/15]", StringComparison.Ordinal), "");
            C("zones: Test / Untest / Assemble / Cancel with no edits are refused", Refused(() => z.Test()) && Refused(() => z.Untest()) && Refused(() => z.Assemble()) && Refused(() => z.Cancel()), "");
        }
        {
            var z = new OnlineEditZones(src.Clone());
            int n2 = z.Program.File(2).Rungs.Count, n10 = z.Program.File(10).Rungs.Count;
            z.Accept(OnlineAcceptKind.Insert, 2, 1, new List<LadderElement> { xic.Clone(), Ins("OTE", "N7:25/0") }, null, true, true);
            z.Accept(OnlineAcceptKind.Delete, 10, 0, null, null, true, true);
            var els = z.Program.File(2).Rungs[0].Elements.Select(e => e.Clone()).ToList(); els.Insert(0, xic.Clone());
            z.Accept(OnlineAcceptKind.Modify, 2, 0, els, null, true, true);
            C("zones: several pending edits across LAD 2 and LAD 10 (insert, modify, delete)", z.ZoneLetters()[2].StartsWith("IRI", StringComparison.Ordinal) && z.ZoneLetters()[10][0] == 'D', z.ZoneLetters()[2][..4] + " / " + z.ZoneLetters()[10][..2]);
            C("zones: an R or D rung cannot be edited again before Test/Assemble/Cancel", Refused(() => z.Accept(OnlineAcceptKind.Delete, 2, 1, null, null, true, true), "marked R")
                && Refused(() => z.Accept(OnlineAcceptKind.Modify, 10, 0, new List<LadderElement> { xic.Clone(), Ins("OTE", "N7:25/1") }, null, true, true), "marked D"), "");
            C("zones: deleting an unassembled I rung is refused (Cancel Edits removes it)", Refused(() => z.Accept(OnlineAcceptKind.Delete, 2, 0, null, null, true, true), "Cancel Edits"), "");
            var d = OnlineEditZones.FromProcessor(z.Program, z.ZoneLetters(), z.Testing);
            C("zones: zone letters round trip through an upload (FromProcessor / ZoneLetters)", d.ZoneLetters()[2] == z.ZoneLetters()[2] && d.ZoneLetters()[10] == z.ZoneLetters()[10], "");
            z.Cancel();
            C("zones: Cancel Edits removes every I rung and keeps R and D rungs as they were", !z.HasEdits && z.Program.File(2).Rungs.Count == n2 && z.Program.File(10).Rungs.Count == n10
                && OnlineEditor.Difference(z.Program, src) is null, OnlineEditor.Difference(z.Program, src) ?? "");
            z.Accept(OnlineAcceptKind.Delete, 10, 0, null, null, true, true); z.Test(); z.Assemble();
            C("zones: Delete, Test, Assemble removes the rung", z.Program.File(10).Rungs.Count == n10 - 1 && !z.HasEdits, "");
        }
        {
            var z = new OnlineEditZones(src.Clone());
            int n = z.Program.File(2).Rungs.Count;
            z.Accept(OnlineAcceptKind.Insert, 2, 0, new List<LadderElement> { xic.Clone(), Ins("OTE", "N7:25/0") }, null, runtime: false, ml1400: true);
            C("zones: Program mode online edit takes effect at once with no markers (1766-UM001P p.126)", !z.HasEdits && z.Program.File(2).Rungs.Count == n + 1, "");
            var msg = new List<LadderElement> { xic.Clone(), Ins("MSG", "N7:25") };
            C("zones: ML1400 RUN mode refuses MSG / PTO / PWM rungs (1766-UM001P ch. 7 wording)",
                Refused(() => z.Accept(OnlineAcceptKind.Insert, 2, 0, msg, null, true, true), OnlineEditZones.RunModeMsgPtoPwm)
                && Refused(() => z.Accept(OnlineAcceptKind.Insert, 2, 0, new List<LadderElement> { xic.Clone(), Ins("PTO", "N7:25") }, null, true, true), OnlineEditZones.RunModeMsgPtoPwm)
                && Refused(() => z.Accept(OnlineAcceptKind.Insert, 2, 0, new List<LadderElement> { xic.Clone(), Ins("PWM", "N7:25") }, null, true, true), OnlineEditZones.RunModeMsgPtoPwm), "");
            C("zones: the MSG RUN rule is ML1400 only; Program mode on the ML1400 accepts it",
                !Refused(() => new OnlineEditZones(src.Clone()).Accept(OnlineAcceptKind.Insert, 2, 0, msg, null, true, ml1400: false))
                && !Refused(() => new OnlineEditZones(src.Clone()).Accept(OnlineAcceptKind.Insert, 2, 0, msg, null, runtime: false, ml1400: true)), "");
            C("zones: a new data file or an element past the end is refused (data tables cannot change size)",
                Refused(() => z.Accept(OnlineAcceptKind.Insert, 2, 0, new List<LadderElement> { xic.Clone(), Ins("OTE", "N60:0/0") }, null, true, true), OnlineEditZones.DataTableResize)
                && Refused(() => z.Accept(OnlineAcceptKind.Insert, 2, 0, new List<LadderElement> { xic.Clone(), Ins("OTE", "N7:999/0") }, null, true, true), OnlineEditZones.DataTableResize), "");
            C("zones: JSR to a program file that does not exist is refused (no program file create online)",
                Refused(() => z.Accept(OnlineAcceptKind.Insert, 2, 0, new List<LadderElement> { xic.Clone(), Ins("JSR", "200") }, null, true, true), OnlineEditZones.ProgramFileCreate), "");
            C("zones: JSR to an existing program file is accepted (JSR 10)",
                !Refused(() => new OnlineEditZones(src.Clone()).Accept(OnlineAcceptKind.Insert, 2, 0, new List<LadderElement> { xic.Clone(), Ins("JSR", "10") }, null, true, true)), "");
            C("zones: an empty rung and a rung past END are refused",
                Refused(() => z.Accept(OnlineAcceptKind.Insert, 2, 0, new List<LadderElement>(), null, true, true))
                && Refused(() => z.Accept(OnlineAcceptKind.Modify, 2, 9999, new List<LadderElement> { xic.Clone() }, null, true, true)), "");
        }
        {
            var ps = OnlineEditZones.ParseRung("SOR XIC S:1/15 TON T4:9 1.0 7 0 EOR", out var els);
            C("zones: rung text from Logic parses with the TON preset (PRE written to the data table on Accept, 1766-UM001P p.124)", els.Count == 2 && ps.Count == 1 && ps[0].Preset == 7, ps.Count + "");
        }

        // ---- Logic's online editor against the in-memory processor ----
        {
            var proj = src.Clone();
            var fp = new FakeProcessor(src.Clone(), ml1400: true);
            var oe = OnlineEditor.Connect(fp, proj, "verify", out var mm);
            C("editor: Connect reads the processor; project matches; ML1400 detected", mm is null && oe.Ml1400 && oe.EditsText == "No Edits", mm ?? "");
            var le = oe.StartModify(2, 0);
            le.Change("Insert XIC", (p, r) => LadderDocument.PlaceInstruction(r, null, null, (Instruction)xic.Clone()));
            var mk = oe.Markers(2);
            C("editor: Start Rung Edits shows lowercase e above r, nothing sent (help 199378)", mk.GetValueOrDefault(0) == 'e' && mk.GetValueOrDefault(1) == 'r' && fp.Sent == 0
                && oe.ViewProgram().File(2).Rungs.Count == src.File(2).Rungs.Count + 1, string.Join(",", mk.Select(k => k.Key + "" + k.Value)));
            oe.AcceptRung();
            mk = oe.Markers(2);
            C("editor: Accept Rung sends once; markers become upper case I and R; Edits Present", fp.Sent == 1 && mk.GetValueOrDefault(0) == 'I' && mk.GetValueOrDefault(1) == 'R' && oe.EditsText == "Edits Present"
                && fp.Z.ZoneLetters()[2] == oe.Proc.ZoneLetters()[2], oe.Status);
            C("editor: the project is unchanged while edits are pending", !oe.ApplyToProject(proj) && OnlineEditor.Difference(proj, src) is null, "");
            oe.Test();
            C("editor: Test Edits on the processor and in Logic", fp.Z.Testing && oe.Proc.Testing && oe.EditsText.Contains("testing", StringComparison.Ordinal), oe.Status);
            oe.Untest();
            C("editor: Untest Edits on the processor and in Logic", !fp.Z.Testing && !oe.Proc.Testing && oe.Proc.HasEdits, oe.Status);
            oe.Test(); oe.Assemble();
            bool changed = oe.ApplyToProject(proj);
            C("editor: Assemble Edits: No Edits; the project gets the assembled rung; project equals an upload",
                changed && oe.EditsText == "No Edits" && OnlineEditor.Difference(proj, fp.Upload().Program) is null
                && OnlineEditZones.Signature(proj.File(2).Rungs[0]).StartsWith("XIC[S:1/15]", StringComparison.Ordinal), OnlineEditor.Difference(proj, fp.Upload().Program) ?? "");
            C("editor: a later Connect matches the assembled project (reconnect)", OnlineEditor.Connect(fp, proj, "verify2", out var mm2) is { Proc.HasEdits: false } && mm2 is null, mm2 ?? "");

            // insert + delete + cancel across files
            oe.StartInsert(10, 0);
            oe.Local!.Change("rung", (p, r) => { LadderDocument.PlaceInstruction(r, null, null, (Instruction)xic.Clone()); LadderDocument.PlaceInstruction(r, r.Elements[0], null, Ins("OTE", "N7:26/0")); });
            C("editor: Insert Rung shows lowercase i", oe.Markers(10).GetValueOrDefault(0) == 'i', "");
            oe.AcceptRung();
            oe.StartDelete(2, 3);
            C("editor: Delete Rung shows lowercase d", oe.Markers(2).GetValueOrDefault(3) == 'd', "");
            oe.AcceptRung();
            C("editor: two pending edits in LAD 10 (I) and LAD 2 (D)", oe.Proc.ZoneAt(10, 0) == EditZone.Insert && oe.Proc.ZoneAt(2, 3) == EditZone.Delete, "");
            var before = proj.Clone();
            oe.CancelEdits();
            C("editor: Cancel Edits: I removed, D kept, project unchanged, processor equals project",
                !oe.Proc.HasEdits && !oe.ApplyToProject(proj) && OnlineEditor.Difference(proj, before) is null && OnlineEditor.Difference(fp.Upload().Program, proj) is null, "");

            // Cancel Rung Edits sends nothing
            int sent = fp.Sent;
            oe.StartModify(2, 2); oe.CancelRungEdits();
            C("editor: Cancel Rung Edits sends nothing and leaves no markers", fp.Sent == sent && oe.Markers(2).Count == 0, "");

            // refusals
            var bad = oe.StartInsert(2, 0);
            bad.Change("rung", (p, r) => { LadderDocument.PlaceInstruction(r, null, null, (Instruction)xic.Clone()); LadderDocument.PlaceInstruction(r, r.Elements[0], null, Ins("OTE", "N60:0/0")); });
            bool refused = Refused(() => oe.AcceptRung());
            C("editor: a processor refusal leaves the rung under edit and no zones", refused && oe.HasLocalEdit && !oe.Proc.HasEdits, "");
            oe.CancelRungEdits();
            oe.StartModify(2, 0);
            fp.Rev += 5; // another device or a download changed the program
            C("editor: a processor change since Logic read it refuses Accept and re-reads", Refused(() => oe.AcceptRung(), "changed since Logic read it") && !oe.HasLocalEdit, "");
            proj.File(2).Rungs.RemoveAt(0);
            C("editor: a project that does not match the processor is reported on Connect", OnlineEditor.Connect(fp, proj, "v3", out var mm3) is not null && mm3 is not null, mm3 ?? "");
        }
        {
            // Program mode: immediate; 1100 identity regression on the same model
            var fp = new FakeProcessor(src.Clone(), ml1400: true) { Runtime = false };
            var proj = src.Clone();
            var oe = OnlineEditor.Connect(fp, proj, "verify", out _);
            oe.StartInsert(2, 0);
            oe.Local!.Change("rung", (p, r) => { LadderDocument.PlaceInstruction(r, null, null, (Instruction)xic.Clone()); LadderDocument.PlaceInstruction(r, r.Elements[0], null, Ins("OTE", "N7:27/0")); });
            oe.AcceptRung();
            C("editor: Program mode Accept is in effect at once; the project follows with no Assemble", !oe.Proc.HasEdits && oe.ApplyToProject(proj) && proj.File(2).Rungs.Count == src.File(2).Rungs.Count + 1, oe.Status);
        }

        // ---- Logic source wiring ----
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            string S(string rel) { var p = Path.Combine(repoRoot, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
            var oeSrc = S("Studio500.Desktop/MainWindow.OnlineEdits.cs");
            var mw = S("Studio500.Desktop/MainWindow.cs");
            C("LogicRevision.Version is 1.12.0 or later", PunchListChecks.VersionAtLeast(S("Studio500.Desktop/LogicRevision.cs"), "1.12.0"), "");
            C("online edits on the emulator use the admin API editor, keep the Engineer login rule, and do not take the 1400 PCCC refusal",
                oeSrc.Contains("PlcWriteSwitch.CanSend(", StringComparison.Ordinal) && !oeSrc.Contains("RefuseUnverified1400(", StringComparison.Ordinal)
                && oeSrc.Contains("new EmulatorOnlineEditTarget(", StringComparison.Ordinal) && mw.Contains("EmulatorEdits ? BeginEmulatorRungEdit(out rung)", StringComparison.Ordinal), "");
            C("Accept / Test / Untest / Assemble / Cancel Edits on the emulator ask Send / Cancel first", oeSrc.Contains("_writes.Confirm(this, \"Accept Rung\"", StringComparison.Ordinal) && oeSrc.Contains("_writes.Confirm(this, title", StringComparison.Ordinal), "");
            C("Edit menu has Start Rung Edits, Accept Rung, Test Edits, Untest Edits, Assemble Edits, Cancel Edits",
                new[] { "Start _Rung Edits", "_Accept Rung", "_Test Edits", "_Untest Edits", "A_ssemble Edits", "Cancel _Edits" }.All(t => mw.Contains("\"" + t + "\"", StringComparison.Ordinal)), "");
            C("online Insert / Delete rung go to the processor editor (not the offline document)",
                S("Studio500.Desktop/MainWindow.RungMenu.cs").Contains("EmulatorInsertRung(", StringComparison.Ordinal) && S("Studio500.Desktop/MainWindow.RungMenu.cs").Contains("EmulatorDeleteRung(", StringComparison.Ordinal), "");
            C("Extend the data file is refused during an online edit (1766-UM001P ch. 7)", mw.Contains("OnlineEditZones.DataTableResize", StringComparison.Ordinal), "");
            C("Allow Online Edits cleared refuses online edits of that file (help 208629)", oeSrc.Contains("AllowOnlineEdits == false", StringComparison.Ordinal), "");
            C("the emulator admin client is loopback only", Refused2(() => new EmulatorOnlineEditTarget("192.0.2.250", 44818)), "");
        }
    }

    static bool Refused2(Action a) { try { a(); return false; } catch (InvalidOperationException) { return true; } }
}
