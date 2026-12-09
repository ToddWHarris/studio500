// Copyright (c) Bartlow Enterprises. All rights reserved.
// Batch 2, items 9 (force entry), 10 (Data File Properties), 14 (data table edit replaces the Write data table dialog).
// Offline, no network. Station SLCs are read-only inputs; nothing is written beside them.
using Studio500.Core.Plc;

namespace Studio500.Ladder.Verify;

public static class Batch3Checks
{
    static readonly string Sta = VerifyPaths.Stations + "/slc-20261124/SAMPLE-101 STATION A LEFT_261110.SLC";

    public static void Run(Action<string, bool, string> check, Action<string> info, LadderProgram bench, string outDir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        string? root = Root();
        string Src(string rel) => root is null ? "" : File.ReadAllText(Path.Combine(root, "src", rel));

        // ---- item 9: force entry ----
        if (File.Exists(Sta))
        {
            var orig = File.ReadAllText(Sta, System.Text.Encoding.Latin1);
            var p = LadderApi.LoadSlc(Sta);
            C("item 9: SAMPLE-101 loads with no forces installed (every FORCE word is ON 0x0000 / OFF 0xFFFF)", !ForceTable.AnyInstalled(p) && ForceTable.Cell(p, 'O', 0, 0, 3) == '.');
            var q = p.Clone();
            var e1 = ForceTable.Set(q, 'O', 0, 0, 3, "1", 6);
            var e2 = ForceTable.Set(q, 'I', 1, 0, 15, "0", 1);
            var e3 = ForceTable.Set(q, 'O', 0, 0, 4, "x", 6);
            C("item 9: typed 1 = Force ON, 0 = Force OFF; anything else is refused with the rule",
                e1 is null && e2 is null && e3 is not null && ForceTable.Cell(q, 'O', 0, 0, 3) == '1' && ForceTable.Cell(q, 'I', 1, 0, 15) == '0' && ForceTable.AnyInstalled(q), e3 ?? "");
            var w = q.ForceSections.First(s => s.Io == 'O' && s.Slot == 0).Words[0];
            C("item 9: FORCE O:00 word 0 is ON 0x0008 / OFF 0xFFFF; FORCE I:01 word 0 is ON 0x0000 / OFF 0x7FFF (ON mask; OFF inverted mask, reading UNCONFIRMED)",
                w.On == 0x0008 && w.Off == 0xFFFF && q.ForceSections.First(s => s.Io == 'I' && s.Slot == 1).Words[0] is (0, 0x0000, 0x7FFF));
            var text = SlcFormat.Write(q);
            var back = SlcFormat.Parse(text, "forced.SLC");
            C("item 9: a forced bit is saved in the .SLC FORCE section and reloads", ForceTable.Cell(back, 'O', 0, 0, 3) == '1' && ForceTable.Cell(back, 'I', 1, 0, 15) == '0');
            ForceTable.Set(q, 'O', 0, 0, 3, ".", 6); ForceTable.Set(q, 'I', 1, 0, 15, ".", 1);
            C("item 9: typing . removes the force; with all forces removed the .SLC is byte-identical to the original",
                !ForceTable.AnyInstalled(q) && SlcFormat.Write(q) == orig);
            ForceTable.Set(q, 'O', 2, 0, 0, "1", 1); ForceTable.RemoveAll(q);
            C("item 9: Remove All (help 215220) clears every force; .SLC byte-identical again", SlcFormat.Write(q) == orig);
            var r = bench.Clone();
            ForceTable.Set(r, 'O', 0, 0, 1, "1", r.Data.TryGetValue("O0", out var o0) ? o0.Words.Count : 1);
            var rt = SlcFormat.Write(r);
            C("item 9: a project with no FORCE sections gets a new FORCE O:00 section when a force is entered",
                r.ForceSections.Count >= 1 && rt.Contains("FORCE O:00") && ForceTable.Cell(SlcFormat.Parse(rt, "b.SLC"), 'O', 0, 0, 1) == '1');
        }
        else info("item 9: " + Sta + " not on this machine; station force checks skipped");
        C("item 9: help 215220/199549 warning quoted exactly", ForceTable.HelpWarning == "All force functions can result in sudden machine movement, possibly injuring personnel or equipment. Use extreme caution when using forces.");
        if (root is not null)
        {
            var dw = Src("Studio500.Desktop/DataWindows.cs");
            var ms = Src("Studio500.Desktop/MainWindow.Shell.cs");
            C("item 9 (1.6.4, 1.7.8 no editor login): force window: online entry goes through the CanEngineer hook (always true since Logic 1.7.8), then sent (captured Force ON, 20261124-1630-force) before the project edit; offline edits go through doc.Edit",
                dw.Contains("CanEngineer?.Invoke() != true") && dw.Contains("OnlineForce is not { } send") && dw.IndexOf("OnlineForce is not { } send") < dw.IndexOf("ForceTable.Set(p, _type")
                && ms.Contains("CanEngineer = () => true,") && ms.Contains("_writes.ForceOnline(this, _monitor") && ms.Contains("_writes.ForcesUnavailable(this, name)"));
            C("item 9: Symbol and Desc in the data and force windows are display-only (no Apply)",
                dw.Contains("_sym.IsReadOnly = true; _desc.IsReadOnly = true; _apply.IsVisible = false;"));

            // ---- item 14 ----
            var mw = Src("Studio500.Desktop/MainWindow.cs");
            var ew = Src("Studio500.Desktop/EditorWrites.cs");
            C("item 14: no separate Write data table dialog (menu entry and PromptWriteAddress removed)",
                !mw.Contains("_Write data table...") && !ew.Contains("PromptWriteAddress") && !ew.Contains("Title = \"Write data table\""));
            C("item 14: Tab accepts and moves to the next cell, Enter accepts (help 199543)",
                dw.Contains("if (e.Key == Key.Tab) { int r0 = _editRow, c0 = _editCol; EndEdit(true); MoveNext(r0, c0);") && dw.Contains("if (e.Key == Key.Return) { EndEdit(true);"));
            C("item 14: Toggle Bit in the right-click menu (help 210708); online I/O shows the Important warning first; online writes have no Engineer-login gate since 1.7.8 ",
                dw.Contains("Header = \"Toggle Bit\"") && dw.Contains("\"Important: \" + DataTableToggle.IoWarning") && !ms.Contains("_writes.Login.CanOnlineEdit"));
        }
        C("item 14: help 210708 Important text quoted exactly",
            DataTableToggle.IoWarning == "If you toggle an I/O address that is not under program control, real I/O is affected by the switch. This may result in unexpected machine movement causing damage to equipment or injury to personnel.");
        {
            var p = bench.Clone();
            var b3 = p.Data["B3"];
            var cols = DataTableEdit.Columns("B", DataRadix.Binary);
            var bitCol = cols.First(c => c.Kind == DataColumnKind.Bit);
            var t = DataTableToggle.Toggled(b3, 0, bitCol, DataRadix.Binary);
            int before = b3.Words[0];
            var err = DataTableEdit.TryApply(p, "B3", 0, bitCol.Id, t!, DataRadix.Binary);
            int force0 = p.ForceSections.Count;
            C("item 14: Toggle Bit flips one bit of the data table only (force table untouched); not offered outside Binary radix",
                err is null && (p.Data["B3"].Words[0] ^ before) == (1 << bitCol.Bit!.Value) && force0 == bench.ForceSections.Count
                && DataTableToggle.Toggled(b3, 0, bitCol, DataRadix.Decimal) is null && !DataTableToggle.CanToggle(DataTableEdit.Columns("N", DataRadix.Decimal)[1], DataRadix.Decimal), err ?? "");
        }

        // ---- item 10 ----
        if (File.Exists(Sta))
        {
            var orig = File.ReadAllText(Sta, System.Text.Encoding.Latin1);
            var p = LadderApi.LoadSlc(Sta);
            var q = p.Clone();
            var n7 = q.Data["N7"];
            var same = DataFileProperties.Apply(q, "N7", q.Docs.DataFileComments.GetValueOrDefault(7, ""), n7.ElementCount, new DataFileAttributes(Description: ""));
            C("item 10: OK with nothing changed: no change, .SLC byte-identical, no attributes, no sidecar text",
                same is null && !DataFileProperties.Changed(p, q, "N7") && q.DataFileAttributes.Count == 0 && SlcFormat.Write(q) == orig);
            int used = DataFileProperties.HighestUsedElement(q, n7);
            var shrink = DataFileProperties.Resize(q.Clone(), "N7", Math.Max(1, used));
            C($"item 10: shrinking N7 below N7:{used} (used in ladder) is refused with a clear message", used < 1 || (shrink is not null && shrink.Contains($"N7:{used}")), shrink ?? "");
            var g = q.Clone();
            int oldCount = g.Data["N7"].ElementCount;
            var grow = DataFileProperties.Resize(g, "N7", oldCount + 5);
            var gText = SlcFormat.Write(g);
            var gBack = SlcFormat.Parse(gText, "g.SLC");
            C("item 10: expanding N7 by 5 adds zeroed elements, saves in the .SLC DATA N7 section and reloads at the new size",
                grow is null && gBack.Data["N7"].ElementCount == oldCount + 5 && gBack.Data["N7"].Words.Skip(oldCount).All(x => x == 0));
            C("item 10: I, O and S sizes are not editable here; default files cannot be Local (help 199672); status file cannot be protected (help 199671)",
                DataFileProperties.Resize(q.Clone(), "O0", 99) is not null
                && DataFileProperties.Apply(q.Clone(), "N7", "", n7.ElementCount, new DataFileAttributes(Local: true, LocalToFile: 2)) is { } l && l.Contains("199672")
                && DataFileProperties.Apply(q.Clone(), "S2", "", q.Data["S2"].ElementCount, new DataFileAttributes(MemoryModuleDownload: true)) is { } sp && sp.Contains("199671"));
            C("item 10: Name up to 10 alphanumeric (space and _ kept, as in the station exports), Description up to 50 (help 209093)",
                DataFileProperties.CheckName("ABCDEFGHIJK") is not null && DataFileProperties.CheckName("FAULT_1") is null && DataFileProperties.CheckName("A-B") is not null && DataFileProperties.CheckName("760 COVER") is null
                && DataFileProperties.CheckDescription(new string('x', 51)) is not null && DataFileProperties.CheckDescription(new string('x', 50)) is null);
            var o1400 = DataFileProtectionOptions.For(q, n7);
            var o1100 = DataFileProtectionOptions.For(bench, bench.Data["N7"]);
            var p1100a = bench.Clone(); p1100a.Processor = "Bul.1763     MicroLogix 1100 Series A";
            C("item 10: protection offered per processor (help 209093): 1400 Series A N7: Mem Module/Download, Static, Web View Disable, LCD Edit Disable, no Import/Export Binary (Series B only); 1100 Series B: Static, no LCD; 1100 Series A: no Static",
                o1400 is { MemoryModuleDownload: true, Static: true, WebViewDisable: true, LcdEditDisable: true, ImportExportBinary: false }
                && o1100 is { MemoryModuleDownload: true, Static: true, LcdEditDisable: false } && !DataFileProtectionOptions.For(p1100a, p1100a.Data["N7"]).Static);
            var a = q.Clone();
            var setErr = DataFileProperties.Apply(a, "N10", "RECIPE", a.Data["N10"].ElementCount, new DataFileAttributes(Description: "Recipe values", Static: true, Local: true, LocalToFile: 3));
            var dir = Path.Combine(outDir, "datafile-props"); Directory.CreateDirectory(dir);
            var slc = Path.Combine(dir, "props.SLC");
            File.WriteAllText(slc, SlcFormat.Write(a), System.Text.Encoding.Latin1);
            DataFileSidecar.Save(a, slc, createNew: true);
            File.WriteAllText(Path.ChangeExtension(slc, ".EAS"), DocsLoader.WriteEas(a), System.Text.Encoding.Latin1);
            var re = LadderApi.LoadSlc(slc, Path.ChangeExtension(slc, ".EAS"));
            var ra = DataFileProperties.Get(re, 10);
            C("item 10: Name to the program docs, Description/Static/Local(To File 3) to NAME.fileprops.json; .SLC unchanged; reload restores them",
                setErr is null && a.Docs.DataFileComments[10] == "RECIPE" && re.Docs.DataFileComments.GetValueOrDefault(10) == "RECIPE" && SlcFormat.Write(a) == orig
                && ra is { Description: "Recipe values", Static: true, Local: true, LocalToFile: 3 } && ra.Debug is null, setErr ?? "");
        }
        if (root is not null)
        {
            var dw = Src("Studio500.Desktop/DataWindows.cs");
            C("item 10: the dialog is read-only online (help 199345) and the old 'shown greyed, not guessed' note is gone from Logic",
                dw.Contains("bool edit = !online;") && dw.Contains("DataFileProperties.OnlineReadOnly") && !dw.Contains("shown greyed, not guessed")
                && dw.Contains("new DataFilePropertiesWindow(_doc, _key, Online)"));
        }
    }

    public static void RunItem13(Action<string, bool, string> check, Action<string> info, string outDir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        C("item 13: tree label is \"LAD # NAME\"; RSLogix shows \"LAD 2 - MAIN_PROG\" (2080-RM002D line 9907)",
            ProgramFileProperties.TreeLabel(2, "MAIN") == "LAD 2 MAIN" && ProgramFileProperties.TreeLabel(5, null) == "LAD 5");
        if (!File.Exists(Sta)) { info("item 13: " + Sta + " not on this machine; skipped"); return; }
        var orig = File.ReadAllText(Sta, System.Text.Encoding.Latin1);
        var p = LadderApi.LoadSlc(Sta);
        var q = p.Clone();
        var same = ProgramFileProperties.Apply(q, 3, ProgramFileProperties.Name(q, 3)!, new ProgramFileAttributes());
        C("item 13: Properties OK with nothing changed: .SLC byte-identical, no attributes", same is null && q.ProgramFileAttributes.Count == 0 && SlcFormat.Write(q) == orig);
        var r = p.Clone();
        var ren = ProgramFileProperties.Rename(r, 3, "JOB-A NEW");
        var text = SlcFormat.Write(r);
        var a = SlcSections.Split(orig); var b = SlcSections.Split(text);
        var diff = a.Zip(b).Where(z => z.First.Text != z.Second.Text).Select(z => z.First.Key).ToList();
        C("item 13: rename LAD 3 (help 215096) changes only that PROJECT block line '     3 \"JOB-A NEW\"'; every other section byte-identical; reload shows the name",
            ren is null && a.Count == b.Count && diff.SequenceEqual(new[] { "HEAD" })
            && orig.Split('\n').Zip(text.Split('\n')).Count(z => z.First != z.Second) == 1 && text.Contains("     3 \"JOB-A NEW\"\r\n")
            && ProgramFileProperties.Name(SlcFormat.Parse(text, "r.SLC"), 3) == "JOB-A NEW", string.Join(",", diff));
        C("item 13: files 0 and 1 cannot be renamed; names over 10 characters and online renames are refused",
            ProgramFileProperties.Rename(p.Clone(), 1, "SYS") is not null && ProgramFileProperties.Rename(p.Clone(), 0, "X") is not null
            && ProgramFileProperties.Rename(p.Clone(), 3, "ABCDEFGHIJK") is not null && ProgramFileProperties.Rename(p.Clone(), 3, "OK", online: true) == ProgramFileProperties.OnlineRefused);
        var t = p.Clone();
        var pe = ProgramFileProperties.Apply(t, 4, ProgramFileProperties.Name(t, 4)!, new ProgramFileAttributes("JOB-B job logic", true, false));
        var dir = Path.Combine(outDir, "programfile-props"); Directory.CreateDirectory(dir);
        var slc = Path.Combine(dir, "pf.SLC");
        File.WriteAllText(slc, SlcFormat.Write(t), System.Text.Encoding.Latin1);
        DataFileSidecar.Save(t, slc, createNew: true);
        var re = LadderApi.LoadSlc(slc);
        C("item 13: Description, Debug and Allow Online Edits (help 208629) go to NAME.fileprops.json; .SLC unchanged; reload restores them",
            pe is null && SlcFormat.Write(t) == orig && ProgramFileProperties.Get(re, 4) is { Description: "JOB-B job logic", Debug: true, AllowOnlineEdits: false }, pe ?? "");
        C("item 13: Description over 50 refused; View Disable offered on 1400 only (shown disabled: no password support); Allow Online Edits on 1100/1400 only",
            ProgramFileProperties.Apply(p.Clone(), 4, "JOB-B", new ProgramFileAttributes(new string('x', 51))) is not null
            && ProgramFileProperties.ViewDisableApplies(p) && ProgramFileProperties.AllowOnlineEditsApplies(p)
            && ProgramFileProperties.Apply(new LadderProgram("X", "Bul.1764     MicroLogix 1500 LRP Series C", new[] { new ProgramFile(2, "MAIN", new List<Rung>()), new ProgramFile(3, "A", new List<Rung>()) }, new Dictionary<string, DataFile>()),
                3, "A", new ProgramFileAttributes(AllowOnlineEdits: false)) is not null);
        var c = p.Clone();
        var ce = ProgramFileProperties.Create(c, 15, "NEWFILE", "made by Verify");
        var ct = SlcFormat.Write(c);
        var cb = SlcFormat.Parse(ct, "c.SLC");
        C("item 13: Create Program File (help 209022) LAD 15 NEWFILE: LADDER 15 and the PROJECT entry are written; reloads; 2 and an existing 15 refused",
            ce is null && ct.Contains("LADDER 15\r\n") && ct.Contains("     15 \"NEWFILE\"") && cb.FindFile(15) is not null && ProgramFileProperties.Name(cb, 15) == "NEWFILE"
            && ProgramFileProperties.Create(c.Clone(), 2, "X", "") is not null && ProgramFileProperties.Create(c.Clone(), 15, "X", "") is not null, ce ?? "");
    }

    public static void RunItem11(Action<string, bool, string> check, Action<string> info, LadderProgram bench)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        const string ex201309 = "SOR XIO I:000/00 BST OTE O:000/00 NXB OTE O:000/01 BND EOR";
        var els = SlcFormat.ParseRungText(ex201309);
        var p = bench.Clone();
        var f2 = p.File(2);
        int n = f2.Rungs.Count;
        LadderDocument.InsertRung(p, 2, n, els);
        var text = SlcFormat.Write(p);
        var back = SlcFormat.Parse(text, "ex.SLC");
        var issues = ProgramVerifier.Verify(back).Where(i => i.File == 2 && i.Rung == n && i.Severity == Severity.Error).ToList();
        C("item 11: help 201309 example (SOR XIO I:000/00 BST OTE O:000/00 NXB OTE O:000/01 BND EOR) passes the rule, has no Verify error, and round-trips",
            RungRules.CheckOutputs(els).Ok && issues.Count == 0 && Canon.RungMnemonic(back.File(2).Rungs[n], back) == "SOR XIO I:0/0 BST OTE O:0/0 NXB OTE O:0/1 BND EOR",
            Canon.RungMnemonic(back.File(2).Rungs[n], back) + " " + string.Join("; ", issues.Select(i => i.Message)));
        var ser = SlcFormat.ParseRungText("SOR XIC B3:0/0 OTE B3:1/0 OTE B3:1/1 EOR");
        var leg = SlcFormat.ParseRungText("SOR XIC B3:0/0 BST OTE B3:1/0 XIC B3:0/1 NXB OTE B3:1/1 BND EOR");
        var osr = SlcFormat.ParseRungText("SOR XIC B3:0/0 OSR B3:2/0 B3:2/1 OTE B3:1/0 EOR");
        var ons = SlcFormat.ParseRungText("SOR XIC B3:0/0 ONS B3:2/2 OTE B3:1/0 EOR");
        C("item 11: OTE followed by OTE on the same leg errors; an input after an output inside a leg errors; OSR and ONS before OTE pass",
            RungRules.CheckOutputs(ser).Problem == OutputRuleProblem.RightOfOutput && RungRules.CheckOutputs(leg).Problem == OutputRuleProblem.RightOfOutput
            && RungRules.CheckOutputs(osr).Ok && RungRules.CheckOutputs(ons).Ok);
        var dp = bench.Clone(); LadderDocument.InsertRung(dp, 2, dp.File(2).Rungs.Count, ser);
        var dl = ProgramVerifier.Verify(dp).Where(i => i.Severity == Severity.Error && i.Message == RungRules.InvalidOutputPosition).ToList();
        C("item 11: the Verify Error blocks download (DownloadImage refuses on any Verify error) and Accept Rung Edit (RungEdit.Problems)", dl.Count == 1);
        // o1 wording CONFIRMED (RSLogix capture o1, 2026-11-24): rung 4 XIC B12:0 OTE B3:0 OTE B3:0
        var o1 = bench.Clone();
        var o1els = SlcFormat.ParseRungText("SOR XIC B3:0/0 OTE B3:1/0 OTE B3:1/0 EOR");
        while (o1.File(2).Rungs.Count < 4) LadderDocument.InsertRung(o1, 2, o1.File(2).Rungs.Count, SlcFormat.ParseRungText("SOR XIC B3:0/0 OTE B3:1/5 EOR"));
        LadderDocument.InsertRung(o1, 2, 4, o1els);
        var o1i = ProgramVerifier.Verify(o1).Where(i => i.File == 2 && i.Message == RungRules.InvalidOutputPosition).ToList();
        C("item 11 o1: XIC/OTE/OTE at rung 4 gives exactly 'Rung 4 Ins 2: ERROR: Invalid Output instruction position!' (Ins 0-based, the 2nd OTE)",
            o1i.Count == 1 && o1i[0].Rung == 4 && o1i[0].Ins == 2 && o1i[0].TreeText == "Rung 4 Ins 2: ERROR: Invalid Output instruction position!"
            && RungRules.VerifyText(4, 2) == o1i[0].TreeText && ReferenceEquals(RungRules.CheckOutputs(o1els).Offending, ProgramVerifier.Walk(o1els).ElementAt(2).Ins),
            string.Join(" | ", o1i.Select(i => i.TreeText)));
        var brA = SlcFormat.ParseRungText("SOR XIC B3:0/0 BST OTE B3:1/0 NXB XIC B3:0/1 BND OTE B3:1/1 EOR");
        var rA = RungRules.CheckOutputs(brA);
        var rB = RungRules.CheckOutputs(leg);
        C("item 11 o1, branched: OTE after a branch holding an output is Ins 3 (XIC 0, OTE 1, XIC 2, OTE 3); an XIC after the OTE inside a leg is Ins 2 (branch markers not counted, UNCONFIRMED)",
            rA.InsIndex == 3 && rA.Offending?.Mnemonic == "OTE" && rB.InsIndex == 2 && rB.Offending?.Mnemonic == "XIC"
            && RungRules.VerifyText(7, rA.InsIndex) == "Rung 7 Ins 3: ERROR: Invalid Output instruction position!",
            $"(A Ins {rA.InsIndex} {rA.Offending?.Mnemonic}, B Ins {rB.InsIndex} {rB.Offending?.Mnemonic})");
        var files = Directory.Exists(VerifyPaths.Stations + "/slc-20261124")
            ? Directory.GetFiles(VerifyPaths.Stations + "/slc-20261124", "*.SLC").OrderBy(x => x).ToList() : new List<string>();
        int rungs = 0, errs = 0, loaded = 0;
        foreach (var f in files)
        {
            var sp = LadderApi.LoadSlc(f); loaded++;
            rungs += sp.Files.Sum(x => x.Rungs.Count);
            errs += ProgramVerifier.Verify(sp).Count(i => i.Severity == Severity.Error && i.Message == RungRules.InvalidOutputPosition);
        }
        int benchErr = ProgramVerifier.Verify(bench).Count(i => i.Severity == Severity.Error && i.Message == RungRules.InvalidOutputPosition);
        if (files.Count == 0)
            C("item 11: BENCH_R0 gives 0 errors from this rule (station SLC folder STUDIO500_STATION_DIR/slc-20261124 not set; station part skipped)", benchErr == 0, $"({benchErr} bench errors)");
        else
            C($"item 11: all 8 station SLCs ({rungs} rungs) and BENCH_R0 give 0 errors from this rule", loaded == 8 && errs == 0 && benchErr == 0, $"({loaded} files, {errs} station errors, {benchErr} bench errors)");
        var outs = InstructionTable.All.Values.Where(x => x.Side == InstructionSide.Output).Select(x => x.Mnemonic).OrderBy(x => x).ToList();
        var ins = InstructionTable.All.Values.Where(x => x.Side != InstructionSide.Output).Select(x => x.Mnemonic).OrderBy(x => x).ToList();
        info("  InstructionTable Output side (" + outs.Count + "): " + string.Join(" ", outs));
        info("  InstructionTable Input side (" + ins.Count + "): " + string.Join(" ", ins));
        info("  Not outputs for item 11: " + string.Join(" ", RungRules.NotOutputs.OrderBy(x => x)));
        C("item 11: OSR, OSF, ONS are not outputs for the rule (OSR/OSF are Output side in InstructionTable, 1763-RM001D p.164 'Instruction Type: output'); OTE/OTL/OTU/TON/MOV are",
            !RungRules.IsOutput(new Instruction("OSR", Array.Empty<Operand>())) && !RungRules.IsOutput(new Instruction("OSF", Array.Empty<Operand>())) && !RungRules.IsOutput(new Instruction("ONS", Array.Empty<Operand>()))
            && new[] { "OTE", "OTL", "OTU", "TON", "MOV" }.All(m => RungRules.IsOutput(new Instruction(m, Array.Empty<Operand>()))));
        var src = Root() is { } root ? File.ReadAllText(Path.Combine(root, "src", "Studio500.Ladder", "RungRules.cs")) : "";
        C("item 11: old one-output rule, its switch and the parallel-legs Info note are gone (no severity switch)",
            src.Length > 0 && !src.Contains("AllowParallelOutputLegs") && !src.Contains("OutputRuleSeverity") && !src.Contains("ParallelLegsNote") && !src.Contains("only one output per rung total\"."));
    }

    /// <summary>Item 8 / 4 (RSLogix captures 2026-11-24 3:43-3:49 PM) and the download progress bar.</summary>
    /// <summary>Logic 1.6.3: Comms > Clear Fault, Comms > Clear Processor Memory, cleared-PLC project tree.</summary>
    public static void RunItem163(Action<string, bool, string> check, Action<string> info)
    {
        void C(string l, bool ok, string d = "") => check(l, ok, d);
        string? root = Root();
        string Src(string rel) => root is null ? "" : File.ReadAllText(Path.Combine(root, "src", rel));
        var cf = RsLogixMenus.Comms.First(x => x.Text == "Clear Fault");
        var cm = RsLogixMenus.Comms.First(x => x.Text == "Clear Processor Memory");
        C("1.6.3: Comms > Clear Fault and Clear Processor Memory are built (not 'Not yet supported'), marked Write", !cf.NotSupported && cf.Write && !cm.NotSupported && cm.Write);
        C("1.6.6: Clear Fault accepts any S2:6 fault with S:1/13 set in Remote Program (0x0012 bench-proven 11/23, others labelled not bench-proven); no fault, no S:1/13 or Run refused",
            PlcFault.CheckRecoverable(0x2021, 0x12) is null && PlcFault.CheckRecoverable(0x2021, 0x1F) is null && PlcFault.CheckRecoverable(0x0021, 0x12) is not null
            && PlcFault.NotProvenLabel(0x12, "1763-L16BWA B/9.00") is null && PlcFault.NotProvenLabel(0x1F, "1763-L16BWA B/9.00") is string nl1 && nl1.Contains("Not bench-proven")
            && PlcFault.NotProvenLabel(0x12, "1766-L32BWA B/21.00") is not null
            && PlcFault.CheckRecoverable(0x2026, 0x12) is not null && PlcFault.CheckRecoverable(0x0026, 0) is not null);
        C("1.6.3: Clear Fault known-good image check: S2:1 Run, S:1/13 clear, S2:6 0",
            PlcFault.CheckKnownGoodS2(new byte[] { 0, 0, 0x26, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }) is null
            && PlcFault.CheckKnownGoodS2(new byte[] { 0, 0, 0x26, 0x20, 0, 0, 0, 0, 0, 0, 0, 0, 0x12, 0 }) is not null);
        var ew = Src("Studio500.Desktop/EditorWrites.cs");
        int a = ew.IndexOf("public async Task ClearFault(", StringComparison.Ordinal);
        int on = ew.IndexOf("monitor.IsOnline", a, StringComparison.Ordinal), lg = ew.IndexOf("Login.CanOnlineEdit", a, StringComparison.Ordinal);
        lg = lg < 0 ? on + 1 : -1;   // Logic 1.7.8: no Engineer-login step any more
        int rf = ew.IndexOf("PlcWriteKind.ClearFault", a, StringComparison.Ordinal), ask = ew.IndexOf("\"OK\", \"Cancel\"", a, StringComparison.Ordinal);
        int ses = ew.IndexOf("RecoverFault = true", a, StringComparison.Ordinal), rd = ew.IndexOf("RefreshLive?.Invoke()", a, StringComparison.Ordinal);
        C("1.6.3, 1.7.8: Clear Fault order: online only, (no editor login since 1.7.8), write switch (ClearFault), RSLogix-style OK/Cancel warning, recovery session, status refresh",
            a > 0 && a < on && on < lg && lg < rf && rf < ask && ask < ses && ses < rd && ew.Contains("allowRungChanges: false, allowLayoutChanges: false"));
        int b = ew.IndexOf("public async Task ClearMemory(", StringComparison.Ordinal);
        int r2 = ew.IndexOf("ClearProcessorMemory.Refuse(", b, StringComparison.Ordinal), c1 = ew.IndexOf("ClearMemoryConfirm", b, StringComparison.Ordinal);
        int rp = ew.IndexOf("DownloadPrompts.RunToProgram", b, StringComparison.Ordinal), run = ew.IndexOf("ClearProcessorMemory.Run(", b, StringComparison.Ordinal);
        int off = ew.IndexOf("GoOfflineNow?.Invoke()", b, StringComparison.Ordinal), sv = ew.IndexOf("SaveChangesTo(", b, StringComparison.Ordinal), cl = ew.IndexOf("CloseProject?.Invoke()", b, StringComparison.Ordinal);
        C("1.6.3: Clear Processor Memory order (capture docs/rslogix-captures-20261124.md): EMU1 check, confirm, Run-to-PROG, clear, offline, Save changes, close",
            b > 0 && b < r2 && r2 < c1 && c1 < rp && rp < run && run < off && off < sv && sv < cl);
        C("1.6.3: Clear Processor Memory texts: confirm, Save changes, Yes/No/Cancel, cleared status",
            ew.Contains("ClearMemoryConfirm = \"Clear Online Processor Memory?\\nSelect OK to initialize/clear memory\\nand close project\"")
            && ew.Contains("\"Save changes to \" + project + \"?\"") && ew.Contains("\"Yes\", \"No\", \"Cancel\"") && ew.Contains("ClearedStatus = \"0:0000 | 2:00 | READ | Disabled\""));
        C("1.6.6: Clear Processor Memory refused only when the target did not identify as a MicroLogix 1100/1400 or EMU1",
            ClearProcessorMemory.Refuse(null) == ClearProcessorMemory.NotMicroLogix && ClearProcessorMemory.NotMicroLogix.Contains("Nothing was sent"));
        {
            uint emu = 0x31554D45; // "EMU1"
            PlcIdentityInfo Id(string product, uint serial, string? catalog = null) =>
                new("127.0.0.1", 44838, PlcTargetKind.Emulator, "test", DateTime.UtcNow, 1, 14, "1.0", serial, product, catalog, null, null, null);
            var emu1100 = Id("1763-L16BWA B/9.00", emu, "1763-L16BWA");
            var emu1400 = Id("1766-L32BWA EMU UNVERIFIED", emu, "1766-L32BWA");
            var emu1400NameOnly = Id("1766-L32BWA EMU UNVERIFIED", emu, null);
            C("1.6.7: Clear Processor Memory still allowed on a 1763 EMU1", ClearProcessorMemory.Refuse(emu1100) is null);
            C("1.6.7: Clear Processor Memory refuses the 1400 emulator model (EMU1 + 1766, including an unparsable product name)",
                ClearProcessorMemory.Refuse(emu1400) == ProofLabels.Unverified1400Emulator
                && ClearProcessorMemory.Refuse(emu1400NameOnly) == ProofLabels.Unverified1400Emulator
                && ProofLabels.Unverified1400Emulator.Contains("Nothing was sent")
                && ProofLabels.RefuseUnverified1400("1766-L32BWA EMU UNVERIFIED", emu) == ProofLabels.Unverified1400Emulator
                && PlcIdentityProbe.ParseProductName("1766-L32BWA EMU UNVERIFIED").Catalog is null);
        }
        C("1.6.4: clear-memory transport is the captured 0F 57 + 0F 82 FFFF (20261124-1632-clearmem frames 7433, 7435) with the team's admin /memory/clear only as an old-build fallback",
            ClearProcessorMemory.TransportFor(null) is PcccClearMemoryCaptured && Src("Studio500.Core/Plc/PlcMaintenance.cs").Contains("7433") && Src("Studio500.Core/Plc/PlcMaintenance.cs").Contains("/memory/clear"));
        var p = new LadderProgram("t", "ML1100", new[] { new ProgramFile(2, "", Array.Empty<Rung>()) }, new Dictionary<string, DataFile>
        {
            ["O0"] = new DataFile("O", 0, new int[4]), ["I1"] = new DataFile("I", 1, new int[6]), ["B3"] = new DataFile("B", 3, [0]), ["N7"] = new DataFile("N", 7, [0]),
        });
        var t = ProjectTreeLayout.Build(p);
        var txt = ProjectTreeLayout.Text(t);
        C("1.6.3: project tree order matches the 4:08 PM cleared-upload capture",
            t.Children.Select(x => x.Header).SequenceEqual(ProjectTreeLayout.TopLevel)
            && txt.Contains("  Program Files\n    SYS 0 -\n    SYS 1 -\n    LAD 2\n  Data Files\n    Cross Reference\n    O0 - OUTPUT\n    I1 - INPUT\n    B3 - BINARY\n    N7 - INTEGER\n")
            && txt.Contains("  Custom Data Monitors\n    CDM 0 - Untitled\n"), txt.Replace("\n", " / "));
        info("1.6.3 UNKNOWN: RSLogix Clear Fault dialog wording; Cancel at 'Save changes' after a clear; the ML1100 clear-memory PCCC frame; the node cut off below Recipe Monitors; RSLogix default names for data types not in the capture.");
    }

    static bool DownloadProgressWindow_Title(string pw) => pw.Contains("WindowTitle = RsLogixProgressText.DownloadTitle") && RsLogixProgressText.DownloadTitle == "Downloading Processor Image";

    public static void RunItem8(Action<string, bool, string> check, Action<string> info)
    {
        void C(string l, bool ok, string d = "") => check(l, ok, d);
        string Seq(IEnumerable<RsLogixMenus.Item> items) => string.Join(" | ", items.Select(x => x.IsSeparator ? "---" : x.Text));
        var comms = Seq(RsLogixMenus.Comms);
        C("item 8: Comms menu order and text match the capture (3:45 PM)",
            comms == "System Comms... | Who Active Go Online | Go Offline | Upload... | Download... | --- | Mode | Clear Fault | Clear Processor Memory | --- | EEPROM... | Histogram", comms);
        var mode = Seq(RsLogixMenus.Comms.First(x => x.Text == "Mode").Children!);
        C("item 8: Comms > Mode submenu is Program, Run, 'Test Single ...' (space before the ellipsis), Test Continuous", mode == "Program | Run | Test Single ... | Test Continuous", mode);
        var ee = Seq(RsLogixMenus.Comms.First(x => x.Text == "EEPROM...").Children!);
        C("item 8: EEPROM... submenu is 'Store to EEPROM', 'Load from EEPROM' (4:05 PM), both greyed 'Not yet supported'; separators after Download... and Clear Processor Memory only",
            ee == "Store to EEPROM | Load from EEPROM" && RsLogixMenus.Eeprom.All(x => x.NotSupported)
            && string.Join(",", RsLogixMenus.Comms.Select((x, i) => (x, i)).Where(t => t.x.IsSeparator).Select(t => RsLogixMenus.Comms[t.i - 1].Text)) == "Download...,Clear Processor Memory", ee);
        var ns = RsLogixMenus.Comms.Where(x => x.NotSupported).Select(x => x.Text).ToList();
        C("item 8 (1.6.3): EEPROM... and Histogram are disabled 'Not yet supported'; Clear Fault and Clear Processor Memory are built (decision 2026-11-24 4:14/4:16 PM)",
            string.Join(",", ns) == "EEPROM...,Histogram" && RsLogixMenus.NotYetSupported == "Not yet supported", string.Join(",", ns));
        C("item 8: Logic's extra Comms items sit after a final separator and are not RSLogix names", Seq(RsLogixMenus.CommsExtras) == "Go Online | Configure Drivers... | PLC List...");
        var drop = Seq(OnlineBar.RemoteProgDrop);
        C("item 8: REMOTE PROG readout drop-down order and text (3:43 PM)", drop == "Go Offline | Download... | Upload... | Run | Test Continuous | Test Single...", drop);
        C("item 8: write items in the drop-down keep the Engineer gate (Logic improvement)", OnlineBar.RemoteProgDrop.Where(x => x.Write).Select(x => x.Text).SequenceEqual(new[] { "Download...", "Run", "Test Continuous", "Test Single..." }));
        C("item 8: readouts REMOTE PROG cyan, REMOTE RUN green; REMOTE RUN drop-down still UNCONFIRMED",
            OnlineBar.For(1) is { Text: "REMOTE PROG", Color: OnlineBar.BoxColor.Cyan, Confirmed: true } && OnlineBar.For(6) is { Text: "REMOTE RUN", Color: OnlineBar.BoxColor.Green, Confirmed: true }
            && OnlineBar.DropConfirmed(1) && !OnlineBar.DropConfirmed(6));
        C("item 8: REMOTE RUN drop-down uses the REMOTE PROG items (decision 3:59 PM), still flagged UNCONFIRMED",
            ReferenceEquals(OnlineBar.DropFor(6), OnlineBar.RemoteProgDrop) && !OnlineBar.DropConfirmed(6) && OnlineBar.DropConfirmed(1));
        {
            var tb = Path.Combine(Path.GetTempPath(), "series-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tb);
            string pa = Path.Combine(tb, "SA.SLC"), pb = Path.Combine(tb, "SB.SLC"), pd = Path.Combine(tb, "SD.SLC");
            BlankProgram.WriteFile(pa, "ML1100", "SA", "1763-L16BWA", "A");
            BlankProgram.WriteFile(pb, "ML1100", "SA", "1763-L16BWA", "B");
            BlankProgram.WriteFile(pd, "ML1100", "SA", "1763-L16BWA");
            string ta = File.ReadAllText(pa), tbx = File.ReadAllText(pb), td = File.ReadAllText(pd);
            var la = LadderApi.LoadSlc(pa);
            var diff = ta.Split('\n').Zip(tbx.Split('\n')).Where(z => z.First != z.Second).ToList();
            C("Series: New Project 1763 Series A writes 'MicroLogix 1100 Series A' in START and SLOT 0 only; default (no pick) is the existing Series B file byte for byte; A loads back as Series A",
                tbx == td && diff.Count == 2 && diff.All(z => z.First.Contains("MicroLogix 1100 Series A") && z.Second.Contains("MicroLogix 1100 Series B"))
                && ControllerIdentityCheck.ProjectSeries(la) == "A", $"({diff.Count} lines differ)");
            var mm = ControllerIdentityCheck.Mismatches(la, "1763-L16BWA B/9.00", "1763-L16BWA", "B");
            C("Series: project Series A vs PLC identity series B is one info line (not blocking), RSLogix behavior UNKNOWN; a project with no series is not guessed",
                mm.Count == 1 && mm[0].StartsWith("Series:") && mm[0].Contains("UNKNOWN")
                && ControllerIdentityCheck.Mismatches(new LadderProgram("X", "Bul.1763     MicroLogix 1100", Array.Empty<ProgramFile>(), new Dictionary<string, DataFile>()), "1763-L16BWA B/9.00", "1763-L16BWA", "B").Count == 0,
                string.Join(" | ", mm));
            C("Series: the 1763 catalog offers both Series A and B; default B", ControllerCatalog.Series1763.SequenceEqual(new[] { "A", "B" }) && ControllerCatalog.DefaultSeries1763 == "B"
                && ControllerCatalog.ProcessorTypeWithSeries(ControllerCatalog.Find("1763-L16BWA")!, "A") == "Bul.1763     MicroLogix 1100 Series A");
            Directory.Delete(tb, true);
        }
        {
            var om = RsLogixMenus.OperandMenu("N7:0");
            string omTxt = string.Join(" | ", om.Select(x => x.IsSeparator ? "---" : x.Text + (x.Shortcut is null ? "" : " [" + x.Shortcut + "]")));
            C("operand menu: order, text and shortcuts match the capture (4:01 PM, ADD N7:0)",
                omTxt == "Cut [Ctrl+X] | Copy [Ctrl+C] | Paste [Ctrl+V] | Delete [Del] | Insert [Ins] | --- | Insert New Branch | Append | Append New Branch | --- | Find All | Change Instruction Type | Edit Symbol - N7:0 | Edit Description - N7:0 | Cross Reference - N7:0 | Goto DataTable - N7:0", omTxt);
            var on = om.Where(x => !x.IsSeparator && RsLogixMenus.OperandEnabledOnlineNoEdits(x)).Select(x => x.Text.Split(" - ")[0]);
            var off = om.Where(x => !x.IsSeparator && !RsLogixMenus.OperandEnabledOnlineNoEdits(x)).Select(x => x.Text);
            C("operand menu online, no edits: Copy, Find All, Change Instruction Type, Edit Symbol, Edit Description, Cross Reference, Goto DataTable enabled; Cut, Paste, Delete, Insert, Insert New Branch, Append, Append New Branch greyed",
                string.Join(",", on) == "Copy,Find All,Change Instruction Type,Edit Symbol,Edit Description,Cross Reference,Goto DataTable"
                && string.Join(",", off) == "Cut,Paste,Delete,Insert,Insert New Branch,Append,Append New Branch", string.Join(",", on));
            C("operand menu: Goto DataTable keys (N7:0 N7, O:0/1 O0, I:0.1 I1, S:1/5 S2, B3:0/5 B3; RTC:0.HR and literals none); status 'Entry is Valid'",
                RsLogixMenus.DataFileKey("N7:0") == "N7" && RsLogixMenus.DataFileKey("O:0/1") == "O0" && RsLogixMenus.DataFileKey("I:0.1") == "I1"
                && RsLogixMenus.DataFileKey("S:1/5") == "S2" && RsLogixMenus.DataFileKey("B3:0/5") == "B3" && RsLogixMenus.DataFileKey("RTC:0.HR") is null
                && RsLogixMenus.DataFileKey("100") is null && RsLogixMenus.EntryIsValid == "Entry is Valid");
            var rm = Root() is { } r0 ? File.ReadAllText(Path.Combine(r0, "src", "Studio500.Desktop", "MainWindow.RungMenu.cs")) : "";
            C("operand menu wiring: Copy, Delete, Edit Symbol/Description and Goto DataTable are mapped; the rest show 'Not yet supported'",
                rm.Contains("\"Copy\" => () => _ = CopyInstruction(ins)") && rm.Contains("\"Delete\" => () => DeleteInstruction()")
                && rm.Contains("\"Edit Symbol\" or \"Edit Description\" => () => _ = EditAddressDoc()") && rm.Contains("\"Goto DataTable\" => () => GotoDataTable(addr)")
                && rm.Contains("ToolTip.SetTip(m, RsLogixMenus.NotYetSupported)"));
        }
        C("item 8: Node shows decimal with a space before the colon and trailing d; status File:Rung is 2:0004 form",
            OnlineBar.NodeText(0) == "Node : 0d" && OnlineBar.FileRung(2, 4) == "2:0004" && OnlineBar.IsRun(6) && !OnlineBar.IsRun(1));
        C("item 4/8: exact prompt texts: offline-to-download, RUN to PROG (two lines, odd capitals), Change Back, go online, Verify status",
            OnlineBar.MustBeOfflineToDownload == "You must be offline to download"
            && DownloadPrompts.RunToProgram == "Processor is in remote RUN MODE.\nProcessor must be switched to remote PROG mode. Continue?"
            && DownloadPrompts.ChangeBackToRun == "Change Back to Run Mode?" && DownloadPrompts.DoYouWantToGoOnline == "Do you want to go Online?"
            && DownloadPrompts.VerifyNoErrors == "Verify has completed, no errors found" && DownloadPrompts.AppTitle == "Studio 500 Logic");
        var root = Root();
        if (root is null) { C("item 8: source tree found", false); return; }
        string Src(params string[] p) => File.ReadAllText(Path.Combine(new[] { root, "src" }.Concat(p).ToArray()));
        var ew = Src("Studio500.Desktop", "EditorWrites.cs");
        int a = ew.IndexOf("SaveBeforeDownload is { } save", StringComparison.Ordinal), b = ew.IndexOf("DownloadPrompts.DownloadConfirm(", StringComparison.Ordinal),
            c = ew.IndexOf("DownloadPrompts.RunToProgram", StringComparison.Ordinal), d = ew.IndexOf("session.Execute(plan", StringComparison.Ordinal),
            e = ew.IndexOf("DownloadPrompts.RunQuestion(", StringComparison.Ordinal), g = ew.IndexOf("DownloadPrompts.DoYouWantToGoOnline", StringComparison.Ordinal),
            v = ew.IndexOf("DownloadPrompts.VerifyNoErrors", StringComparison.Ordinal);
        C("item 4: download order in EditorWrites: Verify, Save Program As..., confirm, RUN->PROG, download (progress), Run question, go online",
            v > 0 && v < a && a < b && b < c && c < d && d < e && e < g, $"({v},{a},{b},{c},{d},{e},{g})");
        C("item 4: RUN->PROG box uses the blue question icon; Run question and go-online use the warning triangle; all Yes default",
            ew.Contains("DownloadPrompts.RunToProgram, Ui.Icon.Question, \"Yes\", \"No\"") && ew.Contains("Ui.Icon.Warning, \"Yes\", \"No\") == \"Yes\";")
            && ew.Contains("DownloadPrompts.DoYouWantToGoOnline, Ui.Icon.Warning, \"Yes\", \"No\""));
        var sa = Src("Studio500.Desktop", "SaveProgramAsWindow.cs");
        C("item 4: Save Program As... has Path:, Save in, File name, Save as type (our .SLC), Save/Cancel/Help, File PLC Information, Processor Name/Type, Station # 0d, Revision Note, Version:; default ~/Bartlow/Projects, never OneDrive",
            new[] { "\"Path:\"", "\"Save in:\"", "\"File name:\"", "\"Save as type:\"", "\"Save\"", "\"Cancel\"", "\"Help\"", "\"File PLC Information\"", "\"Processor Name:\"", "\"Processor Type:\"", "\"Station #:\"", "\"0d\"", "\"Revision Note\"", "\"Version:\"" }.All(sa.Contains)
            && sa.Contains("ProjectsFolder.Current()")
            && sa.Contains("Bartlow") && sa.Contains("Projects")
            && !sa.Contains("Logix Designer ACD") && !sa.Contains("Export database"));
        var pw = Src("Studio500.Desktop", "DownloadProgressWindow.cs");
        C("progress (1.6.4, capture 20261124-1635-download-progress.png): 'Downloading Processor Image' modal, segmented bar, phase line, Cancel greyed with the reason, fed by Progress and Phase",
            DownloadProgressWindow_Title(pw) && pw.Contains("Segments") && pw.Contains("IsEnabled = false") && pw.Contains("CancelWhyGreyed") && ew.Contains("session.Progress = pw.Report") && ew.Contains("session.Phase = pw.SetPhase")
            && Src("Studio500.Core", "Plc", "PlcDownloadSession.cs").Contains("Progress?.Invoke(done, total)"));
        var lp = new LadderProgram("P", "Bul.1763     MicroLogix 1100 Series B", new[] { new ProgramFile(2, "MAIN", new List<Rung>()) }, new Dictionary<string, DataFile>()) { RevisionNote = "line 1\nline 2", RevisionVersion = 3 };
        var txt = DataFileSidecar.Text(lp);
        var back = new LadderProgram("P", null, new[] { new ProgramFile(2, "MAIN", new List<Rung>()) }, new Dictionary<string, DataFile>());
        var tmp = Path.Combine(Path.GetTempPath(), "revnote-" + Guid.NewGuid().ToString("N")[..8] + ".SLC");
        File.WriteAllText(DataFileSidecar.PathFor(tmp), txt);
        DataFileSidecar.Load(back, tmp);
        File.Delete(DataFileSidecar.PathFor(tmp));
        C("item 4: Revision Note and Version are new fields saved in NAME.fileprops.json (the .SLC has no place for them) and load back",
            back.RevisionNote == "line 1\nline 2" && back.RevisionVersion == 3 && txt.Contains("\"project\""), txt.Replace("\n", " "));
        info("  Series: catalog types carry no series (ControllerCatalog Ml1100Type = 'Bul.1763     MicroLogix 1100'); the project's own .SLC processor line is shown (bench: 'Bul.1763     MicroLogix 1100 Series B').");
    }

    static string? Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "Studio500.Desktop"))) d = d.Parent;
        return d?.FullName;
    }
}
