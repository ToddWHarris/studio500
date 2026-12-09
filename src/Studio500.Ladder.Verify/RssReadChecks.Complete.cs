// Copyright (c) Bartlow Enterprises. All rights reserved.
// Gate 5 of the .RSS checks: complete read and Save As round trip (the owner's step 1, Dec 2026). See RssReadChecks.
using System.Text;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder.Verify;

public static partial class RssReadChecks
{
    /// <summary>Paired projects besides the 8 stations: .RSS, RSLogix's own .SLC export of the same project, and what
    /// RssImport must say (complete, or the reason it is not).</summary>
    static readonly (string Rss, string Slc, string? Eas, string Expect)[] OtherPairs =
    {
        (VerifyPaths.Lab + "/weekend-20261205/capture-20261205/UNTITLED_r1.RSS", VerifyPaths.Lab + "/weekend-20261205/capture-20261205/UNTITLED_R1.SLC", null, "complete"),
        (VerifyPaths.Dev + "/rss-research/samples/UNTITLED.RSS", VerifyPaths.Bench + "/source/1121/UNTITLED.SLC", VerifyPaths.Bench + "/source/1121/UNTITLED.EAS", "complete"),
        (VerifyPaths.References + "/samples-rockwell/rockwell-install/panelbuilder32-3.83.01/Demos/MicroLogix/MODBUS.RSS", VerifyPaths.References + "/samples-rockwell/rockwell-install/panelbuilder32-3.83.01/Demos/MicroLogix/MODBUS.SLC", null, "Logic edits MicroLogix 1100 and 1400 projects only"),
    };
    /// <summary>Independent source for data values: the Dec 5 bench session. UNTITLED_R1A.RSS was saved at 16:18:50 ET and
    /// the processor was uploaded (read-only 0xA2) at 16:19 ET into post-session-1400-251-20261205-1619.</summary>
    static readonly string BenchRss = VerifyPaths.Lab + "/weekend-20261205/capture-20261205/UNTITLED_R1A.RSS";
    static readonly string BenchUpload = VerifyPaths.Lab + "/weekend-20261205/bench-backups/post-session-1400-251-20261205-1619";

    static void Complete(Action<string, bool, string> check, Action<string> info, string work, StringBuilder log, List<string> stationCopies)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        // Sections that need your own .RSS files: SKIP (never PASS or FAIL) when none are on this machine.
        void CData(bool have, string l, bool c, string d = "") { if (have) C(l, c, d); else info("- SKIP: " + l + " (no fixture files on this machine; set STUDIO500_STATION_DIR and the other STUDIO500_* folders)"); }
        info(""); info("### 5. Complete read: .RSS to RSLogix's own .SLC/.EAS text, and Save As .s5l round trip"); info("");
        var cdir = Path.Combine(work, "complete"); Directory.CreateDirectory(cdir);
        string Copy(string src)
        {
            var dst = Path.Combine(cdir, Path.GetFileName(src));
            if (!File.Exists(dst)) { File.Copy(src, dst); File.SetAttributes(dst, FileAttributes.ReadOnly); }
            return dst;
        }
        var pairs = new List<(string Copy, string Original, string Slc, string? Eas, string Expect)>();
        foreach (var c in stationCopies)
        {
            var bn = Path.GetFileNameWithoutExtension(c);
            var orig = Directory.GetFiles(StationRssDir, bn + ".RSS", SearchOption.AllDirectories).FirstOrDefault();
            if (orig is null) continue;
            var eas = Path.Combine(StationEasDir, Path.GetFileName(Path.GetDirectoryName(orig)!), bn + ".EAS");
            pairs.Add((c, orig, Path.Combine(StationSlcDir, bn + ".SLC"), eas, "complete"));
        }
        foreach (var (rss, slc, eas, expect) in OtherPairs)
            if (File.Exists(rss) && File.Exists(slc)) pairs.Add((Copy(rss), rss, slc, eas is not null && File.Exists(eas) ? eas : null, expect));
            else info("- SKIP: " + rss + " or its .SLC is not on this machine");
        var hashes = pairs.ToDictionary(p => p.Original, p => Sha(p.Original));
        var copyHashes = pairs.ToDictionary(p => p.Copy, p => Sha(p.Copy));

        int slcSame = 0, easSame = 0, easPairs = 0, modelSame = 0, rtSame = 0, rtSlc = 0, rtEas = 0, completeN = 0, expectOk = 0;
        int dataSecs = 0, forceSecs = 0, slotLines = 0, funcSecs = 0;
        foreach (var pr in pairs)
        {
            var name = Path.GetFileNameWithoutExtension(pr.Copy);
            var orig = File.ReadAllText(pr.Slc, Encoding.Latin1);
            var res = RssImport.Load(pr.Copy);
            var gen = res.Slc.SlcText;
            bool same = gen == orig;
            if (same) slcSame++;
            else
            {
                int i = 0; while (gen is not null && i < Math.Min(gen.Length, orig.Length) && gen[i] == orig[i]) i++;
                info($"    {name}: .SLC text differs at {i}" + (gen is null ? " (no text: " + string.Join("; ", res.Slc.NotVerified.Take(3)) + ")" : ""));
            }
            var secs = SlcSections.Split(orig);
            int ds = secs.Count(s => s.Key.StartsWith("DATA ", StringComparison.Ordinal)), fs = secs.Count(s => s.Key.StartsWith("FORCE ", StringComparison.Ordinal));
            int sl = orig.Split("\r\n").Count(l => l.StartsWith("SLOT ", StringComparison.Ordinal));
            int fn = res.Slc.Data.Count(d => d.Group == 1);
            dataSecs += ds; forceSecs += fs; slotLines += sl; funcSecs += fn;
            bool easOk = true;
            if (pr.Eas is not null && File.Exists(pr.Eas))
            {
                easPairs++;
                easOk = res.Slc.EasText == File.ReadAllText(pr.Eas, Encoding.Latin1);
                if (easOk) easSame++; else info($"    {name}: .EAS text differs");
            }
            bool exp = pr.Expect == "complete" ? res.Complete : !res.Complete && res.Missing.Any(m => m.Contains(pr.Expect, StringComparison.Ordinal));
            if (exp) expectOk++;
            info($"- {name}: .SLC {(same ? "identical" : "DIFFERS")} ({orig.Length} bytes: {sl} SLOT lines, {ds} DATA sections ({fn} function files), {fs} FORCE sections)"
                + (pr.Eas is not null ? $", .EAS {(easOk ? "identical" : "DIFFERS")}" : "") + $"; processor {res.Slc.ProcessorText ?? "not proven"}; "
                + (res.Complete ? "complete" : "not complete: " + string.Join("; ", res.Missing.Take(2))));
            if (!res.Complete) continue;
            completeN++;
            var refp = LadderApi.LoadSlc(pr.Slc, pr.Eas is not null && File.Exists(pr.Eas) ? pr.Eas : null);
            var a = Dump(res.Program); var b = Dump(refp);
            // No .EAS export for this pair (UNTITLED_r1): the .RSS symbols and descriptions have nothing to be compared
            // with, so the comparison leaves out SYM/DESC/DFILE lines and says so.
            bool noEas = pr.Eas is null;
            if (noEas && NoDocs(a) == NoDocs(b)) { modelSame++; info($"    {name}: no .EAS export on hand: model compared without symbols and descriptions"); }
            else if (!noEas && a == b) modelSame++;
            else info($"    {name}: model differs from the import of RSLogix's export at {FirstDiff(noEas ? NoDocs(a) : a, noEas ? NoDocs(b) : b)}");
            var d = LadderDocument.OpenRss(pr.Copy);
            var s5l = Path.Combine(cdir, name + ".s5l");
            if (File.Exists(s5l)) File.Delete(s5l);
            d.SaveRssAsProject(s5l, null, "verify", new DateTime(2026, 12, 7, 15, 0, 0));
            var (lp, p2) = LogicProject.Open(s5l);
            var a2 = Dump(p2);
            if (a2 == a) rtSame++; else info($"    {name}: reopened .s5l differs at {FirstDiff(a, a2)}");
            var files = lp.ExportFiles(p2);
            var expSlc = files.FirstOrDefault(f => f.Name.EndsWith(".SLC", StringComparison.Ordinal)).Bytes;
            if (expSlc is not null && Encoding.Latin1.GetString(expSlc) == orig) rtSlc++; else info($"    {name}: the .s5l's .SLC is not RSLogix's export byte for byte");
            if (pr.Eas is not null)
            {
                var expEas = files.FirstOrDefault(f => f.Name.EndsWith(".EAS", StringComparison.Ordinal)).Bytes;
                if (expEas is not null && Encoding.Latin1.GetString(expEas) == File.ReadAllText(pr.Eas, Encoding.Latin1)) rtEas++; else info($"    {name}: the .s5l's .EAS is not RSLogix's export byte for byte");
            }
            log.Append("COMPLETE ").Append(pr.Copy).Append('\n');
        }
        int pairsN = pairs.Count, completeExp = pairs.Count(p => p.Expect == "complete");
        info($"- TOTAL: {pairsN} paired projects; .SLC identical {slcSame}/{pairsN}; .EAS identical {easSame}/{easPairs}; complete {completeN} (expected {completeExp}); "
            + $"model equal to the export's import {modelSame}/{completeN}; Save As + reopen same model {rtSame}/{completeN}, same .SLC bytes {rtSlc}/{completeN}, same .EAS bytes {rtEas}/{easPairs}; "
            + $"covered: {slotLines} SLOT lines, {dataSecs} DATA sections ({funcSecs} function files), {forceSecs} FORCE sections");
        CData(pairsN > 0, "complete read: every paired .RSS gives RSLogix's own .SLC text byte for byte (header, processor, I/O slots, ladder, comments, data, function files, forces)",
            pairsN > 0 && slcSame == pairsN, $"({slcSame}/{pairsN})");
        CData(easPairs > 0, "complete read: every station .RSS gives RSLogix's own .EAS byte for byte (symbols, descriptions, data file names, program file descriptions)",
            easPairs >= 8 && easSame == easPairs, $"({easSame}/{easPairs})");
        C("complete read: each pair is complete, or not complete for its known reason (MODBUS: MicroLogix 1500; UNTITLED_r1 complete since the 7 Dec instruction additions)",
            expectOk == pairsN, $"({expectOk}/{pairsN})");
        C("complete read: the opened model equals the import of RSLogix's .SLC + .EAS export (ladder, comments, symbols, descriptions, data, I/O, forces, processor)",
            completeN == completeExp && modelSame == completeN, $"({modelSame}/{completeN})");
        CData(completeN > 0, "Save As .s5l then reopen: same model, and the project's .SLC and .EAS are RSLogix's exports byte for byte",
            completeN > 0 && rtSame == completeN && rtSlc == completeN && rtEas == easPairs, $"(model {rtSame}, .SLC {rtSlc}, .EAS {rtEas})");
        var primary = pairs.FirstOrDefault(p => Path.GetFileName(p.Copy).StartsWith(VerifyPaths.StationAPrefix, StringComparison.Ordinal));
        if (primary.Copy is not null)
        {
            var r1 = RssImport.Load(primary.Copy);
        }

        // Independent source for data values: the bench processor's own upload, one minute after the .RSS was saved.
        if (File.Exists(BenchRss) && Directory.Exists(BenchUpload))
        {
            var res = RssSlc.Build(RssReader.Read(Copy(BenchRss)));
            int files = 0, words = 0, same = 0; var diffs = new List<string>();
            var letters = new Dictionary<string, int> { ["82"] = 0, ["83"] = 1, ["84"] = 2, ["85"] = 3, ["86"] = 4, ["87"] = 5, ["88"] = 6, ["89"] = 7, ["8a"] = 8 };
            foreach (var f in Directory.GetFiles(BenchUpload, "file*_type8*_*.bin").OrderBy(x => x, StringComparer.Ordinal))
            {
                var parts = Path.GetFileName(f).Split('_');
                int fnum = int.Parse(parts[0][4..]); if (!letters.TryGetValue(parts[1][4..], out var typ)) continue;
                var bytes = File.ReadAllBytes(f);
                var up = Enumerable.Range(0, bytes.Length / 2).Select(i => (int)BitConverter.ToUInt16(bytes, 2 * i)).ToArray();
                var rec = res.Data.FirstOrDefault(r => r.Group == 0 && r.Type == typ && r.FileNumber == fnum);
                files++;
                if (rec is null) { diffs.Add($"file {fnum} missing in .RSS"); continue; }
                for (int i = 0; i < Math.Max(up.Length, rec.Words.Length); i++)
                {
                    words++;
                    if (i < up.Length && i < rec.Words.Length && up[i] == rec.Words[i]) same++;
                    else diffs.Add($"{"OISBTCRNF"[typ]}{fnum} word {i}: .RSS {(i < rec.Words.Length ? rec.Words[i] : -1)} upload {(i < up.Length ? up[i] : -1)}");
                }
            }
            info($"- bench data check: UNTITLED_R1A.RSS (saved 16:18:50 ET) against the processor upload at 16:19 ET: {files} data files, {words} words, {same} equal; differences: {string.Join("; ", diffs)}");
            // S:4 is the free running clock and S:35 the last scan time: they change every scan, nothing else may differ.
            C("data values: the .RSS data files equal the bench processor's own upload (independent source) except the live S:4 and S:35",
                files == 9 && diffs.Count == 2 && diffs.All(x => x.StartsWith("S2 word 4:", StringComparison.Ordinal) || x.StartsWith("S2 word 35:", StringComparison.Ordinal)), $"({same}/{words} words)");
        }
        else info("- SKIP: bench capture or upload not on this machine");

        // Sweep: every complete file round-trips through Save As .s5l.
        int sc = 0, srt = 0, sp = 0; var why = new Dictionary<string, int>();
        foreach (var (o, c) in SweepCopies)
        {
            RssImport.Result r;
            try { r = RssImport.Load(c); } catch (RssFormatException) { continue; }
            if (!r.Complete)
            {
                sp++;
                foreach (var m in r.Missing.Select(m => System.Text.RegularExpressions.Regex.Replace(m, @"0x[0-9A-F]+|\d+", "#")).Distinct())
                    why[m.Length > 120 ? m[..120] : m] = why.GetValueOrDefault(m.Length > 120 ? m[..120] : m) + 1;
                continue;
            }
            sc++;
            var d = LadderDocument.OpenRss(c);
            var s5l = Path.Combine(cdir, "sweep-" + Path.GetFileNameWithoutExtension(c) + ".s5l");
            if (File.Exists(s5l)) File.Delete(s5l);
            d.SaveRssAsProject(s5l, null, "verify", new DateTime(2026, 12, 7, 15, 0, 0));
            var (lp, p2) = LogicProject.Open(s5l);
            if (Dump(p2) == Dump(r.Program) && SlcFormat.Write(p2) == r.Slc.SlcText) srt++;
            else info("    sweep round trip differs: " + o);
        }
        info($"- sweep: {SweepCopies.Count} distinct .RSS; complete {sc} (Save As + reopen same {srt}); not complete {sp}, files with each reason:");
        foreach (var kv in why.OrderByDescending(k => k.Value)) info($"    {kv.Value} x {kv.Key}");
        CData(sc > 0, "sweep: every .RSS read in full round-trips through Save As .s5l unchanged (model and .SLC text)", sc > 0 && srt == sc, $"({srt}/{sc})");

        C("originals unchanged: sha256 of every paired .RSS before and after gate 5", pairs.All(p => Sha(p.Original) == hashes[p.Original]));
        C("copies unchanged after open and Save As", pairs.All(p => Sha(p.Copy) == copyHashes[p.Copy]));
    }

    static string FirstDiff(string a, string b)
    {
        var x = a.Split('\n'); var y = b.Split('\n');
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var l1 = i < x.Length ? x[i] : "(none)"; var l2 = i < y.Length ? y[i] : "(none)";
            if (l1 != l2) return $"line {i}: '{(l1.Length > 120 ? l1[..120] : l1)}' vs '{(l2.Length > 120 ? l2[..120] : l2)}'";
        }
        return "(no line differs)";
    }

    /// <summary>Everything Logic keeps of a project, one line per item: processor, header (I/O slots), program names,
    /// every rung (instructions, title, comment, output comment), every data file's words, I/O images, forces, function
    /// files, data order, symbols, descriptions, data file names.</summary>
    static string NoDocs(string dump) => string.Join("\n", dump.Split('\n').Where(l => !l.StartsWith("SYM ", StringComparison.Ordinal)
        && !l.StartsWith("DESC ", StringComparison.Ordinal) && !l.StartsWith("DFILE ", StringComparison.Ordinal)));

    internal static string Dump(LadderProgram p)
    {
        var sb = new StringBuilder();
        sb.Append("PROCESSOR ").Append(p.Processor).Append('\n').Append("NAME ").Append(p.Name).Append('\n');
        sb.Append("HEADER ").Append((p.SlcHeaderText ?? "(none)").Replace("\r\n", "|")).Append('\n');
        foreach (var kv in p.ProjectNames) sb.Append("PNAME ").Append(kv.Key).Append(' ').Append(kv.Value).Append('\n');
        foreach (var f in p.Files)
        {
            sb.Append("LAD ").Append(f.Number).Append(' ').Append(f.Name).Append(' ').Append(f.Rungs.Count).Append('\n');
            foreach (var r in f.Rungs)
            {
                sb.Append("  R").Append(r.Number).Append(' ').Append(Canon.RungMnemonic(r, p)).Append('\n');
                if (r.Title is { Length: > 0 }) sb.Append("    T ").Append(r.Title).Append('\n');
                if (r.Comment is { Length: > 0 }) sb.Append("    C ").Append(r.Comment.Replace("\r", "").Replace("\n", "|")).Append('\n');
                if (p.OutputComments.TryGetValue((f.Number, r.Number), out var oc)) sb.Append("    O ").Append(oc.Title).Append(" / ").Append(oc.Description).Append('\n');
            }
        }
        foreach (var kv in p.Data) sb.Append("DATA ").Append(kv.Key).Append(' ').Append(kv.Value.TypeName).Append(' ').Append(string.Join(",", kv.Value.Words)).Append('\n');
        foreach (var kv in p.IoSlotImages.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append("IO ").Append(kv.Key).Append(' ').Append(string.Join(",", kv.Value)).Append('\n');
        foreach (var fs in p.ForceSections) sb.Append("FORCE ").Append(fs.Name).Append(' ').Append(string.Join(",", fs.Words.Select(w => w.Word + ":" + w.On + "/" + w.Off))).Append('\n');
        foreach (var (n, body) in p.UnparsedDataSections) sb.Append("FUNC ").Append(n).Append(' ').Append(body.Replace("\r\n", "|").Replace("\n", "|")).Append('\n');
        sb.Append("ORDER ").Append(string.Join(",", p.DataOrder)).Append('\n');
        foreach (var kv in p.Docs.Symbols.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append("SYM ").Append(kv.Key).Append(' ').Append(kv.Value).Append('\n');
        foreach (var kv in p.Docs.Descriptions.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append("DESC ").Append(kv.Key).Append(' ').Append(string.Join("|", kv.Value)).Append('\n');
        foreach (var kv in p.Docs.DataFileComments.OrderBy(k => k.Key)) sb.Append("DFILE ").Append(kv.Key).Append(' ').Append(kv.Value).Append('\n');
        sb.Append("PROC_OF ").Append(InstructionSets.ProcessorOf(p)).Append('\n');
        return sb.ToString();
    }
}
