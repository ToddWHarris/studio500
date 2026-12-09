// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.14.0 (weekend, "as mature and capable as possible"): ladder editor groundwork.
// Rung text edit / insert (checked like Accept Rung), rung Cut / Copy / Paste, instruction Paste, Replace
// instruction, User tab editing, project.json links and the read-only machine folder check.
// Headless only: these drive the editing core and read the Desktop source. Nobody has clicked the new menu items.
// The station A program is read from the fixture (read-only file) into memory; nothing is written back to it.
using System.Security.Cryptography;
using System.Text;
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500.IO;

namespace Studio500.Ladder.Verify;

static class LogicEditorChecks
{
    delegate void Ck(string label, bool ok, string? detail = "");
    static bool Throws(Action a) { try { a(); return false; } catch (InvalidOperationException) { return true; } catch (ArgumentException) { return true; } }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        Ck C = (l, c, d) => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        var tmp = Path.Combine(Path.GetTempPath(), "logic-editor-checks-" + Environment.ProcessId);
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        try
        {
            Info("Logic 1.14.0: rung text, rung clipboard, Replace instruction, User tab, project links, machine folder check");
            RungTextChecks(C, Info);
            ClipChecks(C);
            ReplaceChecks(C);
            UserTabChecks(C, tmp);
            LinkChecks(C, tmp);
            AuditChecks(C, tmp);
            SourceChecks(C, Src);
        }
        finally
        {
            UserTab.PathOverride = null; UserTab.Reset();
            try { Directory.Delete(tmp, true); } catch (IOException) { }
        }
    }

    static LadderProgram Blank() => BlankProgram.Create("ML1100", "EDITTEST");

    static void RungTextChecks(Ck C, Action<string> Info)
    {
        var p = Blank();
        int file = 2;
        var ok = RungText.Check(p, file, 0, "XIC I:0/0 BST XIC B3:0/1 NXB XIO B3:0/2 BND OTE O:0/0", insert: true);
        C("rung text: a typed rung with a branch checks clean on a blank ML1100 program", ok.Ok, ok.Summary);
        var lower = RungText.Check(p, file, 0, "xic i:0/0 ote o:0/0", insert: true);
        C("rung text: lowercase typing is accepted", lower.Ok, lower.Summary);
        var sor = RungText.Check(p, file, 0, "SOR XIC I:0/0 OTE O:0/0 EOR", insert: true);
        C("rung text: SOR / EOR are optional", sor.Ok, sor.Summary);

        (string Text, string Why)[] bad =
        {
            ("", "empty text"),
            ("XIC B3:0/0", "no output"),
            ("OTE O:0/0 XIC B3:0/0", "instruction right of an output"),
            ("XIQ B3:0/0 OTE O:0/0", "unknown mnemonic"),
            ("BST XIC B3:0/0 NXB XIC B3:0/1 OTE O:0/0", "BST without BND"),
            ("TON T4:0 0.5 5 0", "time base not 0.001 / 0.01 / 1.0"),
            ("XIC B3:0/0 OTE N99:0/0", "data file not in the project"),
            ("XIC I:0/0 BST BST BST BST BST XIC B3:0/0 NXB XIC B3:0/1 BND NXB XIC B3:0/2 BND NXB XIC B3:0/3 BND NXB XIC B3:0/4 BND NXB XIC B3:0/5 BND OTE O:0/0", "branches nested 5 deep"),
        };
        foreach (var (t, why) in bad)
        {
            var r = RungText.Check(p, file, 0, t, insert: true);
            C("rung text refuses: " + why, !r.Ok && r.Errors.Any(), r.Summary);
        }

        // Apply: one undo step each way, Undo restores, Redo re-applies.
        var doc = new LadderDocument(p);
        int before = doc.Program.File(file).Rungs.Count;
        RungText.Apply(doc, file, 0, "XIC I:0/0 OTE O:0/0", insert: true);
        C("Insert rung from text adds one rung (one undo step)", doc.Program.File(file).Rungs.Count == before + 1 && doc.UndoLabel == "Insert rung 0000 from text", doc.UndoLabel);
        RungText.Apply(doc, file, 0, "XIO I:0/0 OTL O:0/1", insert: false);
        var r0 = doc.Program.File(file).Rungs[0];
        C("Edit rung as text replaces the rung", Canon.RungMnemonic(r0, doc.Program).Contains("XIO I:0/0 OTL O:0/1", StringComparison.Ordinal), Canon.RungMnemonic(r0, doc.Program));
        doc.Undo();
        C("Undo of Edit rung as text restores the earlier rung", Canon.RungMnemonic(doc.Program.File(file).Rungs[0], doc.Program).Contains("XIC I:0/0 OTE O:0/0", StringComparison.Ordinal));
        doc.Redo();
        C("Redo re-applies it", Canon.RungMnemonic(doc.Program.File(file).Rungs[0], doc.Program).Contains("XIO I:0/0 OTL O:0/1", StringComparison.Ordinal));
        C("a refused text changes nothing and adds no undo step",
            Throws(() => RungText.Apply(doc, file, 0, "XIC B3:0/0", insert: false)) && doc.UndoLabel == "Rung 0000 edit as text");

        // Timer text writes preset / accum and the time base to the data table.
        RungText.Apply(doc, file, 1, "XIC I:0/1 TON T4:0 0.01 250 0", insert: true);
        var tk = Canon.RungMnemonic(doc.Program.File(file).Rungs[1], doc.Program);
        C("timer typed as TON T4:0 0.01 250 0 keeps time base and preset", tk.Contains("TON T4:0 0.01 250 0", StringComparison.Ordinal), tk);

        // Comment kept when a rung is edited as text.
        doc.Edit("comment", q => LadderDocument.SetComment(q, file, 0, "Pump start"));
        RungText.Apply(doc, file, 0, "XIC I:0/2 OTE O:0/2", insert: false);
        C("Edit rung as text keeps the rung comment", doc.Program.File(file).Rungs[0].Comment == "Pump start");

        // Cross reference follows the edit.
        var x = CrossReference.Find(doc.Program, "I:0/2");
        C("Cross Reference finds the address typed into the edited rung (file 2 rung 0)", x.Exact.Any(h => h.File == file && h.Rung == 0), x.Exact.Count + " hit(s)");
        var gone = CrossReference.Find(doc.Program, "I:0/0");
        C("Cross Reference no longer lists the address the edit removed", gone.Exact.All(h => !(h.File == file && h.Rung == 0)));

        // station A fixture (read-only): every rung's own text parses back to the same tokens.
        var sta = Batch164Checks.StationA;
        if (!File.Exists(sta)) { Info("SKIP: station A fixture not on this box (" + sta + ")"); return; }
        var a = LadderApi.LoadSlc(sta);
        int total = 0, same = 0, clean = 0, cleanBefore = 0; string? firstDiff = null;
        var issuesBefore = ProgramVerifier.Verify(a).Where(v => v.Severity == Severity.Error).Select(v => (v.File, v.Rung)).ToHashSet();
        foreach (var f in a.Files)
            for (int i = 0; i < f.Rungs.Count; i++)
            {
                total++;
                var text = RungText.ToText(f.Rungs[i], a);
                var back = SlcFormat.ParseRungText(text, null, typed: true);
                if (string.Join(" ", Canon.Tokens(back, a)) == text) same++; else firstDiff ??= $"{f.Number}:{i}";
                if (!issuesBefore.Contains((f.Number, f.Rungs[i].Number)))
                {
                    cleanBefore++;
                    if (RungText.Check(a, f.Number, i, text, insert: false).Ok) clean++;
                }
            }
        C($"station A (read-only copy in memory): all {total} rungs' text parses back to the same tokens", same == total, $"{same}/{total}, first difference {firstDiff ?? "none"}");
        C($"station A: every rung that verifies clean also checks clean as text ({cleanBefore} rungs)", clean == cleanBefore, $"{clean}/{cleanBefore}");
    }

    static void ClipChecks(Ck C)
    {
        var doc = new LadderDocument(Blank());
        int file = 2;
        RungText.Apply(doc, file, 0, "XIC I:0/0 OTE O:0/0", insert: true);
        RungText.Apply(doc, file, 1, "XIC I:0/1 BST XIC B3:0/0 NXB XIO B3:0/1 BND OTE O:0/1", insert: true);
        doc.Edit("c", q => { LadderDocument.SetComment(q, file, 1, "Clamp"); LadderDocument.SetPageTitle(q, file, 1, "Clamps"); });
        int n = doc.Program.File(file).Rungs.Count;
        var clip = RungClipboard.Copy(doc.Program, file, new[] { 1 });
        C("Copy rung: one rung, text is SOR ... EOR", clip.Rungs.Count == 1 && clip.Text.StartsWith("SOR ", StringComparison.Ordinal) && clip.Text.EndsWith("EOR", StringComparison.Ordinal), clip.Text);
        C("Copy rung refuses the END rung / no selection", Throws(() => RungClipboard.Copy(doc.Program, file, new[] { n })) && Throws(() => RungClipboard.Copy(doc.Program, file, new[] { -1 })));
        int at = RungClipboard.PasteIndex(n, 0);
        RungClipboard.Paste(doc, file, at, clip);
        var pasted = doc.Program.File(file).Rungs[at];
        C("Paste rung puts a copy above the selected rung with its comment and page title (one undo step)",
            doc.Program.File(file).Rungs.Count == n + 1 && pasted.Comment == "Clamp" && pasted.Title == "Clamps"
            && Canon.RungMnemonic(pasted, doc.Program) == Canon.RungMnemonic(doc.Program.File(file).Rungs[2], doc.Program) && doc.UndoLabel == "Paste rung 0000", doc.UndoLabel);
        C("pasted rung is a copy (changing it leaves the original alone)", !ReferenceEquals(pasted.Elements[0], doc.Program.File(file).Rungs[2].Elements[0]));
        doc.Undo();
        C("Undo Paste removes the pasted rung", doc.Program.File(file).Rungs.Count == n);
        var cut = RungClipboard.Cut(doc, file, new[] { 0 });
        C("Cut rung removes it (one undo step) and keeps it to paste", doc.Program.File(file).Rungs.Count == n - 1 && cut.Rungs.Count == 1 && doc.UndoLabel == "Cut rung 0000");
        doc.Undo();
        C("Undo Cut puts it back", doc.Program.File(file).Rungs.Count == n && Canon.RungMnemonic(doc.Program.File(file).Rungs[0], doc.Program).Contains("XIC I:0/0 OTE O:0/0", StringComparison.Ordinal));
        var (tc, tp) = RungClipboard.FromText(doc.Program, file, "SOR XIC I:0/3 OTE O:0/3 EOR\r\n% comment line\r\nXIC I:0/4 OTE O:0/4");
        C("Paste from clipboard text: two rung lines, comment skipped", tc is not null && tc.Rungs.Count == 2 && tp.Count == 0, string.Join("; ", tp));
        var (bc, bp) = RungClipboard.FromText(doc.Program, file, "XIC I:0/3 OTE O:0/3\nXIC B3:0/0");
        C("Paste from text refuses the whole paste when one line is bad (says which line)", bc is null && bp.Any(x => x.StartsWith("line 2", StringComparison.Ordinal)), string.Join("; ", bp));
        var ml1400Only = doc.Program.Clone();
        var ins = (Instruction)ProgramVerifier.Walk(doc.Program.File(file).Rungs[0].Elements).First().Ins;
        var copy = RungClipboard.CopyInstruction(ins);
        var r = doc.Program.File(file).Rungs[0].Clone();
        RungClipboard.PasteInstruction(doc.Program, r, r.Elements[0], copy);
        C("Paste instruction puts a copy in front of the selected instruction", r.Elements.Count == 3 && r.Elements[0] is Instruction pi && pi.Mnemonic == "XIC" && !ReferenceEquals(pi, ins));
    }

    static void ReplaceChecks(Ck C)
    {
        var p = Blank();
        var xic = InstructionReplace.Candidates(p, "XIC");
        C("Replace XIC offers XIO and no output or one-shot (same side, same drawing)", xic.Contains("XIO") && !xic.Contains("OTE") && !xic.Contains("ONS"), string.Join(" ", xic));
        var ote = InstructionReplace.Candidates(p, "OTE");
        C("Replace OTE offers OTL and OTU, not an input", ote.Contains("OTL") && ote.Contains("OTU") && !ote.Contains("XIC"), string.Join(" ", ote));
        var ton = InstructionReplace.Candidates(p, "TON");
        C("Replace TON offers TOF and RTO, not a counter", ton.Contains("TOF") && ton.Contains("RTO") && !ton.Contains("CTU"), string.Join(" ", ton));
        var equ = InstructionReplace.Candidates(p, "EQU");
        C("Replace EQU offers the other two-operand compares (NEQ LES GRT LEQ GEQ)", new[] { "NEQ", "LES", "GRT", "LEQ", "GEQ" }.All(equ.Contains), string.Join(" ", equ));
        C("Replace never offers a different operand count (XIC never offers MOV)", !xic.Contains("MOV") && !InstructionReplace.Candidates(p, "MOV").Contains("XIC"));
        var doc = new LadderDocument(p);
        RungText.Apply(doc, 2, 0, "XIC I:0/0 TON T4:1 1.0 10 0", insert: true);
        var rung = doc.Program.File(2).Rungs[0];
        var tonIns = ProgramVerifier.Walk(rung.Elements).Select(x => x.Ins).First(i => i.Mnemonic == "TON");
        Instruction? made = null;
        doc.Edit("rep", q => made = InstructionReplace.Replace(q, q.File(2).Rungs[0], ProgramVerifier.Walk(q.File(2).Rungs[0].Elements).Select(x => x.Ins).First(i => i.Mnemonic == "TON"), "RTO"));
        var txt = Canon.RungMnemonic(doc.Program.File(2).Rungs[0], doc.Program);
        C("Replace TON with RTO keeps the timer address, time base and preset", txt.Contains("RTO T4:1 1.0 10 0", StringComparison.Ordinal), txt);
        C("Replace refuses an instruction with other operands", Throws(() => InstructionReplace.Replace(doc.Program, doc.Program.File(2).Rungs[0], tonIns, "MOV")));
    }

    static void UserTabChecks(Ck C, string tmp)
    {
        UserTab.PathOverride = Path.Combine(tmp, "appdata", "studio500", "user-tab.json");
        UserTab.Reset();
        C("User tab starts as the shipped list XIC XIO OTE OTL OTU TON CTU MOV", UserTab.Current.SequenceEqual(new[] { "XIC", "XIO", "OTE", "OTL", "OTU", "TON", "CTU", "MOV" }) && UserTab.IsDefault);
        var l = UserTab.Add(UserTab.Current, "ONS");
        C("Add ONS puts it at the end", l.Last() == "ONS" && l.Count == 9);
        C("Add refuses a duplicate, an unknown mnemonic and an empty name",
            UserTab.CannotAdd(l, "ONS") is not null && UserTab.CannotAdd(l, "ZZZ") is not null && UserTab.CannotAdd(l, " ") is not null);
        l = UserTab.Move(l, "ONS", -1);
        C("Move left swaps with the neighbour", l[7] == "ONS" && l[8] == "MOV");
        C("Move at the end does not wrap", UserTab.Move(l, "XIC", -1)[0] == "XIC");
        l = UserTab.Remove(l, "OTU");
        UserTab.Set(l);
        C("Set saves the list (per-user file, not in the project)", File.Exists(UserTab.FilePath) && !UserTab.IsDefault);
        C("InstructionSets.Tabs[0] is the edited User tab (the bar rebuilds from it)", InstructionSets.Tabs[0].Name == "User" && InstructionSets.Tabs[0].Mnemonics.SequenceEqual(l));
        UserTab.Reset();
        C("Load restores the saved list", UserTab.Load() is null && UserTab.Current.SequenceEqual(l));
        File.WriteAllText(UserTab.FilePath, "[\"XIC\",\"NOPE\",\"OTE\"]");
        var note = UserTab.Load();
        C("Load drops a saved mnemonic this Logic does not know, and says so", note is not null && UserTab.Current.SequenceEqual(new[] { "XIC", "OTE" }), note);
        File.WriteAllText(UserTab.FilePath, "not json");
        C("a damaged settings file falls back to the shipped list", UserTab.Load() is not null && UserTab.IsDefault);
        UserTab.Set(InstructionSets.DefaultUser);
        C("saving the shipped list removes the settings file (a later Logic's default then applies)", !File.Exists(UserTab.FilePath));
        var (pl, pp) = UserTab.Parse("xic, xio ote  ONS zz");
        C("Customize dialog text: parsed in order, unknown names reported", pl.SequenceEqual(new[] { "XIC", "XIO", "OTE", "ONS" }) && pp.Count == 1, string.Join("; ", pp));
        C("other tabs are unchanged by User tab edits", InstructionSets.Tabs[1].Name == "Bit" && InstructionSets.Tabs.Length == 9);
    }

    static void LinkChecks(Ck C, string tmp)
    {
        var mach = Path.Combine(tmp, "Projects", "SampleCo", "LinkMachine");
        ProjectLayout.EnsureSkeleton(mach);
        var prog = BlankProgram.Create("ML1100", "LINKTEST");
        var lp = LogicProject.FromProgram(prog, "LINKTEST");
        var s5l = Path.Combine(mach, "Logic", "LINKTEST.s5l");
        var sim = Path.Combine(mach, "Sim", "LINK.s5s");
        S5Bin.Write(sim, S5Kind.Sim, new[] { ("sim.json", Encoding.UTF8.GetBytes("{\"format\":\"studio500.sim\"}")) });
        C("links: SuggestSim proposes the only .s5s in Sim/ (never set automatically)", LogicProjectLinks.SuggestSim(s5l) == Path.GetFullPath(sim) && LogicProjectLinks.Get(lp, LogicProjectLinks.Sim) is null);
        LogicProjectLinks.Set(lp, s5l, LogicProjectLinks.Sim, sim);
        LogicProjectLinks.Set(lp, s5l, LogicProjectLinks.IoConfig, Path.Combine(mach, "Sim", "LINK-io-config.json"));
        C("links are stored relative to the .s5l folder with forward slashes", LogicProjectLinks.Get(lp, LogicProjectLinks.Sim) == "../Sim/LINK.s5s", LogicProjectLinks.Get(lp, LogicProjectLinks.Sim));
        lp.Save(prog, s5l, "verify");
        var (lp2, _) = LogicProject.Open(s5l);
        C("links survive Save and Open of the S5BIN .s5l", LogicProjectLinks.Get(lp2, LogicProjectLinks.Sim) == "../Sim/LINK.s5s" && LogicProjectLinks.Get(lp2, LogicProjectLinks.IoConfig) == "../Sim/LINK-io-config.json");
        C("Resolve gives the absolute sim path; Exists is false for the io-config that is not there",
            LogicProjectLinks.Resolve(lp2, s5l, LogicProjectLinks.Sim) == Path.GetFullPath(sim) && LogicProjectLinks.Exists(lp2, s5l, LogicProjectLinks.Sim) && !LogicProjectLinks.Exists(lp2, s5l, LogicProjectLinks.IoConfig));
        C("links refuse an .RSS, a sim that is not .s5s / .sim.json, an unknown kind",
            Throws(() => LogicProjectLinks.Set(lp2, s5l, LogicProjectLinks.IoConfig, "x.RSS")) && Throws(() => LogicProjectLinks.Set(lp2, s5l, LogicProjectLinks.Sim, "x.txt")) && Throws(() => LogicProjectLinks.Set(lp2, s5l, "plc", "x.s5s")));
        LogicProjectLinks.Set(lp2, s5l, LogicProjectLinks.Sim, null);
        LogicProjectLinks.Set(lp2, s5l, LogicProjectLinks.IoConfig, null);
        C("removing every link removes the links member", lp2.Manifest["links"] is null);
    }

    static string TreeHash(string dir)
    {
        var sb = new StringBuilder();
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            sb.Append(Path.GetRelativePath(dir, f)).Append('=').Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))).Append('|').Append(File.GetLastWriteTimeUtc(f).Ticks).Append('\n');
        foreach (var d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal)) sb.Append(Path.GetRelativePath(dir, d)).Append("/\n");
        return sb.ToString();
    }

    static void AuditChecks(Ck C, string tmp)
    {
        var cust = Path.Combine(tmp, "Projects", "SampleCo");
        var mach = Path.Combine(cust, "AuditMachine");
        ProjectLayout.EnsureSkeleton(mach);
        var orig = Path.Combine(mach, "original", "AUDIT.SLC");
        File.WriteAllText(orig, "fake customer source for the check");
        var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(orig))).ToLowerInvariant();
        File.WriteAllText(Path.Combine(cust, "ORIGINAL-SHA256SUMS.txt"), sha + "  ./AuditMachine/original/AUDIT.SLC\n");
        var prog = BlankProgram.Create("ML1100", "AUDIT");
        LogicProject.FromProgram(prog, "AUDIT").Save(prog, Path.Combine(mach, "Logic", "AUDIT.s5l"), "verify");
        S5Bin.Write(Path.Combine(mach, "Sim", "AUDIT.s5s"), S5Kind.Sim, new[] { ("sim.json", Encoding.UTF8.GetBytes("{}")) });
        var clean = MachineFolderAudit.Check(mach);
        C("check-machine: a §6 folder with authentic files and matching originals conforms", clean.Conforms, clean.ToText());
        C("check-machine: originals checked against ORIGINAL-SHA256SUMS.txt (1 of 1 match)", clean.Findings.Any(f => f.Message.Contains("1 of 1 listed", StringComparison.Ordinal)));

        File.WriteAllText(Path.Combine(mach, "Sim", "OLD.sim.json"), "{}");
        Directory.CreateDirectory(Path.Combine(mach, "work"));
        File.WriteAllText(Path.Combine(mach, "work", "copy.SLC"), "x");
        File.WriteAllText(Path.Combine(mach, "DRAFT"), "DRAFT\n");
        var bad = Path.Combine(mach, "View", "BAD.s5v");
        var vbytes = S5Bin.Encode(S5Kind.View, new[] { ("station.json", Encoding.UTF8.GetBytes("{}")) }, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        vbytes[^1] ^= 1; File.WriteAllBytes(bad, vbytes);
        File.AppendAllText(orig, "changed");
        var before = TreeHash(mach);
        var rep = MachineFolderAudit.Check(mach);
        C("check-machine is read-only (every file, size, time and folder unchanged)", TreeHash(mach) == before);
        C("check-machine notes the legacy .sim.json, the retired work/ folder and a loose root file",
            rep.Findings.Any(f => f.Level == AuditLevel.Note && f.Path == "Sim/OLD.sim.json") && rep.Findings.Any(f => f.Level == AuditLevel.Note && f.Path == "work/") && rep.Findings.Any(f => f.Path == "DRAFT"), rep.ToText());
        C("check-machine reports a flipped-byte .s5v as a problem (S5BIN authentication)", rep.Findings.Any(f => f.Level == AuditLevel.Problem && f.Path == "View/BAD.s5v"));
        C("check-machine reports a changed customer original as a problem", rep.Findings.Any(f => f.Level == AuditLevel.Problem && f.Path == "original/AUDIT.SLC"));
        C("check-machine on a missing folder is a problem, not a crash", MachineFolderAudit.Check(Path.Combine(cust, "Nope")).Problems == 1);
    }

    static void SourceChecks(Ck C, Func<string, string> Src)
    {
        var menu = Src("Studio500.Desktop/MainWindow.RungMenu.cs");
        C("rung menu: Insert rung from text / Edit rung as text are built (no longer NotBuiltYet)",
            menu.Contains("Act(\"Insert rung from text...\", () => _ = InsertRungFromText()", StringComparison.Ordinal) && menu.Contains("Act(\"Edit rung as text...\", () => _ = EditRungAsText()", StringComparison.Ordinal)
            && !menu.Contains("Off(\"Insert rung from text...\"", StringComparison.Ordinal) && !menu.Contains("Off(\"Edit rung as text...\"", StringComparison.Ordinal));
        C("rung menu: Cut rung / Copy rung / Paste rung and Replace instruction are built",
            menu.Contains("Act(\"Cut rung\"", StringComparison.Ordinal) && menu.Contains("Act(\"Copy rung\"", StringComparison.Ordinal) && menu.Contains("Act(\"Paste rung\"", StringComparison.Ordinal)
            && menu.Contains("Act(\"Replace instruction...\"", StringComparison.Ordinal) && !menu.Contains("Off(\"Replace instruction...\"", StringComparison.Ordinal));
        C("rung menu keeps the branch Paste and the Cross Reference items", menu.Contains("PasteBranch()", StringComparison.Ordinal) && menu.Contains("AddXrefItems(menu);", StringComparison.Ordinal));
        var clip = Src("Studio500.Desktop/MainWindow.RungClip.cs");
        C("text edits, clipboard and Replace are offline only in the window", clip.Contains("bool OfflineDoc => _doc is not null && !_monitor.IsOnline && _online is null;", StringComparison.Ordinal));
        var win = Src("Studio500.Desktop/RungTextWindow.cs");
        C("rung text dialog: OK disabled while the text has an error", win.Contains("_ok.IsEnabled = r.Ok;", StringComparison.Ordinal));
        var chrome = Src("Studio500.Desktop/EditorChrome.cs");
        C("instruction bar: right-click Add to User tab / Remove / Move / Customize / Reset",
            new[] { "\"Add \" + m + \" to User tab\"", "\"Remove \" + m + \" from User tab\"", "\"Move left\"", "\"Move right\"", "\"Customize User tab...\"", "\"Reset User tab\"" }.All(t => chrome.Contains(t, StringComparison.Ordinal)));
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        C("Logic loads the saved User tab at start", mw.Contains("UserTab.Load()", StringComparison.Ordinal));
        var cli = Src("Studio500.Client/S5BinCommand.cs");
        C("s5bin check-machine is in the CLI usage and is read-only", cli.Contains("s5bin check-machine <Machine folder>", StringComparison.Ordinal) && cli.Contains("MachineFolderAudit.Check(args[1])", StringComparison.Ordinal));
    }
}
