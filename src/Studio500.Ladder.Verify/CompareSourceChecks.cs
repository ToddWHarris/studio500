// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section 26 (continued), compare-gaps-20261205 second round: the I/O configuration, processor name and force table that Logic's
// read-only .RSS reader and upload reader now bring in (RssFacts, UploadFacts), proven against real files:
//   - the 8 station .RSS against RSLogix 500's own .SLC exports of the same projects (SLOT lines, PROJECT line, FORCE sections),
//   - BENCH_R0_BAK001.RSS against BENCH_R0_ML1100.SLC,
//   - every distinct .RSS on this box (the reader's own cross-checks: force words equal the I/O words),
//   - the bench upload folders (A1 and A2 force files, SYS 0 name).
// Programs are opened from read-only copies and the originals' sha256 are compared before and after. Nothing is written to a source.
// A forced value is NOT proven by any .RSS sample, so those checks build the bytes in memory (marked "constructed") and test the rule
// that an unproven force word is refused rather than guessed.
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Studio500.Ladder;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder.Verify;

static class CompareSourceChecks
{
    delegate void Ck(string label, bool ok, string? detail = "");
    static string Sha(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));

    static string ReadOnlyFile(string src, string dir)
    {
        Directory.CreateDirectory(dir);
        var to = Path.Combine(dir, Path.GetFileName(src));
        ScratchCopy.Copy(src, to, true);
        File.SetAttributes(to, FileAttributes.ReadOnly);
        return to;
    }

    static Func<string, byte[]?> Sections(byte[] rssBytes, Dictionary<string, byte[]>? patch = null)
    {
        var streams = new CompoundFile(rssBytes).Streams;
        return name => patch is not null && patch.TryGetValue(name, out var pb) ? pb
            : streams.TryGetValue(name + "/ObjectData", out var raw) ? RssReader.Unpack(raw, name) : null;
    }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string slc, string? uploadFolder, string? rssPath, string tmp)
    {
        Ck C = (l, c, d) => C3(l, c, d ?? "");
        Info("compare sources (compare-gaps-20261205, round 2): I/O configuration, processor name and force table read from an .RSS and an upload folder, proven against real files.");
        var ro = Path.Combine(tmp, "src-ro");

        // ---- 1. the 8 station .RSS against RSLogix's .SLC exports
        var rssFiles = Directory.Exists(RssReadChecks.StationRssDir) ? Directory.GetFiles(RssReadChecks.StationRssDir, "*.RSS", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).ToList() : new List<string>();
        if (rssFiles.Count == 0) Info("- SKIP: station .RSS files not on this machine (" + RssReadChecks.StationRssDir + ")");
        else
        {
            int ioOk = 0, forceOk = 0, nameOk = 0, slotsTotal = 0, wordsTotal = 0, tried = 0;
            var origSha = rssFiles.ToDictionary(x => x, Sha);
            foreach (var f in rssFiles)
            {
                string stem = Path.GetFileNameWithoutExtension(f), slcPath = Path.Combine(RssReadChecks.StationSlcDir, stem + ".SLC");
                if (!File.Exists(slcPath)) { C(stem + ": RSLogix .SLC export present", false, slcPath); continue; }
                tried++;
                var copy = ReadOnlyFile(f, Path.Combine(ro, "stations"));
                var rp = RssImport.Load(copy).Program;
                var sp = LadderApi.LoadSlc(slcPath);
                var facts = rp.Facts!;
                var hdr = ProjectCompare.IoSlotsOf(sp)!;
                bool io = facts.IoSlots is { } sl && sl.Count == hdr.Count && sl.All(s => hdr.TryGetValue(s.Slot, out var h) && h.InWords == s.ScanIn && h.OutWords == s.ScanOut && (s.Slot != 0 || h.ConfigWords == s.GFile))
                          && sl.Where(s => s.Slot > 0).All(s => s.Catalog == hdr[s.Slot].Catalog && s.Description == hdr[s.Slot].Description) && sl[0].CardCode == 526;
                var cmp = ProjectCompare.Compare(sp, rp, "RSLogix .SLC", ".RSS");
                bool force = facts.Forces is { } fs && sp.ForceSections.Count == fs.Count
                             && sp.ForceSections.All(a => fs.FirstOrDefault(b => b.Io == a.Io && b.Slot == a.Slot) is { } b && b.Words.SequenceEqual(a.Words));
                C(stem[..Math.Min(10, stem.Length)] + ": I/O slots (slot, SCAN_IN, SCAN_OUT, slot 0 G_FILE, slot 0 card code 526, card catalog and description) equal the .SLC SLOT lines", io, string.Join(",", facts.IoSlots?.Select(s => s.Slot + ":" + s.ScanIn + "/" + s.ScanOut) ?? new[] { facts.IoNote ?? "?" }));
                C(stem[..Math.Min(10, stem.Length)] + ": every force section and word equals the .SLC FORCE sections (same sections, same word count, ON 0000 OFF FFFF)", force, facts.ForcesNote);
                C(stem[..Math.Min(10, stem.Length)] + ": Compare of the .SLC against the .RSS compares I/O and forces and finds none of either", cmp.IoNotCompared is null && cmp.Io.Count == 0 && cmp.IoSlotsCompared == hdr.Count && cmp.ForcesNotCompared is null && cmp.Forces.Count == 0 && cmp.ForcesScope is null, cmp.Summary);
                bool nm = facts.ProcessorName == sp.Name && cmp.Processor.First(p => p.Item == "Processor name") is { Compared: true, Differs: false };
                C(stem[..Math.Min(10, stem.Length)] + ": processor name equals the .SLC PROJECT line (" + sp.Name + ")", nm);
                if (io) ioOk++; if (force) forceOk++; if (nm) nameOk++; slotsTotal += facts.IoSlots?.Count ?? 0; wordsTotal += facts.Forces?.Sum(s => s.Words.Count) ?? 0;
            }
            Info($"- stations: {tried} .RSS against their .SLC: I/O equal {ioOk}/{tried} ({slotsTotal} slots), force sections equal {forceOk}/{tried} ({wordsTotal} force words), processor name equal {nameOk}/{tried}.");
            C("stations: the original .RSS files are unchanged (sha256 equal)", rssFiles.All(x => Sha(x) == origSha[x]), rssFiles.Count + " files");
        }

        // ---- 2. the bench .RSS (BENCH_R0_BAK001) against BENCH_R0_ML1100.SLC
        var bench = FindUp("samples", "BENCH_R0", "BENCH_R0_ML1100.SLC");
        if (rssPath is not null && File.Exists(rssPath) && bench is not null)
        {
            string benchSha = Sha(rssPath);
            var rb = ReadOnlyFile(rssPath, Path.Combine(ro, "bench"));
            var rp = RssImport.Load(rb).Program;
            var sp = LadderApi.LoadSlc(ReadOnlyFile(bench, Path.Combine(ro, "benchslc")));
            var cmp = ProjectCompare.Compare(sp, rp, "BENCH_R0_ML1100.SLC", ".RSS");
            C("bench: the compare notes say why bulletin, series and catalog are not compared for an .RSS", cmp.Notes.Any(n => n.Contains("no field was found that holds the processor type")));
            C("bench: the .RSS slot 0 (SCAN_IN 8, SCAN_OUT 6, G_FILE 17, card code 526) equals the BENCH_R0_ML1100.SLC SLOT lines", cmp.IoNotCompared is null && cmp.Io.Count == 0 && cmp.IoSlotsCompared == 1, cmp.Summary);
            C("bench: the processor name ML1100 equals the .SLC PROJECT line", rp.Facts!.ProcessorName == "ML1100" && sp.Name == "ML1100");
            C("bench: the original bench .RSS is unchanged (sha256 equal) and the copy is read-only", Sha(rssPath) == benchSha && new FileInfo(rb).IsReadOnly);
        }
        else Info("- SKIP: bench .RSS against BENCH_R0_ML1100.SLC (no --compare-rss file or no bench sample)");

        // ---- 3. every distinct .RSS on this box
        var seen = new HashSet<string>(); int n = 0, ioRead = 0, forcesRead = 0, ioOld = 0, bad = 0; var badNames = new List<string>(); var unread = new List<string>();
        foreach (var root in RssReadChecks.SweepRoots.Concat(new[] { VerifyPaths.Dev + "/rss-research/samples" }).Where(Directory.Exists))
            foreach (var f in Directory.EnumerateFiles(root, "*.RSS", SearchOption.AllDirectories))
            {
                byte[] bytes; try { bytes = File.ReadAllBytes(f); } catch (IOException) { continue; }
                if (!seen.Add(Convert.ToHexString(SHA256.HashData(bytes)))) continue;
                SourceFacts? fa;
                try { fa = RssFacts.Read(Sections(bytes)); } catch (Exception ex) when (ex is RssFormatException or IOException or InvalidDataException or ArgumentException) { continue; }   // not a project (the sweep of RssReadChecks covers those)
                n++;
                if (fa.IoSlots is not null) ioRead++;
                else { if (fa.IoNote is null || fa.ForcesNote is null || fa.Forces is not null) { bad++; badNames.Add(Path.GetFileName(f) + ": not read without a reason"); } else unread.Add(Path.GetFileName(f) + ": " + fa.IoNote); continue; }
                if (fa.Forces is not null)
                {
                    forcesRead++;
                    int wo = fa.Forces.Where(s => s.Io == 'O').Sum(s => s.Words.Count), wi = fa.Forces.Where(s => s.Io == 'I').Sum(s => s.Words.Count);
                    if (wo != fa.IoSlots!.Sum(s => s.ScanOut) || wi != fa.IoSlots.Sum(s => s.ScanIn) || fa.Forces.Any(s => s.AnyForce)) { bad++; badNames.Add(Path.GetFileName(f) + ": force words do not fit the slots"); }
                }
                else { bad++; badNames.Add(Path.GetFileName(f) + ": " + fa.ForcesNote); }
                if (fa.IoSlots is { } s0 && s0[0].GFile is null) ioOld++;
            }
        if (n == 0) Info("- SKIP: no .RSS files to sweep on this machine");
        else
        {
            Info($"- sweep: {n} distinct .RSS files, I/O read {ioRead}, force table read {forcesRead}, {ioOld} of them an older file version (slot 0 G_FILE and card code not read); {unread.Count} left unread with a reason (file version no sample has): " + string.Join("; ", unread.Take(20)));
            C("sweep: every distinct .RSS is either read (I/O slots, force words equal to the I/O words, nothing forced) or left unread with a reason; none is read wrongly", bad == 0 && ioRead + unread.Count == n, string.Join(" | ", badNames.Take(4)) + $" read {ioRead} unread {unread.Count} of {n}");
        }

        // ---- 4. rules for what is not proven (bytes constructed in memory from a real .RSS; nothing is written)
        if (rssPath is not null && File.Exists(rssPath))
        {
            var bytes = File.ReadAllBytes(rssPath);
            var data = (byte[])Sections(bytes)("DATA FILES")!.Clone();
            // OUTPUT's pairs end 3 bytes before the length-prefixed name; make word 0 "forced ON bit 3"
            int p = data.AsSpan().IndexOf(new byte[] { 6, (byte)'O', (byte)'U', (byte)'T', (byte)'P', (byte)'U', (byte)'T' });
            int nO = RssFacts.Read(Sections(bytes)).Forces!.Where(s => s.Io == 'O').Sum(s => s.Words.Count);
            data[p - 3 - 4 * nO] = 0x08;
            var forced = RssFacts.Read(Sections(bytes, new() { ["DATA FILES"] = data }));
            C("constructed: an .RSS force word that is not 0000/FFFF is refused (no sample has a forced value), the force table is 'not read' and the reason says so", forced.Forces is null && forced.ForcesNote is { } fnote && fnote.Contains("not 0000/FFFF") && forced.IoSlots is not null, forced.ForcesNote);
            var io = (byte[])Sections(bytes)("IO CONFIGURATION")!.Clone(); io[0x0D] = 0x40;
            var badVer = RssFacts.Read(Sections(bytes, new() { ["IO CONFIGURATION"] = io }));
            C("constructed: an IO CONFIGURATION with a file version no sample has is not read, and neither are the forces that depend on it", badVer.IoSlots is null && badVer.Forces is null && badVer.IoNote!.Contains("file version 0x40"), badVer.IoNote);
            var io2 = (byte[])Sections(bytes)("IO CONFIGURATION")!.Clone(); io2[0x0F] = 2;
            C("constructed: a slot count that does not fit the section length is not read", RssFacts.Read(Sections(bytes, new() { ["IO CONFIGURATION"] = io2 })).IoSlots is null);
            var cut = Sections(bytes, new() { ["DATA FILES"] = data[..(p - 20)] });
            C("constructed: a DATA FILES section cut short does not throw and is 'not read'", RssFacts.Read(cut).Forces is null);
        }

        // ---- 5. upload folders
        if (uploadFolder is not null && Directory.Exists(uploadFolder))
        {
            var (up, _) = CompareSources.Open(uploadFolder);
            var fa = up.Facts!;
            C("upload: the processor name is the SYS 0 name (ML1100)", fa.ProcessorName == "ML1100" && up.Name == "ML1100");
            C("upload: the force files (A1 4 pairs, A2 6 pairs on the ML1100) are read as slot 0, all 0000/FFFF, nothing forced", fa.Forces is { Count: 2 } fs && fs[0].Words.Count == 4 && fs[1].Words.Count == 6 && fs.All(s => !s.AnyForce) && fa.ForcesCovered!.SetEquals(new[] { ('O', 0), ('I', 0) }), fa.ForcesNote);
            C("upload: the I/O configuration is not read, and the reason says why (no sample has an expansion card)", fa.IoSlots is null && fa.IoNote is { } n1 && n1.Contains("expansion card"), fa.IoNote);
            var bsp = bench is null ? null : LadderApi.LoadSlc(ReadOnlyFile(bench, Path.Combine(ro, "benchslc2")));
            if (bsp is not null)
            {
                var c = ProjectCompare.Compare(bsp, up, "BENCH_R0_ML1100.SLC", "upload");
                C("upload: the bench .SLC against the bench upload compares forces for slot 0 (none on either side) and I/O is 'not compared' with the reason", c.ForcesNotCompared is null && c.Forces.Count == 0 && c.ForcesScope is not null && c.IoNotCompared is not null && c.IoNotCompared.Contains("expansion card"), c.ForcesScope);
                C("upload: the processor name is compared against the .SLC PROJECT line and is equal", c.Processor.First(p => p.Item == "Processor name") is { Compared: true, Differs: false });
            }
            // constructed forced upload: the live folder copied to a temp folder, A1 pair 0 = ON bit 3 (the decoding the online force table already uses)
            var cp = Path.Combine(tmp, "upload-forced"); Directory.CreateDirectory(cp);
            foreach (var f in Directory.GetFiles(uploadFolder)) ScratchCopy.Copy(f, Path.Combine(cp, Path.GetFileName(f)), true);
            var a1 = Directory.GetFiles(cp, "file00_typeA1*").Single(); var b = File.ReadAllBytes(a1); b[0] = 0x08; File.WriteAllBytes(a1, b);
            var fu = LadderApi.LoadUpload(cp);
            var fl = ForceList.Project(fu);   // Project reads ForceSections: an upload's are not there on purpose
            var res = ProjectCompare.Compare(Variant1A(slc), fu, "station A with forces", "constructed upload");
            C("constructed: an upload whose A1 pair 0 has ON bit 3 shows exactly O:0/3 Forced ON, and Compare against a project with that force and I:0/5 forced OFF has one difference (I:0/5)", fl.Count == 0 && fu.Facts!.Forces!.First(s => s.Io == 'O').ForcedOn(0) == 8 && res.Forces is [{ Address: "I:0/5", Left: "Forced OFF", Right: "(no force)" }] && res.ForcesBase == 2 && res.ForcesCompare == 1, string.Join("; ", res.Forces.Select(d => d.Address + " " + d.Left + " | " + d.Right)));
            var rep = ProjectCompare.Report(res);
            // an ML1100 upload holds 4 output and 6 input words for slot 0, the SLC SLOT line scans 6 and 8: a force on a word the upload does not hold is not a difference
            var far = Variant1A(slc); ForceTable.Set(far, 'I', 0, 7, 2, "1", 8);
            var rfar = ProjectCompare.Compare(far, fu, "station A with I:0.7/2 forced", "constructed upload");
            C("constructed: a force on I:0 word 7 (the upload holds words 0 to 5) is not reported as a difference, and the scope says words 0 to 5 and how many bits were left out", rfar.Forces.All(d => !d.Address.StartsWith("I:0.7")) && rfar.ForcesScope is { } sc && sc.Contains("I:0 (words 0 to 5)") && sc.Contains("O:0 (words 0 to 3)") && sc.Contains("1 forced bit(s) outside them"), rfar.ForcesScope);
            C("constructed: the report states the slot 0 scope of the upload force compare", rep.Contains("Forces compared for", StringComparison.Ordinal));
        }
        else Info("- SKIP: upload source checks (no --compare-upload folder given)");
        // fixtures: the ML1400 uploads in the repo
        var fx = FindUpDir("src", "Studio500.Ladder.Verify", "fixtures");
        if (fx is not null)
        {
            int ok = 0, tot = 0; var why = new List<string>();
            foreach (var d in Directory.GetDirectories(fx, "bench-1400-*"))
            {
                // Logic's upload reader cannot decode the 1400 ladder opcodes, so the facts are read from SYS 0 and the force files directly (UploadFacts).
                var sysFile = Directory.GetFiles(d).FirstOrDefault(x => Path.GetFileName(x).StartsWith("file00_type03", StringComparison.OrdinalIgnoreCase));
                if (sysFile is null) continue;
                tot++;
                var sys0 = File.ReadAllBytes(sysFile);
                int z = Array.IndexOf(sys0, (byte)0, 0, 18); if (z < 0) z = 18;
                var fa = UploadFacts.Read(d, BinaryCodec.ParseDirectory(sys0), sys0, System.Text.Encoding.ASCII.GetString(sys0, 0, z).Trim());
                bool good = fa.Forces is null ? fa.ForcesNote is not null : fa.Forces.Count == 2 && fa.Forces[0].Words.Count == 6 && fa.Forces[1].Words.Count == 8 && fa.Forces.All(s => !s.AnyForce);
                if (good) ok++; else why.Add(Path.GetFileName(d) + ": " + fa.ForcesNote);
            }
            Info($"- ML1400 upload fixtures: {tot} folders, force table read as 6 O words and 8 I words (all unforced) or reported as not in the upload: {ok}/{tot}");
            C("ML1400 upload fixtures: A1 has 6 pairs and A2 8 pairs (slot 0 of the 1400), unforced, or the folder has no force files and says so", tot > 0 && ok == tot, string.Join("; ", why));
        }
        else Info("- SKIP: ML1400 upload fixtures not found");
    }

    static LadderProgram Variant1A(string slc)
    {
        var (_, prog) = LogicProject.Import(slc, "verify");
        var p = prog.Clone();
        ForceTable.Set(p, 'O', 0, 0, 3, "1", 1); ForceTable.Set(p, 'I', 0, 0, 5, "0", 1);
        return p;
    }

    static string? FindUp(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            var p = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(p)) return p;
        }
        return null;
    }

    static string? FindUpDir(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            var p = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (Directory.Exists(p)) return p;
        }
        return null;
    }
}
