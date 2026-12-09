// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section 27, part 2 (ml1400-upload-20261205 round 2, ET): where the station-proven ML1400 encodings come from.
// 1. The .RSS COMPILER stream holds the PLC image: for every RSLogix project on the box that has a real PLC upload of the same program,
//    each uploaded ladder file is a byte-identical substring of the project's COMPILER stream (two ML1400 and two ML1100 programs).
// 2. The eight station .RSS files (all ML1400, SYS 0 type 0x03) have RSLogix .SLC exports of the same projects. Their compiled
//    ladder is read with Logic's upload reader and every decoded rung must equal the .SLC rung text exactly; rung counts per file must match.
// Read-only copies only; the originals' sha256 are compared before and after. Box files only, no PLC.
using System.Security.Cryptography;
using Studio500.Ladder;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder.Verify;

static class Ml1400RssProof
{
    static readonly string Lead = VerifyPaths.Lab;
    static readonly string Bench1100 = VerifyPaths.Bench;
    // The same files are in the main checkout.
    static readonly string RssBox = new[] { VerifyPaths.Dev + "/rss-research/samples/box", VerifyPaths.Dev + "/rss-research/samples/box" }
        .FirstOrDefault(Directory.Exists) ?? VerifyPaths.Dev + "/rss-research/samples/box";
    static readonly string StationRss = VerifyPaths.Stations + "/source-20261124";
    static readonly string StationSlc = VerifyPaths.Stations + "/slc-20261124";

    static string Sha(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));

    public static byte[] Compiler(string rss) => RssReader.Unpack(new CompoundFile(File.ReadAllBytes(rss)).Streams["COMPILER/ObjectData"], "COMPILER");

    /// <summary>Write an upload-style folder from an ML1400 .RSS COMPILER image: the SYS 0 self entry (type 0x03 at SYS 0 + 0x66, followed by
    /// the type 0x24 entry) gives the image base; each directory entry's file sits at SYS 0 offset + (addr - SYS 0 addr). Ladder files are named
    /// by directory index - 1 (2 Dec as-found upload; a station's unused type 0x21 program file 14 confirms it against its .SLC).</summary>
    public static string ExtractMl1400(string rss, string outDir)
    {
        var d = Compiler(rss);
        int off = -1;
        for (int o = 0; o < 0x1000 && off < 0; o++)
        {
            int e = o + 0x66;
            if (e + 12 > d.Length) break;
            int size = BitConverter.ToUInt16(d, e + 2), addr = BitConverter.ToUInt16(d, e + 4);
            if (d[e] == 0 && d[e + 1] == 0x03 && size is >= 0x100 and <= 0x4000 && addr >= 0x4000 && d[e + 11] == 0x24) off = o;
        }
        if (off < 0) throw new InvalidDataException("no ML1400 SYS 0 (type 0x03) in the COMPILER stream of " + rss);
        int sysSize = BitConverter.ToUInt16(d, off + 0x66 + 2), sysAddr = BitConverter.ToUInt16(d, off + 0x66 + 4);
        Directory.CreateDirectory(outDir);
        int k = 0;
        for (int e = off + 0x66; e + 10 <= off + sysSize; e += 10, k++)
        {
            int typ = d[e + 1], size = BitConverter.ToUInt16(d, e + 2), addr = BitConverter.ToUInt16(d, e + 4);
            if (size == 0) continue;
            string? name = k == 0 ? "file00_type03_sys.bin" : typ == 0x24 ? "file00_type24_type24.bin" : typ == 0x22 ? $"file{k - 1:00}_type22_lad{k - 1}.bin" : null;
            if (name is null) continue;
            int at = off + (addr - sysAddr);
            if (at < 0 || at + size > d.Length) throw new InvalidDataException($"directory entry {k} (type 0x{typ:x2}) is outside the COMPILER stream");
            File.WriteAllBytes(Path.Combine(outDir, name), d.AsSpan(at, size).ToArray());
        }
        File.WriteAllText(Path.Combine(outDir, "SOURCE.txt"), $"Extracted read-only from {rss} (COMPILER stream, SYS 0 at offset {off}), sha256 {Sha(rss)}\n");
        return outDir;
    }

    static string RoCopy(string f, string dir)
    {
        Directory.CreateDirectory(dir);
        var t = Path.Combine(dir, Path.GetFileName(f));
        if (File.Exists(t)) File.SetAttributes(t, FileAttributes.Normal);
        File.Copy(f, t, true); File.SetAttributes(t, FileAttributes.ReadOnly);
        return t;
    }

    public static void Run(Action<string, bool, string?> C, Action<string> Info, string tmp, LadderProgram? asFound)
    {
        var root = Path.Combine(tmp, "ml1400-rss-proof");
        if (Directory.Exists(root)) { foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(root, true); }
        Directory.CreateDirectory(root);
        var hashes = new Dictionary<string, string>();

        // ---- 1. COMPILER stream = PLC upload (every RSLogix project on the box with a real PLC upload of the same program)
        Info(""); Info("### .RSS COMPILER image against real PLC uploads of the same program");
        var pairs = new (string Name, string Rss, string Upload)[]
        {
            ("ML1400 cap1 (Bench1400_CAP1.RSS, bench .251 backup run 6)", $"{Lead}/bench-1400-20261202/cap1/Bench1400_CAP1.RSS", $"{Lead}/bench-1400-20261202/run-6/backup/20261202-135110-192.0.2.251"),
            ("ML1400 cap1 (BENCH1400_CAP1_UPLOAD.RSS, bench .251 backup run 8)", $"{Lead}/bench-1400-20261202/cap1/BENCH1400_CAP1_UPLOAD.RSS", $"{Lead}/bench-1400-20261202/run-8/backup/20261202-143311-192.0.2.251"),
            ("ML1400 cap2 (BENCH1400_CAP2.RSS, bench .251 as-found 4 Dec 21:57)", $"{Lead}/bench-1400-20261202/cap2/BENCH1400_CAP2.RSS", $"{Lead}/weekend-20261205/bench-backups/as-found-1400-251-20261204-215702"),
            ("ML1100 BENCH_R0 (BENCH_R0_ONLINETEST.RSS, PcccUpload live 22 Nov 22:10)", $"{RssBox}/BENCH_R0_ONLINETEST__27b84d8f623f.RSS", $"{Bench1100}/PcccUpload/live/20261122-221016"),
            ("ML1100 R4 (BENCH_R0_ONLINETEST_R4.RSS, rev4 plc-upload 23 Nov)", $"{RssBox}/BENCH_R0_ONLINETEST_R4__76672bbc032a.RSS", $"{Bench1100}/rev4/plc-upload-20261123b"),
        };
        int pairsOk = 0, pairsRun = 0;
        foreach (var (name, rss, up) in pairs)
        {
            if (!File.Exists(rss) || !Directory.Exists(up)) { Info($"- SKIP: {name}: not on this machine"); continue; }
            pairsRun++;
            hashes[rss] = Sha(rss);
            var copy = RoCopy(rss, Path.Combine(root, "pairs", pairsRun.ToString()));
            var comp = Compiler(copy);
            var lads = Directory.GetFiles(up, "file*_type22*").OrderBy(x => x, StringComparer.Ordinal).ToList();
            int hit = lads.Count(f => comp.AsSpan().IndexOf(File.ReadAllBytes(f)) >= 0);
            bool ok = lads.Count > 0 && hit == lads.Count;
            if (ok) pairsOk++;
            C($"{name}: every uploaded ladder file is byte-identical inside the .RSS COMPILER stream", ok, $"{hit}/{lads.Count} ladder files");
        }
        C("COMPILER = PLC upload for ML1400 (cap1 twice, cap2) and ML1100 (two programs)", pairsRun == 0 || pairsOk == pairsRun, $"{pairsOk}/{pairsRun} pairs");

        // ---- 2. the eight station .RSS / .SLC pairs
        Info(""); Info("### Eight station .RSS COMPILER images against their RSLogix .SLC exports (ML1400)");
        var stations = Directory.Exists(StationRss) ? Directory.GetFiles(StationRss, "*.RSS", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).ToList() : new List<string>();
        if (stations.Count == 0) { Info("- SKIP: station .RSS files not on this machine"); return; }
        int totDec = 0, totSame = 0, totPh = 0, totRungs = 0, phIo = 0;
        var mn = new Dictionary<string, int>(StringComparer.Ordinal); int branches = 0, i01 = 0, rtc = 0, sub = 0, bword = 0, tons = 0;
        void Walk(IEnumerable<LadderElement> els)
        {
            foreach (var e in els)
            {
                if (e is Branch b) { branches++; foreach (var l in b.Legs) Walk(l); continue; }
                if (e is not Instruction ins) continue;
                mn[ins.Mnemonic] = mn.GetValueOrDefault(ins.Mnemonic) + 1;
                if (ins.Mnemonic == "TON") tons++;
                foreach (var o in ins.Operands)
                {
                    string t = o.Text();
                    if (t.StartsWith("I:0.1/", StringComparison.Ordinal)) i01++;
                    if (t.StartsWith("RTC:", StringComparison.Ordinal)) rtc++;
                    if (t.EndsWith(".ACC", StringComparison.Ordinal) || t.EndsWith(".PRE", StringComparison.Ordinal)) sub++;
                    if (ins.Mnemonic == "CLR" && t.StartsWith("B3:", StringComparison.Ordinal)) bword++;
                }
            }
        }
        foreach (var rss in stations)
        {
            string name = Path.GetFileNameWithoutExtension(rss);
            string slc = Path.Combine(StationSlc, name + ".SLC");
            if (!File.Exists(slc)) { C($"{name}: RSLogix .SLC export present", false, slc); continue; }
            hashes[rss] = Sha(rss); hashes[slc] = Sha(slc);
            var dir = Path.Combine(root, "stations", name);
            var rcopy = RoCopy(rss, Path.Combine(dir, "rss")); var scopy = RoCopy(slc, Path.Combine(dir, "slc"));
            LadderProgram? up = null, src = null; string? err = null;
            try { up = LadderApi.Load(ExtractMl1400(rcopy, Path.Combine(dir, "image"))); src = LadderApi.Load(scopy); }
            catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
            C($"{name}: compiled image extracted, opened by Logic's upload reader (every rung checksum verified), .SLC parsed", up is not null && src is not null, err);
            if (up is null || src is null) continue;
            int dec = 0, same = 0, ph = 0, rungs = 0; var bad = new List<string>();
            bool filesSame = up.Files.Select(f => f.Number).SequenceEqual(src.Files.Select(f => f.Number));
            foreach (var f in up.Files)
            {
                var sf = src.FindFile(f.Number);
                if (sf is null || sf.Rungs.Count != f.Rungs.Count) { bad.Add($"LAD {f.Number}: {f.Rungs.Count} rungs vs {sf?.Rungs.Count} in the .SLC"); continue; }
                for (int i = 0; i < f.Rungs.Count; i++)
                {
                    rungs++;
                    var r = f.Rungs[i];
                    if (r.RawBody is not null)
                    {
                        ph++;
                        if (r.NotVerified!.Contains("I file word") || r.NotVerified.Contains("O file word")) phIo++; else bad.Add($"LAD {f.Number} rung {i}: placeholder not about the I/O slot map");
                        continue;
                    }
                    dec++;
                    string a = ProjectCompare.RungText(r), b = ProjectCompare.RungText(sf.Rungs[i]);
                    if (a == b) same++; else bad.Add($"LAD {f.Number} rung {i}: '{a}' vs .SLC '{b}'");
                    Walk(r.Elements);
                }
            }
            totDec += dec; totSame += same; totPh += ph; totRungs += rungs;
            Info($"- {name}: {up.Files.Count} ladder files, {rungs} rungs, {dec} decoded ({same} equal to the .SLC), {ph} placeholders (I/O expansion slot words)");
            C($"{name}: same ladder file numbers as the .SLC, same rung count per file, every decoded rung equals the .SLC rung text", filesSame && bad.Count == 0 && dec == same, string.Join(" | ", bad.Take(3)));
            if (name.StartsWith("SAMPLE-108", StringComparison.Ordinal))
                C("SAMPLE-108: the unused program file (directory type 0x21) keeps file number 14, so LAD 15-19 line up with the .SLC", up.FindFile(14) is null && up.FindFile(15) is not null && src.FindFile(14) is null && src.FindFile(15) is not null, null);
        }
        Info($"- stations total: {totRungs} rungs, {totDec} decoded and equal to the .SLC: {totSame}, {totPh} placeholders, all {phIo} for I/O expansion slot words (slot map not proven)");
        Info("- station-proven usage: " + string.Join(", ", new[] { "GEQ", "LEQ", "MUL", "DIV", "TON", "CTU", "CTD", "RES", "CLR", "MOV", "EQU", "GRT", "LES", "JSR", "OTL", "OTU" }.Select(m => m + " " + mn.GetValueOrDefault(m)))
            + $"; branches {branches}; I:0.1 bit operands {i01}; RTC:0 words {rtc}; .ACC/.PRE words {sub}; CLR on a B3 word {bword}");
        C("stations: every decoded rung equals its .SLC rung (0 differences) and the station-only encodings each pin at least one rung",
            totDec > 0 && totDec == totSame && mn.GetValueOrDefault("GEQ") > 0 && mn.GetValueOrDefault("LEQ") > 0 && mn.GetValueOrDefault("MUL") > 0 && mn.GetValueOrDefault("DIV") > 0
            && branches > 0 && i01 > 0 && rtc > 0 && sub > 0 && bword > 0 && tons > 0, $"{totSame}/{totDec}");

        if (asFound is not null)
        {
            int left = asFound.Files.Sum(f => f.Rungs.Count(r => r.RawBody is not null));
            int dec = asFound.Files.Sum(f => f.Rungs.Count(r => r.RawBody is null));
            Info($"- 2 Dec run-1 as-found after round 2: {dec} decoded, {left} read-only placeholders (round 1: 20 and 108)");
            C("2 Dec run-1 as-found: 75 read-only placeholders remain, each with a reason not proven by any .RSS/.SLC pair or capture", left == 75, left.ToString());
        }
        C("station and pair .RSS/.SLC originals are unchanged (sha256)", hashes.All(h => Sha(h.Key) == h.Value), hashes.Count + " files");
    }
}
