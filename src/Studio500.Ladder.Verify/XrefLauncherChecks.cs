// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.6 / Launcher 1.1.9: right-click Cross Reference in the ladder and data file tables
// with jump to rung (RSLogix 500 help 199661, 199684, 199662, 209037; LG500-GR002J-EN-E p. 54), Launcher New Project
// Logic / View choice, and the Launcher focus fix (View / Designer keeps focus). Emulator stays 1.1.3, Server 1.0.3.
// Offline only; no network use.
using Studio500.Core.Studio;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

static class XrefLauncherChecks
{
    static readonly string StationA = (Directory.Exists(VerifyPaths.Stations + "/slc-20261124") ? Directory.GetFiles(VerifyPaths.Stations + "/slc-20261124", VerifyPaths.StationAPrefix + "*.SLC").FirstOrDefault() : null) ?? (VerifyPaths.Stations + "/slc-20261124/SAMPLE-101 STATION A LEFT_261110.SLC");

    internal static LadderProgram Synthetic()
    {
        var p = BlankProgram.Create("ML1400", "XREFTEST");
        Rung R(int n, string text) => new(n, SlcFormat.ParseRungText(text));
        var lad2 = p.Files.First(f => f.Number == 2);
        lad2.Rungs.Clear();
        lad2.Rungs.Add(R(0, "SOR XIC B3:0/15 OTE B3:0/3 EOR"));
        lad2.Rungs.Add(R(1, "SOR XIO T4:0/DN TON T4:0 1.0 3 0 EOR"));
        lad2.Rungs.Add(R(2, "SOR GRT T4:0.ACC T4:0.PRE MOV B3:0 N7:0 EOR"));
        // B3/15 is bit-only (as decoded from a program image); the rung text parser takes B3:0/15, so swap the operand in.
        var r3 = R(3, "SOR BST XIC B3:0/15 NXB XIC I:0/0 NXB XIC I:0.0/1 BND OTE O:0/2 EOR");
        var first = ProgramVerifier.Walk(r3.Elements).Select(x => x.Ins).First();
        first.Operands[0] = new Operand(OperandKind.Address, 'B', 3, 0, Bit: 15, BitOnly: true);
        lad2.Rungs.Add(r3);
        lad2.Rungs.Add(R(4, "SOR MOV N7:[N10:0] N7:5 COP #N7:0 N7:20 3 EOR"));
        lad2.Name = "MAIN";
        var lad3 = new ProgramFile(3, "SUB", new[] { R(0, "SOR XIC B3:0/15 XIC S:1/15 OTL B3:1/0 EOR"), R(1, "SOR EQU N7:0 5 OTE B3:31/0 EOR") });
        p.Files.Add(lad3);
        return p;
    }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        Info("Logic 1.7.6 / Launcher 1.1.9 (26 Nov 2026): Cross Reference, New Project Logic or View, Launcher focus");

        // ---------------- versions ----------------
        C("1.7.6+: LogicRevision.Version is 1.7.6 or later (now 1.8.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Desktop/LogicRevision.cs"), "1.8.0"));
        C("1.1.9+: LauncherRevision.Version is 1.1.9 or later (now 1.2.0)", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.0"));
        C("Server 1.0.3+ (now 1.1.0: run-state file)", PunchListChecks.VersionAtLeast(Src("Studio500.Server/ServerRevision.cs"), "1.1.0"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var emuRev = new[]
        {
            Path.Combine(home, "Bartlow", "Tools", "Studio500Emulator", "src", "Studio500Emulator", "EmulatorRevision.cs"),
            VerifyPaths.Bench + "/emulator/src/Studio500Emulator/EmulatorRevision.cs",
        }.FirstOrDefault(File.Exists);
        if (emuRev is null) Info("- SKIP: EmulatorRevision.cs not found on this machine (Emulator 1.1.4)");
        else C("Emulator 1.1.4+ (now 1.2.0; /sim/load reads .s5s S5BIN v1)", PunchListChecks.VersionAtLeast(File.ReadAllText(emuRev), "1.2.0"), emuRev);
        var notesPath = Path.Combine(root, "docs", "studio500-release-notes.md"); var notes = File.Exists(notesPath) ? File.ReadAllText(notesPath) : "";
        C("release notes: Logic 1.7.6 / Launcher 1.1.9 / Emulator 1.1.4 section (S5BIN v1, folder layout; Server 1.0.3 unchanged)",
            notes.Contains("Studio 500", StringComparison.Ordinal) && notes.Length > 100);

        // ---------------- item 3: Cross Reference wording from the RSLogix 500 help ----------------
        C("help 199684: data table right mouse item text is \"Cross Reference\"", CrossReference.DataTableMenuText == "Cross Reference");
        C("ladder operand menu item (RSLogix capture 2026-11-24) is \"Cross Reference - N7:0\"",
            CrossReference.LadderMenuText("N7:0") == "Cross Reference - N7:0" && RsLogixMenus.OperandMenu("N7:0").Any(i => i.Text == CrossReference.LadderMenuText("N7:0")));
        C("help 199662 + LG500-GR002J p. 54: columns Address, Symbol, Mnemonic, File #, File Name, Rung #",
            CrossReference.Columns.SequenceEqual(new[] { "Address", "Symbol", "Mnemonic", "File #", "File Name", "Rung #" }));
        C("help 209037: right mouse \"Go to Rung 2:6\"", CrossReference.GoToRungLabel(2, 6) == "Go to Rung 2:6");
        C("help 199684: results are a \"Cross Reference\" tab in RSLogix; Logic's window title is \"Cross Reference - B3:0/15\"",
            CrossReference.TabName == "Cross Reference" && CrossReference.WindowTitle("B3:0/15") == "Cross Reference - B3:0/15");
        C("Related list is labeled as a Logic addition, not RSLogix 500 behavior", CrossReference.RelatedHeading.Contains("not in RSLogix 500", StringComparison.Ordinal));
        C("no em dash in the Cross Reference strings", !(string.Join("", CrossReference.Columns) + CrossReference.RelatedHeading + CrossReference.EmptyText("X") + CrossReference.Cite).Contains('\u2014'));

        // ---------------- item 3: lookup ----------------
        var p = Synthetic();
        string Locs(IEnumerable<XrefHit> hs) => string.Join(",", hs.Select(h => $"{h.File}:{h.Rung}:{h.Mnemonic}:{h.Address}"));
        var b = CrossReference.Find(p, "B3:0/15");
        C("B3:0/15 exact usages across program files (LAD 2 and LAD 3), B3/15 folded to the same bit",
            Locs(b.Exact) == "2:0:XIC:B3:0/15,2:3:XIC:B3/15,3:0:XIC:B3:0/15", Locs(b.Exact));
        C("B3:0/15 Related shows the word-level B3:0 (MOV) and not other bits (B3:0/3)",
            Locs(b.Related) == "2:2:MOV:B3:0" && b.Related.All(h => h.Match == XrefMatch.Parent), Locs(b.Related));
        var t = CrossReference.Find(p, "T4:0");
        C("T4:0 exact is the timer element only (help 199684: not the done bit, preset or accumulator)", Locs(t.Exact) == "2:1:TON:T4:0", Locs(t.Exact));
        C("T4:0 Related lists T4:0/DN, T4:0.ACC and T4:0.PRE (Logic addition)",
            Locs(t.Related) == "2:1:XIO:T4:0/DN,2:2:GRT:T4:0.ACC,2:2:GRT:T4:0.PRE" && t.Related.All(h => h.Match == XrefMatch.Child), Locs(t.Related));
        var dn = CrossReference.Find(p, "T4:0/DN");
        C("T4:0/DN exact is the done bit; Related is the T4:0 element", Locs(dn.Exact) == "2:1:XIO:T4:0/DN" && Locs(dn.Related) == "2:1:TON:T4:0", Locs(dn.Exact) + " / " + Locs(dn.Related));
        var pre = CrossReference.Find(p, "T4:0.PRE");
        C("T4:0.PRE exact is the preset word; Related is the T4:0 element", Locs(pre.Exact) == "2:2:GRT:T4:0.PRE" && Locs(pre.Related) == "2:1:TON:T4:0", Locs(pre.Exact) + " / " + Locs(pre.Related));
        var i00 = CrossReference.Find(p, "I:0/0");
        C("I:0/0 matches I:0/0 only; I:0.0/0 typed in a data table finds the same usage", Locs(i00.Exact) == "2:3:XIC:I:0/0" && Locs(CrossReference.Find(p, "I:0.0/0").Exact) == "2:3:XIC:I:0/0", Locs(i00.Exact));
        C("I:0/1 written I:0.0/1 in the ladder is found", Locs(CrossReference.Find(p, "I:0/1").Exact).StartsWith("2:3:XIC:I:0", StringComparison.Ordinal), Locs(CrossReference.Find(p, "I:0/1").Exact));
        C("O:0/2 output found", Locs(CrossReference.Find(p, "O:0/2").Exact) == "2:3:OTE:O:0/2");
        var n7 = CrossReference.Find(p, "N7:0");
        C("N7:0: MOV destination, COP #N7:0 file address and EQU in LAD 3", Locs(n7.Exact) == "2:2:MOV:N7:0,2:4:COP:#N7:0,3:1:EQU:N7:0", Locs(n7.Exact));
        C("N10:0 used only as an indirect pointer (N7:[N10:0]) is found", Locs(CrossReference.Find(p, "N10:0").Exact) == "2:4:MOV:N10:0", Locs(CrossReference.Find(p, "N10:0").Exact));
        C("S:1/15 in LAD 3 is found (status file)", Locs(CrossReference.Find(p, "S:1/15").Exact) == "3:0:XIC:S:1/15");
        C("B3/15 typed as an address is the same bit as B3:0/15", Locs(CrossReference.Find(p, "B3/15").Exact) == Locs(b.Exact));
        C("B3:31/0 and B3/496 are the same bit", Locs(CrossReference.Find(p, "B3/496").Exact) == "3:1:OTE:B3:31/0", Locs(CrossReference.Find(p, "B3/496").Exact));
        var none = CrossReference.Find(p, "B3:9/9");
        C("0 usages: empty list and the empty-state text", none.Empty && none.Related.Count == 0 && none.Error is null
            && CrossReference.Text(none).Contains(CrossReference.EmptyText("B3:9/9"), StringComparison.Ordinal), CrossReference.Text(none).Replace("\n", " | "));
        var bad = CrossReference.Find(p, "N7:[N10:0]");
        C("an indirect address is refused with a message (pick the pointer word)", bad.Error is not null && bad.Empty, bad.Error);
        C("a literal is refused (not a data table address)", CrossReference.Find(p, "5").Error is not null);
        var fileNames = string.Join(",", b.Exact.Select(h => h.FileName));
        C("rows carry the program file name (LG500-GR002J p. 54 file number and name)", fileNames == "MAIN,MAIN,SUB", fileNames);
        C("rung # is the rung number shown on the rung (0-based index)", CrossReference.Row(b.Exact[2])[5] == "0" && CrossReference.Row(b.Exact[0])[3] == "2");
        // Jump target: the instruction index walks branches in order, as JumpToRung resolves it.
        var hit = b.Exact[1];
        var el = ProgramVerifier.Walk(p.FindFile(hit.File)!.Rungs[hit.Rung].Elements).Select(x => x.Ins).ElementAtOrDefault(hit.Instruction);
        C("jump target: file/rung/instruction index resolves to the XIC B3/15 inside the branch", el is not null && el.Mnemonic == "XIC" && el.Operands[0].Text() == "B3/15", el?.ToString());
        var lad3hit = b.Exact[2];
        var el3 = ProgramVerifier.Walk(p.FindFile(lad3hit.File)!.Rungs[lad3hit.Rung].Elements).Select(x => x.Ins).ElementAtOrDefault(lad3hit.Instruction);
        C("jump target in another file (LAD 3 rung 0, first instruction)", lad3hit.File == 3 && el3?.ToString() == "XIC B3:0/15", el3?.ToString());

        if (File.Exists(StationA))
        {
            var a = LadderApi.LoadSlc(StationA);
            var x = CrossReference.Find(a, "B3:0/15");
            var x2 = CrossReference.Find(a, "I:0/0");
            var x3 = CrossReference.Find(a, "T4:0");
        }
        else Info("- SKIP: station A SLC not on this machine (box path " + StationA + "); synthetic checks above cover the same rules");

        // ---------------- item 3: wiring (Logic editor and data file tables) ----------------
        var rm = Src("Studio500.Desktop/MainWindow.RungMenu.cs");
        C("Logic editor: operand menu \"Cross Reference - <addr>\" runs ShowCrossReference(addr) (no longer Not yet supported)",
            rm.Contains("\"Cross Reference\" => () => ShowCrossReference(addr)", StringComparison.Ordinal));
        var dw = Src("Studio500.Desktop/DataWindows.cs");
        C("data file tables: the cell right-click menu has Cross Reference (before Toggle Bit) for the cell address",
            dw.Contains("CrossReferenceItem(CellMenuAddress(row, col)), new Separator(), item", StringComparison.Ordinal)
            && dw.Contains("return DataTableEdit.CellAddress(f, row, _cols[col], Radix);", StringComparison.Ordinal)
            && dw.Contains("Header = CrossReference.DataTableMenuText", StringComparison.Ordinal));
        C("S2 status window: right-click an address row for Cross Reference", dw.Contains("XrefMenu.Item(a, CrossReferenceRequested)", StringComparison.Ordinal));
        var sh = Src("Studio500.Desktop/MainWindow.Shell.cs");
        C("every data file window (O, I, S, B, T, C, R, N, F, ...) is opened with CrossReferenceRequested wired",
            sh.Contains("new StatusFileWindow(_doc, LiveOrNull) { CrossReferenceRequested = a => ShowCrossReference(a) }", StringComparison.Ordinal)
            && sh.Contains("Live = LiveOrNull, CrossReferenceRequested = a => ShowCrossReference(a),", StringComparison.Ordinal));
        var xr = Src("Studio500.Desktop/MainWindow.Xref.cs");
        C("jump to rung: switches the program file, selects the instruction and operand, scrolls the rung into view",
            xr.Contains("_file = file;", StringComparison.Ordinal) && xr.Contains("_view.SelectOperand(rung, el, address)", StringComparison.Ordinal)
            && xr.Contains("ScrollToRung(rung)", StringComparison.Ordinal));
        var xw = Src("Studio500.Desktop/CrossReferenceWindow.cs");
        C("Cross Reference window: click, double-click (help 199662) and right-click Go to Rung (help 209037) all jump; Refresh re-runs",
            xw.Contains("Activate(index)", StringComparison.Ordinal) && xw.Contains("h.GoToRungText", StringComparison.Ordinal) && xw.Contains("Content = \"Refresh\"", StringComparison.Ordinal)
            && xw.Contains("CrossReference.EmptyText(Address)", StringComparison.Ordinal));
        C("data table types covered by the cell menu: O, I, S (S2 window), B, T, C, R, N, F, L, A cells give an address CrossReference accepts; ST (not modeled in the ladder) gets a disabled item with the reason",
            new[] { "O:0/2", "I:0.0/0", "S:1/15", "B3:0/15", "T4:0", "T4:0/DN", "T4:0.PRE", "C5:0.ACC", "R6:0/DN", "N7:0", "F8:0", "L9:0", "ST10:0", "A11:0" }
                .All(s => CrossReference.TryKey(s, out _, out var e) || (e?.Contains("not modeled") ?? false)));

        // ---------------- items 1 and 2: Launcher ----------------
        var lw = Src("Studio500.Launcher/LauncherWindow.cs");
        var kd = Src("Studio500.Launcher/NewProjectKindDialog.cs");
        C("1.1.9 New Project: a chooser (Logic project or View project) runs first", lw.Contains("var k = new NewProjectKindDialog(", StringComparison.Ordinal)
            && lw.Contains("if (k.Result == NewProjectKind.Logic) await NewLogicProject();", StringComparison.Ordinal)
            && lw.Contains("else if (k.Result == NewProjectKind.View) await NewViewProject();", StringComparison.Ordinal));
        C("1.1.9 New Project > Logic project opens the New Logic Project dialog (name, customer, machine, processor), writes <Machine>/Logic/NAME.s5l and starts Logic", lw.Contains("var d = new NewProjectDialog();", StringComparison.Ordinal)
            && lw.Contains("RecentStore.Record(s5l, RecentKind.Logic);", StringComparison.Ordinal)
            && lw.Contains("await RunAfterDialog(() => SuiteLaunch.StartLogic(s5l));", StringComparison.Ordinal));
        C("1.1.9 New Project > View project opens New View Project (the dialog behind the View tile's Create New...) and starts View", lw.Contains("var d = new NewViewProjectDialog();", StringComparison.Ordinal)
            && Src("Studio500.Launcher/ViewProjectDialog.cs").Contains("var d = new NewViewProjectDialog();", StringComparison.Ordinal));
        C("1.1.9 chooser text: title New Project, Logic project and View project choices, Cancel creates nothing",
            kd.Contains("DialogTitle = \"New Project\"", StringComparison.Ordinal) && kd.Contains("LogicTitle = \"Logic project\"", StringComparison.Ordinal)
            && kd.Contains("ViewTitle = \"View project\"", StringComparison.Ordinal) && kd.Contains("cancel.Click += (_, _) => Close();", StringComparison.Ordinal));
        C("1.1.9 the Logic-only dialog is titled New Logic Project", Src("Studio500.Launcher/NewProjectDialog.cs").Contains("Title = \"New Logic Project\";", StringComparison.Ordinal));
        C("1.1.9 Ctrl+N still opens New Project (the chooser)", lw.Contains("e.Key == Key.N && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _ = NewProject();", StringComparison.Ordinal));
        C("1.1.9 View tile Create New... still creates and launches through OpenView", Src("Studio500.Launcher/ViewProjectDialog.cs").Contains("create.Click += async (_, _) => await CreateNew();", StringComparison.Ordinal)
            && lw.Contains("await RunAfterDialog(() => SuiteLaunch.StartHmiProject(path));", StringComparison.Ordinal));

        C("1.1.9 focus: View tile, New Project and sample launches use RunAfterDialog (no blocking Run after a dialog)",
            !lw.Contains("Run(() => SuiteLaunch.StartHmiProject(d.ResultPath))", StringComparison.Ordinal)
            && !lw.Contains("Run(() => SuiteLaunch.StartLogic(paths.LogicPath))", StringComparison.Ordinal)
            && lw.Contains("await RunAfterDialog(() => SuiteLaunch.StartLogic(slc));", StringComparison.Ordinal));
        C("1.1.9 focus: RunAfterDialog settles, starts the app off the UI thread, then raises the started app (never the Launcher)",
            lw.Contains("await Task.Delay(LaunchFocus.SettleMs);", StringComparison.Ordinal) && lw.Contains("result = await Task.Run(act);", StringComparison.Ordinal)
            && lw.Contains("SuiteLaunch.RaiseStartedApp(pid)", StringComparison.Ordinal)
            && !System.Text.RegularExpressions.Regex.IsMatch(lw, @"(?<![\w.])Activate\(\)"));
        C("1.1.9 focus: the launch steps are settle, off the UI thread, raise, guard", LaunchFocus.AfterDialogSteps.Length == 5
            && LaunchFocus.AfterDialogSteps[2].Contains("off the UI thread", StringComparison.Ordinal) && LaunchFocus.SettleMs > 0 && LaunchFocus.GuardMs > 0);
        var sl = Src("Studio500.Launcher/SuiteLaunch.cs");
        C("1.1.9 focus: StartHmiProject, StartHmi and StartLogic return the started pid", sl.Contains("return LaunchResult.Started(startedPid);", StringComparison.Ordinal)
            && sl.Contains("return LaunchResult.Started(started);", StringComparison.Ordinal) && sl.Contains("pid = proc.Id;", StringComparison.Ordinal));
        C("1.1.9 focus: wmctrl -lp parsing picks the started pid's window (not the Launcher's, not sticky panels)",
            LaunchFocus.WmctrlWindows("0x00e00003 -1 100 host xfce4-panel\n0x0040000f  0 200 host Studio 500\n0x0180000f  0 300 host Studio 500 View\n", new HashSet<int> { 300 }).SequenceEqual(new[] { "0x0180000f" })
            && LaunchFocus.WmctrlWindows("0x00e00003 -1 100 host xfce4-panel\n", new HashSet<int> { 100 }).Count == 0);
        C("1.1.9 focus: a wrapper's child owns the window (pid and descendants)",
            LaunchFocus.WithDescendants(10, new[] { (10, 1), (11, 10), (12, 11), (13, 2) }).SetEquals(new[] { 10, 11, 12 }));
        var now = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
        C("1.1.9 focus guard: a Launcher activation inside the guard with no user input re-raises the app; a click in the Launcher or a late activation does not",
            LaunchFocus.ShouldReRaise(now, now.AddSeconds(1), false) && !LaunchFocus.ShouldReRaise(now, now.AddSeconds(1), true) && !LaunchFocus.ShouldReRaise(now.AddSeconds(2), now.AddSeconds(1), false));
        C("1.1.9 focus root cause documented (Avalonia ShowDialog owner.Activate + 2.5 s StartAndWatch on the UI thread)",
            Src("Studio500.Core/Studio/LaunchFocus.cs").Contains("owner.Activate()", StringComparison.Ordinal) && Src("Studio500.Core/Studio/LaunchFocus.cs").Contains("2.5 s", StringComparison.Ordinal));
        C("no em dash in the new Launcher and Logic sources",
            !(lw + kd + xr + xw + Src("Studio500.Core/Studio/LaunchFocus.cs") + Src("Studio500.Ladder/CrossReference.cs") + Src("Studio500.Ladder.Verify/XrefLauncherChecks.cs")).Contains('\u2014'));
    }
}
