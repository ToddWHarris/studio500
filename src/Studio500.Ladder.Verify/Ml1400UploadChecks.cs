// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section 27 (ml1400-upload-20261205): Logic's upload reader on MicroLogix 1400 upload folders (SYS 0 type 0x03).
// Sources of every encoding read (see BinaryCodec1400 header): cap1 (RSLogix 500 download of Bench1400_CAP1, 2 Dec 2026) and cap2
// (BENCH1400_CAP2.RSS compiled image). The source rungs come from Cap1EncodeChecks.Cap1Ladder2 and Cap2EncodeChecks.Cap2Ladder2/3, which
// were written from those .RSS files. Each folder is loaded from a read-only copy, and the originals' sha256 are compared before and after.
// A rung with anything not proven must come back as a read-only placeholder holding its exact bytes; nothing is guessed.
using System.Security.Cryptography;
using Studio500.Ladder;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder.Verify;

static class Ml1400UploadChecks
{
    delegate void Ck(string label, bool ok, string? detail = "");

    static string ShaDir(string d) => string.Join("|", Directory.GetFiles(d).OrderBy(x => x, StringComparer.Ordinal)
        .Select(f => Path.GetFileName(f) + "=" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

    static string ReadOnlyCopy(string src, string root)
    {
        var to = Path.Combine(root, Path.GetFileName(src.TrimEnd('/')));
        if (Directory.Exists(to)) { foreach (var f in Directory.GetFiles(to)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(to, true); }
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(src)) { var t = Path.Combine(to, Path.GetFileName(f)); File.Copy(f, t); File.SetAttributes(t, FileAttributes.ReadOnly); }
        return to;
    }

    public static string? Fixtures()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "src", "Studio500.Ladder.Verify", "fixtures");
            if (Directory.Exists(p)) return p;
        }
        return null;
    }

    static string Texts(ProgramFile f) => string.Join(" ; ", f.Rungs.Select(ProjectCompare.RungText));

    /// <summary>Every rung of every ladder file: split count, decoded rungs re-encoded with the 1400 encoder equal the bytes read.</summary>
    static (int Rungs, int Decoded, int Placeholders, int Reencoded, int End, List<string> Bad, int Refused) Account(string dir, LadderProgram p)
    {
        int rungs = 0, dec = 0, ph = 0, re = 0, end = 0, refused = 0; var bad = new List<string>();
        foreach (var f in p.Files)
        {
            var fn = Directory.GetFiles(dir, $"file{f.Number:00}_type22*").Single();
            var split = BinaryCodec.SplitRungs(File.ReadAllBytes(fn));
            rungs += split.Count;
            if (f.HasEndRung) end++;
            if (split.Count != f.Rungs.Count + (f.HasEndRung ? 1 : 0)) bad.Add($"LAD {f.Number}: {split.Count} rungs in the file, {f.Rungs.Count} in the model");
            foreach (var r in f.Rungs)
            {
                var raw = split[r.Number].Raw;
                if (r.RawBody is not null)
                {
                    ph++;
                    if (!r.RawBody.AsSpan().SequenceEqual(raw.AsSpan(6)) || r.Elements.Count != 0 || r.NotVerified is null) bad.Add($"LAD {f.Number} rung {r.Number}: placeholder does not hold the exact bytes");
                    continue;
                }
                dec++;
                try
                {
                    var enc = BinaryCodec1400.EncodeRung(r.Elements, p.AddressMap!);
                    if (enc.AsSpan().SequenceEqual(raw)) re++; else bad.Add($"LAD {f.Number} rung {r.Number}: re-encode differs");
                }
                // Branches and the station-proven GEQ / LEQ / MUL / DIV and word operands are read only: the 1400 encoder refuses them
                // (NotObservedException), so such a rung can never be written back with a guessed encoding.
                catch (NotObservedException) { refused++; }
                catch (Exception ex) { bad.Add($"LAD {f.Number} rung {r.Number}: re-encode failed ({ex.GetType().Name}: {ex.Message})"); }
            }
        }
        return (rungs, dec, ph, re, end, bad, refused);
    }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? extraUploads, string? cap2Rss, string tmp)
    {
        Ck C = (l, c, d) => C3(l, c, d ?? "");
        Info("ML1400 upload reader (ml1400-upload-20261205): every ladder opcode in the real 1400 uploads, decoded only from encodings proven by cap1/cap2 or by the station .RSS COMPILER images against their .SLC exports, else a read-only placeholder with its raw bytes.");
        var fx = Fixtures();
        if (fx is null) { C("fixtures folder present", false); return; }
        var ro = Path.Combine(tmp, "ml1400-ro"); Directory.CreateDirectory(ro);
        var folders = Directory.GetDirectories(fx, "bench-1400-*").Where(LadderApi.IsMl1400UploadFolder).OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (extraUploads is not null) folders.AddRange(extraUploads.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(Directory.Exists));
        var before = folders.ToDictionary(x => x, ShaDir);
        var loaded = new Dictionary<string, LadderProgram>();

        // ---- 1. every 1400 folder opens through Logic's normal path, with every rung kept
        foreach (var src in folders)
        {
            string name = Path.GetFileName(src.TrimEnd('/'));
            var dir = ReadOnlyCopy(src, Path.Combine(ro, loaded.Count.ToString("00")));
            LadderProgram? p = null; string? err = null;
            try { p = LadderApi.Load(dir); } catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
            C($"{name}: opens as an ML1400 upload (LadderApi.Load; it threw NotObservedException on opcode 0xE8 before)", p is not null, err);
            if (p is null) continue;
            loaded[src] = p;
            var a = Account(dir, p);
            Info($"- {name}: {p.Files.Count} ladder file(s), {a.Rungs} rungs incl. {a.End} END, {a.Decoded} decoded ({a.Reencoded} re-encode byte-identical, {a.Refused} read-only encodings the encoder refuses), {a.Placeholders} read-only placeholder(s).");
            C($"{name}: every rung is kept (decoded, END or placeholder with its exact bytes); every decoded rung re-encodes to the same bytes or the encoder refuses it, never different bytes",
                a.Bad.Count == 0 && a.Decoded == a.Reencoded + a.Refused && a.Decoded + a.Placeholders + a.End == a.Rungs, string.Join(" | ", a.Bad.Take(4)));
            if (name is "bench-1400-20261202-cap1" or "bench-1400-20261202-cap2" or "bench-1400-20261204-as-found-251")
                C($"{name}: every rung re-encodes byte-identical (TON trailing word = timer element)", a.Refused == 0 && a.Reencoded == a.Decoded);
            C($"{name}: read-only exactly when it has placeholders", (LadderApi.UploadReadOnlyReason(p) is not null) == (a.Placeholders > 0), LadderApi.UploadReadOnlyReason(p));
        }

        // ---- 2. the bench .251 upload of 4 Dec 2026 (= cap2 program): fully decoded and equal to the .RSS source rungs
        var bench = folders.FirstOrDefault(x => x.EndsWith("bench-1400-20261204-as-found-251", StringComparison.Ordinal));
        if (bench is not null && loaded.TryGetValue(bench, out var bp))
        {
            C("bench .251 upload (4 Dec): no placeholders, LAD 2 has 12 rungs and LAD 3 has 1 rung plus END", bp.Files.All(f => f.Rungs.All(r => r.RawBody is null)) && bp.FindFile(2)?.Rungs.Count == 12 && bp.FindFile(3)?.Rungs.Count == 1);
            C("bench .251 upload: LAD 2 equals the BENCH1400_CAP2.RSS source rungs (XIO, XIC I/O/T/C bits, LES, RES T and C, TON 1.0 and 0.001, JSR)",
                Texts(bp.FindFile(2)!) == Texts(Cap2EncodeChecks.Cap2Ladder2()), Texts(bp.FindFile(2)!));
            C("bench .251 upload: LAD 3 equals the cap2 source rung (XIC B3:1/8 OTE B3:1/9)", Texts(bp.FindFile(3)!) == Texts(Cap2EncodeChecks.Cap2Ladder3()), Texts(bp.FindFile(3)!));
            var tons = bp.FindFile(2)!.Rungs.SelectMany(r => r.Elements).OfType<Instruction>().Where(i => i.Mnemonic == "TON").Select(i => i.TimeBase).ToList();
            C("bench .251 upload: TON time bases come from the opcode (1.0 and 0.001)", tons.SequenceEqual(new[] { "1.0", "0.001" }), string.Join(",", tons));
            C("bench .251 upload: processor read as ML1400", InstructionSets.ProcessorOf(bp) == "ML1400", InstructionSets.ProcessorOf(bp));
            if (cap2Rss is not null && File.Exists(cap2Rss))
            {
                string rssSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(cap2Rss)));
                var rcopy = Path.Combine(ro, "cap2-rss"); Directory.CreateDirectory(rcopy);
                var rf = Path.Combine(rcopy, Path.GetFileName(cap2Rss)); if (File.Exists(rf)) File.SetAttributes(rf, FileAttributes.Normal);
                File.Copy(cap2Rss, rf, true); File.SetAttributes(rf, FileAttributes.ReadOnly);
                var rp = RssImport.Load(rf).Program;
                var cmp = ProjectCompare.Compare(rp, bp, "BENCH1400_CAP2.RSS", "bench .251 upload");
                C("bench .251 upload against BENCH1400_CAP2.RSS in Compare: no rung differences in LAD 2 and LAD 3", cmp.Files.Where(f => f.Number is 2 or 3).All(f => f.Status == FileStatus.Same), cmp.Summary);
                C("BENCH1400_CAP2.RSS is unchanged (sha256)", Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(cap2Rss))) == rssSha);
            }
            else Info("- SKIP: BENCH1400_CAP2.RSS not given (--ml1400-rss); the rung texts above are checked against the source rungs in Cap2EncodeChecks");
        }
        else C("bench .251 upload fixture present (fixtures/bench-1400-20261204-as-found-251)", false);

        // ---- 3. cap1 image: every rung decoded and equal to the cap1 source rungs
        var cap1 = folders.FirstOrDefault(x => x.EndsWith("bench-1400-20261202-cap1", StringComparison.Ordinal));
        if (cap1 is not null && loaded.TryGetValue(cap1, out var c1))
            C("cap1 image: LAD 2 decodes to the Bench1400_CAP1.RSS source rungs (XIC, OTE, OTL, OTU, EQU, GRT, CLR, CTU, CTD, TON 0.01, MOV)",
                Texts(c1.FindFile(2)!) == Texts(Cap1EncodeChecks.Cap1Ladder2()), Texts(c1.FindFile(2)!));

        // ---- 4. the 2 Dec as-found image (no source export exists): proven rungs decoded, the rest placeholders with a reason
        var asf = folders.FirstOrDefault(x => x.EndsWith("bench-1400-20261202-as-found", StringComparison.Ordinal));
        if (asf is not null && loaded.TryGetValue(asf, out var ap))
        {
            var ph = ap.Files.SelectMany(f => f.Rungs).Where(r => r.RawBody is not null).ToList();
            var reasons = ph.Select(r => { string t = r.NotVerified!; int a = t.IndexOf(BinaryCodec1400.PlaceholderNote + " (", StringComparison.Ordinal); int b = t.LastIndexOf("). Raw bytes:", StringComparison.Ordinal); return a >= 0 && b > a ? t[(a + BinaryCodec1400.PlaceholderNote.Length + 2)..b] : t; })
                .Select(x => System.Text.RegularExpressions.Regex.Replace(x, @" at byte \d+", "")).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Count() + "x " + g.Key);
            Info("- as-found 2 Dec placeholder reasons: " + string.Join("; ", reasons));
            C("as-found 2 Dec image: opens, read-only, every placeholder says why and keeps its bytes", ph.Count > 0 && ph.All(r => r.NotVerified!.Contains("Raw bytes: " + Convert.ToHexString(r.RawBody!).ToLowerInvariant())) && LadderApi.UploadReadOnlyReason(ap) is not null);
            var doc = new LadderDocument(ap) { ReadOnlyReason = LadderApi.UploadReadOnlyReason(ap) };
            bool refused = false; try { doc.Edit("x", q => q.Files[0].Rungs.Clear()); } catch (InvalidOperationException) { refused = true; }
            C("as-found 2 Dec image: an edit is refused while it has placeholders", refused && ap.Files[0].Rungs.Count > 0);
            var c = ProjectCompare.Compare(ap, ap.Clone(), "a", "b");
            var ph2 = ap.Clone(); var r0 = ph2.Files.SelectMany(f => f.Rungs).First(r => r.RawBody is not null); r0.RawBody = r0.RawBody!.ToArray(); r0.RawBody[^1] ^= 1;
            var c2 = ProjectCompare.Compare(ap, ph2, "a", "b");
            C("Compare: an upload against itself is identical, and a placeholder whose bytes differ is a rung difference (never compared as an empty rung)", c.Identical && c2.Files.Any(f => f.Status == FileStatus.Different));
        }

        // ---- 5. constructed: what is not proven becomes a placeholder, never a guess
        if (bench is not null && loaded.TryGetValue(bench, out var bp2))
        {
            var am = bp2.AddressMap!;
            byte[] Body(string hex) => Convert.FromHexString(hex.Replace(" ", ""));
            (List<LadderElement>? E, bool End, string? U) D(string hex) => BinaryCodec1400.DecodeRungBody(Body(hex), am);
            var known = D("e4 00 01 03 ae 4f 02 00 bc 00 01 03 b0 4f 04 00");
            var opc = D("e4 00 01 03 ae 4f 02 00 40 00 0a 00 96 04 b8 4f 01 00");
            var nbit = D("e4 00 01 07 d6 4f 01 00 bc 00 01 03 b0 4f 04 00");
            var tonPair = D("e4 00 01 03 ae 4f 02 00 3c 00 0a 00 96 04 b8 4f 02 00");
            var branch = D("08 00 d4 02 e4 00 01 03 ae 4f 02 00 d0 02 10 00 e4 00 01 03 ae 4f 03 00 14 00 0c 00 bc 00 01 03 b0 4f 04 00");
            var io1 = D("e4 00 00 01 a0 4f 00 00 bc 00 01 03 b0 4f 04 00");
            var io2 = D("e4 00 00 01 a2 4f 00 00 bc 00 01 03 b0 4f 04 00");
            var bstBad = D("08 00 00 00 e4 00 01 03 ae 4f 02 00 d0 02 10 00 e4 00 01 03 ae 4f 03 00 14 00 0c 00 bc 00 01 03 b0 4f 04 00");
            var legBad = D("08 00 d4 02 e4 00 01 03 ae 4f 02 00 18 00 10 00 e4 00 01 03 ae 4f 03 00 14 00 0c 00 bc 00 01 03 b0 4f 04 00");
            var open = D("08 00 d4 02 e4 00 01 03 ae 4f 02 00 d0 02 10 00 e4 00 01 03 ae 4f 03 00 bc 00 01 03 b0 4f 04 00");
            C("constructed: a proven rung decodes (XIC B3:0/2 OTE B3:1/4)", known.E is { Count: 2 } && known.U is null);
            C("constructed: opcode 0x0040 (seen in the as-found image, no source) is not decoded and the reason names it", opc.E is null && opc.U!.Contains("0x0040"), opc.U);
            C("constructed: a bit qualifier 01 07 (N7 bit, no source) is not decoded", nbit.E is null && nbit.U!.Contains("01 07"), nbit.U);
            C("constructed: TON whose trailing word is not its timer element number is not decoded", tonPair.E is null && tonPair.U!.Contains("trailing word 2"), tonPair.U);
            C("constructed: BST XIC NXB XIC BND OTE (station-proven branch tokens) decodes to a two-leg branch",
                branch.E is { Count: 2 } && branch.E[0] is Branch { Legs.Count: 2 } && ProjectCompare.RungText(new Rung(0, branch.E)) == "BST XIC B3:0/2 NXB XIC B3:0/3 BND OTE B3:1/4", branch.E is null ? branch.U : ProjectCompare.RungText(new Rung(0, branch.E)));
            C("constructed: I:0 word 1 decodes as I:0.1/0 (station-proven)", io1.E is { Count: 2 } && ProjectCompare.RungText(new Rung(0, io1.E)).StartsWith("XIC I:0.1/0", StringComparison.Ordinal), io1.E is null ? io1.U : ProjectCompare.RungText(new Rung(0, io1.E)));
            C("constructed: I:0 word 2 (no station or capture uses it; slot map not proven) is not decoded", io2.E is null && io2.U!.Contains("word 2"), io2.U);
            C("constructed: opcode 0x0008 with a second word other than 0x02D4 is not decoded", bstBad.E is null && bstBad.U!.Contains("0x0008"), bstBad.U);
            C("constructed: a branch leg token 0x0018 0x0010 (not one of the two proven forms) is not decoded", legBad.E is null && legBad.U!.Contains("0x0018"), legBad.U);
            C("constructed: a branch left open at the end of the rung is not decoded", open.E is null && open.U!.Contains("not closed"), open.U);
        }

        // ---- 5b. the .RSS COMPILER image is the PLC image, and the station .RSS/.SLC pairs (round 2)
        Ml1400RssProof.Run(C3, Info, tmp, asf is not null && loaded.TryGetValue(asf, out var ap2) ? ap2 : null);

        // ---- 6. originals unchanged
        C("every original 1400 upload folder is unchanged (sha256 of every file)", folders.All(x => ShaDir(x) == before[x]), folders.Count + " folders");
    }
}
