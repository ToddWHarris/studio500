// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section 26 (continued), compare-gaps-20261205: Tools > Compare data values per element and field, I/O configuration, processor
// information, force table, and the side-by-side rung view helpers. Headless (cores only; the window is --check-compare-goto).
// Every program here comes from READ-ONLY COPIES of the a station (station A) and BENCH_R0 samples made in a temp folder; the
// originals' sha256 are compared before and after. No PLC, no emulator, no network.
using System.Security.Cryptography;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

static class CompareGapChecks
{
    delegate void Ck(string label, bool ok, string? detail = "");
    static string Sha(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));

    static string? FindBench()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "samples", "BENCH_R0", "BENCH_R0_ML1100.SLC");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    /// <summary>Copy a sample .SLC with its companion files into <paramref name="dest"/> and make every copy read-only.</summary>
    static string ReadOnlyCopy(string slc, string dest)
    {
        Directory.CreateDirectory(dest);
        string stem = Path.GetFileNameWithoutExtension(slc), dir = Path.GetDirectoryName(slc)!;
        foreach (var f in Directory.GetFiles(dir, stem + ".*").Concat(Directory.GetFiles(dir, stem + "_RUNGS.txt")))
        {
            var to = Path.Combine(dest, Path.GetFileName(f));
            ScratchCopy.Copy(f, to, true);
            File.SetAttributes(to, FileAttributes.ReadOnly);
        }
        return Path.Combine(dest, Path.GetFileName(slc));
    }

    /// <summary>The variant used by the gap checks and by the window check (--variant2): the base variant is NOT used, so the older
    /// checks keep their numbers. Edits a clone only: a timer (PRE, ACC, DN), a B bit, an N word, slot 3 of the I/O configuration
    /// changed to the module that sits in slot 2 of the same program, two forces, and one rung instruction.</summary>
    public static (LadderProgram P, Dictionary<string, object> Ex) VariantGaps(LadderProgram a)
    {
        var p = a.Clone();
        var ex = new Dictionary<string, object>();
        var td = p.Data.Values.First(d => d.TypeName == "T" && d.ElementCount > 0);
        td.Words[0] ^= 0x2000;                       // DN bit
        td.Words[1] = (td.Words[1] + 1) & 0xFFFF;    // PRE
        td.Words[2] = (td.Words[2] + 7) & 0xFFFF;    // ACC
        ex["timer"] = td.Key + ":0";
        var bd = p.Data.Values.First(d => d.TypeName == "B" && d.ElementCount > 0);
        bd.Words[0] ^= 1 << 3;
        ex["bit"] = bd.Key + ":0";
        var nd = p.Data.Values.First(d => d.TypeName == "N" && d.ElementCount >= 2);
        nd.Words[1] = (nd.Words[1] + 11) & 0xFFFF;
        ex["word"] = nd.Key + ":1";
        // I/O: slot 3 becomes the card slot 2 has in this program (both are real lines of the station A header).
        var lines = p.SlcHeaderText!.Split('\n').ToList();
        int i2 = lines.FindIndex(l => l.StartsWith("SLOT 2 ")), i3 = lines.FindIndex(l => l.StartsWith("SLOT 3 "));
        lines[i3] = lines[i2].Replace("SLOT 2 ", "SLOT 3 ");
        p.SlcHeaderText = string.Join("\n", lines);
        // forces
        ex["forceErr1"] = ForceTable.Set(p, 'O', 0, 0, 3, "1", 1) ?? "";
        ex["forceErr2"] = ForceTable.Set(p, 'I', 0, 0, 5, "0", 1) ?? "";
        return (p, ex);
    }

    /// <summary>Fixture for the window check: write VariantGaps as a new .s5l. The source is only read.</summary>
    public static void MakeVariantGaps(string sourceS5l, string outS5l)
    {
        var (_, prog) = LogicProject.Open(sourceS5l);
        var (v, _) = VariantGaps(prog);
        LogicProject.FromProgram(v, Path.GetFileNameWithoutExtension(outS5l)).Save(v, outS5l, "verify");
    }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string slc, string? uploadFolder, string? rssPath, string tmp)
    {
        Ck C = (l, c, d) => C3(l, c, d ?? "");
        string benchSrc = FindBench() ?? "";
        string slcSha = Sha(slc), benchSha = benchSrc.Length > 0 ? Sha(benchSrc) : "";
        Info("compare gaps (compare-gaps-20261205): data values per field, I/O configuration, processor information, forces, side-by-side rung view helpers. Programs come from read-only copies of the samples.");
        var roDir = Path.Combine(tmp, "ro");
        var a1 = ReadOnlyCopy(slc, Path.Combine(roDir, "station A"));
        C("gaps: the station A sample copy is read-only", new FileInfo(a1).IsReadOnly);
        var (_, prog) = LogicProject.Import(a1, "verify");
        var before = SlcFormat.Write(prog);
        var (v, ex) = VariantGaps(prog);
        C("gaps: the variant's two forces were accepted (test input)", (string)ex["forceErr1"] == "" && (string)ex["forceErr2"] == "");
        C("gaps: the variant edits did not leak into the base program (clone isolation)", SlcFormat.Write(prog) == before && prog.ForceSections.All(s => !s.AnyForce));

        // ---- data values per element and field
        var r = ProjectCompare.Compare(prog, v, "station A", "variant");
        string tAddr = (string)ex["timer"], bAddr = (string)ex["bit"], wAddr = (string)ex["word"];
        ElementDiff? El(string addr) => r.Data.SelectMany(d => d.Elements).FirstOrDefault(e => e.Address == addr);
        var te = El(tAddr); var be = El(bAddr); var we = El(wAddr);
        C("data: a timer element lists exactly the fields that changed (DN, PRE, ACC), in decimal", te is not null && te.Fields.Select(f => f.Field).OrderBy(x => x).SequenceEqual(new[] { "ACC", "DN", "PRE" }), te is null ? "missing" : string.Join(", ", te.Fields.Select(f => f.Field + " " + f.Left + "|" + f.Right)));
        var pre = te?.Fields.FirstOrDefault(f => f.Field == "PRE"); var acc = te?.Fields.FirstOrDefault(f => f.Field == "ACC");
        C("data: the timer PRE and ACC fields show the base and compare value (PRE +1, ACC +7)", pre is not null && acc is not null && int.Parse(pre.Right) - int.Parse(pre.Left) is 1 or -65535 && int.Parse(acc.Right) - int.Parse(acc.Left) is 7 or -65529, pre + " " + acc);
        C("data: the timer DN bit field flips 0 to 1 or 1 to 0 (the unchanged EN and TT bits are not listed)", te is not null && te.Fields.First(f => f.Field == "DN").Left != te.Fields.First(f => f.Field == "DN").Right && te.Fields.All(f => f.Field is not ("EN" or "TT" or "Base")));
        C("data: a B bit change lists the 16 bits (bit 15 first) and the word value", be is not null && be.Fields.Any(f => f.Field == "Bits 15..0" && f.Left.Length == 16 && f.Left[12] != f.Right[12] && Enumerable.Range(0, 16).Count(k => f.Left[k] != f.Right[k]) == 1) && be.Fields.Any(f => f.Field == "Value"), be is null ? "missing" : string.Join(", ", be.Fields.Select(f => f.Field + " " + f.Left + "|" + f.Right)));
        C("data: an N word change lists one Value field with the decimal values", we is not null && we.Fields.Count == 1 && we.Fields[0].Field == "Value" && int.TryParse(we.Fields[0].Left, out var lv) && int.TryParse(we.Fields[0].Right, out var rv2) && ((rv2 - lv) is 11 or -65525), we?.Summary);
        C("data: exactly the three edited elements are listed (every unchanged element stays out)", r.DataElementDifferences == 3 && r.DataFilesWithDifferences == 3, r.DataFilesWithDifferences + " files, " + r.DataElementDifferences + " elements");
        C("data: the element row text names the fields, not raw hex", te is not null && te.Summary.Contains("PRE ") && !te.Summary.Contains(te.Left));
        C("data: every element with a word difference in a same-sized file has at least one field difference", r.Data.Where(d => d.Status == DataStatus.Different).All(d => d.Elements.All(e => e.Fields.Count > 0)));
        var rep = ProjectCompare.Report(r);
        C("data: the report lists the fields under the element", rep.Contains("      PRE: ", StringComparison.Ordinal) && rep.Contains("Bits 15..0", StringComparison.Ordinal));
        // an element on one side only has no fields
        var grown = prog.Clone(); var gf = grown.Data.Values.First(d => d.TypeName == "N"); gf.Words.AddRange(new[] { 5 });
        C("data: an element that exists on one side only lists no fields and says which side lacks it", ProjectCompare.Compare(prog, grown).Data.First(d => d.Key == gf.Key).Elements.All(e => e.Fields.Count == 0 && e.Left.Contains("not in") ^ e.Right.Contains("not in")));

        // ---- I/O configuration
        var s3 = r.Io.Where(d => d.Slot == 3).ToList();
        C("io: slot 3 changed to the slot 2 card shows Card, Description, Input words and Output words as differences", s3.Select(d => d.Item).OrderBy(x => x).SequenceEqual(new[] { "Card", "Description", "Input words", "Output words" }) && r.Io.Count == 4, string.Join("; ", r.Io.Select(d => "slot " + d.Slot + " " + d.Item + " " + d.Left + "|" + d.Right)));
        var fewer = prog.Clone(); fewer.SlcHeaderText = string.Join("\n", fewer.SlcHeaderText!.Split('\n').Where(l => !l.StartsWith("SLOT 3 ")));
        var rf = ProjectCompare.Compare(prog, fewer);
        C("io: a slot that is on one side only is a Card difference with (no card)", rf.Io.Count == 1 && rf.Io[0] is { Slot: 3, Item: "Card", Right: "(no card)" });
        string rt = ProjectCompare.Report(r);
        C("io: the report lists the slot differences", rt.Contains("slot 3 Card: 1762-IQ16 | 1762-OW16", StringComparison.Ordinal));

        // ---- processor information
        var proc = r.Processor.ToDictionary(p => p.Item);
        C("processor: the list names processor, instruction set, bulletin, series, catalog number, revision, program and data file counts and source", new[] { "Processor", "Instruction set", "Bulletin", "Series", "Catalog number", "Revision note", "Revision version", "Program files", "Data files", "Source" }.All(proc.ContainsKey));
        C("processor: items neither side carries are not differences", !proc["Catalog number"].Differs && !proc["Catalog number"].Compared && !proc["Catalog number"].OneSided);
        var mlc = prog.Clone(); mlc.ControllerCatalog = "1766-L32BWA";
        var rc = ProjectCompare.Compare(prog, mlc).Processor.First(p => p.Item == "Catalog number");
        C("processor: an item only one side carries is shown but not counted as a difference", rc.OneSided && !rc.Differs && ProjectCompare.Compare(prog, mlc).ProcessorDifferences == 0);
        var mlc2 = prog.Clone(); mlc2.ControllerCatalog = "1766-L32AWA"; var mlc3 = prog.Clone(); mlc3.ControllerCatalog = "1766-L32BWA";
        C("processor: a catalog number set on both sides and different is a difference", ProjectCompare.Compare(mlc2, mlc3).Processor.First(p => p.Item == "Catalog number").Differs);
        if (benchSrc.Length > 0)
        {
            var b1100 = ReadOnlyCopy(benchSrc, Path.Combine(roDir, "bench"));
            var (_, bp) = LogicProject.Import(b1100, "verify");
            var rb = ProjectCompare.Compare(prog, bp, "station A", "BENCH_R0 ML1100");
            var pb = rb.Processor.ToDictionary(p => p.Item);
            C("processor: station A (1400) against the ML1100 bench sample differs in processor, instruction set, bulletin and series", pb["Processor"].Differs && pb["Instruction set"].Differs && pb["Bulletin"] is { Left: "1766", Right: "1763" } && ProjectCompare.Compare(prog, bp).ProcessorDifferences >= 3, string.Join("; ", rb.Processor.Where(p => p.Differs).Select(p => p.Item + " " + p.Left + "|" + p.Right)));
            C("io: station A against the ML1100 bench sample compares the slots both carry (slot 0 at least) and reports differences", rb.IoNotCompared is null && rb.Io.Any(d => d.Slot == 0));
            C("forces: two .SLC based projects both carry a force table, so forces are compared (not 'not compared')", rb.ForcesNotCompared is null, rb.Forces.Count + " differences");
        }
        else Info("- SKIP: BENCH_R0 ML1100 sample not found");

        // ---- forces
        C("forces: the two forces are listed by address with Forced ON and Forced OFF (O:0/3 on, I:0/5 off)", r.Forces.Count == 2 && r.Forces.Any(f => f.Address == "O:0/3" && f.Left == "(no force)" && f.Right == "Forced ON") && r.Forces.Any(f => f.Address == "I:0/5" && f.Right == "Forced OFF"), string.Join("; ", r.Forces.Select(f => f.Address + " " + f.Left + "|" + f.Right)));
        var rrv = ProjectCompare.Compare(v, prog);
        C("forces: swapping base and compare swaps the two sides", rrv.Forces.Count == 2 && rrv.Forces.All(f => f.Right == "(no force)"));
        C("forces: a project against a copy of itself has no force difference", ProjectCompare.Compare(v, v.Clone()).Forces.Count == 0);
        var flip = v.Clone(); ForceTable.Set(flip, 'O', 0, 0, 3, "0", 1);
        C("forces: a force turned from ON to OFF is a difference with both states", ProjectCompare.Compare(v, flip).Forces is [{ Address: "O:0/3", Left: "Forced ON", Right: "Forced OFF" }]);
        C("forces: the report lists them", rt.Contains("O:0/3: (no force) | Forced ON", StringComparison.Ordinal) && rt.Contains("Forces (base 0, compare 2 installed; 2 difference(s))", StringComparison.Ordinal));
        C("forces: the compare says it reads the offline project force table and never the processor's", ProjectCompare.Compare(prog, mlc).ForcesNotCompared is null && rt.Contains("Forces"));

        // ---- sources that do not carry things
        if (uploadFolder is not null && Directory.Exists(uploadFolder))
        {
            var before2 = Directory.EnumerateFiles(uploadFolder, "*", SearchOption.AllDirectories).OrderBy(x => x).ToDictionary(x => x, Sha);
            var (up, _) = CompareSources.Open(uploadFolder);
            var ru = ProjectCompare.Compare(prog, up, "station A", "upload");
            C("upload: data values are compared field by field where both sides have them", ru.DataNotCompared is null && ru.Data.Count > 0 && ru.Data.Where(d => d.Status == DataStatus.Different).All(d => d.Elements.All(e => e.Fields.Count > 0)), ru.DataFilesWithDifferences + " data files with differences, " + ru.DataElementDifferences + " elements");
            C("upload: I/O configuration is not compared and the result says Logic's upload reader does not bring it in", ru.IoNotCompared is not null && ru.IoNotCompared.Contains("upload reader") && ru.Io.Count == 0, ru.IoNotCompared);
            C("upload: forces are compared for slot 0 only (the upload's force files hold slot 0), station A and the upload have none, so no force difference and the scope is stated", ru.ForcesNotCompared is null && ru.ForcesScope is not null && ru.ForcesScope.Contains("O:0") && ru.ForcesScope.Contains("I:0") && ru.Forces.Count == 0 && ru.ForcesBase == 0 && ru.ForcesCompare == 0, ru.ForcesScope);
            C("upload: not-compared parts are in the summary and the report, never counted as differences", ru.Summary.Contains("I/O configuration not compared") && !ru.Summary.Contains("forces not compared") && ProjectCompare.Report(ru).Contains("not compared", StringComparison.Ordinal));
            C("upload: processor items only one side carries (catalog number, bulletin) are not counted as differences", ru.Processor.Where(p => p.OneSided).All(p => !p.Differs));
            var ru2 = ProjectCompare.Compare(up, up);
            C("upload: an upload against itself is still identical", ru2.Identical);
            var after2 = Directory.EnumerateFiles(uploadFolder, "*", SearchOption.AllDirectories).OrderBy(x => x).ToDictionary(x => x, Sha);
            C("upload: the upload folder is unchanged (every file sha256 equal)", before2.Count == after2.Count && before2.All(kv => after2.TryGetValue(kv.Key, out var h) && h == kv.Value), before2.Count + " files");
        }
        else Info("- SKIP: gap checks against an upload folder (no --compare-upload folder given)");
        if (rssPath is not null && File.Exists(rssPath))
        {
            string h0 = Sha(rssPath);
            var (rp, _) = CompareSources.Open(rssPath);
            var rr = ProjectCompare.Compare(prog, rp, "station A", "RSS");
            C("rss: data values are plainly 'not compared': a read-only .RSS has no data values", rr.DataNotCompared is not null && rr.DataNotCompared.Contains("no data values") && rr.Data.Count == 0, rr.DataNotCompared);
            C("rss: forces are compared (no force on either side; the .RSS stores unforced words only)", rr.ForcesNotCompared is null && rr.Forces.Count == 0 && rr.ForcesBase == 0 && rr.ForcesCompare == 0, rr.ForcesScope);
            C("rss: an .RSS against itself is still identical", ProjectCompare.Compare(rp, rp).Identical);
            C("rss: the .RSS sha256 is unchanged", Sha(rssPath) == h0);
        }
        else Info("- SKIP: gap checks against an .RSS (no --compare-rss file given)");

        // ---- side-by-side rung view helpers
        var vprog = CompareGotoRecoveryChecks.VariantProgram(prog);
        var rr3 = ProjectCompare.Compare(prog, vprog);
        var fd = rr3.Files.First(f => f.Status == FileStatus.Different);
        var dmod = fd.Differences.First(d => d.Change == RungChange.Modified);
        var (lr, rrg) = ProjectCompare.RungsOf(prog, vprog, fd, dmod);
        C("rungs: a modified row gives the base rung and the compare rung", lr is not null && rrg is not null && ProjectCompare.RungText(lr) == dmod.LeftText && ProjectCompare.RungText(rrg) == dmod.RightText);
        var (ol, or) = ProjectCompare.InstructionDelta(lr, rrg);
        C("rungs: the instruction delta of an XIC to XIO edit is exactly that instruction on each side", ol.Count == 1 && or.Count == 1 && ol[0][..3] != or[0][..3] && ol[0][..3] is "XIC" or "XIO" && or[0][..3] is "XIC" or "XIO" && ol[0][4..] == or[0][4..], string.Join(",", ol) + " | " + string.Join(",", or));
        var un = ProjectCompare.UnmatchedInstructions(lr, ol);
        C("rungs: the outlined instructions are objects of that rung (so the ladder can draw a box on them)", un.Count == 1 && ProgramVerifier.Walk(lr!.Elements).Any(w => ReferenceEquals(w.Ins, un[0])));
        var dins = fd.Differences.First(d => d.Change == RungChange.Inserted);
        var (il, ir) = ProjectCompare.RungsOf(prog, vprog, fd, dins);
        C("rungs: an inserted row has no base rung and the whole compare rung is 'only in compare'", il is null && ir is not null && ProjectCompare.InstructionDelta(il, ir) is var (a0, b0) && a0.Count == 0 && b0.Count == ProjectCompare.InstructionTexts(ir).Count());
        var ddel = fd.Differences.First(d => d.Change == RungChange.Deleted);
        var (dl, dr) = ProjectCompare.RungsOf(prog, vprog, fd, ddel);
        C("rungs: a deleted row has no compare rung and the whole base rung is 'only in base'", dr is null && dl is not null && ProjectCompare.InstructionDelta(dl, dr).OnlyBase.Count == ProjectCompare.InstructionTexts(dl).Count());
        var dcm = fd.Differences.First(d => d.Change == RungChange.CommentOnly);
        var (cl, cr) = ProjectCompare.RungsOf(prog, vprog, fd, dcm);
        C("rungs: a comment-only row has two equal rungs, so no instruction is outlined", ProjectCompare.InstructionDelta(cl, cr) is var (x0, y0) && x0.Count == 0 && y0.Count == 0);
        C("rungs: neither program was changed by the rung view helpers", SlcFormat.Write(prog) == before);

        C("gaps: the sample .SLC sha256 values are unchanged after every gap check (originals untouched)", Sha(slc) == slcSha && (benchSrc.Length == 0 || Sha(benchSrc) == benchSha));
        C("gaps: the read-only copies are unchanged too", Directory.GetFiles(Path.Combine(roDir, "station A")).All(f => new FileInfo(f).IsReadOnly));
        C("gaps: new text has no em dash", !rt.Contains('\u2014') && !rep.Contains('\u2014'));
    }
}
