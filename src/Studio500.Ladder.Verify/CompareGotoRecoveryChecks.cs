// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section 26 (branch compare-goto-20261205): Tools > Compare, Search > Goto (Ctrl+G), and .s5l auto-backup /
// crash recovery. Headless: these drive the cores (ProjectCompare, GotoResolver, AutoRecovery) and read the Desktop source.
// The real-window checks are separate (Logic --check-compare-goto and --check-recovery under Xvfb, tools/compare-goto-check.sh).
// The station A program comes from samples/a station (read-only fixture) and is only read; every write goes to a temp folder.
// No PLC, no emulator, no network. Install nothing.
using System.Security.Cryptography;
using System.Text;
using Studio500.Core.Studio;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

static class CompareGotoRecoveryChecks
{
    delegate void Ck(string label, bool ok, string? detail = "");
    static string Sha(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));

    static string? FindSample()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC");
            if (File.Exists(p)) return p;
            p = Path.Combine(dir.FullName, "sim-samples", "SAMPLE-101", "SAMPLE-101 STATION A LEFT_261110.SLC");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? uploadFolder, string? rssPath)
    {
        Ck C = (l, c, d) => C3(l, c, d ?? "");
        var slc = FindSample();
        if (slc is null) { C("section 26: the station A sample (samples/SAMPLE-101) is present", false, "not found from " + AppContext.BaseDirectory); return; }
        var tmp = Path.Combine(Path.GetTempPath(), "s5-compare-goto-" + Environment.ProcessId);
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        string slcSha = Sha(slc);
        try
        {
            Info("Tools > Compare, Search > Goto, auto-backup and crash recovery (section 26). Cites: " + ProjectCompare.Cite + "; " + GotoResolver.Cite + "; " + AutoRecovery.Cite);
            var (lp, prog) = LogicProject.Import(slc, "verify");
            Info("station A program: files " + string.Join(",", prog.Files.Select(f => f.Number + "(" + f.Rungs.Count + ")")) + "; data " + string.Join(",", prog.Data.Values.Select(d => d.Key + "x" + d.ElementCount)) + "; symbols " + prog.Docs.Symbols.Count);
            CompareChecks(C, Info, prog, uploadFolder, rssPath, tmp);
            CompareGapChecks.Run(C3, Info, slc, uploadFolder, rssPath, tmp);
            CompareSourceChecks.Run(C3, Info, slc, uploadFolder, rssPath, tmp);
            GotoChecks(C, prog);
            RecoveryChecks(C, Info, slc, rssPath, tmp);
            C("the station A .SLC fixture sha256 is unchanged after all section 26 checks", Sha(slc) == slcSha);
        }
        finally { AutoRecovery.RootOverride = null; try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }

    /// <summary>Fixture for the real-window check: write a variant of an existing .s5l (four rung edits, one data word, one symbol, one file name) as a new .s5l. The source is only read.</summary>
    public static void MakeVariant(string sourceS5l, string outS5l)
    {
        var (_, prog) = LogicProject.Open(sourceS5l);
        var (v, _, _) = Variant(prog);
        LogicProject.FromProgram(v, Path.GetFileNameWithoutExtension(outS5l)).Save(v, outS5l, "verify");
    }

    // ---------------------------------------------------------------- Compare

    /// <summary>The four-rung-edit variant (section 26), for the gap checks' rung helpers.</summary>
    internal static LadderProgram VariantProgram(LadderProgram a) => Variant(a).P;

    static (LadderProgram P, string Note, Dictionary<string, object> Ex) Variant(LadderProgram a)
    {
        var p = a.Clone();
        var ex = new Dictionary<string, object>();
        var f = p.Files.First(x => x.Rungs.Count >= 8);
        ex["file"] = f.Number;
        int n = f.Rungs.Count;
        // modified: change XIC to XIO (or the reverse) on the first rung that has a plain XIC/XIO at top level
        int modRung = f.Rungs.FindIndex(r => r.Elements.OfType<Instruction>().Any(i => i.Mnemonic is "XIC" or "XIO"));
        var mi = f.Rungs[modRung].Elements.OfType<Instruction>().First(i => i.Mnemonic is "XIC" or "XIO");
        mi.Mnemonic = mi.Mnemonic == "XIC" ? "XIO" : "XIC";
        ex["mod"] = modRung;
        // comment only: a rung other than modRung
        int cmtRung = f.Rungs.FindIndex(r => r != f.Rungs[modRung] && r.Elements.Count > 0 && r.Comment is null);
        f.Rungs[cmtRung].Comment = "COMPARE CHECK COMMENT";
        ex["cmt"] = cmtRung;
        // deleted: a late rung; inserted: a clone of an early rung placed in the middle
        int delRung = n - 2;
        if (delRung == modRung || delRung == cmtRung) delRung = n - 3;
        var delText = ProjectCompare.RungText(f.Rungs[delRung]);
        f.Rungs.RemoveAt(delRung);
        ex["delText"] = delText; ex["del"] = delRung;
        var src = f.Rungs.First(r => r != f.Rungs[modRung] && r != f.Rungs[cmtRung] && r.Elements.OfType<Instruction>().Any(i => i.Operands.Count > 0 && i.Operands[0].IsAddress));
        var ins = src.Clone(); ins.Comment = null; ins.Title = null;
        ins.Elements.Insert(0, new Instruction("XIC", new[] { src.Elements.OfType<Instruction>().First(i => i.Operands.Count > 0 && i.Operands[0].IsAddress).Operands[0] }));
        f.Rungs.Insert(3, ins);
        ex["insText"] = ProjectCompare.RungText(ins);
        f.Renumber();
        // data
        var df = p.Data.Values.First(d => d.TypeName == "N" && d.ElementCount >= 4);
        df.Words[3] = (df.Words[3] + 1) & 0xFFFF;
        ex["dataKey"] = df.Key; ex["dataAddr"] = df.Key + ":3";
        // docs
        var symAddr = src.Elements.OfType<Instruction>().First(i => i.Operands.Count > 0 && i.Operands[0].IsAddress).Operands[0].Text();   // an address that is in the program
        p.Docs.Symbols[symAddr] = "CMPCHK";
        ex["symAddr"] = symAddr;
        f.Name = "RENAMED CMP";
        return (p, "variant", ex);
    }

    static void CompareChecks(Ck C, Action<string> Info, LadderProgram prog, string? uploadFolder, string? rssPath, string tmp)
    {
        var before = SlcFormat.Write(prog);
        var self = ProjectCompare.Compare(prog, prog.Clone());
        C("compare: a project against a copy of itself has no differences", self.Identical && self.RungDifferences == 0 && self.DataFilesWithDifferences == 0 && self.TextDifferences == 0, self.Summary);
        C("compare: identical projects mark no file with a difference", self.Files.All(f => f.Status == FileStatus.Same));

        var (v, _, ex) = Variant(prog);
        int file = (int)ex["file"], mod = (int)ex["mod"], cmt = (int)ex["cmt"];
        var r = ProjectCompare.Compare(prog, v, "base", "variant");
        C("compare: the edited program file is marked different, the others are not", r.Files.Count(f => f.Status != FileStatus.Same) == 1 && r.Files.First(f => f.Number == file).Status == FileStatus.Different, r.Summary);
        var fd = r.Files.First(f => f.Number == file);
        var diffs = fd.Differences.ToList();
        C("compare: exactly four rung differences (modified, comment only, deleted, inserted)", diffs.Count == 4, string.Join(",", diffs.Select(d => d.Code + (d.LeftRung?.ToString() ?? "-") + "/" + (d.RightRung?.ToString() ?? "-"))));
        var dm = diffs.FirstOrDefault(d => d.Change == RungChange.Modified);
        C("compare: the XIC/XIO edit shows as m at the edited rung on the base side", dm is not null && dm.LeftRung == mod && dm.LeftText != dm.RightText, dm?.LeftRung + " " + dm?.LeftText + " | " + dm?.RightText);
        var dc = diffs.FirstOrDefault(d => d.Change == RungChange.CommentOnly);
        C("compare: a rung comment change shows as c with both comments", dc is not null && dc.RightComment == "COMPARE CHECK COMMENT" && dc.LeftComment is null && dc.LeftText == dc.RightText, dc?.LeftRung + " " + dc?.RightComment);
        var dd = diffs.FirstOrDefault(d => d.Change == RungChange.Deleted);
        C("compare: a removed rung shows as d with its text and no compare rung", dd is not null && dd.RightRung is null && dd.LeftText == (string)ex["delText"], dd?.LeftText);
        var di = diffs.FirstOrDefault(d => d.Change == RungChange.Inserted);
        C("compare: an added rung shows as i with its text and no base rung", di is not null && di.LeftRung is null && di.RightText == (string)ex["insText"], di?.RightText);
        C("compare: an inserted rung points at a real base rung to jump to (the one after the gap)", di is not null && di.LeftTarget >= 0 && di.LeftTarget < prog.FindFile(file)!.Rungs.Count, di?.LeftTarget.ToString());
        C("compare: rung codes are d, i, m, c", diffs.Select(d => d.Code).OrderBy(x => x).SequenceEqual(new[] { "c", "d", "i", "m" }));
        C("compare: unchanged rungs after an insert and a delete still line up as same (no cascade of false differences)",
            fd.Rungs.Count(x => x.Change == RungChange.Same) >= fd.LeftRungCount - 4, fd.Rungs.Count(x => x.Change == RungChange.Same) + " same of " + fd.LeftRungCount);
        string da = (string)ex["dataAddr"];
        var dfd = r.Data.FirstOrDefault(d => d.Key == (string)ex["dataKey"]);
        C("compare: one data table file differs, with one element difference at the edited address", r.DataFilesWithDifferences == 1 && dfd is not null && dfd.Elements.Count == 1 && dfd.Elements[0].Address == da, dfd?.Elements.FirstOrDefault()?.Address);
        C("compare: the data difference shows both word values", dfd is not null && dfd.Elements[0].Left != dfd.Elements[0].Right && dfd.Elements[0].Left.Length == 4, dfd?.Elements[0].Left + " | " + dfd?.Elements[0].Right);
        C("compare: an added symbol is listed for its address (none on the base side)", r.Symbols.Count == 1 && r.Symbols[0].Key.Equals((string)ex["symAddr"], StringComparison.OrdinalIgnoreCase) && r.Symbols[0].Left is null && r.Symbols[0].Right == "CMPCHK", string.Join(";", r.Symbols.Select(s => s.Key + "=" + s.Left + "|" + s.Right)));
        C("compare: a renamed program file is listed", r.FileNames.Count == 1 && r.FileNames[0].Right == "RENAMED CMP");
        C("compare: neither program was changed by comparing (SLC text identical before and after)", SlcFormat.Write(prog) == before);

        // Reverse: base and compare swap roles.
        var rv = ProjectCompare.Compare(v, prog);
        var codes = rv.Files.First(f => f.Number == file).Differences.Select(d => d.Code).OrderBy(x => x).ToArray();
        C("compare: swapping the projects swaps d and i, keeps m and c", codes.SequenceEqual(new[] { "c", "d", "i", "m" }) && rv.Files.First(f => f.Number == file).Differences.First(d => d.Change == RungChange.Deleted).LeftText == (string)ex["insText"]);

        // Files in one project only.
        var small = prog.Clone();
        var gone = small.Files.First(f => f.Number != file && f.Rungs.Count > 0);
        small.Files.Remove(gone);
        var ro = ProjectCompare.Compare(prog, small);
        C("compare: a program file that is only in the base project is flagged base only", ro.Files.First(f => f.Number == gone.Number).Status == FileStatus.LeftOnly && ro.Files.First(f => f.Number == gone.Number).Rungs.All(x => x.Change == RungChange.Deleted));
        var ro2 = ProjectCompare.Compare(small, prog);
        C("compare: a program file that is only in the compare project is flagged compare only", ro2.Files.First(f => f.Number == gone.Number).Status == FileStatus.RightOnly);
        var smallData = prog.Clone();
        var removed = smallData.Data.Keys.Last(); smallData.Data.Remove(removed);
        var rd = ProjectCompare.Compare(prog, smallData);
        C("compare: a data file in the base project only is 'base project only' (RSLogix wording, help 204000)", rd.Data.First(d => d.Key == removed).Status == DataStatus.LeftOnly && rd.Data.First(d => d.Key == removed).Label.Contains("base project only"));
        var grown = prog.Clone();
        var gf = grown.Data.Values.First(d => d.TypeName == "N"); gf.Words.AddRange(new[] { 1, 2 });
        var rg = ProjectCompare.Compare(prog, grown);
        C("compare: a data file of a different size is a size mismatch with the extra elements listed", rg.Data.First(d => d.Key == gf.Key).Status == DataStatus.SizeMismatch && rg.Data.First(d => d.Key == gf.Key).Elements.Count == 2);

        // Timer preset is a data difference, not a rung difference (our design, stated in the header).
        var tp = prog.Clone();
        var tdf = tp.Data.Values.FirstOrDefault(d => d.TypeName == "T" && d.ElementCount > 0);
        if (tdf is not null)
        {
            tdf.Words[1] = (tdf.Words[1] + 1) & 0xFFFF;
            var rt = ProjectCompare.Compare(prog, tp);
            C("compare: a timer preset change is a T data difference and leaves every rung 'same' (our design)", rt.RungDifferences == 0 && rt.Data.First(d => d.Key == tdf.Key).Elements.Count == 1);
        }

        // Report text.
        var rep = ProjectCompare.Report(r);
        C("compare: the report names the deleted rung text, the data address, the symbol and says nothing was changed",
            rep.Contains((string)ex["delText"], StringComparison.Ordinal) && rep.Contains(da, StringComparison.Ordinal) && rep.Contains("CMPCHK", StringComparison.Ordinal) && rep.Contains("nothing was changed", StringComparison.Ordinal));
        C("compare: report and tree text contain no em dash", !rep.Contains('\u2014'));

        // Sources.
        var s5l = Path.Combine(tmp, "base.s5l"); var s5lv = Path.Combine(tmp, "variant.s5l");
        var lpBase = LogicProject.FromProgram(prog.Clone(), "base"); lpBase.Save(prog.Clone(), s5l, "verify");
        var lpVar = LogicProject.FromProgram(v.Clone(), "variant"); lpVar.Save(v.Clone(), s5lv, "verify");
        string sb = Sha(s5l), sv = Sha(s5lv);
        var (pa, ka) = CompareSources.Open(s5l); var (pb, kb) = CompareSources.Open(s5lv);
        var rs = ProjectCompare.Compare(pa, pb);
        C("compare sources: two saved .s5l projects compare the same as the in-memory programs", ka == "project" && kb == "project" && rs.RungDifferences == 4 && rs.DataFilesWithDifferences == 1 && rs.Symbols.Count == 1, rs.Summary);
        C("compare sources: reading two .s5l files left both byte for byte unchanged", Sha(s5l) == sb && Sha(s5lv) == sv);
        C("compare sources: a missing path and a folder that is not an upload set and an unknown extension are refused with a reason",
            Throws(() => CompareSources.Open(Path.Combine(tmp, "nope.s5l"))) && Throws(() => CompareSources.Open(tmp)) && Throws(() => { File.WriteAllText(Path.Combine(tmp, "x.txt"), "x"); CompareSources.Open(Path.Combine(tmp, "x.txt")); }));

        if (uploadFolder is not null && Directory.Exists(uploadFolder))
        {
            var before2 = Directory.EnumerateFiles(uploadFolder, "*", SearchOption.AllDirectories).OrderBy(x => x).ToDictionary(x => x, Sha);
            var (up, uk) = CompareSources.Open(uploadFolder);
            var ru = ProjectCompare.Compare(pa, up, "station A project", "upload");
            C("compare vs upload: a read-only upload folder loads and compares (kind upload, binary upload program)", uk == "upload" && up.SourceKind == ProgramSourceKind.BinaryUpload, ru.Summary);
            C("compare vs upload: data tables are compared (an upload carries data values)", ru.DataNotCompared is null && ru.Data.Count > 0);
            var after2 = Directory.EnumerateFiles(uploadFolder, "*", SearchOption.AllDirectories).OrderBy(x => x).ToDictionary(x => x, Sha);
            C("compare vs upload: the upload folder is unchanged (every file sha256 equal)", before2.Count == after2.Count && before2.All(kv => after2.TryGetValue(kv.Key, out var h) && h == kv.Value), before2.Count + " files");
            var ru2 = ProjectCompare.Compare(up, up);
            C("compare vs upload: an upload against itself is identical", ru2.Identical);
        }
        else Info("- SKIP: compare vs upload (no --compare-upload folder given)");

        if (rssPath is not null && File.Exists(rssPath))
        {
            string h0 = Sha(rssPath);
            var (rp, rk) = CompareSources.Open(rssPath);
            var rr = ProjectCompare.Compare(pa, rp, "station A project", "RSS");
            C("compare vs .RSS: a read-only .RSS opens as a compare side (kind rss)", rk == "rss" && rp.SourceKind == ProgramSourceKind.Rss, rr.Summary);
            C("compare vs .RSS: data tables are reported 'not compared' (an .RSS has no data values), not as differences", rr.DataNotCompared is not null && rr.Data.Count == 0 && rr.DataNotCompared.Contains(".RSS"));
            C("compare vs .RSS: ladder files are compared (files and rungs differ between station A and a different station)", rr.FilesWithDifferences > 0 && rr.RungDifferences > 0);
            var rr2 = ProjectCompare.Compare(rp, rp);
            C("compare vs .RSS: an .RSS against itself is identical", rr2.Identical && rr2.DataNotCompared is not null);
            C("compare vs .RSS: the .RSS sha256 is unchanged", Sha(rssPath) == h0);
        }
        else Info("- SKIP: compare vs .RSS (no --compare-rss file given)");

        // Source rules.
        var root = AppContext.BaseDirectory;
        string Src(string name) { var d = new DirectoryInfo(root); for (int i = 0; i < 12 && d is not null; i++, d = d.Parent) { var p = Path.Combine(d.FullName, "src", name); if (File.Exists(p)) return File.ReadAllText(p); } return ""; }
        var core = Src("Studio500.Ladder/ProjectCompare.cs");
        C("compare: the compare core never writes a file (no File.Write, Save or Delete in ProjectCompare.cs)", core.Length > 0 && !core.Contains("File.Write") && !core.Contains(".Save(") && !core.Contains("File.Delete") && !core.Contains("File.Copy"));
        var menu = Src("Studio500.Desktop/MainWindow.cs");
        C("compare: Tools has a Compare... item", menu.Contains("CompareMenuItem()", StringComparison.Ordinal) && Src("Studio500.Desktop/MainWindow.Compare.cs").Contains("\"_Compare...\"", StringComparison.Ordinal));
        C("compare: source marks what is not cited as our design", core.Contains("our design, unverified", StringComparison.Ordinal) && core.Contains("199331", StringComparison.Ordinal));
    }

    static bool Throws(Action a) { try { a(); return false; } catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or ArgumentException) { return true; } }

    // ---------------------------------------------------------------- Goto

    static void GotoChecks(Ck C, LadderProgram p)
    {
        var f = p.Files.First(x => x.Rungs.Count >= 8);
        int cur = f.Number;
        var ok = GotoResolver.Resolve(p, f.Number + ":3", GotoMode.Auto, 99);
        C("goto: 'file:rung' goes to that file and rung", ok.Kind == GotoKind.Rung && ok.File == f.Number && ok.Rung == 3 && ok.Mode == GotoMode.Rung, ok.Message);
        C("goto: 'LAD file:rung' and 'file rung' and 'file.rung' mean the same", new[] { "LAD " + f.Number + ":3", f.Number + " 3", f.Number + ".3", "lad" + f.Number + ":3" }.All(t => { var r = GotoResolver.Resolve(p, t, GotoMode.Auto, 99); return r.Kind == GotoKind.Rung && r.File == f.Number && r.Rung == 3; }));
        var bare = GotoResolver.Resolve(p, "5", GotoMode.Auto, cur);
        C("goto: a bare number is a rung of the open file", bare.Kind == GotoKind.Rung && bare.File == cur && bare.Rung == 5, bare.Message);
        var last = f.Rungs.Count - 1;
        C("goto: the last rung resolves and one past it is refused with the valid range", GotoResolver.Resolve(p, f.Number + ":" + last, GotoMode.Rung, cur).Ok
            && GotoResolver.Resolve(p, f.Number + ":" + (last + 1), GotoMode.Rung, cur) is { Kind: GotoKind.Error } e1 && e1.Message.Contains("0 to " + last, StringComparison.Ordinal));
        var nofile = GotoResolver.Resolve(p, "98:0", GotoMode.Rung, cur);
        C("goto: a program file that is not in the project is refused and the real file numbers are listed", nofile.Kind == GotoKind.Error && nofile.Message.Contains("98") && p.Files.All(x => nofile.Message.Contains(x.Number.ToString())), nofile.Message);
        C("goto: empty text and nonsense are refused with a hint, never a guess", GotoResolver.Resolve(p, "", GotoMode.Auto, cur).Kind == GotoKind.Error
            && GotoResolver.Resolve(p, "zzz!", GotoMode.Auto, cur).Kind == GotoKind.Error && GotoResolver.Resolve(p, "-1", GotoMode.Rung, cur).Kind == GotoKind.Error);

        // Address: one with at least two exact uses.
        string? multi = null; XrefResult? xr = null;
        foreach (var file in p.Files)
            foreach (var rung in file.Rungs)
                foreach (var (ins, _) in ProgramVerifier.Walk(rung.Elements))
                    foreach (var op in ins.Operands.Where(o => o.IsAddress && !o.IsIndirect))
                    {
                        var t = op.Text();
                        if (multi is not null) continue;
                        var x = CrossReference.Find(p, t);
                        if (x.Error is null && x.Exact.Count >= 2) { multi = t; xr = x; }
                    }
        C("goto: the station A program has an address with at least two uses (test input)", multi is not null);
        if (multi is not null && xr is not null)
        {
            var a0 = GotoResolver.Resolve(p, multi, GotoMode.Auto, cur, 0);
            var a1 = GotoResolver.Resolve(p, multi, GotoMode.Auto, cur, 1);
            C("goto: an address used in the ladder is guessed as 'Address in ladder'", GotoResolver.Guess(p, multi) == GotoMode.Address && a0.Kind == GotoKind.Address, a0.Message);
            C("goto: the first use is the first cross reference hit, and going again steps to the next use", a0.File == xr.Exact[0].File && a0.Rung == xr.Exact[0].Rung && a1.File == xr.Exact[1].File && a1.Rung == xr.Exact[1].Rung && a0.Uses == xr.Exact.Count);
            C("goto: stepping past the last use wraps to the first", GotoResolver.Resolve(p, multi, GotoMode.Address, cur, xr.Exact.Count).Rung == xr.Exact[0].Rung);
            C("goto: lowercase address typing resolves the same", GotoResolver.Resolve(p, multi.ToLowerInvariant(), GotoMode.Address, cur).Rung == a0.Rung);
            var sp = p.Clone(); sp.Docs.Symbols[multi] = "GOTOSYM";   // the station A sample has no .EAS, so give an address in the program a symbol
            var bs = GotoResolver.Resolve(sp, "gotosym", GotoMode.Auto, cur);
            C("goto: a symbol resolves to its address (case-insensitive, one match only)", bs.Kind == GotoKind.Address && bs.Address!.Equals(multi, StringComparison.OrdinalIgnoreCase) && bs.Symbol == "GOTOSYM", bs.Message);
            sp.Docs.Symbols[multi == "B3:0/1" ? "B3:0/2" : "B3:0/1"] = "GOTOSYM";
            C("goto: a symbol on two addresses is refused (no guessing which one)", GotoResolver.Resolve(sp, "GOTOSYM", GotoMode.Auto, cur).Kind == GotoKind.Error);
        }
        var df = p.Data.Values.First(d => d.TypeName == "N" && d.ElementCount >= 4);
        var dt = GotoResolver.Resolve(p, df.Key + ":3", GotoMode.DataFile, cur);
        C("goto: a data file element resolves to its data file and a cell address built from the typed text", dt.Kind == GotoKind.DataElement && dt.DataKey == df.Key && dt.CellCandidates is { Count: > 0 } && dt.CellCandidates[0] == df.Key + ":3", dt.Message);
        var dfile = GotoResolver.Resolve(p, df.Key, GotoMode.Auto, cur);
        C("goto: a bare data file (N7) opens the file", dfile.Kind == GotoKind.DataElement && dfile.DataKey == df.Key && dfile.CellCandidates is { Count: 0 }, dfile.Message);
        var far = GotoResolver.Resolve(p, df.Key + ":" + df.ElementCount, GotoMode.DataFile, cur);
        C("goto: an element past the end of the file is refused with the valid range", far.Kind == GotoKind.Error && far.Message.Contains("0 to " + (df.ElementCount - 1)), far.Message);
        var nodf = GotoResolver.Resolve(p, "N99:0", GotoMode.DataFile, cur);
        C("goto: a data file that is not in the project is refused and the files in the project are listed (no invented file)", nodf.Kind == GotoKind.Error && nodf.Message.Contains("N99") && !p.Data.ContainsKey("N99"), nodf.Message);
        var bit = GotoResolver.Resolve(p, "B3:0/5", GotoMode.DataFile, cur);
        C("goto: a bit address goes to its element's data file", !p.Data.ContainsKey("B3") || (bit.Ok && bit.DataKey == "B3"), bit.Message);
        // An address with no ladder use is guessed as a data table element.
        string? unused = null;
        foreach (var d in p.Data.Values.Where(d => d.TypeName == "N" && d.ElementCount > 0))
            for (int e = 0; e < d.ElementCount && unused is null; e++) { var a = d.Key + ":" + e; if (CrossReference.Find(p, a).Exact.Count == 0) unused = a; }
        if (unused is not null)
        {
            C("goto: an address that is not in any rung is guessed as 'Data table element'", GotoResolver.Guess(p, unused) == GotoMode.DataFile && GotoResolver.Resolve(p, unused, GotoMode.Auto, cur).Kind == GotoKind.DataElement, unused);
            var wrong = GotoResolver.Resolve(p, unused, GotoMode.Address, cur);
            C("goto: forcing 'Address in ladder' on an unused address says so and offers the data table", wrong.Kind == GotoKind.Error && wrong.Message.Contains("not used", StringComparison.Ordinal), wrong.Message);
        }
        var src = new Func<string, string>(name => { var d = new DirectoryInfo(AppContext.BaseDirectory); for (int i = 0; i < 12 && d is not null; i++, d = d.Parent) { var q = Path.Combine(d.FullName, "src", name); if (File.Exists(q)) return File.ReadAllText(q); } return ""; });
        var g = src("Studio500.Desktop/MainWindow.Goto.cs");
        C("goto: Search > Goto is Ctrl+G", g.Contains("Key.G, KeyModifiers.Control", StringComparison.Ordinal) && src("Studio500.Desktop/MainWindow.FindReplace.cs").Contains("search.Items.Add(GotoMenuItem());", StringComparison.Ordinal));
        var gr = src("Studio500.Ladder/GotoResolver.cs");
        C("goto: source cites help 199716 and marks the rest as our design", gr.Contains("199716") && gr.Contains("our design, unverified"));
    }

    // ---------------------------------------------------------------- Recovery

    static void RecoveryChecks(Ck C, Action<string> Info, string slc, string? rssPath, string tmp)
    {
        AutoRecovery.RootOverride = Path.Combine(tmp, "recovery-root");
        var projDir = Path.Combine(tmp, "Projects", "Mach", "Logic");
        Directory.CreateDirectory(projDir);
        var proj = Path.Combine(projDir, "AUTO.s5l");
        var imp = LadderDocument.ImportSlc(slc, "verify");
        imp.SaveProject(proj, "verify", new DateTime(2026, 12, 4, 20, 0, 0));
        var doc = LadderDocument.OpenProject(proj);
        string shaProj = Sha(proj);
        C("recovery: a clean document (not dirty) has nothing to recover and Find offers nothing", !doc.Dirty && AutoRecovery.Find(proj, out _) is null);

        var f = doc.Program.Files.First(x => x.Rungs.Count > 2);
        doc.Edit("recovery check edit", pr => LadderDocument.SetComment(pr, f.Number, 1, "RECOVERY CHECK EDIT"));
        var t0 = DateTime.Now;
        var side = AutoRecovery.Write(doc, "verify", out var why, t0);
        C("recovery: Write on a dirty saved project makes the recovery file", side is not null && File.Exists(side) && why is null, why);
        var slot = AutoRecovery.SlotDir(proj);
        C("recovery: the recovery files sit under the local recovery root, in a slot folder, and are only recovery.s5l and recovery.json",
            side!.StartsWith(Path.GetFullPath(AutoRecovery.Root())) && Directory.GetFileSystemEntries(slot).Select(Path.GetFileName).OrderBy(x => x).SequenceEqual(new[] { "recovery.json", "recovery.s5l" }),
            string.Join(",", Directory.GetFileSystemEntries(slot).Select(Path.GetFileName)));
        C("recovery: the project file itself was not written by the auto-save (sha256 unchanged, no backups folder made)", Sha(proj) == shaProj && !Directory.Exists(Path.Combine(projDir, "backups")));
        C("recovery: writing the recovery file did not change the live document (still dirty, edit still there, undo available)", doc.Dirty && f.Rungs[1].Comment == "RECOVERY CHECK EDIT" && doc.CanUndo);
        var (_, recProg) = LogicProject.Open(side);
        C("recovery: the recovery file opens as a project and holds the unsaved edit", recProg.FindFile(f.Number)!.Rungs[1].Comment == "RECOVERY CHECK EDIT");
        var w2 = AutoRecovery.Write(doc, "verify", out _, t0.AddMinutes(5));
        C("recovery: a second auto-save replaces the first (still two files, no backups folder inside the slot)", w2 == side && Directory.GetFileSystemEntries(slot).Length == 2);

        // Offer logic.
        var offer = AutoRecovery.Find(proj, out var stale);
        C("recovery: a recovery file newer than the project file, made from it, is offered on the next open", offer is not null && offer.ProjectPath == Path.GetFullPath(proj) && stale is null, stale);
        var rec = LadderDocument.OpenRecovered(offer!);
        C("recovery: opening the recovered document gives a dirty document for the original path with the edit", rec.Dirty && rec.CurrentPath == Path.GetFullPath(proj) && rec.Program.FindFile(f.Number)!.Rungs[1].Comment == "RECOVERY CHECK EDIT");
        C("recovery: opening it wrote nothing: project sha256 unchanged and the recovery file still there", Sha(proj) == shaProj && File.Exists(side));
        C("recovery: Save from the recovered document may not target the recovery file", Throws(() => rec.SaveProject(side, "verify")));
        var bak = rec.SaveProject(null, "verify", DateTime.Now.AddSeconds(2));
        C("recovery: Save writes the original path, backs the old file up first, and ends the recovery file", bak is not null && File.Exists(bak) && Sha(bak) == shaProj && Sha(proj) != shaProj && !Directory.Exists(slot) && AutoRecovery.Find(proj, out _) is null);
        var reopened = LadderDocument.OpenProject(proj);
        C("recovery: the saved project has the recovered edit", reopened.Program.FindFile(f.Number)!.Rungs[1].Comment == "RECOVERY CHECK EDIT");

        // Stale: project replaced after the recovery file was made.
        var doc2 = LadderDocument.OpenProject(proj);
        doc2.Edit("e2", pr => LadderDocument.SetComment(pr, f.Number, 0, "SECOND EDIT"));
        AutoRecovery.Write(doc2, "verify", out _);
        File.SetLastWriteTimeUtc(proj, DateTime.UtcNow.AddMinutes(10));
        var st = AutoRecovery.Find(proj, out var why2);
        C("recovery: a project file that changed after the recovery file was made is not offered (stale), with the reason", st is null && why2 is not null && why2.Contains("changed"), why2);
        AutoRecovery.Discard(proj);
        C("recovery: Discard deletes the slot", !Directory.Exists(AutoRecovery.SlotDir(proj)));

        // Refusals.
        var od = Path.Combine(tmp, "OneDrive - Bartlow", "Mach", "X.s5l");
        Directory.CreateDirectory(Path.GetDirectoryName(od)!);
        var odDoc = LadderDocument.ImportSlc(slc, "verify");
        odDoc.SaveProject(Path.Combine(tmp, "tmp-od.s5l"), "verify");
        ScratchCopy.Copy(Path.Combine(tmp, "tmp-od.s5l"), od);
        var docOd = LadderDocument.OpenProject(od);
        docOd.Edit("e", pr => LadderDocument.SetComment(pr, f.Number, 0, "X"));
        var odSide = AutoRecovery.Write(docOd, "verify", out var odWhy);
        C("recovery: a project under a OneDrive folder is refused and nothing is written", odSide is null && odWhy is not null && odWhy.Contains("OneDrive") && !Directory.Exists(AutoRecovery.SlotDir(od)), odWhy);
        var saveRoot = AutoRecovery.RootOverride;
        AutoRecovery.RootOverride = Path.Combine(tmp, "OneDrive", "rec");
        var odRoot = AutoRecovery.Write(doc2, "verify", out var odRootWhy);
        C("recovery: a recovery folder under OneDrive is refused and not created", odRoot is null && odRootWhy is not null && odRootWhy.Contains("OneDrive") && !Directory.Exists(AutoRecovery.RootOverride), odRootWhy);
        AutoRecovery.RootOverride = saveRoot;
        var orig = Path.Combine(tmp, "original", "O.s5l");
        C("recovery: a project in an original/ folder is refused", AutoRecovery.RefuseTarget(orig) is { } r1 && r1.Contains("original"));
        C("recovery: .RSS, .SLC and other file types are refused as targets (only .s5l is auto-saved)", AutoRecovery.RefuseTarget(Path.Combine(tmp, "a.RSS")) is not null && AutoRecovery.RefuseTarget(Path.Combine(tmp, "a.SLC")) is not null && AutoRecovery.RefuseTarget(Path.Combine(tmp, "a.txt")) is not null);
        var unsaved = LadderDocument.ImportSlc(slc, "verify");
        unsaved.Edit("e", pr => LadderDocument.SetComment(pr, f.Number, 0, "Y"));
        C("recovery: an imported .SLC with no project path yet is not auto-saved, and the reason says use Save As", AutoRecovery.Write(unsaved, "verify", out var uw) is null && uw!.Contains("Save As"), uw);
        if (rssPath is not null && File.Exists(rssPath))
        {
            string hr = Sha(rssPath);
            var rdoc = LadderDocument.OpenRss(rssPath);
            C("recovery: a read-only .RSS document is never auto-saved and the .RSS sha256 is unchanged", AutoRecovery.Write(rdoc, "verify", out var rw) is null && rw!.Contains("read-only") && Sha(rssPath) == hr, rw);
        }
        else Info("- SKIP: .RSS recovery refusal (no --compare-rss file given)");
        var slcCopy = Path.Combine(tmp, "orig.SLC"); ScratchCopy.Copy(slc, slcCopy);
        string hs = Sha(slcCopy);
        C("recovery: no recovery file is ever written for an .SLC source (sha256 of the SLC unchanged, no sidecar)", Sha(slcCopy) == hs && !Directory.Exists(AutoRecovery.SlotDir(slcCopy)));

        // Settings.
        var (on0, sec0) = AutoRecovery.Settings();
        C("recovery: default is on, every 5 minutes", on0 && (sec0 == 300 || Environment.GetEnvironmentVariable("STUDIO500_AUTOSAVE_SECONDS") is not null), on0 + " " + sec0);
        Directory.CreateDirectory(Path.GetDirectoryName(AutoRecovery.SettingsPath())!);
        File.WriteAllText(AutoRecovery.SettingsPath(), "{\"enabled\":false,\"minutes\":2}");
        var (on1, sec1) = AutoRecovery.Settings();
        File.WriteAllText(AutoRecovery.SettingsPath(), "{\"enabled\":true,\"minutes\":0}");
        var (on2, sec2) = AutoRecovery.Settings();
        File.WriteAllText(AutoRecovery.SettingsPath(), "{\"enabled\":true,\"minutes\":3}");
        var (on3, sec3) = AutoRecovery.Settings();
        C("recovery: settings file can turn it off, 0 minutes is not valid (RSLogix help 215081), and minutes are honored",
            (Environment.GetEnvironmentVariable("STUDIO500_AUTOSAVE_SECONDS") is not null) || (!on1 && sec1 == 120 && on2 && sec2 == 300 && on3 && sec3 == 180), $"{on1}/{sec1} {on2}/{sec2} {on3}/{sec3}");

        // Source rules.
        var d = new DirectoryInfo(AppContext.BaseDirectory); string core = "", win = "";
        for (int i = 0; i < 12 && d is not null; i++, d = d.Parent)
        {
            var p1 = Path.Combine(d.FullName, "src", "Studio500.Ladder", "AutoRecovery.cs");
            if (File.Exists(p1)) { core = File.ReadAllText(p1); win = File.ReadAllText(Path.Combine(d.FullName, "src", "Studio500.Desktop", "MainWindow.Recovery.cs")); break; }
        }
        C("recovery: the core refuses OneDrive and original/ and checks the target is inside the recovery root and is .s5l", core.Contains("OneDrive") && core.Contains("IsOriginalFolder") && core.Contains("StartsWith(rootFull") && core.Contains("IsProjectPath(side)"));
        C("recovery: the window runs it from a timer and prompts in OpenPath", win.Contains("DispatcherTimer") && win.Contains("RecoveryGate") && win.Contains("RecoveryPromptWindow"));
        C("recovery: source cites help 199559 and 215081 and marks what is our design", core.Contains("199559") && core.Contains("215081") && core.Contains("our design, unverified"));
    }
}
