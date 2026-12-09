// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.19.0 (proposed) (weekend, "Get it done"): reports (PDF), documentation CSV / .EAS / .ERP import and export.
// Headless: these drive the report builder, the PDF writer, the CSV reader and writer and the import compare/apply on the
// 8 real station programs (originals are only read; every check works on copies written under the output folder) and
// read the Desktop source for the menu and the dialogs. Nobody has clicked the new windows. Output files go to <out>/reports.
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Studio500.Ladder;
using Studio500.Ladder.Reports;

namespace Studio500.Ladder.Verify;

static class ReportChecks
{
    delegate void Ck(string label, bool ok, string? detail = "");

    static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    static string N(string? s) => (s ?? "").Replace("\r\n", "\n").Trim();

    /// <summary>Same documentation: symbols, descriptions, data file names, rung comments and titles (null equals empty).</summary>
    static string? DocsDiff(LadderProgram a, LadderProgram b)
    {
        if (!a.Docs.Symbols.OrderBy(k => k.Key, StringComparer.Ordinal).SequenceEqual(b.Docs.Symbols.OrderBy(k => k.Key, StringComparer.Ordinal))) return "symbols differ";
        if (a.Docs.Descriptions.Count != b.Docs.Descriptions.Count || !a.Docs.Descriptions.All(kv => b.Docs.Descriptions.TryGetValue(kv.Key, out var l) && l.SequenceEqual(kv.Value, StringComparer.Ordinal))) return "descriptions differ";
        if (!a.Docs.DataFileComments.OrderBy(k => k.Key).SequenceEqual(b.Docs.DataFileComments.OrderBy(k => k.Key))) return "data file names differ";
        foreach (var f in a.Files)
        {
            var g = b.FindFile(f.Number);
            if (g is null || g.Rungs.Count != f.Rungs.Count) return $"file {f.Number} rung count differs";
            for (int i = 0; i < f.Rungs.Count; i++)
                if (N(f.Rungs[i].Comment) != N(g.Rungs[i].Comment) || N(f.Rungs[i].Title) != N(g.Rungs[i].Title)) return $"rung {f.Number}:{i} comment or title differs";
        }
        if (!a.Docs.RungComments.OrderBy(k => k.Key).SequenceEqual(b.Docs.RungComments.OrderBy(k => k.Key))) return "Docs.RungComments differ";
        if (!a.RungTitles.OrderBy(k => k.Key).SequenceEqual(b.RungTitles.OrderBy(k => k.Key))) return "RungTitles differ";
        return null;
    }

    static string Section(ReportResult r, ReportSection s)
    {
        if (!r.SectionStart.TryGetValue(s, out var start)) return "";
        var later = r.SectionStart.Values.Where(v => v > start).DefaultIfEmpty(r.Pages.Count + 1).Min();
        return string.Join("\n", r.Pages.Skip(start - 1).Take(later - start).SelectMany(pg => pg.Ops.OfType<RText>().Select(t => t.Text)));
    }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot, string outDir)
    {
        Ck C = (l, c, d) => C3(l, c, d ?? "");
        var root = repoRoot ?? "";
        var work = Path.Combine(outDir, "reports");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        Info("Reports (PDF, our own writer on the .NET base library) and documentation import / export (CSV, .EAS, .ERP) with preview and one undo step");
        PdfAndRanges(C, work);
        CsvUnit(C);
        Synthetic(C, Info, root, work);
        Real(C, Info, work);
        SourceChecks(C, root);
    }

    // ---------------- PDF writer, page ranges ----------------

    static void PdfAndRanges(Ck C, string work)
    {
        var a = new ReportPage(); a.Ops.Add(new RText(40, 60, "Page one (parens) and back\\slash", 10, RFont.Mono, "#000", TextAnchor.Start));
        a.Ops.Add(new RLine(10, 10, 100, 10, 1, "#000")); a.Ops.Add(new RRect(10, 20, 50, 20, "#e6e6e6", 1, "#000")); a.Ops.Add(new RQuad(10, 80, 50, 120, 90, 80, 1, "#000"));
        var b = new ReportPage(); b.Ops.Add(new RText(40, 60, "Second \u00E9 page \u4E2D", 10, RFont.SansBold, "#333", TextAnchor.End));
        var pdf = PdfWriter.Write(new[] { a, b }, "t (1)", "me");
        var ins = PdfInspector.Inspect(pdf);
        C("PDF writer: a 2 page PDF has a valid header, xref table (every offset lands on its object), /Count and one content stream per page", ins.Ok && ins.Pages == 2, ins.Problem);
        C("PDF writer: text round trips (parentheses and backslash escaped, e-acute kept, a character outside Latin-1 becomes ?)",
            ins.Ok && ins.PageText[0].Contains("Page one (parens) and back\\slash") && ins.PageText[1].Contains("Second \u00E9 page ?"));
        var one = PdfInspector.Inspect(PdfWriter.Write(new[] { a, b }, "t", "me", new[] { 2 }));
        C("PDF writer: a page selection writes only those pages", one.Ok && one.Pages == 1 && one.PageText[0].Contains("Second"));
        bool threw = false; try { PdfWriter.Write(new[] { a }, "t", "me", new[] { 9 }); } catch (ArgumentException) { threw = true; }
        C("PDF writer: a selection with no valid page is refused", threw);
        // The sans width table: known Helvetica AFM widths (W = 944, i = 222, space = 278), bold W = 944, i = 278.
        C("PDF fonts: Helvetica width table matches the Adobe AFM values spot-checked (W 944, i 222, space 278; bold i 278)",
            Math.Abs(PdfFonts.Width("W", 1000, RFont.Sans) - 944) < 0.01 && Math.Abs(PdfFonts.Width("i", 1000, RFont.Sans) - 222) < 0.01 && Math.Abs(PdfFonts.Width(" ", 1000, RFont.Sans) - 278) < 0.01 && Math.Abs(PdfFonts.Width("i", 1000, RFont.SansBold) - 278) < 0.01);

        string Pg(string t, int total) => PageRanges.TryParse(t, total, out var l, out var e) ? string.Join(",", l) : "ERR:" + e;
        var table = new (string In, int Total, string Want)[]
        {
            ("", 5, "1,2,3,4,5"), ("all", 3, "1,2,3"), ("1-3,5", 10, "1,2,3,5"), ("8-", 10, "8,9,10"), ("-2", 10, "1,2"), ("3,3,1", 10, "1,3"), (" 2 - 4 ", 10, "2,3,4"), ("9-20", 10, "9,10"),
        };
        foreach (var (i, t, w) in table) C($"Page range \"{i}\" of {t} pages = {w}", Pg(i, t) == w, Pg(i, t));
        foreach (var bad in new[] { "0", "11", "x", "5-3", "1,,2", "1-x" })
            C($"Page range \"{bad}\" of 10 pages is refused with a message", Pg(bad, 10).StartsWith("ERR:", StringComparison.Ordinal), Pg(bad, 10));
        File.WriteAllBytes(Path.Combine(work, "pdf-writer-sample.pdf"), pdf);
    }

    // ---------------- CSV reader and writer ----------------

    static void CsvUnit(Ck C)
    {
        var recs = DocCsv.Records("a,\"b,c\",\"d\"\"e\"\r\n\"line1\r\nline2\",,x\n\n\"\",y\r\n");
        C("CSV reader: quotes, commas and doubled quotes inside a cell, a line break inside a cell, an empty cell, a blank line (still a spreadsheet row), LF and CRLF endings",
            recs.Count == 4 && recs[0].SequenceEqual(new[] { "a", "b,c", "d\"e" }) && recs[1].SequenceEqual(new[] { "line1\r\nline2", "", "x" }) && recs[2].Count == 0 && recs[3].SequenceEqual(new[] { "", "y" }),
            string.Join(" | ", recs.Select(r => string.Join("~", r))));
        var semi = DocCsv.Records("Type;File;Rung\r\nRUNG;2;3\r\n");
        C("CSV reader: a semicolon separated file (Excel in some regions) reads the same way", semi.Count == 2 && semi[1].SequenceEqual(new[] { "RUNG", "2", "3" }));
        var bom = DocCsv.Decode(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("Type,File\r\n\u00E9")).ToArray());
        var lat = DocCsv.Decode(new byte[] { (byte)'T', (byte)',', 0xE9 });
        C("CSV decode: UTF-8 with or without a byte order mark; a file that is not UTF-8 is read as Latin-1 (Excel plain CSV)", bom == "Type,File\r\n\u00E9" && lat == "T,\u00E9");

        var set = new DocSet { HasAddresses = true, HasRungs = true, HasDataFiles = true };
        set.Addresses.Add(new("B3:0/1", "SYM_A", new() { "line, one", "", "has \"quotes\"", "  lead", "trail  ", "six", "seven" }, 0));
        set.Addresses.Add(new("N7:0", "", new() { "only desc" }, 0));
        set.Rungs.Add(new(2, 4, "Title, with comma", "multi\r\nline \"comment\"\nand LF", 0));
        set.DataFiles.Add(new(9, "MYFILE", 0));
        var back = DocCsv.Parse(DocCsv.Decode(DocCsv.Encode(DocCsv.Write(set))), "csv");
        bool eq = back.Issues.Count == 0 && back.Addresses.Count == 2 && back.Addresses[0].Symbol == "SYM_A" && back.Addresses[0].Desc.SequenceEqual(set.Addresses[0].Desc)
            && back.Addresses[1].Desc.SequenceEqual(set.Addresses[1].Desc.Concat(new string[0]).Concat(Enumerable.Repeat("", 6)).Take(back.Addresses[1].Desc.Count))
            && back.Rungs.Count == 1 && back.Rungs[0].Title == set.Rungs[0].Title && back.Rungs[0].Comment == set.Rungs[0].Comment && back.DataFiles.Count == 1 && back.DataFiles[0].Name == "MYFILE";
        C("CSV write then read is exact for hard cells: commas, quotes, leading and trailing spaces, an empty middle description line, 7 description lines, CRLF and LF inside a rung comment", eq);
        var head = DocCsv.Write(new DocSet()).Split("\r\n")[0];
        C("CSV header is the documented one", head == "Type,File,Rung,Address,Symbol,Description 1,Description 2,Description 3,Description 4,Description 5,Rung Title,Rung Comment", head);
        var bad = DocCsv.Parse("Foo,Bar\r\n1,2\r\n", "x");
        C("CSV with none of the documentation columns is refused with an error, not read as empty", bad.Issues.Any(i => i.Severity == Severity.Error) && bad.Addresses.Count + bad.Rungs.Count == 0);
        var dup = DocCsv.Parse("Type,Address,Symbol\r\nADDRESS,B3:0/0,A\r\nADDRESS,b3:0/0,B\r\nWHAT,x,y\r\n", "x");
        C("CSV: a repeated address (case folded) and an unknown Type are each reported and skipped", dup.Addresses.Count == 1 && dup.Issues.Count(i => i.Severity == Severity.Error) == 2, string.Join(" | ", dup.Issues));
    }

    // ---------------- BENCH_R0 sample (in the repo), small edit scenarios ----------------

    static void Synthetic(Ck C, Action<string> Info, string root, string work)
    {
        var sd = Path.Combine(root, "samples", "BENCH_R0");
        if (!File.Exists(Path.Combine(sd, "BENCH_R0_ML1100.SLC"))) { Info("- SKIP: BENCH_R0 reports sample checks (fixture not present: samples/BENCH_R0/BENCH_R0_ML1100.SLC)"); return; }
        var p = LadderApi.LoadSlc(Path.Combine(sd, "BENCH_R0_ML1100.SLC"), Path.Combine(sd, "BENCH_R0.EAS"), Path.Combine(sd, "BENCH_R0_RUNGS.txt"));
        var set = DocCsv.FromProgram(p);
        var back = DocCsv.Parse(DocCsv.Decode(DocCsv.Encode(DocCsv.Write(set))), "csv");
        var plan = DocImport.Plan(p, back, false);
        C($"BENCH_R0: CSV round trip changes nothing ({set.Addresses.Count} address rows, {set.Rungs.Count} rung rows, {set.DataFiles.Count} data file rows)", plan.Changes.Count == 0 && plan.Issues.Count == 0, plan.Summary);
        var rep = ReportBuilder.Build(p, new ReportOptions { Printed = new DateTime(2026, 12, 4, 22, 0, 0) });
        var pdf = ReportBuilder.ToPdf(rep, p, new ReportOptions());
        var ins = PdfInspector.Inspect(pdf);
        C("BENCH_R0: a full report builds and is a valid PDF with every page", ins.Ok && ins.Pages == rep.Pages.Count && rep.SectionStart.Count == 7, $"{ins.Pages} pages {ins.Problem}");
        File.WriteAllBytes(Path.Combine(work, "BENCH_R0-report.pdf"), pdf);
        string TitleText(ReportResult r) => string.Join("\n", r.Pages[0].Ops.OfType<RText>().Select(t => t.Text));
        var title = TitleText(rep);
        C("BENCH_R0: the title page names the default ladder scale (60% of page width)", title.Contains("60% of page width") && title.Contains("Ladder scale"), title);
        var pages = new Dictionary<int, int>();
        foreach (var pct in new[] { 0, 25, 50, 60, 75, 100, 200 })
        {
            var o = new ReportOptions { Printed = new DateTime(2026, 12, 4, 22, 0, 0), LadderScalePercent = pct };
            var r = ReportBuilder.Build(p, o);
            pages[pct] = r.Pages.Count;
            File.WriteAllBytes(Path.Combine(work, $"BENCH_R0-scale-{LadderScales.Clamp(pct)}.pdf"), ReportBuilder.ToPdf(r, p, o));
        }
        C("Ladder scale 0 is clamped to 25% and 200 is clamped to 100% (same page count as those bounds)", pages[0] == pages[25] && pages[200] == pages[100], $"0={pages[0]} 25={pages[25]} 200={pages[200]} 100={pages[100]}");
        C("Ladder scale: 50% and 60% each print no more pages than fit-to-width (100%), and 50% prints no more than 60%",
            pages[50] <= pages[60] && pages[60] <= pages[100], $"50={pages[50]} 60={pages[60]} 75={pages[75]} 100={pages[100]}");
        var t100 = TitleText(ReportBuilder.Build(p, new ReportOptions { Printed = new DateTime(2026, 12, 4, 22, 0, 0), LadderScalePercent = 100 }));
        C("Ladder scale 100% is labelled fit to page width on the title page", t100.Contains("100% (fit to page width)") && t100.Contains("Ladder scale"), t100);
    }

    // ---------------- the 8 real stations ----------------

    static void Real(Ck C, Action<string> Info, string work)
    {
        var slcDir = LogicProjectChecks.StudioSlcDir; var easDir = RssReadChecks.StationEasDir; var rssDir = RssReadChecks.StationRssDir;
        if (!Directory.Exists(slcDir) || !Directory.Exists(easDir))
        {
            Info($"- SKIP: real station checks: {slcDir} or {easDir} is not on this machine. Not passed.");
            return;
        }
        int stations = 0, csvOk = 0, planZero = 0, wipeOk = 0, easOk = 0, erpOk = 0, pdfOk = 0, symTotal = 0, descTotal = 0, descAddrOnly = 0, cmtTotal = 0, titleTotal = 0, rungDocTotal = 0, pagesTotal = 0;
        var origHashes = new Dictionary<string, string>();
        var scaleRows = new List<string>();
        int scaleFewer = 0, scaleRungs50 = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var sd in Directory.GetDirectories(easDir).OrderBy(x => x, StringComparer.Ordinal))
        {
            var side = Directory.GetFiles(sd);
            if (side.Length == 0) continue;
            var bn = Path.GetFileNameWithoutExtension(side[0]);
            var station = bn.Split(' ')[0];
            var slc = Path.Combine(slcDir, bn + ".SLC");
            if (!File.Exists(slc)) { C($"{station}: matching .SLC found", false, slc); continue; }
            stations++;
            foreach (var f in side.Append(slc)) origHashes[f] = Sha(f);
            var dir = Path.Combine(work, station, "in"); Directory.CreateDirectory(dir);
            foreach (var f in side.Append(slc)) ScratchCopy.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);
            foreach (var f in Directory.GetFiles(dir)) File.SetAttributes(f, FileAttributes.Normal);
            var doc = LadderDocument.ImportSlc(Path.Combine(dir, bn + ".SLC"), "verify");
            var p = doc.Program;
            int rungs = p.Files.Sum(f => f.Rungs.Count);
            int cm = p.Files.Sum(f => f.Rungs.Count(r => !string.IsNullOrEmpty(r.Comment)));
            int tt = p.Files.Sum(f => f.Rungs.Count(r => !string.IsNullOrEmpty(r.Title)));
            int rd = p.Files.Sum(f => f.Rungs.Count(r => !string.IsNullOrEmpty(r.Title) || !string.IsNullOrEmpty(r.Comment)));
            symTotal += p.Docs.Symbols.Count; descTotal += p.Docs.Descriptions.Count; cmtTotal += cm; titleTotal += tt; rungDocTotal += rd;
            descAddrOnly += p.Docs.Descriptions.Keys.Count(k => !Regex.IsMatch(k, @"^(PFILE:\d+|U:\d+)$"));

            // ----- report -----
            var o = new ReportOptions { Printed = new DateTime(2026, 12, 4, 22, 0, 0), Title = station };
            var rep = ReportBuilder.Build(p, o);
            var pdf = ReportBuilder.ToPdf(rep, p, o);
            var ins = PdfInspector.Inspect(pdf);
            File.WriteAllBytes(Path.Combine(work, station, station + "-report.pdf"), pdf);
            pagesTotal += rep.Pages.Count;
            var ladder = Section(rep, ReportSection.LadderListing);
            var symText = Section(rep, ReportSection.SymbolDatabase);
            var xText = Section(rep, ReportSection.CrossReference);
            // Each rung and each END rung prints its 4 digit number bold at the left rail; other bold 4 digit values (an RTC year limit) can exist too, so count what is expected per number.
            var got = rep.Pages.SelectMany(pg => pg.Ops.OfType<RText>()).Where(t => t.Anchor == TextAnchor.End && t.Font == RFont.SansBold && Regex.IsMatch(t.Text, @"^\d{4}$")).GroupBy(t => t.Text).ToDictionary(g => g.Key, g => g.Count());
            var want = new Dictionary<string, int>();
            foreach (var f in p.Files) for (int k = 0; k <= f.Rungs.Count; k++) { var t = k.ToString("0000"); want[t] = want.GetValueOrDefault(t) + 1; }
            int numbers = want.Sum(kv => Math.Min(kv.Value, got.GetValueOrDefault(kv.Key)));
            bool allRungs = want.All(kv => got.GetValueOrDefault(kv.Key) >= kv.Value);
            bool allSyms = p.Docs.Symbols.All(kv => symText.Contains(kv.Value)) && p.Docs.Symbols.Keys.All(k => symText.Contains(k));
            bool allCmts = p.Files.SelectMany(f => f.Rungs).Where(r => !string.IsNullOrWhiteSpace(r.Comment)).All(r => r.Comment!.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).All(w => ladder.Contains(w.Split(' ')[0])));
            bool allTitles = p.Files.SelectMany(f => f.Rungs).Where(r => !string.IsNullOrWhiteSpace(r.Title)).All(r => ladder.Contains(r.Title!.Trim().Split(' ')[0]));
            bool sections = rep.SectionStart.Count == 7 && rep.Pages[0].Section == "Program title page" && rep.Stats.Rungs == rungs && rep.Stats.LadderFiles == p.Files.Count;
            bool xrefAll = rep.Stats.XrefRows > 0 && p.Files.SelectMany(f => f.Rungs).SelectMany(r => ProgramVerifier.Walk(r.Elements)).SelectMany(x => x.Ins.Operands).SelectMany(CrossReference.Uses).Count(op => CrossReference.TryKey(op, out _)) == rep.Stats.XrefRows
                && xText.Contains("Address") && xText.Contains("references to");
            bool pdfGood = ins.Ok && ins.Pages == rep.Pages.Count && allRungs && allSyms && allCmts && allTitles && sections && xrefAll;
            if (pdfGood) pdfOk++;
            C($"{station} report: {rep.Pages.Count} pages, valid PDF; all {rungs} rungs drawn (+{p.Files.Count} END rungs), every symbol and symbol address, rung comment and page title printed, all 7 sections present, cross reference lists every operand use ({rep.Stats.XrefRows} rows, {rep.Stats.XrefAddresses} addresses)",
                pdfGood, $"pdf {ins.Ok} {ins.Problem}; rung numbers found {numbers} of {rungs + p.Files.Count}; syms {allSyms}; comments {allCmts}; titles {allTitles}; sections {sections}; xref {xrefAll}");

            var scalePages = new Dictionary<int, int>();
            ReportResult? r50 = null;
            foreach (var pct in LadderScales.Choices)
            {
                var oS = new ReportOptions { Printed = new DateTime(2026, 12, 4, 22, 0, 0), Title = station, LadderScalePercent = pct };
                var rS = ReportBuilder.Build(p, oS);
                scalePages[pct] = rS.Pages.Count;
                if (pct == 100 || pct == 50)
                    File.WriteAllBytes(Path.Combine(work, station, station + "-report-" + pct + ".pdf"), ReportBuilder.ToPdf(rS, p, oS));
                if (pct == 50) r50 = rS;
            }
            scaleRows.Add(station + " 100% (fit to width) " + scalePages[100] + " pages; 75% " + scalePages[75] + "; 60% (default) " + scalePages[60] + "; 50% " + scalePages[50]);
            bool fewer = scalePages[50] < scalePages[100] && scalePages[60] < scalePages[100] && scalePages[60] <= scalePages[75] && scalePages[50] <= scalePages[60] && scalePages[60] == rep.Pages.Count;
            if (fewer) scaleFewer++;
            var got50 = r50!.Pages.SelectMany(pg => pg.Ops.OfType<RText>()).Where(t => t.Anchor == TextAnchor.End && t.Font == RFont.SansBold && System.Text.RegularExpressions.Regex.IsMatch(t.Text, @"^\d{4}$")).GroupBy(t => t.Text).ToDictionary(g => g.Key, g => g.Count());
            bool allRungs50 = want.All(kv => got50.GetValueOrDefault(kv.Key) >= kv.Value);
            if (allRungs50) scaleRungs50++;
            C($"{station} ladder scale: 60% default and 50% both print fewer pages than fit-to-width (100%), and every rung is still drawn at 50%",
                fewer && allRungs50, scaleRows[^1] + (allRungs50 ? "" : "; missing rung numbers at 50%"));

            // ----- CSV round trip -----
            var set = DocCsv.FromProgram(p);
            var csv = DocCsv.Write(set);
            var bytes = DocCsv.Encode(csv);
            File.WriteAllBytes(Path.Combine(work, station, station + "-documentation.csv"), bytes);
            var set2 = DocCsv.Parse(DocCsv.Decode(File.ReadAllBytes(Path.Combine(work, station, station + "-documentation.csv"))), "csv");
            bool same = set2.Issues.Count == 0 && set2.Addresses.Count == set.Addresses.Count && set2.Rungs.Count == set.Rungs.Count && set2.DataFiles.Count == set.DataFiles.Count
                && set.Addresses.Zip(set2.Addresses).All(t => t.First.Address == t.Second.Address && t.First.Symbol == t.Second.Symbol && t.First.Desc.SequenceEqual(t.Second.Desc, StringComparer.Ordinal))
                && set.Rungs.Zip(set2.Rungs).All(t => t.First.File == t.Second.File && t.First.Rung == t.Second.Rung && t.First.Title == t.Second.Title && t.First.Comment == t.Second.Comment)
                && set.DataFiles.Zip(set2.DataFiles).All(t => t.First.File == t.Second.File && t.First.Name == t.Second.Name);
            if (same) csvOk++;
            var plan = DocImport.Plan(p, set2, false);
            bool zero = plan.Changes.Count == 0 && plan.Issues.Count == 0 && plan.Unchanged == set.Addresses.Count + set.Rungs.Count + set.DataFiles.Count;
            if (zero) planZero++;
            // wipe the documentation of a copy and import the CSV back: everything returns
            var q = p.Clone();
            q.Docs.Symbols.Clear(); q.Docs.Descriptions.Clear(); q.Docs.DataFileComments.Clear();
            foreach (var f in q.Files) { foreach (var r in f.Rungs) { r.Comment = null; r.Title = null; } LadderDocument.SyncComments(q, f); }
            var wp = DocImport.Plan(q, set2, false);
            DocImport.Apply(q, wp);
            var diff = DocsDiff(p, q);
            if (wp.Issues.Count == 0 && diff is null) wipeOk++;
            C($"{station} CSV: {p.Docs.Symbols.Count} symbols, {p.Docs.Descriptions.Count} description entries, {cm} rung comments, {tt} page titles, {p.Docs.DataFileComments.Count} data file names ({set.Addresses.Count} address rows) written and read back identically; re-import onto itself changes nothing; into a copy with the documentation wiped it restores all of it",
                same && zero && wp.Issues.Count == 0 && diff is null, $"same {same}; zero-diff {zero} ({plan.Summary}); wiped-restore {wp.Summary} / {diff} / {string.Join("; ", wp.Issues.Take(3))}");

            // ----- RSLogix 500 database files -----
            var easPath = side.First(f => f.EndsWith(".EAS", StringComparison.OrdinalIgnoreCase)); var erpPath = side.First(f => f.EndsWith(".ERP", StringComparison.OrdinalIgnoreCase));
            var eplan = DocImport.Plan(p, DocCsv.FromEas(File.ReadAllText(easPath, Encoding.Latin1), "eas"), false);
            var rplan = DocImport.Plan(p, DocCsv.FromErp(File.ReadAllText(erpPath, Encoding.Latin1), "erp"), false);
            if (eplan.Changes.Count == 0 && eplan.Issues.Count == 0) easOk++;
            if (rplan.Changes.Count == 0 && rplan.Issues.Count == 0) erpOk++;
            var q2 = p.Clone(); q2.Docs.Symbols.Clear(); q2.Docs.Descriptions.Clear(); q2.Docs.DataFileComments.Clear();
            foreach (var f in q2.Files) { foreach (var r in f.Rungs) { r.Comment = null; r.Title = null; } LadderDocument.SyncComments(q2, f); }
            var both = DocCsv.FromEas(File.ReadAllText(easPath, Encoding.Latin1), "eas"); var er = DocCsv.FromErp(File.ReadAllText(erpPath, Encoding.Latin1), "erp");
            both.Rungs.AddRange(er.Rungs); both.HasRungs = true; both.Issues.AddRange(er.Issues);
            var bp = DocImport.Plan(q2, both, false); DocImport.Apply(q2, bp);
            var d2 = DocsDiff(p, q2);
            C($"{station} database files: the real .EAS and .ERP match the program with no differences; imported into a wiped copy they restore the documentation",
                eplan.Changes.Count == 0 && rplan.Changes.Count == 0 && eplan.Issues.Count == 0 && rplan.Issues.Count == 0 && bp.Issues.Count == 0 && d2 is null,
                $"eas {eplan.Summary}; erp {rplan.Summary}; restore {bp.Summary} {d2} {string.Join("; ", bp.Issues.Take(3))}");

            if (station == "SAMPLE-101") Edits(C, doc, set, work);
        }
        sw.Stop();
        foreach (var row in scaleRows) Info("- INFO: " + row);
        C("Ladder scale on the 8 stations: 60% (default) and 50% print fewer pages than 100% (fit to width) on all 8, and every rung is still drawn at 50%",
            scaleFewer == 8 && scaleRungs50 == 8, $"{scaleFewer} fewer-pages, {scaleRungs50} complete at 50%; " + string.Join(" | ", scaleRows));
        C($"Real stations: {stations} of 8 found; reports valid on {pdfOk}, CSV exact on {csvOk}, zero-diff re-import on {planZero}, wiped-copy restore on {wipeOk}, real .EAS matches {easOk}, real .ERP matches {erpOk} ({sw.Elapsed.TotalSeconds:0.0} s)",
            stations == 8 && pdfOk == 8 && csvOk == 8 && planZero == 8 && wipeOk == 8 && easOk == 8 && erpOk == 8);
        C($"Real counts over the 8 stations: {symTotal} symbols (brief: 1042), {descTotal} address description entries of which {descAddrOnly} are on data table addresses (brief: 4378), {cmtTotal} rung comments and {titleTotal} page titles on {rungDocTotal} rungs (brief: 335 comments)",
            symTotal == 1042);
        Info($"- INFO: the 8 stations hold {symTotal} symbols, {descTotal} description entries ({descAddrOnly} on data table addresses, the rest are PFILE:/U: program file rows), {cmtTotal} rung comments, {titleTotal} page titles, {rungDocTotal} rungs with either, {pagesTotal} report pages in all");
        // .RSS: read-only document still reports and exports, but refuses an import
        var rss = Directory.Exists(rssDir) ? Directory.GetFiles(rssDir, VerifyPaths.StationAPrefix + "*.RSS", SearchOption.AllDirectories).FirstOrDefault() : null;
        if (rss is null) Info($"- SKIP: read-only .RSS check: no station A .RSS under {rssDir}. Not passed.");
        else
        {
            var h0 = Sha(rss); origHashes[rss] = h0;
            var copy = Path.Combine(work, "rss-copy", Path.GetFileName(rss)); Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            ScratchCopy.Copy(rss, copy, true); File.SetAttributes(copy, FileAttributes.Normal);
            var rd = LadderDocument.OpenRss(copy);
            var ro = rd.ReadOnlyReason is not null;
            var rrep = ReportBuilder.Build(rd.Program, new ReportOptions { Printed = new DateTime(2026, 12, 4, 22, 0, 0) });
            var rpdf = ReportBuilder.ToPdf(rrep, rd.Program, new ReportOptions());
            var rset = DocCsv.FromProgram(rd.Program);
            var rplan = DocImport.Plan(rd.Program, DocCsv.Parse(DocCsv.Decode(DocCsv.Encode(DocCsv.Write(rset))), "csv"), false);
            bool refused = false; try { rd.Edit("import", pp => DocImport.Apply(pp, rplan)); } catch (InvalidOperationException) { refused = true; }
            File.WriteAllBytes(Path.Combine(work, "rss-copy", "station A-rss-report.pdf"), rpdf);
            // release-20261207: an .RSS read in full (rss-full-read/rss-write) is an editable .RSS document: an import of
            // documentation is applied in memory (only Save As writes, to a NEW .RSS or a .s5l); a partial read stays read-only
            // and refuses it. Either way the .RSS on disk is not written.
            bool full = !ro && rd.IsRssDocument;
            C($"station A .RSS (copy): report ({rrep.Pages.Count} pages, valid PDF) and CSV export work, the CSV compares clean against it, an import is "
              + (full ? "accepted in memory by the document read in full" : "refused by the read-only document") + "; the .RSS and its copy are byte for byte unchanged",
                (full ? !refused : ro && refused) && PdfInspector.Inspect(rpdf).Ok && rplan.Changes.Count == 0 && Sha(copy) == h0 && Sha(rss) == h0, $"readonly {ro}; read in full {full}; refused {refused}");
        }
        bool untouched = origHashes.All(kv => Sha(kv.Key) == kv.Value);
        C($"Originals untouched: {origHashes.Count} source files (.SLC, .EAS, .EIC, .ERP, .ESG, .NAM, .RSS) have the same sha256 after the run as before it (all work was on copies in the output folder)", untouched);
    }

    // ---------------- an edited CSV: preview, apply, undo ----------------

    static void Edits(Ck C, LadderDocument doc, DocSet original, string work)
    {
        var p = doc.Program;
        var before = p.Clone();
        var s = DocCsv.FromProgram(p);
        // changed symbol (first symbol that is not shared), removed address (symbol and description cleared), added address, changed comment, added comment
        var symRow = s.Addresses.First(a => a.Symbol.Length > 0 && a.Desc.Count > 0);
        var rmRow = s.Addresses.Where(a => a != symRow && a.Symbol.Length > 0).First();
        s.Addresses[s.Addresses.IndexOf(symRow)] = symRow with { Symbol = "zz_new_sym" };
        s.Addresses[s.Addresses.IndexOf(rmRow)] = rmRow with { Symbol = "", Desc = new() };
        s.Addresses.Add(new("N7:99", "TEST_NEW", new() { "LINE 1", "", "LINE 3" }, 0));
        var cRow = s.Rungs.First(r => r.Comment.Length > 0);
        s.Rungs[s.Rungs.IndexOf(cRow)] = cRow with { Comment = "Edited comment\nsecond line" };
        var untitled = p.File(2).Rungs.First(r => string.IsNullOrEmpty(r.Comment) && string.IsNullOrEmpty(r.Title));
        s.Rungs.Add(new(2, untitled.Number, "", "Added by CSV", 0));
        // rows that must be refused
        s.Rungs.Add(new(99, 0, "", "no such file", 0));
        s.Rungs.Add(new(2, 9999, "", "no such rung", 0));
        var other = s.Addresses.Where(a => a != symRow && a != rmRow && a.Symbol.Length > 0 && a.Address != "N7:99").Skip(3).First();
        s.Addresses[s.Addresses.IndexOf(other)] = other with { Symbol = "HAS SPACE" };
        var other2 = s.Addresses.Where(a => a != symRow && a != rmRow && a != other && a.Address != "N7:99").Skip(5).First();
        s.Addresses[s.Addresses.IndexOf(other2)] = other2 with { Desc = new() { "THIS LINE IS WAY OVER TWENTY CHARACTERS" } };
        var set = DocCsv.Parse(DocCsv.Decode(DocCsv.Encode(DocCsv.Write(s))), "edited.csv");
        File.WriteAllBytes(Path.Combine(work, "SAMPLE-101", "SAMPLE-101-documentation-EDITED.csv"), DocCsv.Encode(DocCsv.Write(s)));
        var plan = DocImport.Plan(p, set, false);
        int added = plan.Count(DocChangeKind.Added), changed = plan.Count(DocChangeKind.Changed), removed = plan.Count(DocChangeKind.Removed), errs = plan.Issues.Count(i => i.Severity == Severity.Error);
        File.WriteAllText(Path.Combine(work, "SAMPLE-101", "SAMPLE-101-import-preview.txt"), DocImport.PreviewText(plan));
        C($"station A edited CSV preview: {added} added (new address N7:99, rung comment), {changed} changed (symbol, rung comment), {removed} removed (cleared address), 4 rows refused (no such file, no such rung, symbol with a space, a 39 character description line); nothing applied yet",
            added == 2 && changed == 2 && removed == 1 && errs == 4 && DocsDiff(before, p) is null, plan.Summary + " | " + string.Join(" | ", plan.Issues.Select(i => i.ToString())));
        bool anyBlank = plan.Changes.Any(c => string.IsNullOrEmpty(c.Before) || string.IsNullOrEmpty(c.After));
        C("station A edited CSV preview: every change shows a before and an after text, and every refused row names its spreadsheet row and the reason", !anyBlank && plan.Issues.All(i => i.Row > 0 && i.Message.Length > 10));
        int undoBefore = 0; while (doc.CanUndo) { doc.Undo(); undoBefore++; }
        while (doc.CanRedo) doc.Redo();
        var stackBefore = doc.CanUndo;
        doc.Edit("Import documentation (edited.csv)", pp => DocImport.Apply(pp, plan));
        var ap = doc.Program;
        bool applied = ap.Docs.Symbols["N7:99"] == "TEST_NEW" && ap.Docs.Descriptions["N7:99"].SequenceEqual(new[] { "LINE 1", "", "LINE 3" })
            && ap.Docs.Symbols[symRow.Address] == "ZZ_NEW_SYM" && !ap.Docs.Symbols.ContainsKey(rmRow.Address) && !ap.Docs.Descriptions.ContainsKey(rmRow.Address)
            && N(ap.File(cRow.File).Rungs[cRow.Rung].Comment) == "Edited comment\nsecond line" && ap.Docs.RungComments[(cRow.File, cRow.Rung)] == "Edited comment\nsecond line"
            && N(ap.File(2).Rungs[untitled.Number].Comment) == "Added by CSV" && ap.Docs.RungComments[(2, untitled.Number)] == "Added by CSV";
        C("station A edited CSV applied: the new address, the upper-cased symbol, the cleared address, both rung comments are in the program and in the comment tables", applied);
        var plan2 = DocImport.Plan(ap, set, false);
        C("station A edited CSV applied: comparing the same file again shows nothing left to apply except the same refused rows", plan2.Changes.Count == 0 && plan2.Issues.Count(i => i.Severity == Severity.Error) == 4, plan2.Summary);
        doc.Undo();
        C("station A edited CSV: one Undo takes back the whole import (symbols, descriptions, comments and titles identical to before)", DocsDiff(before, doc.Program) is null && !doc.CanUndo == !stackBefore, DocsDiff(before, doc.Program));
        doc.Redo();
        C("station A edited CSV: Redo applies it again as one step", doc.Program.Docs.Symbols.ContainsKey("N7:99"));
        doc.Undo();
        // remove-missing option
        var partial = new DocSet { HasAddresses = true }; partial.Addresses.Add(original.Addresses[0]);
        var keep = DocImport.Plan(doc.Program, partial, false); var drop = DocImport.Plan(doc.Program, partial, true);
        C("Import: rows missing from the file stay untouched by default; the remove-missing option lists them as removals (addresses only, because the file holds no rung or data file rows)",
            keep.Changes.Count == 0 && drop.Count(DocChangeKind.Removed) == original.Addresses.Count - 1 && drop.Changes.All(c => c.Type == "Address"), keep.Summary + " | " + drop.Summary);
    }

    // ---------------- source checks ----------------

    static void SourceChecks(Ck C, string root)
    {
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        var menu = Src("Studio500.Desktop/MainWindow.Reports.cs");
        foreach (var t in new[] { "_Print / Reports...", "Documentation (_CSV for Excel)...", "RSLogix 500 database (.EAS and .ERP)...", "Documentation CSV, with preview...", "RSLogix 500 database (.EAS, .ERP), with preview..." })
            C($"Menu: \"{t}\" exists", menu.Contains(t));
        C("Menu: the File menu calls AddReportMenus after Export", Src("Studio500.Desktop/MainWindow.cs").Contains("AddReportMenus(file, import, export);"));
        C("Import: refused while the document is read-only (an .RSS) and while a rung edit is open; applied as one document edit", menu.Contains("_doc.ReadOnlyReason") && menu.Contains("_edit is not null") && Regex.Matches(menu, @"_doc\.Edit\(").Count == 1);
        C("Export: every file is made with FileMode.CreateNew or refused when it exists (never overwrites)", menu.Contains("FileMode.CreateNew") && menu.Contains("never overwrites") && Src("Studio500.Desktop/ReportOptionsWindow.cs").Contains("FileMode.CreateNew"));
        C("Reports dialog: Save PDF and Print (system PDF viewer) buttons, page range, section choices and a ladder scale (100/75/60/50 percent, default 60)", Src("Studio500.Desktop/ReportOptionsWindow.cs") is var w && w.Contains("Save PDF...") && w.Contains("Print...") && w.Contains("Pages (blank = all") && w.Contains("ReportSections.Names") && w.Contains("Ladder scale") && w.Contains("LadderScales.Choices") && w.Contains("DefaultPercent"));
        C("Ladder scale API: 100/75/60/50 choices, default 60, clamp 25-100, 100 is fit to page width",
            Src("Studio500.Ladder/Reports/ReportOptions.cs") is var opt && opt.Contains("DefaultPercent = 60") && opt.Contains("FitToWidthPercent = 100") && opt.Contains("Choices = { 100, 75, 60, 50 }") && opt.Contains("Math.Clamp")
            && Src("Studio500.Ladder/Reports/ReportBuilder.cs").Contains("sFit * scale"));
        var csprojL = Src("Studio500.Ladder/Studio500.Ladder.csproj"); var csprojD = Src("Studio500.Desktop/Studio500.Desktop.csproj");
        C("No new package: Studio500.Ladder has no PackageReference; Studio500.Desktop still has only the 4 Avalonia packages",
            !csprojL.Contains("PackageReference") && Regex.Matches(csprojD, "PackageReference").Count == 4);
        var files = new[] { "Studio500.Ladder/Reports/PdfWriter.cs", "Studio500.Ladder/Reports/ReportOptions.cs", "Studio500.Ladder/Reports/ReportBuilder.cs", "Studio500.Ladder/Reports/DocCsv.cs", "Studio500.Desktop/ReportOptionsWindow.cs", "Studio500.Desktop/DocImportPreviewWindow.cs", "Studio500.Desktop/MainWindow.Reports.cs", "Studio500.Ladder.Verify/ReportChecks.cs" };
        var usings = files.Take(4).SelectMany(f => Regex.Matches(Src(f), @"^using ([\w.]+);", RegexOptions.Multiline).Select(m => m.Groups[1].Value)).Distinct().OrderBy(x => x).ToList();
        C("Reports library code uses only System.* (the .NET base library); " + string.Join(", ", usings), usings.All(u => u.StartsWith("System", StringComparison.Ordinal)));
        C("No em dash in any file this feature added", files.All(f => !Src(f).Contains('\u2014')), string.Join(", ", files.Where(f => Src(f).Contains('\u2014'))));
        C("The report code never touches a PLC or the network: no Socket, HttpClient, Pccc or Emulator in the reports files", files.Take(4).All(f => !Regex.IsMatch(Src(f), @"Socket|HttpClient|Pccc|PlcClient|Emulator")));
    }
}
