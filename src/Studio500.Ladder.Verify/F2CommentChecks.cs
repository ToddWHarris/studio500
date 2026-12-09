// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// F2: Save and Export keep every rung's embedded comment block on the right rung. On COPIES of the 8
// station SLCs (never the originals): edit a commented rung (a logically harmless duplicate of its first input),
// insert a rung, delete an uncommented rung, move a commented rung, change one rung comment; save .s5l, reopen,
// export, and check every original "ATTACHED TO:RUNG" block by count, by text and by the rung it follows.
// Also: a matching .EAS beside the SLC is picked up at Import and written beside the exported SLC.
using System.Text;
using Studio500.Core.Studio;
using Studio500.Ladder;

static class F2CommentChecks
{
    const string RungMarker = "% TITLE/RUNG DESCRIPTION  ATTACHED TO:RUNG";
    const string OutputMarker = "% TITLE/RUNG DESCRIPTION  ATTACHED TO:OUTPUT";
    public const string NewComment = "F2 VERIFY TEST COMMENT (COPY ONLY)";

    /// <summary>Rung sections of SLC text in file order: (ladder number, index in that ladder, SOR line, trailer).</summary>
    public static List<(int File, int Index, string Sor, string Trailer)> Rungs(string text)
    {
        var o = new List<(int, int, string, string)>();
        var idx = new Dictionary<int, int>();
        foreach (var (key, t) in SlcSections.Split(text))
        {
            int bar = key.IndexOf('|');
            if (bar < 0 || !key.StartsWith("LADDER ", StringComparison.Ordinal) || !int.TryParse(key[7..bar], out var fn)) continue;
            int a = t.IndexOf('\n'); int b = a < 0 ? -1 : t.IndexOf('\n', a + 1);
            if (b < 0) continue;
            idx.TryGetValue(fn, out var i); idx[fn] = i + 1;
            o.Add((fn, i, t[(a + 1)..(b + 1)].TrimEnd('\r', '\n'), t[(b + 1)..]));
        }
        return o;
    }

    static string? RungBlockOf(string trailer)
    {
        int i = trailer.IndexOf(RungMarker, StringComparison.Ordinal);
        return i < 0 ? null : trailer[i..];
    }

    static bool IsInputFirst(Rung r) =>
        r.Elements.Count > 0 && (r.Elements[0] is Branch || r.Elements[0] is Instruction { Mnemonic: "XIC" or "XIO" });

    public static void Run(Action<string, bool, string> check, Action<string> info, string work, string stationDir, DateTime t0)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        if (!Directory.Exists(stationDir)) { info($"- SKIP: F2 comment tests need the 8 station SLCs ({stationDir}); they run on the box."); return; }
        var root = Path.Combine(work, "f2");
        Directory.CreateDirectory(root);
        var tsv = new StringBuilder("station\trung_blocks_in\trung_blocks_out\toutput_blocks_in\toutput_blocks_out\tedited\tinserted_at\tdeleted\tmoved\tcomment_changed\tresult\n");
        int stations = 0, passed = 0;
        foreach (var orig in Directory.GetFiles(stationDir, "*.SLC").OrderBy(x => x, StringComparer.Ordinal))
        {
            stations++;
            var name = Path.GetFileNameWithoutExtension(orig);
            var station = name.Split(' ')[0];
            var origHash = LogicProjectArchive.Sha256(File.ReadAllBytes(orig));
            var dir = Path.Combine(root, station, "in");
            Directory.CreateDirectory(dir);
            var copy = Path.Combine(dir, Path.GetFileName(orig));
            Studio500.Ladder.Verify.ScratchCopy.Copy(orig, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            var origText = File.ReadAllText(copy, Encoding.Latin1);
            var origRungs = Rungs(origText);
            int blocksIn = origRungs.Count(r => RungBlockOf(r.Trailer) is not null);
            int outIn = origRungs.Count(r => r.Trailer.Contains(OutputMarker, StringComparison.Ordinal));
            var byNum = origRungs.ToDictionary(r => (r.File, r.Index), r => (r.Sor, r.Trailer));

            var doc = LadderDocument.ImportSlc(copy, "verify");
            // What each rung object looked like in the file (captured before any edit).
            var was = new Dictionary<Rung, (string Sor, string Trailer)>(ReferenceEqualityComparer.Instance);
            foreach (var f in doc.Program.Files) foreach (var r in f.Rungs) was[r] = byNum[(f.Number, r.Number)];
            C($"F2 {station}: every rung carries the text that followed it in the file", doc.Program.Files.All(f => f.Rungs.All(r => r.SlcTrailer == was[r].Trailer)));

            // Pick the ladder with the most commented rungs, then the rungs to work on.
            var lf = doc.Program.Files.OrderByDescending(f => f.Rungs.Count(r => r.SlcHadRungBlock)).First();
            var commented = lf.Rungs.Where(r => r.SlcHadRungBlock).ToList();
            var editR = commented.FirstOrDefault(IsInputFirst);
            var changeR = commented.FirstOrDefault(r => r != editR);
            var moveR = commented.LastOrDefault(r => r != editR && r != changeR);
            var delR = lf.Rungs.LastOrDefault(r => r.SlcTrailer is { Length: 0 } || (r.SlcTrailer is not null && !r.SlcHadRungBlock && r.SlcOutputBlock is null && r.SlcTrailer.Trim().Length == 0));
            if (editR is null || changeR is null || moveR is null || delR is null)
            {
                C($"F2 {station}: found a commented rung to edit, one to re-comment, one to move and an uncommented rung to delete", false);
                continue;
            }
            int editIdx = lf.Rungs.IndexOf(editR), delIdx = lf.Rungs.IndexOf(delR), moveFrom = lf.Rungs.IndexOf(moveR), changeIdx = lf.Rungs.IndexOf(changeR);
            string changeTitle = changeR.Title ?? "";
            doc.Edit("F2 test edits (copy)", p =>
            {
                var f = p.File(lf.Number);
                editR.Elements.Insert(0, editR.Elements[0].Clone());                 // A AND A: same logic, new text
                LadderDocument.SetComment(p, lf.Number, f.Rungs.IndexOf(changeR), NewComment);
                LadderDocument.InsertRung(p, lf.Number, 1, Array.Empty<LadderElement>());
                LadderDocument.DeleteRung(p, lf.Number, f.Rungs.IndexOf(delR));
                LadderDocument.MoveRung(p, lf.Number, f.Rungs.IndexOf(moveR), 0);
            });
            var s5l = Path.Combine(root, station, "Projects", station, station + ".s5l");
            doc.SaveProject(s5l, "verify", t0);
            var reopened = LadderDocument.OpenProject(s5l);
            var outDir = Path.Combine(root, station, "export");
            var files = reopened.ExportSlc(outDir, t0);
            var expText = File.ReadAllText(files[0].Path, Encoding.Latin1);
            var exp = Rungs(expText);
            int blocksOut = exp.Count(r => RungBlockOf(r.Trailer) is not null);
            int outOut = exp.Count(r => r.Trailer.Contains(OutputMarker, StringComparison.Ordinal));

            // Expected per final rung of the edited ladder: unchanged rungs keep the SOR line and exact trailer they had.
            var finalRungs = doc.Program.File(lf.Number).Rungs;
            var expL = exp.Where(r => r.File == lf.Number).ToList();
            bool shape = finalRungs.Count == expL.Count;
            var bad = new List<string>();
            for (int i = 0; shape && i < finalRungs.Count; i++)
            {
                var r = finalRungs[i];
                var e = expL[i];
                if (!was.TryGetValue(r, out var w)) { if (e.Trailer.Contains(RungMarker, StringComparison.Ordinal)) bad.Add($"inserted rung {i} got a comment block"); continue; }
                string wantTrailer = r == changeR ? (r.SlcOutputBlock ?? "") + SlcFormat.RungBlockText(r.Title, NewComment) : w.Trailer;
                if (e.Trailer != wantTrailer) bad.Add($"rung {i}: comment block differs");
                if (r != editR && e.Sor != w.Sor) bad.Add($"rung {i}: SOR line differs");
            }
            // Other ladders: every rung exactly as in the file.
            foreach (var e in exp.Where(r => r.File != lf.Number))
                if (!byNum.TryGetValue((e.File, e.Index), out var w) || w.Sor != e.Sor || w.Trailer != e.Trailer) bad.Add($"LAD {e.File} rung {e.Index} changed");
            // Count and text: the original blocks, with only the re-commented one replaced.
            var wantBlocks = origRungs.Select(r => RungBlockOf(r.Trailer)).Where(b => b is not null).Select(b => b!).ToList();
            var oldChange = RungBlockOf(was[changeR].Trailer)!;
            wantBlocks.Remove(oldChange);
            wantBlocks.Add(SlcFormat.RungBlockText(changeTitle, NewComment));
            var gotBlocks = exp.Select(r => RungBlockOf(r.Trailer)).Where(b => b is not null).Select(b => b!).ToList();
            bool sameText = wantBlocks.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(gotBlocks.OrderBy(x => x, StringComparer.Ordinal));
            var re = SlcFormat.Parse(expText, files[0].Path);
            var reChanged = re.File(lf.Number).Rungs[finalRungs.IndexOf(changeR)];
            bool commentBack = reChanged.Comment == NewComment && (reChanged.Title ?? "") == changeTitle.Trim();
            bool ok = shape && bad.Count == 0 && blocksOut == blocksIn && outOut == outIn && sameText && commentBack && blocksIn is >= 28 and <= 47;
            if (ok) passed++;
            C($"F2 {station}: {blocksIn} rung comment blocks in, {blocksOut} out, each on its own rung, same text (one re-commented); {outIn} output blocks kept; edit LAD {lf.Number} rung {editIdx}, insert at 1, delete {delIdx}, move {moveFrom} to 0",
                ok, (shape ? "" : $"rung count {finalRungs.Count} vs {expL.Count}; ") + string.Join("; ", bad.Take(5)) + (sameText ? "" : " block text set differs") + (commentBack ? "" : " changed comment not read back"));
            C($"F2 {station}: station original unchanged", LogicProjectArchive.Sha256(File.ReadAllBytes(orig)) == origHash);
            tsv.Append($"{station}\t{blocksIn}\t{blocksOut}\t{outIn}\t{outOut}\t{editIdx}\t1\t{delIdx}\t{moveFrom}->0\t{changeIdx}\t{(ok ? "pass" : "FAIL")}\n");
        }
        File.WriteAllText(Path.Combine(work, "f2-comment-blocks.tsv"), tsv.ToString());
        C($"F2 GATE: {passed} of {stations} station copies keep every rung comment block on the right rung after edit, insert, delete and move", passed == stations && stations == 8);

        // .EAS beside the SLC is picked up at Import and written beside the exported SLC; no .EAS still works.
        var first = Directory.GetFiles(stationDir, "*.SLC").OrderBy(x => x, StringComparer.Ordinal).First();
        var station0 = Path.GetFileName(first).Split(' ')[0];
        var ed = Path.Combine(root, "eas", "in");
        Directory.CreateDirectory(ed);
        var c0 = Path.Combine(ed, Path.GetFileName(first));
        Studio500.Ladder.Verify.ScratchCopy.Copy(first, c0); File.SetAttributes(c0, FileAttributes.Normal);
        var none = LadderDocument.ImportSlc(c0, "verify");
        var noneOut = none.ExportSlc(Path.Combine(root, "eas", "export-none"), t0);
        C("Import with no .EAS beside the SLC works; Export writes the SLC alone", noneOut.Count == 1 && noneOut[0].Path.EndsWith(".SLC", StringComparison.Ordinal));
        // A test .EAS (written by our own writer from a copy, documentation only) named like the owner's station export.
        var tmpDoc = LadderDocument.ImportSlc(c0, "verify");
        tmpDoc.Edit("test doc", p => LadderDocument.SetAddressDoc(p, "B3:0/0", "F2_TEST_ONLY", ["VERIFY TEST DESC"])); // 16 chars; 20 per line (help 199387)
        var easBytes = Encoding.Latin1.GetBytes(DocsLoader.WriteEas(tmpDoc.Program));
        var easPath = Path.Combine(ed, station0 + ".EAS");
        File.WriteAllBytes(easPath, easBytes);
        var withEas = LadderDocument.ImportSlc(c0, "verify");
        var easOut = withEas.ExportSlc(Path.Combine(root, "eas", "export-with"), t0);
        var easExp = easOut.FirstOrDefault(x => x.Path.EndsWith(".EAS", StringComparison.Ordinal));
        C($"Import picks up {station0}.EAS beside the SLC automatically; Export writes NAME.EAS beside NAME.SLC, byte-identical",
            withEas.Program.Docs.Symbols.ContainsValue("F2_TEST_ONLY") && easExp is not null
            && File.ReadAllBytes(easExp.Path).SequenceEqual(easBytes) && File.ReadAllBytes(easOut[0].Path).SequenceEqual(File.ReadAllBytes(c0)),
            string.Join(", ", easOut.Select(x => Path.GetFileName(x.Path))));
    }
}
