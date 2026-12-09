// Copyright (c) Bartlow Enterprises. All rights reserved.
// Verify section 25 (renumbered from 24 at release integration; weekend, "Get it done!"): data table monitor Columns and Usage, Force List,
// Search Find / Find All / Replace. Headless: the Ladder engine plus Desktop source checks. The station A program is read from the
// read-only fixture into memory (sha256 compared before and after). Every station A address used here is taken from the program
// itself (first match of a rule), never typed in. Blank-program checks use a blank ML1100 program built in memory.
using System.Security.Cryptography;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

static class DtmFindChecks
{
    delegate void Ck(string label, bool ok, string? detail = "");

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        Ck C = (l, c, d) => C3(l, c, d);
        BlankChecks(C);
        ForceListChecks(C);
        SourceChecks(C, repoRoot);
        var sta = Batch164Checks.StationA;
        if (!File.Exists(sta)) { Info("SKIP: station A fixture not on this box (" + sta + ")"); return; }
        string Sha() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sta))).ToLowerInvariant();
        var before = Sha();
        OneAChecks(C, Info, sta);
        C("station A fixture unchanged by section 25 (sha256 before and after)", Sha() == before, before[..16] + "...");
    }

    static LadderProgram Blank(params string[] rungs)
    {
        var p = BlankProgram.Create("ML1100", "DTMTEST");
        // Test data files sized here (10 words each) so the test addresses are inside them.
        p.Data["B3"] = new DataFile('B', 3, new int[10]);
        p.Data["N7"] = new DataFile('N', 7, new int[10]);
        var f = p.File(2);
        for (int i = 0; i < rungs.Length; i++) f.Rungs.Insert(i, new Rung(i, SlcFormat.ParseRungText(rungs[i])));
        f.Renumber();
        return p;
    }

    static int Count(LadderProgram p, Func<Instruction, bool> pred)
        => p.Files.Sum(f => f.Rungs.Sum(r => ProgramVerifier.Walk(r.Elements).Count(x => pred(x.Ins))));

    static string AllText(LadderProgram p)
        => string.Join("\n", p.Files.SelectMany(f => f.Rungs.Select(r => f.Number + ":" + string.Join(" ", ProgramVerifier.Walk(r.Elements).Select(x => x.Ins.ToString())))));

    static void BlankChecks(Ck C)
    {
        // Test program built here (blank ML1100 data files B3, N7): addresses are inside those blank files.
        var p = Blank("XIC B3:0/1 OTE B3:0/2", "XIC B3:0/1 BST XIO B3:1/4 NXB XIC B3:1/5 BND OTE B3:0/3", "MOV N7:0 N7:1");
        var doc = new LadderDocument(p);
        var r = FindReplace.Find(p, "B3:0/1", FindScope.All);
        C("find: address B3:0/1 in a test program finds both rungs", r.Ok && r.Hits.Count == 2 && r.Hits.All(h => h.Where == FindWhere.Instruction), FindReplace.Text(r));
        var bo = FindReplace.Find(p, "B3/1", FindScope.All);
        C("find: bit-only form B3/1 is the same address as B3:0/1 (RSLogix B file bit numbering)", bo.Ok && bo.Hits.Count == 2);
        var combo = FindReplace.Find(p, "XIO B3:1/4", FindScope.All);
        C("find: mnemonic plus address (XIO B3:1/4, LG500-GR002J form) finds only that instruction", combo.Ok && combo.Hits.Count == 1 && combo.Hits[0].Mnemonic == "XIO");
        var mn = FindReplace.Find(p, "ote", FindScope.All);
        C("find: mnemonic OTE (lowercase typed) lists every OTE", mn.Ok && mn.Resolved == FindKind.Mnemonic && mn.Hits.Count == 2);
        var bits = FindReplace.Find(p, "B3:1", FindScope.All, new FindOptions(IncludeBits: true));
        C("find: word B3:1 with Include bits lists its bits B3:1/4 and B3:1/5 (two instructions on rung 1)", bits.Ok && bits.Hits.Count == 2 && bits.Hits.All(h => h.Rung == 1), FindReplace.Text(bits));
        var nb = FindReplace.Find(p, "B3:1", FindScope.All);
        C("find: word B3:1 without Include bits finds no instruction (none uses the word itself)", nb.Ok && nb.Hits.Count == 0);
        var empty = FindReplace.Find(p, "  ", FindScope.All);
        C("find: empty text is refused with a hint", !empty.Ok);
        var cur = FindReplace.Find(p, "B3:0/1", new FindScope(FindScopeKind.CurrentFile, 99));
        C("find: Current file scope on another file finds nothing", cur.Ok && cur.Hits.Count == 0);
        var next = FindReplace.Next(r, 2, 1, 0);
        C("find next: after the last hit wraps to the first", next is not null && next.Rung == 0);
        p.Docs.Symbols["B3:0/1"] = "START_PB";
        p.Docs.Descriptions["B3:0/2"] = new List<string> { "Motor run", "latch" };
        p.Docs.Descriptions["B3:5/0"] = new List<string> { "Spare motor bit" };
        var sym = FindReplace.Find(p, "start_pb", FindScope.All);
        C("find: symbol (case-insensitive) resolves to its address and finds both uses", sym.Ok && sym.Resolved == FindKind.Symbol && sym.Hits.Count == 2);
        var symw = FindReplace.Find(p, "STA*", FindScope.All, new FindOptions(FindKind.Symbol));
        C("find: symbol wildcard STA* finds the START_PB uses", symw.Ok && symw.Hits.Count == 2);
        var desc = FindReplace.Find(p, "motor", FindScope.All);
        C("find: description text 'motor' finds the OTE B3:0/2 rung and lists the unused B3:5/0 as data table docs only",
            desc.Ok && desc.Resolved == FindKind.Description && desc.Hits.Any(h => h.Address == "B3:0/2" && h.CanJump) && desc.Hits.Any(h => h.Address == "B3:5/0" && !h.CanJump), FindReplace.Text(desc));
        p.File(2).Rungs[2].Comment = "Copy the motor count";
        var rc = FindReplace.Find(p, "motor count", FindScope.All);
        C("find: description text also searches rung comments", rc.Ok && rc.Hits.Any(h => h.Where == FindWhere.RungComment && h.Rung == 2));

        // Replace
        var txt0 = AllText(doc.Program);
        var plan = FindReplace.Plan(doc.Program, "B3:0/1", "B3:2/7", FindScope.All, includeSymbols: false);
        C("replace: B3:0/1 -> B3:2/7 checks clean with 2 changes and changes nothing yet", plan.CanApply && plan.Changes.Count == 2 && AllText(doc.Program) == txt0, FindReplace.Summary(plan));
        int n = FindReplace.Apply(doc, plan);
        C("replace: applied as ONE undo step labelled with the replace", n == 2 && doc.CanUndo && doc.UndoLabel == plan.Label);
        C("replace: B3:0/1 is gone and B3:2/7 has its 2 uses", FindReplace.Find(doc.Program, "B3:0/1", FindScope.All).Hits.Count == 0 && FindReplace.Find(doc.Program, "B3:2/7", FindScope.All).Hits.Count == 2);
        C("replace: the symbol stays on the old address (documentation is not moved)", doc.Program.Docs.Symbols.TryGetValue("B3:0/1", out var s0) && s0 == "START_PB");
        doc.Undo();
        C("replace: one Undo restores every operand", AllText(doc.Program) == txt0);
        doc.Redo();
        C("replace: Redo re-applies all of it", FindReplace.Find(doc.Program, "B3:2/7", FindScope.All).Hits.Count == 2);
        doc.Undo();

        C("replace: refused when the file type differs (B3 to N7)", FindReplace.Plan(doc.Program, "B3:0/1", "N7:0/1", FindScope.All, false).Errors.Any(e => e.Contains("file type")));
        C("replace: refused bit to word (B3:0/1 to B3:3)", FindReplace.Plan(doc.Program, "B3:0/1", "B3:3", FindScope.All, false).Errors.Any(e => e.Contains("both be bits")));
        int b3 = doc.Program.Data["B3"].ElementCount;
        C($"replace: refused past the end of B3 ({b3} elements)", FindReplace.Plan(doc.Program, "B3:0/1", $"B3:{b3}/0", FindScope.All, false).Errors.Any(e => e.Contains("beyond")));
        C("replace: a symbol without Include symbols is refused", FindReplace.Plan(doc.Program, "START_PB", "B3:2/7", FindScope.All, false).Errors.Any(e => e.Contains("Include symbols")));
        var bySym = FindReplace.Plan(doc.Program, "START_PB", "B3:2/7", FindScope.All, includeSymbols: true);
        C("replace: with Include symbols, START_PB resolves to B3:0/1 (2 changes)", bySym.CanApply && bySym.Changes.Count == 2);
        C("replace: not used in scope is refused (nothing to replace)", FindReplace.Plan(doc.Program, "B3:9/9", "B3:2/7", FindScope.All, false).Errors.Any(e => e.Contains("not used")));
        var scoped = FindReplace.Plan(doc.Program, "B3:0/1", "B3:2/7", new FindScope(FindScopeKind.SelectedFiles, 2, new[] { 2 }), false);
        C("replace: Selected files scope (file 2) plans only file 2", scoped.CanApply && scoped.Changes.All(c => c.File == 2));
        var word = FindReplace.Plan(doc.Program, "B3:1", "B3:4", FindScope.All, false, includeBits: true);
        C("replace: Include bits moves B3:1/4 and B3:1/5 to B3:4/4 and B3:4/5", word.CanApply && word.Changes.Select(c => c.NewText).OrderBy(x => x).SequenceEqual(new[] { "B3:4/4", "B3:4/5" }), FindReplace.Summary(word));
        C("replace: same address is refused", FindReplace.Plan(doc.Program, "B3:0/1", "B3/1", FindScope.All, false).Errors.Any(e => e.Contains("same address")));
        var stale = FindReplace.Plan(doc.Program, "N7:0", "N7:2", FindScope.All, false);
        doc.Edit("other edit", pp => pp.File(2).Rungs.RemoveAt(2));
        bool threw = false; try { FindReplace.Apply(doc, stale); } catch (InvalidOperationException) { threw = true; }
        C("replace: a plan checked before another edit is refused at apply (check again)", threw);
        doc.Undo();

        var rss = Blank("XIC B3:0/1 OTE B3:0/2");
        rss.Source = "/tmp/never-written/BENCH.RSS";
        C("replace: refused on a program opened from .RSS (read-only)", FindReplace.Plan(rss, "B3:0/1", "B3:2/7", FindScope.All, false).Errors.Contains(FindReplace.RssRefusal));

        try
        {
            var ind = Blank("MOV N7:[N7:0] N7:1");
            var ip = FindReplace.Plan(ind, "N7:0", "N7:2", FindScope.All, false);
            C("replace: an indirect address that uses N7:0 as its pointer is listed as skipped, not changed", ip.Skipped.Count == 1 && ip.Changes.Count == 0, FindReplace.Summary(ip));
        }
        catch (FormatException ex) { C("replace: indirect test program parses", false, ex.Message); }

        // Data monitor: Columns
        var n7 = new DataFile("N", 7, Enumerable.Range(0, 23));
        var lp = BlankProgram.Create("ML1100", "COLS");
        lp.Data["N7"] = n7;
        C("columns: N7 with 23 words at 10 per row is 3 rows; headers Offset,0..9", DataColumnsLayout.Rows(n7, DataRadix.Decimal, 10) == 3
            && DataColumnsLayout.Headers(n7, DataRadix.Decimal, 10).SequenceEqual(new[] { "Offset" }.Concat(Enumerable.Range(0, 10).Select(i => i.ToString()))));
        C("columns: row 2 col 2 is N7:22 = 22; row 2 col 3 is past the end (blank)", DataColumnsLayout.CellAddress(n7, DataRadix.Decimal, 10, 2, 2) == "N7:22"
            && DataColumnsLayout.FormatCell(n7, DataRadix.Decimal, 10, 2, 2) == "22" && DataColumnsLayout.FormatCell(n7, DataRadix.Decimal, 10, 2, 3) == "" && DataColumnsLayout.CellAddress(n7, DataRadix.Decimal, 10, 2, 3) is null);
        C("columns: row label of row 1 is N7:10", DataColumnsLayout.RowLabel(n7, DataRadix.Decimal, 10, 1) == "N7:10");
        C("columns: hex radix formats the same cell as the one-per-row view", DataColumnsLayout.FormatCell(n7, DataRadix.Hex, 10, 1, 5) == DataTableEdit.FormatCell(n7, 15, DataTableEdit.Columns("N", DataRadix.Hex)[1], DataRadix.Hex));
        var docC = new LadderDocument(lp);
        docC.Edit("N7 edit", pp => { var e = DataColumnsLayout.TryApply(pp, "N7", DataRadix.Decimal, 10, 1, 4, "-123"); if (e is not null) throw new InvalidOperationException(e); });
        C("columns: editing row 1 col 4 offline sets N7:14 = -123 in the project, one undo step", (short)docC.Program.Data["N7"].Words[14] == -123 && docC.UndoLabel == "N7 edit");
        C("columns: an edit past the end is refused", DataColumnsLayout.TryApply(docC.Program, "N7", DataRadix.Decimal, 10, 2, 5, "1") is not null);
        C("columns: not offered for Binary bit grids (fixed 16), T, C, R, ST", !DataColumnsLayout.Applies("B", DataRadix.Binary) && !DataColumnsLayout.Applies("T", DataRadix.Decimal)
            && !DataColumnsLayout.Applies("C", DataRadix.Decimal) && !DataColumnsLayout.Applies("R", DataRadix.Decimal) && !DataColumnsLayout.Applies("ST", DataRadix.Decimal) && DataColumnsLayout.Applies("B", DataRadix.Hex));
        C("columns: an unknown count falls back to 1", DataColumnsLayout.Normalize("N", DataRadix.Decimal, 7) == 1);
        C("radix: Binary, Octal, Decimal, Hex and ASCII are offered", new[] { "Binary", "Octal", "Decimal", "Hex", "ASCII" }.All(DataTableEdit.RadixNames.Contains));
        foreach (var t in new[] { "O", "I", "S", "B", "T", "C", "R", "N", "F", "ST", "L", "A" })
            C($"data monitor: file type {t} has columns and a known element size", FileTypes.IsKnownType(t) && DataTableEdit.Columns(t, DataRadix.Decimal).Count >= 2);

        // Usage
        var up = Blank("XIC B3:0/1 OTE B3:0/2", "MOV N7:0 N7:1", "TON T4:0 1.0 5 0");
        var u = DataUsage.Build(up);
        C("usage: B3:0 bits 1 and 2 used; bit 3 not", u.BitCount("B3", 0, 1) == 1 && u.BitCount("B3", 0, 2) == 1 && u.BitCount("B3", 0, 3) == 0);
        C("usage: N7:0 and N7:1 used, N7:2 not; T4:0 element used", u.WordCount("N7", 0) == 1 && u.WordCount("N7", 1) == 1 && u.WordCount("N7", 2) == 0 && u.WordCount("T4", 0) == 1);
        C("usage: Used list for B3 says B3:0 with bits 1,2", u.UsedList(up.Data["B3"]).FirstOrDefault()?.Contains("bits 1,2") == true, string.Join("; ", u.UsedList(up.Data["B3"])));
        C("usage: pane text for B3:0/1 says 1 in ladder", DataUsage.PaneText(up, "B3:0/1").StartsWith("Usage: 1 in ladder", StringComparison.Ordinal), DataUsage.PaneText(up, "B3:0/1"));
    }

    static void ForceListChecks(Ck C)
    {
        var p = BlankProgram.Create("ML1100", "FORCE");
        int wi = p.Data.TryGetValue("I1", out var i1) ? Math.Max(1, i1.Words.Count) : 1;
        int wo = p.Data.TryGetValue("O0", out var o0) ? Math.Max(1, o0.Words.Count) : 1;
        C("force list: a blank program shows No Forces", ForceList.Project(p).Count == 0 && ForceList.Text(ForceList.Project(p)).Contains("No Forces"));
        var e1 = ForceTable.Set(p, 'I', 0, 0, 3, "1", wi);
        var e2 = ForceTable.Set(p, 'O', 0, 0, 1, "0", wo);
        var rows = ForceList.Project(p);
        C("force list: project forces I:0/3 ON and O:0/1 OFF are listed, outputs first", e1 is null && e2 is null && rows.Count == 2 && rows[0].Address == "O:0/1" && rows[0].State == '0' && rows[1].Address == "I:0/3" && rows[1].State == '1', ForceList.Text(rows));
        C("force list: labels: slot 0 I and O bench verified on the 1400; expansion slots 'emulator only, not bench verified'",
            ForceList.Verification('I', 0) == ForceList.InputSlot0 && ForceList.Verification('O', 0) == ForceList.OutputSlot0 && ForceList.Verification('I', 1) == ForceList.EmulatorOnly && ForceList.Verification('O', 2) == ForceList.EmulatorOnly && ForceList.EmulatorOnly == "emulator only, not bench verified");
        C("force list: S2 readout says Forces Installed while any force is in the table", ForceTable.AnyInstalled(p) && ForceTable.StatusLine(true, true, false) == "Offline. Forces Installed / Forces Enabled");
        ForceTable.RemoveAll(p);
        C("force list: Remove All empties it and the readout returns to No Forces", ForceList.Project(p).Count == 0 && !ForceTable.AnyInstalled(p) && ForceTable.StatusLine(true, false, false) == "Offline. No Forces");
        var snap = new ForceSnapshot();
        snap.Set('I', new ushort[] { 0x0001, 0 }, new ushort[] { 0, 0 });
        snap.Set('O', new ushort[] { 0 }, new ushort[] { 0x0004 });
        var pr = ForceList.Processor(snap);
        C("force list: processor table (as read over 0F A2) lists I:0/0 ON and O:0/2 OFF with their labels", pr.Count == 2 && pr.Any(r => r.Address == "I:0/0" && r.State == '1' && r.Verification == ForceList.InputSlot0) && pr.Any(r => r.Address == "O:0/2" && r.State == '0' && r.Verification == ForceList.OutputSlot0), ForceList.Text(pr));
        C("force list: Enable/Disable Forces stay greyed on the 1100/1400 ", !ForceTable.EnableAvailable(true) && !ForceTable.DisableAvailable(true));
    }

    static void SourceChecks(Ck C, string? root)
    {
        string Src(string rel) { var p = Path.Combine(root ?? "", "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        var mw = Src("Studio500.Desktop/MainWindow.cs");
        C("source: Logic menu bar has Search between Edit and View", mw.Contains("BuildSearchMenu()") && mw.Contains("{ file, edit, search, view, tools, comms, help }"));
        C("source: View > Force Files has Force List", mw.Contains("forces.Items.Add(ForceListMenuItem());"));
        var fr = Src("Studio500.Desktop/MainWindow.FindReplace.cs");
        C("source: Find Ctrl+F, Find Next F3, Replace Ctrl+H", fr.Contains("Key.F, KeyModifiers.Control") && fr.Contains("Key.F3") && fr.Contains("Key.H, KeyModifiers.Control"));
        C("source: Replace is refused online and finishes an open rung edit first", fr.Contains("_monitor.IsOnline") && fr.Contains("FinishEdit("));
        var dw = Src("Studio500.Desktop/DataWindows.cs");
        C("source: data file window has Columns and Usage", dw.Contains("\"Columns:\"") && dw.Contains("Content = \"Usage\""));
        C("source: online cell edits still go through PlcWriteAsync (EditorWrites.WriteData: write switch, writable set, roles, log)", dw.Contains("if (PlcWriteAsync is { } write)"));
        foreach (var rel in new[] { "Studio500.Ladder/FindReplace.cs", "Studio500.Ladder/DataMonitor.cs", "Studio500.Desktop/FindReplaceWindow.cs", "Studio500.Desktop/MainWindow.FindReplace.cs", "Studio500.Ladder.Verify/DtmFindChecks.cs" })
        {
            var t = Src(rel);
            C("source: " + rel + " exists and has no em dash", t.Length > 0 && !t.Contains('\u2014'));
        }
    }

    static string? word0(LadderProgram p) => p.Docs.Descriptions.Values.SelectMany(v => v).FirstOrDefault();

    static void OneAChecks(Ck C, Action<string> Info, string sta)
    {
        var eas = Path.Combine(DocDbChecks.StudioDocDbDir, "STATION A LEFT (SAMPLE-101)", "SAMPLE-101 STATION A LEFT_261110.EAS");
        string? easSha = File.Exists(eas) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(eas))) : null;
        var p = easSha is null ? LadderApi.LoadSlc(sta) : LadderApi.LoadSlc(sta, eas);
        Info("station A docs: " + (easSha is null ? "none (.EAS not found)" : $"{p.Docs.Symbols.Count} symbols, {p.Docs.Descriptions.Count} descriptions from the read-only .EAS"));
        int rungs = p.Files.Sum(f => f.Rungs.Count);
        Info($"station A: {rungs} rungs in {p.Files.Count} program files (read-only load)");
        // First XIC with a direct bit address in a B file, taken from the program.
        var pick = p.Files.SelectMany(f => f.Rungs.SelectMany(r => ProgramVerifier.Walk(r.Elements).Select(x => x.Ins)))
            .Where(i => i.Mnemonic == "XIC" && i.Operands.Count == 1 && i.Operands[0] is { IsAddress: true, IsIndirect: false, FileType: 'B', Bit: not null })
            .Select(i => i.Operands[0].Text()).FirstOrDefault();
        if (pick is null) { C("station A: has an XIC on a B file bit to test with", false); return; }
        var xr = CrossReference.Find(p, pick);
        var fr = FindReplace.Find(p, pick, FindScope.All);
        int xrIns = xr.Exact.Select(h => (h.File, h.Rung, h.Instruction)).Distinct().Count();
        C($"station A find: {pick} (first XIC B bit in the program) Find All rows = Cross Reference instructions ({xrIns})", fr.Ok && fr.Hits.Count == xrIns && xrIns > 0, fr.Hits.Count + " vs " + xrIns);
        var xic = FindReplace.Find(p, "XIC " + pick, FindScope.All);
        C($"station A find: XIC {pick} = Cross Reference rows with mnemonic XIC", xic.Ok && xic.Hits.Count == xr.Exact.Where(h => h.Mnemonic == "XIC").Select(h => (h.File, h.Rung, h.Instruction)).Distinct().Count());
        foreach (var mn in new[] { "TON", "OTE", "MOV" })
        {
            var m = FindReplace.Find(p, mn, FindScope.All);
            int want = Count(p, i => i.Mnemonic == mn);
            C($"station A find: mnemonic {mn} lists every {mn} ({want})", m.Ok && m.Hits.Count == want);
        }
        var symKv = p.Docs.Symbols.FirstOrDefault(kv => AddressAssist.ResolveSymbol(p, kv.Value) == kv.Key && FindReplace.Find(p, kv.Key, FindScope.All).Hits.Count > 0);
        if (symKv.Key is not null)
        {
            var s = FindReplace.Find(p, symKv.Value, FindScope.All);
            C($"station A find: symbol {symKv.Value} (first used, unique symbol) finds the same rows as its address {symKv.Key}", s.Ok && s.Resolved == FindKind.Symbol && s.Hits.Count == FindReplace.Find(p, symKv.Key, FindScope.All).Hits.Count);
        }
        else Info("station A: no unique used symbol found to test symbol search");
        if (word0(p) is null) Info("station A: no address descriptions loaded with the .SLC alone; description search tested on the blank program only");
        var word = p.Docs.Descriptions.Values.SelectMany(v => v).SelectMany(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).FirstOrDefault(w => w.Length >= 5 && w.All(char.IsLetter));
        if (word is not null)
        {
            var d = FindReplace.Find(p, word, FindScope.All, new FindOptions(FindKind.Description));
            C($"station A find: description text '{word}' (first 5+ letter word in the descriptions) finds at least one row", d.Ok && d.Hits.Count > 0, d.Hits.Count + " rows");
        }
        var file = p.Files.First(f => f.Rungs.Count > 0 && FindReplace.Find(p, pick, new FindScope(FindScopeKind.CurrentFile, f.Number)).Hits.Count > 0).Number;
        var sc = FindReplace.Find(p, pick, new FindScope(FindScopeKind.CurrentFile, file));
        C($"station A find: Current file scope (file {file}) returns only file {file}", sc.Hits.All(h => h.File == file) && sc.Hits.Count > 0);

        // Replace on the in-memory copy: pick an unused bit in the same B file (DataUsage), inside the file.
        var key = SlcFormat.ParseOperand(pick).DataKey;
        var u = DataUsage.Build(p);
        var bf = p.Data[key];
        string? target = null;
        for (int w = bf.Words.Count - 1; w >= 0 && target is null; w--)
            if (u.WordCount(key, w) == 0) target = $"{key}:{w}/0";
        if (target is null) { Info("station A: no unused word in " + key + " to replace into; replace test skipped"); return; }
        var doc = new LadderDocument(p);
        var txt0 = AllText(doc.Program);
        var errs0 = ProgramVerifier.Verify(doc.Program).Count(v => v.Severity == Severity.Error);
        var plan = FindReplace.Plan(doc.Program, pick, target, FindScope.All, includeSymbols: false);
        int xrOps = xr.Exact.Count;
        C($"station A replace: {pick} -> {target} (an unused word of {key}) checks clean, {xrOps} operand(s), nothing changed yet", plan.CanApply && plan.Changes.Count == xrOps && AllText(doc.Program) == txt0, plan.Errors.FirstOrDefault() ?? "");
        if (!plan.CanApply) return;
        FindReplace.Apply(doc, plan);
        C("station A replace: applied: old address 0 uses, new address has them all, Verify errors not increased",
            FindReplace.Find(doc.Program, pick, FindScope.All).Hits.Count == 0 && FindReplace.Find(doc.Program, target, FindScope.All).Hits.Count == fr.Hits.Count
            && ProgramVerifier.Verify(doc.Program).Count(v => v.Severity == Severity.Error) <= errs0);
        doc.Undo();
        C("station A replace: one Undo restores all rung text exactly", AllText(doc.Program) == txt0);
        p = doc.Program;   // Edit changes the loaded object in place; Undo hands back the snapshot, so keep checking that.

        // Columns and Usage on station A's own files
        var nKey = p.Data.Keys.FirstOrDefault(k => p.Data[k].TypeName == "N" && p.Data[k].Words.Count > 10);
        if (nKey is not null)
        {
            var nf = p.Data[nKey];
            bool same = true;
            for (int i = 0; i < nf.Words.Count; i++)
                same &= DataColumnsLayout.FormatCell(nf, DataRadix.Decimal, 10, i / 10, i % 10) == DataTableEdit.FormatCell(nf, i, DataTableEdit.Columns("N", DataRadix.Decimal)[1], DataRadix.Decimal);
            C($"station A columns: {nKey} at 10 per row shows the same {nf.Words.Count} values as one per row", same);
        }
        int usedB = u.UsedList(bf).Count;
        C($"station A usage: {key} has used words listed ({usedB}) and {pick} is marked used", usedB > 0 && DataUsage.PaneText(p, pick).StartsWith("Usage: " + xr.Exact.Count, StringComparison.Ordinal), DataUsage.PaneText(p, pick));
        var forces = ForceList.Project(p);
        int cells = p.ForceSections.Sum(s => s.Words.Sum(w => Enumerable.Range(0, 16).Count(b => ForceTable.Cell(p, s.Io, s.Slot, w.Word, b) != '.')));
        if (easSha is not null) C("station A .EAS unchanged (sha256 before and after)", Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(eas))) == easSha);
        C($"station A force list: the project's force table lists {forces.Count} forced bit(s), same as its FORCE sections", forces.Count == cells, ForceList.Text(forces).Trim());
    }
}
