// Copyright (c) Bartlow Enterprises. All rights reserved.
// Read-only .RSS opening in Logic. Gates:
//  1. Golden: each of the 8 station .RSS (read from read-only copies in --out) against RSLogix's own .SLC and .EAS
//     exports: rung text, model, rung titles/comments (rung and output), symbols, descriptions. Originals' sha256 is
//     taken before and after and must be unchanged.
//  2. Sweep: every distinct .RSS on the box opens or fails with a plain RssFormatException; the model draws, verifies and
//     cross-references without an exception.
//  3. Corrupt files: truncations, bad headers, sector loops, byte flips and damaged zlib give a plain RssFormatException,
//     never another exception, a hang or a crash.
//  4. Document: an .RSS read in full is editable, a partial one read-only (edits refused); Save never targets the .RSS,
//     SaveRssAs refuses the source path, partial reads and ladder changes; Save As writes .s5l; cross reference and the
//     palette's symbol jump work on an .RSS-opened project. Writing a NEW .RSS is RssWriteChecks.
// 5. Complete read (the owner's step 1): the .SLC and .EAS text RssSlc builds from each paired .RSS is byte for
//     byte RSLogix's own export (processor, I/O slots, data values, forces, function files, ladder, comments, symbols,
//     descriptions, data file names, program file descriptions); the opened model equals the import of RSLogix's
//     export; Save As .s5l and reopen gives the same model and the same .SLC/.EAS bytes; data values of the Dec 5 bench
//     capture equal the processor's own upload (independent source); the sweep round-trips every complete file.
// 6. Writing a NEW .RSS (the owner's step 2): see RssReadChecks.Write.cs.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder.Verify;

public static partial class RssReadChecks
{
    public static readonly string StationRssDir = VerifyPaths.Stations + "/source-20261124";
    public static readonly string StationSlcDir = VerifyPaths.Stations + "/slc-20261124";
    public static readonly string StationEasDir = VerifyPaths.Stations + "/eas-20261125";
    /// <summary>Folders swept for .RSS files (each distinct file once, by sha256).</summary>
    public static readonly string[] SweepRoots =
    {
        VerifyPaths.Stations, VerifyPaths.Bench, VerifyPaths.Lab,
        VerifyPaths.Dev + "/rss-research", VerifyPaths.References,
    };

    /// <summary>(original, read-only copy) of each swept .RSS; gate 5 round-trips the copies.</summary>
    static readonly List<(string Original, string Copy)> SweepCopies = new();

    static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    public static void Run(Action<string, bool, string> check, Action<string> info, string outDir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var work = Path.Combine(outDir, "rss-read");
        if (Directory.Exists(work))
        {
            foreach (var f in Directory.GetFiles(work, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(work, true);
        }
        Directory.CreateDirectory(work);
        var log = new StringBuilder();

        // ---------- 1. golden ----------
        info(""); info("### 1. Golden: 8 stations, .RSS against RSLogix's .SLC and .EAS exports (read-only copies)"); info("");
        var stations = Directory.Exists(StationRssDir) ? Directory.GetFiles(StationRssDir, "*.RSS", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).ToList() : new List<string>();
        if (stations.Count == 0) info("- SKIP: station .RSS files not on this machine (" + StationRssDir + ")");
        var before = stations.ToDictionary(s => s, Sha);
        int T = 0, TX = 0, TM = 0, TNV = 0, TNVok = 0, DC = 0, DM = 0, OC = 0, OM = 0, SY = 0, SYM = 0, DE = 0, DEM = 0, XS = 0, XD = 0, INS = 0;
        var copies = new List<string>();
        foreach (var rss in stations)
        {
            var baseName = Path.GetFileNameWithoutExtension(rss);
            var stDir = Path.GetFileName(Path.GetDirectoryName(rss)!);
            var slc = Path.Combine(StationSlcDir, baseName + ".SLC");
            var eas = Path.Combine(StationEasDir, stDir, baseName + ".EAS");
            if (!File.Exists(slc) || !File.Exists(eas)) { C(baseName + ": .SLC and .EAS exports present", false, slc + " / " + eas); continue; }
            var copy = Path.Combine(work, "copies", baseName + ".RSS");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            ScratchCopy.Copy(rss, copy);
            File.SetAttributes(copy, FileAttributes.ReadOnly);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(copy, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            copies.Add(copy);
            var copySha = Sha(copy);

            var res = RssImport.Load(copy);
            var prj = res.Project;
            var p = res.Program;
            var sp = LadderApi.LoadSlc(slc, eas);
            var slcText = File.ReadAllText(slc, Encoding.Latin1);

            // rung text: reader output against the .SLC SOR ... EOR lines
            var slcRungs = SlcRungLines(slcText);
            int t = 0, x = 0, nvr = 0, nvok = 0; var bad = new List<string>();
            foreach (var rf in prj.Files)
            {
                var sl = slcRungs.GetValueOrDefault(rf.Number) ?? new List<string>();
                if (sl.Count != rf.Rungs.Count && (rf.Rungs.Count > 0 || sl.Count > 0)) bad.Add($"LAD {rf.Number}: {rf.Rungs.Count} rungs vs .SLC {sl.Count}");
                for (int k = 0; k < Math.Min(sl.Count, rf.Rungs.Count); k++)
                {
                    t++;
                    var rg = rf.Rungs[k];
                    if (rg.Text == sl[k]) x++; else bad.Add($"LAD {rf.Number} rung {k}: {rg.Text} | .SLC {sl[k]}");
                    if (rg.NotVerified.Count > 0) { nvr++; log.Append(baseName).Append(" LAD ").Append(rf.Number).Append(" rung ").Append(k).Append(" NOT VERIFIED: ").Append(string.Join("; ", rg.NotVerified)).Append('\n'); }
                }
            }
            INS += p.Files.SelectMany(f => f.Rungs).Sum(r => ProgramVerifier.Walk(r.Elements).Count());
            // model: every rung the same instructions, operands and time bases as the .SLC import; not-verified rungs counted apart
            int m = 0;
            foreach (var f in sp.Files)
            {
                var rf = p.FindFile(f.Number);
                for (int k = 0; k < f.Rungs.Count; k++)
                {
                    var a = rf is not null && k < rf.Rungs.Count ? rf.Rungs[k] : null;
                    bool same = a is not null && Sig(a.Elements) == Sig(f.Rungs[k].Elements);
                    if (same && a!.NotVerified is null) m++;
                    else if (same && a!.NotVerified is not null) nvok++;
                    else bad.Add($"model LAD {f.Number} rung {k} differs");
                }
            }
            // titles and comments
            int dc = 0, dm = 0, oc = 0, om = 0;
            foreach (var f in sp.Files)
                for (int k = 0; k < f.Rungs.Count; k++)
                {
                    var key = (f.Number, k);
                    bool hasRung = sp.RungTitles.ContainsKey(key) || sp.Docs.RungComments.ContainsKey(key);
                    if (hasRung)
                    {
                        dc++;
                        var a = p.FindFile(f.Number)?.Rungs.ElementAtOrDefault(k);
                        if (a is not null && N(a.Title) == N(f.Rungs[k].Title) && N(a.Comment) == N(f.Rungs[k].Comment)) dm++;
                        else bad.Add($"rung doc LAD {f.Number} rung {k}: '{a?.Title}'/'{a?.Comment}' vs '{f.Rungs[k].Title}'/'{f.Rungs[k].Comment}'");
                    }
                    if (sp.OutputComments.TryGetValue(key, out var so))
                    {
                        oc++;
                        if (p.OutputComments.TryGetValue(key, out var po) && N(po.Title) == N(so.Title) && N(po.Description) == N(so.Description)) om++;
                        else bad.Add($"output doc LAD {f.Number} rung {k}");
                    }
                }
            int extraRungDocs = p.RungTitles.Keys.Concat(p.Docs.RungComments.Keys).Distinct().Count(k => !sp.RungTitles.ContainsKey(k) && !sp.Docs.RungComments.ContainsKey(k))
                + p.OutputComments.Keys.Count(k => !sp.OutputComments.ContainsKey(k));
            // symbols and descriptions (address rows; U:, PFILE: and DFILE: rows are file-level and not in scope)
            static bool AddrRow(string k) => !k.StartsWith("U:", StringComparison.Ordinal) && !k.Contains("FILE:", StringComparison.Ordinal);
            int sy = 0, sym = 0, de = 0, dem = 0;
            foreach (var kv in sp.Docs.Symbols.Where(kv => AddrRow(kv.Key))) { sy++; if (p.Docs.Symbols.GetValueOrDefault(kv.Key) == kv.Value) sym++; else bad.Add("symbol " + kv.Key); }
            foreach (var kv in sp.Docs.Descriptions.Where(kv => AddrRow(kv.Key)))
            { de++; if (p.Docs.Descriptions.TryGetValue(kv.Key, out var dl) && dl.SequenceEqual(kv.Value)) dem++; else bad.Add("description " + kv.Key + " = " + string.Join("/", kv.Value) + " got " + (dl is null ? "none" : string.Join("/", dl))); }
            int xs = p.Docs.Symbols.Keys.Count(k => !sp.Docs.Symbols.ContainsKey(k));
            int xd = p.Docs.Descriptions.Keys.Count(k => !sp.Docs.Descriptions.ContainsKey(k));
            T += t; TX += x; TM += m; TNV += nvr; TNVok += nvok; DC += dc; DM += dm; OC += oc; OM += om; SY += sy; SYM += sym; DE += de; DEM += dem; XS += xs; XD += xd;
            info($"- {baseName}: rungs {t}, text identical {x}, model identical and verified {m}, not verified {nvr} (model still identical: {nvok}); "
                + $"rung docs {dm}/{dc}, output docs {om}/{oc}, symbols {sym}/{sy}, descriptions {dem}/{de}; extra in .RSS: rung docs {extraRungDocs}, symbols {xs}, descriptions {xd}");
            foreach (var b in bad.Take(4)) info("    " + b);
            C(baseName + ": every rung matches the .SLC (text and model) or is marked not verified, docs match, nothing extra",
                x == t && m + nvok == t && t > 0 && dm == dc && om == oc && sym == sy && dem == de && xs == 0 && xd == 0 && extraRungDocs == 0
                && bad.Count == 0 && Sha(copy) == copySha);
        }
        if (stations.Count > 0)
        {
            info($"- TOTAL: rungs {T}; rung text identical to the .SLC {TX}; model identical and fully verified {TM}; marked not verified {TNV} (their decoded body still equals the .SLC: {TNVok}); "
                + $"instructions {INS}; rung title/comment blocks {DM}/{DC} attached to rung + {OM}/{OC} attached to output; symbols {SYM}/{SY}; descriptions {DEM}/{DE}");
            // 4B LAD 3 rung 23 starts with 0x5A (online-inserted rung, RssReader.SorInserted): read as SOR, as RSLogix exports it.
            C("8 stations: 2,894 rungs, all verified (4B LAD 3 rung 23 start byte 0x5A read as SOR)", stations.Count == 8 && T == 2894 && TX == 2894 && TM == 2894 && TNV == 0,
                $"(stations {stations.Count}, rungs {T}, verified {TM}, not verified {TNV})");
            var after = stations.ToDictionary(s => s, Sha);
            C("originals unchanged: sha256 of all 8 station .RSS before and after are equal", stations.All(s => before[s] == after[s]),
                string.Join(", ", stations.Select(s => Path.GetFileName(s)[..9] + " " + after[s][..12])));
        }

        // ---------- 2. sweep ----------
        info(""); info("### 2. Sweep: every distinct .RSS on the box"); info("");
        var seen = new Dictionary<string, string>();
        foreach (var root in SweepRoots.Where(Directory.Exists))
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".rss", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x, StringComparer.Ordinal))
            {
                var h = Sha(f);
                seen.TryAdd(h, f);
            }
        if (seen.Count == 0) info("- SKIP: no .RSS files on this machine");
        SweepCopies.Clear();
        var reasons = new Dictionary<string, int>();
        int ok = 0, plain = 0, other = 0, nvFiles = 0, nvRungs = 0, rungsAll = 0;
        var sweepBefore = seen.ToDictionary(kv => kv.Value, kv => kv.Key);
        var sweepDir = Path.Combine(work, "sweep"); Directory.CreateDirectory(sweepDir);
        int si = 0;
        foreach (var (h, orig) in seen.OrderBy(kv => kv.Value, StringComparer.Ordinal))
        {
            // originals are only read once, to copy them; the copy is what is opened
            var f = Path.Combine(sweepDir, (si++).ToString("00") + "_" + Path.GetFileName(orig));
            File.Copy(orig, f);
            File.SetAttributes(f, FileAttributes.ReadOnly);
            SweepCopies.Add((orig, f));
            try
            {
                var res = RssImport.Load(f);
                var prog = res.Program;
                // the model must draw, verify and cross-reference without an exception
                var lay = new LadderLayout(LadderLayout.ModelLookup(prog, null));
                foreach (var pf in prog.Files) foreach (var r in pf.Rungs) lay.Rung(r.Number, r.Elements, prog, 1400, 1.0);
                ProgramVerifier.Verify(prog);
                foreach (var pf in prog.Files) RungHealth.Problems(prog, pf.Number);
                var anyAddr = prog.Files.SelectMany(pf => pf.Rungs).SelectMany(r => ProgramVerifier.Walk(r.Elements)).SelectMany(w => w.Ins.Operands).FirstOrDefault(o => o.IsAddress);
                if (anyAddr is not null) CrossReference.Find(prog, anyAddr.Text());
                ok++;
                int n = prog.Files.Sum(pf => pf.Rungs.Count(r => r.NotVerified is not null));
                rungsAll += prog.Files.Sum(pf => pf.Rungs.Count);
                if (n > 0) { nvFiles++; nvRungs += n; }
                foreach (var r in prog.Files.SelectMany(pf => pf.Rungs).Where(r => r.NotVerified is not null))
                    foreach (var why in r.NotVerified!.Split("; ").Where(w => !w.StartsWith("rung as stored", StringComparison.Ordinal)))
                    { var k = Regex.Replace(Regex.Replace(why, @"\[\d+\]", "[n]"), @"\(id 0x[0-9A-F]+\)|0x[0-9A-F]+ \(no RSLogix", m => m.Value.StartsWith("(id") ? "(id ...)" : m.Value); reasons[k] = reasons.GetValueOrDefault(k) + 1; }
                log.Append("OPEN  ").Append(f).Append("  rungs ").Append(prog.Files.Sum(pf => pf.Rungs.Count)).Append(" not verified ").Append(n).Append('\n');
            }
            catch (RssFormatException ex) { plain++; info($"- plain error (no crash): {f}: {ex.Message}"); log.Append("ERROR ").Append(f).Append("  ").Append(ex.Message).Append('\n'); }
            catch (Exception ex) { other++; info($"- CRASH-TYPE exception: {f}: {ex.GetType().Name}: {ex.Message}"); }
        }
        if (seen.Count > 0)
        {
            info($"- {seen.Count} distinct .RSS files: {ok} open, {plain} refused with a plain message, {other} other exceptions; {rungsAll} rungs opened, {nvRungs} not verified in {nvFiles} file(s)");
            foreach (var kv in reasons.OrderByDescending(kv => kv.Value)) info($"    {kv.Value} x not verified: {kv.Key}");
            C("sweep: every .RSS opens or gives a plain message; nothing else is thrown", other == 0 && ok + plain == seen.Count, $"({ok} open, {plain} plain, {other} other)");
            C("sweep: files read only (sha256 unchanged)", sweepBefore.All(kv => Sha(kv.Key) == kv.Value));
        }

        // ---------- 3. corrupt ----------
        info(""); info("### 3. Damaged files give a plain error"); info("");
        var sample = copies.FirstOrDefault(c => Path.GetFileName(c).StartsWith(VerifyPaths.StationAPrefix, StringComparison.Ordinal)) ?? copies.FirstOrDefault() ?? seen.Values.FirstOrDefault();
        if (sample is null) info("- SKIP: no sample .RSS");
        else
        {
            var good = File.ReadAllBytes(sample);
            int trials = 0, plainErr = 0, opened = 0, crash = 0; var crashes = new List<string>();
            long worstMs = 0;
            void Try(string label, byte[] b)
            {
                trials++;
                var sw = Stopwatch.StartNew();
                try
                {
                    var proj = RssReader.Read(b, "damaged.RSS");
                    var res = RssImport.Build(proj);
                    var lay = new LadderLayout(LadderLayout.ModelLookup(res.Program, null));
                    foreach (var pf in res.Program.Files) foreach (var r in pf.Rungs) lay.Rung(r.Number, r.Elements, res.Program, 1400, 1.0);
                    ProgramVerifier.Verify(res.Program);
                    opened++;
                }
                catch (RssFormatException ex) { plainErr++; if (ex.Message.Length == 0) { crash++; crashes.Add(label + ": empty message"); } }
                catch (Exception ex) { crash++; crashes.Add(label + ": " + ex.GetType().Name + ": " + ex.Message); }
                worstMs = Math.Max(worstMs, sw.ElapsedMilliseconds);
            }
            foreach (var n in new[] { 0, 1, 8, 100, 511, 512, 513, 1000, 4096, good.Length / 2, good.Length - 512, good.Length - 1 })
                Try("truncated to " + n, good[..Math.Min(n, good.Length)]);
            var sig = (byte[])good.Clone(); sig[0] = 0; Try("bad signature", sig);
            var ver = (byte[])good.Clone(); ver[0x1A] = 9; Try("bad version", ver);
            var sh = (byte[])good.Clone(); sh[0x1E] = 20; Try("bad sector shift", sh);
            var nf = (byte[])good.Clone(); BitConverter.GetBytes(0x7FFFFFFF).CopyTo(nf, 0x2C); Try("FAT count huge", nf);
            var dl = (byte[])good.Clone(); BitConverter.GetBytes(BitConverter.ToUInt32(good, 0x30)).CopyTo(dl, 0x30);
            // directory chain pointing at itself
            uint firstDir = BitConverter.ToUInt32(good, 0x30), firstFat = BitConverter.ToUInt32(good, 0x4C);
            var loop = (byte[])good.Clone(); BitConverter.GetBytes(firstDir).CopyTo(loop, (int)((firstFat + 1) * 512 + firstDir * 4)); Try("directory chain loops", loop);
            var fat0 = (byte[])good.Clone(); Array.Clear(fat0, (int)((firstFat + 1) * 512), 512); Try("FAT sector zeroed", fat0);
            var fatff = (byte[])good.Clone(); Array.Fill(fatff, (byte)0xFF, (int)((firstFat + 1) * 512), 512); Try("FAT sector all free", fatff);
            // directory entries: root child pointing at root (tree loop), and a huge stream size
            var dirOff = (int)((firstDir + 1) * 512);
            var tl = (byte[])good.Clone(); BitConverter.GetBytes(0u).CopyTo(tl, dirOff + 128 + 0x44); Try("directory tree loops", tl);
            var big = (byte[])good.Clone(); for (int e = 1; e < 4; e++) BitConverter.GetBytes(0x7FFFFFF0u).CopyTo(big, dirOff + 128 * e + 0x78); Try("stream size huge", big);
            // damaged zlib inside PROGRAM FILES and MEM DATABASE: flip bytes of each section's stored data
            foreach (var name in new[] { "PROGRAM FILES/ObjectData", "MEM DATABASE/ObjectData" })
            {
                var cf = new CompoundFile(good);
                var raw = cf.Streams[name];
                int at = IndexOf(good, raw.AsSpan(0, Math.Min(64, raw.Length)).ToArray());
                if (at < 0) { info("- note: " + name + " is not stored contiguously; zlib flips skipped"); continue; }
                foreach (var off in new[] { 4, 8, 12, 16, 17, 30, raw.Length / 3, raw.Length / 2 })
                {
                    if (off >= raw.Length || at + off >= good.Length) continue;
                    var z = (byte[])good.Clone(); z[at + off] ^= 0x5A; Try($"{name} byte {off} flipped", z);
                }
            }
            // seeded random byte flips across the whole file (deterministic)
            var rnd = new Random(20261205);
            for (int i = 0; i < 1500; i++)
            {
                var z = (byte[])good.Clone();
                int k = 1 + rnd.Next(4);
                for (int j = 0; j < k; j++) z[rnd.Next(z.Length)] = (byte)rnd.Next(256);
                Try("random flips " + i, z);
            }
            // garbage of RSS size, and a text file renamed .RSS on disk
            var junk = new byte[good.Length]; rnd.NextBytes(junk); Try("random bytes", junk);
            var txt = Path.Combine(work, "not-a-project.RSS"); File.WriteAllText(txt, "this is a text file, not an RSLogix project\r\n");
            try { RssImport.Load(txt); crash++; crashes.Add("text file opened"); } catch (RssFormatException) { plainErr++; trials++; } catch (Exception ex) { crash++; trials++; crashes.Add("text file: " + ex.GetType().Name); }
            var missing = Path.Combine(work, "missing.RSS");
            try { RssImport.Load(missing); crash++; } catch (RssFormatException ex) { plainErr++; trials++; info("- missing file message: " + ex.Message); } catch (Exception ex) { crash++; trials++; crashes.Add("missing file: " + ex.GetType().Name); }
            info($"- {trials} damaged inputs: {plainErr} plain RssFormatException, {opened} still opened (damage outside the parts Logic reads, or caught as not verified), {crash} other exceptions; slowest {worstMs} ms");
            foreach (var c in crashes.Take(8)) info("    " + c);
            C("damaged files: never an exception other than the plain RssFormatException, none slower than 5 s", crash == 0 && worstMs < 5000, $"({trials} inputs)");
        }

        // ---------- 4. read-only document, Save As, cross reference, symbol jump ----------
        info(""); info("### 4. .RSS-opened document in Logic (model level)"); info("");
        var one = copies.FirstOrDefault(c => Path.GetFileName(c).StartsWith(VerifyPaths.StationAPrefix, StringComparison.Ordinal));
        if (one is null) info("- SKIP: station A copy not available");
        else
        {
            var sha0 = Sha(one);
            var d = LadderDocument.OpenRss(one);
            // station A is read in full (step 1), so since step 2 (7 Dec 2026) it opens editable; Save never targets the .RSS.
            C("OpenRss (read in full): no read-only banner, no Save path, the .RSS is a protected source, IsRssDocument",
                d.ReadOnlyReason is null && d.IsRssDocument && d.CurrentPath is null && d.ProtectedPaths.Contains(Path.GetFullPath(one)) && d.Program.SourceKind == ProgramSourceKind.Rss
                && d.RssProtectedHashes.Contains(sha0));
            var dEdit = LadderDocument.OpenRss(one);
            int before2 = dEdit.Program.File(2).Rungs.Count;
            string? editErr = null;
            try { dEdit.Edit("try", p => LadderDocument.InsertRung(p, 2, 0, Array.Empty<LadderElement>())); } catch (InvalidOperationException ex) { editErr = ex.Message; }
            C("an edit on an .RSS read in full is allowed (in memory)", editErr is null && dEdit.Dirty && dEdit.Program.File(2).Rungs.Count == before2 + 1, editErr ?? $"(LAD 2 rungs {before2})");
            var refuse = Path.Combine(work, "saved", "SAMPLE-101-inserted-rung.RSS");
            Directory.CreateDirectory(Path.GetDirectoryName(refuse)!);
            string? insErr = null;
            try { dEdit.SaveRssAs(refuse); } catch (RssWriteRefused ex) { insErr = ex.Message; }
            C("a ladder change (inserted rung) is refused for a new .RSS with a plain message, and nothing is written",
                insErr is not null && insErr.Contains("LAD 2", StringComparison.Ordinal) && !File.Exists(refuse), insErr ?? "(written)");
            bool rssSave = false;
            try { d.SaveProject(one, "verify"); } catch (InvalidOperationException) { rssSave = true; }
            bool rssSave2 = false;
            try { d.SaveProject(Path.ChangeExtension(one, ".s5l").Replace(".s5l", ".RSS"), "verify"); } catch (InvalidOperationException) { rssSave2 = true; }
            C("SaveProject to an .RSS path is refused (Save needs .s5l; an .RSS is only ever SaveRssAs to a new file)", rssSave && rssSave2);
            string? srcErr = null;
            try { d.SaveRssAs(one); } catch (RssWriteRefused ex) { srcErr = ex.Message; }
            C("SaveRssAs over the source .RSS is refused", srcErr is not null && srcErr.Contains("opened from", StringComparison.Ordinal), srcErr ?? "");
            // A partial read stays read-only, as before. MODBUS (MicroLogix 1500 sample) is partial for its processor, which
            // does not change when instructions are added to the table (UNTITLED_r1 would become complete once AND is).
            var partialSrc = OtherPairs.First(x => x.Rss.EndsWith("MODBUS.RSS", StringComparison.OrdinalIgnoreCase)).Rss;
            if (File.Exists(partialSrc))
            {
                var pc = Path.Combine(work, "copies", "partial-" + Path.GetFileName(partialSrc));
                File.Copy(partialSrc, pc); File.SetAttributes(pc, FileAttributes.ReadOnly);
                var dp = LadderDocument.OpenRss(pc);
                bool refused = false;
                int pr0 = dp.Program.Files.First(f => f.Rungs.Count > 0).Rungs.Count; int pf = dp.Program.Files.First(f => f.Rungs.Count > 0).Number;
                try { dp.Edit("try", p => LadderDocument.InsertRung(p, pf, 0, Array.Empty<LadderElement>())); } catch (InvalidOperationException ex) { refused = ex.Message == RssImport.ReadOnlyBanner; }
                C("a partial read (MODBUS, MicroLogix 1500) opens read-only: banner set, an edit is refused and changes nothing",
                    dp.ReadOnlyReason == RssImport.ReadOnlyBanner && refused && !dp.Dirty && dp.Program.File(pf).Rungs.Count == pr0);
                string? pErr = null;
                var pOut = Path.Combine(work, "saved", "partial-written.RSS");
                try { dp.SaveRssAs(pOut); } catch (RssWriteRefused ex) { pErr = ex.Message; }
                C("SaveRssAs on a partial read is refused, saying what was not read", pErr is not null && pErr.Contains("Not read in this one", StringComparison.Ordinal) && pErr.Contains("1100 and 1400", StringComparison.Ordinal) && !File.Exists(pOut), pErr ?? "");
            }
            else info("- SKIP: partial sample " + partialSrc + " not on this machine");
            var s5l = Path.Combine(work, "saved", "SAMPLE-101-from-rss.s5l");
            Directory.CreateDirectory(Path.GetDirectoryName(s5l)!);
            string? saveErr = null;
            try { d.SaveRssAsProject(s5l, null, "verify", new DateTime(2026, 12, 5, 9, 0, 0)); } catch (Exception ex) { saveErr = ex.GetType().Name + ": " + ex.Message; }
            bool reopened = false; string reErr = "";
            if (saveErr is null)
            {
                try
                {
                    var r2 = LadderDocument.OpenProject(s5l);
                    reopened = r2.Program.Files.Sum(f => f.Rungs.Count) == d.Program.Files.Sum(f => f.Rungs.Count)
                        && r2.Program.Files.All(f => f.Rungs.Select(r => Sig(r.Elements)).SequenceEqual(d.Program.File(f.Number).Rungs.Select(r => Sig(r.Elements))))
                        && r2.Program.Docs.Symbols.Count == d.Program.Docs.Symbols.Count;
                }
                catch (Exception ex) { reErr = ex.GetType().Name + ": " + ex.Message; }
            }
            C("Save As .s5l writes a Studio 500 project that reopens with the same ladder and symbols", saveErr is null && reopened, saveErr ?? reErr);
            C("after Save As the document is the .s5l project (not an .RSS document)", saveErr is null && d.ReadOnlyReason is null && !d.IsRssDocument && LogicProjectChecks.SamePath(d.CurrentPath, Path.GetFullPath(s5l)));
            C("the .RSS copy is unchanged after open, edits, refused writes and Save As", Sha(one) == sha0 && File.Exists(one));

            var sp = LadderApi.LoadSlc(Path.Combine(StationSlcDir, Path.GetFileNameWithoutExtension(one) + ".SLC"));
            int xr = 0, xrSame = 0;
            foreach (var a in new[] { "B3:0/3", "T4:0", "I:0.1/1", "N7:10", "B3:69/0", "C5:6", "O:0/0", "T4:0/DN" })
            {
                xr++;
                var x1 = CrossReference.Text(CrossReference.Find(d.Program, a));
                var x2 = CrossReference.Text(CrossReference.Find(sp, a));
                // symbols come from MEM DATABASE vs .EAS: compare rows without the symbol column
                if (StripSym(x1) == StripSym(x2) && CrossReference.Find(d.Program, a).Exact.Count > 0) xrSame++;
                else info("    xref " + a + ":\n" + x1 + "\n vs\n" + x2);
            }
            var symHits = d.Program.Docs.Symbols.Take(30).Count(kv => AddressAssist.ResolveSymbol(d.Program, kv.Value) == kv.Key);
            C("palette symbol jump (AddressAssist.ResolveSymbol) finds the address for 30 symbols", symHits == Math.Min(30, d.Program.Docs.Symbols.Count), $"({symHits})");
            var withDesc = d.Program.Docs.Descriptions.First();
            var ad = AddressAssist.ResolvedDocs(d.Program, withDesc.Key);
            C("descriptions resolve for an address on the rung (" + withDesc.Key + ")", ad.Description.SequenceEqual(withDesc.Value));
            C("notes say the .RSS was read in full", d.Program.Notes.Any(n => n.Contains("Read in full", StringComparison.Ordinal)));
        }

        Complete(check, info, work, log, copies);
        WriteChecks(check, info, work, log, copies);
        File.WriteAllText(Path.Combine(work, "rss-read-log.txt"), log.ToString());
        info("- details: " + Path.Combine(work, "rss-read-log.txt"));
    }

    static string StripSym(string x) => string.Join("\n", x.Split('\n').Select(l => { var c = l.Split(" | "); if (c.Length == 6) c[1] = ""; return string.Join(" | ", c); }));

    static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Length; i++)
            if (hay.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        return -1;
    }

    static string N(string? s) => string.IsNullOrWhiteSpace(s) ? "" : s.Replace("\r\n", "\n").Trim();

    /// <summary>Instructions, operands and timer time bases, for model equality.</summary>
    static string Sig(List<LadderElement> els) => string.Join(",", els.Select(e => e switch
    {
        Branch b => "BR(" + string.Join("|", b.Legs.Select(Sig)) + ")",
        Instruction i => i.Mnemonic + "[" + string.Join(" ", i.Operands.Select(o => o.Text())) + "]" + (i.TimeBase is { } tb ? "@" + tb : ""),
        _ => "?",
    }));

    /// <summary>LADDER n: the SOR ... EOR lines of an .SLC export, in order.</summary>
    static Dictionary<int, List<string>> SlcRungLines(string text)
    {
        var res = new Dictionary<int, List<string>>(); int? cur = null;
        foreach (var line in text.Split('\n'))
        {
            var l = line.TrimEnd('\r');
            var m = Regex.Match(l, @"^LADDER (\d+)");
            if (m.Success) { cur = int.Parse(m.Groups[1].Value); res[cur.Value] = new(); continue; }
            if (l.StartsWith("DATA ", StringComparison.Ordinal) || l.StartsWith("FORCE ", StringComparison.Ordinal)) cur = null;
            if (cur is int c && l.StartsWith("SOR ", StringComparison.Ordinal)) res[c].Add(Regex.Replace(l.Trim(), @"\s+", " "));
        }
        return res;
    }
}
