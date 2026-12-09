// Copyright (c) Bartlow Enterprises. All rights reserved.
// Gate 6 of the .RSS checks: writing a NEW .RSS (the owner's step 2, ET). See RssWriter.
//  a. ZlibDeflate gives RSLogix's compressed bytes for every compressed section on the box, and its Adler-32 equals an
//     independent bytewise Adler-32 and the inflater's own check (ZLibStream).
//  b. MEM DATABASE decodes and encodes back to the same bytes on every swept file.
//  c. Rebuilding each compound file from its own streams gives the same bytes (CompoundFileEditor).
//  d. An unedited write of every complete file is the source byte for byte; for the 8 stations the written file reopens
//     with the same model and gives RSLogix's own .SLC and .EAS byte for byte.
//  e. Edited station A: one existing rung comment changed; the new .RSS reopens with only that change (model and .SLC line
//     diff), only MEM DATABASE changes, and the bytes that differ are inside that stream's sectors or its directory size.
//  f. Other edits (add a rung comment, change a rung title, change a symbol, add a description, change an output
//     description) write and reopen exactly.
//  g. Refusals: data value change, '%' in a comment, a line break in a title, a non Latin-1 character, a target that
//     exists, a target with the original's hash; nothing is written for any of them.
// Every file written here is under --out; the originals are hashed before and after.
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder.Verify;

public static partial class RssReadChecks
{
    static uint Adler(ReadOnlySpan<byte> d) { uint a = 1, b = 0; foreach (var x in d) { a = (a + x) % 65521; b = (b + a) % 65521; } return (b << 16) | a; }

    static List<string> LineDiff(string a, string b)
    {
        var x = a.Split('\n'); var y = b.Split('\n'); var res = new List<string>();
        if (x.Length != y.Length) { res.Add($"line count {x.Length} became {y.Length}"); return res; }
        for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) res.Add($"line {i + 1}: '{x[i]}' became '{y[i]}'");
        return res;
    }

    static void WriteChecks(Action<string, bool, string> check, Action<string> info, string work, StringBuilder log, List<string> stationCopies)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        // Sections that need your own .RSS files: SKIP (never PASS or FAIL) when none are on this machine.
        void CData(bool have, string l, bool c, string d = "") { if (have) C(l, c, d); else info("- SKIP: " + l + " (no fixture files on this machine; set STUDIO500_STATION_DIR and the other STUDIO500_* folders)"); }
        info(""); info("### 6. Writing a NEW .RSS (step 2): compressor, MEM DATABASE, compound file, unedited and edited writes, refusals"); info("");
        var wdir = Path.Combine(work, "write"); Directory.CreateDirectory(wdir);
        var sweep = SweepCopies.Select(s => s.Copy).Where(File.Exists).ToList();
        var origHash = SweepCopies.Where(s => File.Exists(s.Original)).ToDictionary(s => s.Original, s => Sha(s.Original));

        // a. compressor
        int secs = 0, secSame = 0, adlerOk = 0; long secBytes = 0;
        // b, c, d
        int memN = 0, memSame = 0, rebuiltSame = 0, rebuildPlain = 0, rebuildOther = 0, complete = 0, unedSame = 0;
        var rebuildMsgs = new List<string>();
        foreach (var f in sweep)
        {
            var b = File.ReadAllBytes(f);
            CompoundFile cf;
            try { cf = new CompoundFile(b); } catch (RssFormatException) { continue; }
            foreach (var (name, raw) in cf.Streams)
            {
                if (!name.EndsWith("/ObjectData", StringComparison.Ordinal) || raw.Length < 16 || BitConverter.ToUInt32(raw, 0) != 2) continue;
                byte[] plain;
                try { plain = RssReader.Unpack(raw, name); } catch (RssFormatException) { continue; }
                secs++; secBytes += plain.Length;
                var z = ZlibDeflate.Compress(plain);
                int stored = (int)BitConverter.ToUInt32(raw, 8);
                if (16 + stored <= raw.Length && z.AsSpan().SequenceEqual(raw.AsSpan(16, stored))) secSame++;
                uint trailer = (uint)(z[^4] << 24 | z[^3] << 16 | z[^2] << 8 | z[^1]);
                byte[] back;
                using (var ms = new MemoryStream()) { using (var zs = new ZLibStream(new MemoryStream(z), CompressionMode.Decompress)) zs.CopyTo(ms); back = ms.ToArray(); }
                if (trailer == Adler(plain) && trailer == ZlibDeflate.Adler32(plain) && back.AsSpan().SequenceEqual(plain)) adlerOk++;
            }
            if (cf.Streams.TryGetValue("MEM DATABASE/ObjectData", out var mr))
            {
                memN++;
                try { var m = RssReader.Unpack(mr, "MEM"); if (MemDatabase.Parse(m).Serialize().AsSpan().SequenceEqual(m)) memSame++; else info("    MEM DATABASE does not encode back: " + Path.GetFileName(f)); }
                catch (RssFormatException ex) { info("    MEM DATABASE not decoded: " + Path.GetFileName(f) + ": " + ex.Message); }
            }
            try { if (RssWriter.Rebuild(b).AsSpan().SequenceEqual(b)) rebuiltSame++; else rebuildMsgs.Add("DIFFERENT " + Path.GetFileName(f)); }
            catch (RssFormatException ex) { rebuildPlain++; rebuildMsgs.Add("refused (plain) " + Path.GetFileName(f) + ": " + ex.Message); }
            catch (Exception ex) { rebuildOther++; rebuildMsgs.Add("EXCEPTION " + Path.GetFileName(f) + ": " + ex.GetType().Name + " " + ex.Message); }
            RssImport.Result res;
            try { res = RssImport.Load(f); } catch (RssFormatException) { continue; }
            if (!res.Complete) continue;
            complete++;
            var o = RssWriter.Write(b, f, res.Program);
            if (o.Bytes.AsSpan().SequenceEqual(b) && o.SectionsWritten.Count == 0) unedSame++; else info("    unedited write differs: " + Path.GetFileName(f));
        }
        info($"- compressor: {secSame}/{secs} compressed sections ({secBytes} bytes unpacked) re-compressed to RSLogix's bytes; Adler-32 equal to an independent bytewise Adler-32 and inflated back by ZLibStream {adlerOk}/{secs}");
        info($"- MEM DATABASE decode + encode identical {memSame}/{memN}; rebuild identical {rebuiltSame}, refused with a plain message {rebuildPlain}, other exceptions {rebuildOther} ({sweep.Count} swept copies)");
        foreach (var m in rebuildMsgs) info("    " + m);
        info($"- complete files: {complete}; unedited write identical to the source {unedSame}/{complete}");
        CData(secs > 0, "ZlibDeflate gives RSLogix's own compressed bytes for every compressed section on the box", secs > 1000 && secSame == secs, $"({secSame}/{secs})");
        C("every Adler-32 written equals an independent Adler-32 and ZLibStream inflates it back to the data", adlerOk == secs, $"({adlerOk}/{secs})");
        CData(memN > 0, "MEM DATABASE decodes and encodes back to the same bytes on every swept file", memN > 50 && memSame == memN, $"({memSame}/{memN})");
        CData(sweep.Count > 0, "compound file rebuild: same bytes, or a plain refusal (never different bytes, never another exception)", rebuiltSame > 50 && rebuildOther == 0 && rebuildMsgs.All(m => !m.StartsWith("DIFFERENT", StringComparison.Ordinal)), $"(same {rebuiltSame}, plain {rebuildPlain})");
        CData(complete > 0, "an unedited write of every complete .RSS is the source byte for byte", complete >= 16 && unedSame == complete, $"({unedSame}/{complete})");

        // d. 8 stations: write, reopen, model and exports
        int stN = 0, stModel = 0, stSlc = 0, stEas = 0, stBytes = 0;
        foreach (var c in stationCopies)
        {
            var bn = Path.GetFileNameWithoutExtension(c);
            var orig = Directory.GetFiles(StationRssDir, bn + ".RSS", SearchOption.AllDirectories).FirstOrDefault();
            if (orig is null) continue;
            var slc = Path.Combine(StationSlcDir, bn + ".SLC");
            var eas = Path.Combine(StationEasDir, Path.GetFileName(Path.GetDirectoryName(orig)!), bn + ".EAS");
            stN++;
            var d = LadderDocument.OpenRss(c);
            var outPath = Path.Combine(wdir, "stations", bn + "_S500.RSS");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            if (File.Exists(outPath)) File.Delete(outPath);
            d.SaveRssAs(outPath);
            if (File.ReadAllBytes(outPath).AsSpan().SequenceEqual(File.ReadAllBytes(c))) stBytes++;
            var r2 = RssImport.Load(outPath);
            if (r2.Complete && Dump(r2.Program) == Dump(RssImport.Load(c).Program)) stModel++;
            if (r2.Slc.SlcText == File.ReadAllText(slc, Encoding.Latin1)) stSlc++;
            if (r2.Slc.EasText == File.ReadAllText(eas, Encoding.Latin1)) stEas++;
            log.Append("WROTE ").Append(outPath).Append(' ').Append(Sha(outPath)).Append('\n');
        }
        info($"- 8 stations: written {stN}, bytes equal to the source {stBytes}, reopened model equal {stModel}, .SLC equal to RSLogix's export {stSlc}, .EAS equal {stEas}");
        CData(stN > 0, "round trip on the 8 stations: Save As a new .RSS, reopen: same model, and the .SLC and .EAS are RSLogix's own exports byte for byte",
            stN == 8 && stModel == 8 && stSlc == 8 && stEas == 8 && stBytes == 8, $"(model {stModel}, .SLC {stSlc}, .EAS {stEas}, bytes {stBytes})");

        // e. edited station A
        var one = stationCopies.FirstOrDefault(c => Path.GetFileName(c).StartsWith(VerifyPaths.StationAPrefix, StringComparison.Ordinal));
        if (one is null) { info("- SKIP: station A copy not available"); return; }
        var src = File.ReadAllBytes(one);
        var baseRes = RssImport.Load(one);
        var dE = LadderDocument.OpenRss(one);
        var fr = dE.Program.Files.SelectMany(f => f.Rungs.Select((r, i) => (F: f.Number, I: i, R: r))).First(x => !string.IsNullOrWhiteSpace(x.R.Comment) && !x.R.Comment!.Contains('\n') && x.R.Comment.Length < 60);
        var oldC = fr.R.Comment!;
        var newC = "STUDIO 500 WRITE TEST: " + oldC;
        dE.Edit("comment", p => LadderDocument.SetComment(p, fr.F, fr.I, newC));
        var edPath = Path.Combine(wdir, "SAMPLE-101 STATION A LEFT_261110_EDITED.RSS");
        if (File.Exists(edPath)) File.Delete(edPath);
        string? edErr = null; RssWriter.Output? edOut = null;
        try { edOut = dE.SaveRssAs(edPath); } catch (RssWriteRefused ex) { edErr = ex.Message; }
        info($"- edited station A: LAD {fr.F} rung {fr.I} comment '{oldC}' became '{newC}'; " + (edErr ?? "changes: " + string.Join("; ", edOut!.Changes) + "; sections written: " + string.Join(", ", edOut.SectionsWritten)));
        if (edErr is null)
        {
            var r2 = RssImport.Load(edPath);
            var dm = LineDiff(Dump(baseRes.Program), Dump(r2.Program));
            var sl = LineDiff(baseRes.Slc.SlcText!, r2.Slc.SlcText!);
            bool easSame = baseRes.Slc.EasText == r2.Slc.EasText;
            foreach (var l in dm) info("    model diff " + l);
            foreach (var l in sl.Take(6)) info("    .SLC diff " + l);
            C("edited station A reopens complete with exactly one model change: that rung's comment",
                r2.Complete && dm.Count == 1 && dm[0].Contains(oldC, StringComparison.Ordinal) && dm[0].Contains(newC, StringComparison.Ordinal) && r2.Program.File(fr.F).Rungs[fr.I].Comment == newC, string.Join(" / ", dm));
            C("edited station A: the regenerated .SLC differs from RSLogix's export only in that comment's lines, the .EAS not at all",
                sl.Count >= 1 && sl.All(l => l.Contains("STUDIO 500 WRITE TEST", StringComparison.Ordinal) || l.Contains(oldC, StringComparison.Ordinal)) && easSame, $"({sl.Count} .SLC lines)");
            var c0 = new CompoundFile(src); var c1 = new CompoundFile(File.ReadAllBytes(edPath));
            var changedStreams = c0.Streams.Keys.Union(c1.Streams.Keys).Where(k => !c0.Streams.TryGetValue(k, out var x) || !c1.Streams.TryGetValue(k, out var y) || !x.AsSpan().SequenceEqual(y)).ToList();
            info("    streams that differ: " + string.Join(", ", changedStreams));
            C("edited station A: only the MEM DATABASE stream differs; every other stream (ladder, data, ONLINEIMAGE, VBA, COMPILER) is the source's bytes",
                changedStreams.SequenceEqual(new[] { "MEM DATABASE/ObjectData" }), string.Join(", ", changedStreams));
        }
        else C("edited station A writes", false, edErr);

        // f. more edits, each on a fresh document from the station A copy
        int fN = 0, fOk = 0;
        void Try(string what, Action<LadderProgram> edit)
        {
            fN++;
            var d = LadderDocument.OpenRss(one);
            string? err = null;
            try
            {
                d.Edit(what, edit);
                var want = RssWriter.Canon(d.Program);
                var pth = Path.Combine(wdir, "edit-" + fN + ".RSS");
                if (File.Exists(pth)) File.Delete(pth);
                var o = d.SaveRssAs(pth);
                var back = RssImport.Load(pth);
                var diff = LineDiff(RssWriter.Canon(baseRes.Program), RssWriter.Canon(back.Program));
                if (!back.Complete) err = "reopened incomplete";
                else if (RssWriter.Canon(back.Program) != want) err = "reopened differently";
                else if (diff.Count == 0) err = "no change reached the file";
                info($"- {what}: {(err ?? "ok")}; {string.Join("; ", o.Changes)}; " + string.Join(" / ", diff.Take(3)));
            }
            catch (InvalidOperationException ex) { err = ex.Message; info($"- {what}: REFUSED {ex.Message}"); }
            if (err is null) fOk++;
        }
        var p0 = baseRes.Program;
        var noComment = p0.Files.SelectMany(f => f.Rungs.Select((r, i) => (F: f.Number, I: i, R: r))).First(x => string.IsNullOrWhiteSpace(x.R.Comment) && string.IsNullOrWhiteSpace(x.R.Title) && !p0.OutputComments.ContainsKey((x.F, x.I)));
        Try($"add a rung comment to LAD {noComment.F} rung {noComment.I}", p => LadderDocument.SetComment(p, noComment.F, noComment.I, "ADDED BY STUDIO 500 WRITE TEST"));
        var withTitle = p0.Files.SelectMany(f => f.Rungs.Select((r, i) => (F: f.Number, I: i, R: r))).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.R.Title));
        if (withTitle.R is not null) Try($"change the rung title of LAD {withTitle.F} rung {withTitle.I}", p => LadderDocument.SetPageTitle(p, withTitle.F, withTitle.I, "TITLE CHANGED BY TEST"));
        Try($"clear the comment of LAD {fr.F} rung {fr.I}", p => LadderDocument.SetComment(p, fr.F, fr.I, null));
        var sym = p0.Docs.Symbols.First(kv => !kv.Key.Contains(':') || Regex.IsMatch(kv.Key, @"^[BNTC]\d+:\d+"));
        Try($"change the symbol of {sym.Key} ({sym.Value})", p => LadderDocument.SetAddressDoc(p, sym.Key, sym.Value.Length < 18 ? sym.Value + "_X" : "TEST_SYM", p.Docs.Descriptions.GetValueOrDefault(sym.Key)));
        var used = p0.Files.SelectMany(f => f.Rungs).SelectMany(r => Ops(r.Elements)).Distinct().Where(a => Regex.IsMatch(a, @"^[BN]\d+:\d+(/\d+)?$") && !p0.Docs.Symbols.ContainsKey(a) && !p0.Docs.Descriptions.ContainsKey(a)).OrderBy(a => a, StringComparer.Ordinal).FirstOrDefault();
        if (used is not null) Try($"add a symbol and description to {used} (no record before)", p => LadderDocument.SetAddressDoc(p, used, "TEST_NEW_SYM", new[] { "ADDED BY", "STUDIO 500" }));
        else info("- SKIP: no undocumented B/N address in station A's ladder");
        // An output description is one MEM DATABASE record shared by every rung that shows it (same text); change all of them.
        var oc = p0.OutputComments.FirstOrDefault();
        var ocKeys = p0.OutputComments.Where(kv => kv.Value == oc.Value).Select(kv => kv.Key).ToList();
        if (oc.Value.Description is not null) Try($"change the output description on {string.Join(", ", ocKeys.Select(k => "LAD " + k.File + " rung " + k.Rung))}", p => { foreach (var k in ocKeys) p.OutputComments[k] = (oc.Value.Title, oc.Value.Description + " TEST"); });
        C("other edits on station A (add comment, change title, clear comment, change symbol, add a new address record, change output text) write and reopen exactly", fN >= 5 && fOk == fN, $"({fOk}/{fN})");

        // g. refusals
        int gN = 0, gOk = 0;
        void Refuse(string what, Action<LadderDocument> edit, string target, string expect)
        {
            gN++;
            var d = LadderDocument.OpenRss(one);
            string? msg = null; bool existed = File.Exists(target); var shaBefore = existed ? Sha(target) : null;
            try { edit(d); d.SaveRssAs(target); } catch (InvalidOperationException ex) { msg = ex.Message; }
            bool ok = msg is not null && msg.Contains(expect, StringComparison.Ordinal) && (existed ? Sha(target) == shaBefore : !File.Exists(target));
            if (ok) gOk++;
            info($"- refuse {what}: " + (msg ?? "NOT REFUSED (written)"));
        }
        var dk = p0.Data.First(kv => kv.Value.Words.Count > 0 && kv.Key.StartsWith("N", StringComparison.Ordinal)).Key;
        Refuse("a data value change (" + dk + ")", d => d.Edit("data", p => p.Data[dk].Words[0] = p.Data[dk].Words[0] + 1), Path.Combine(wdir, "refused-data.RSS"), "data values");
        Refuse("'%' in a rung comment", d => d.Edit("c", p => LadderDocument.SetComment(p, fr.F, fr.I, "50% TEST")), Path.Combine(wdir, "refused-pct.RSS"), "%");
        Refuse("a non Latin-1 character", d => d.Edit("c", p => LadderDocument.SetComment(p, fr.F, fr.I, "TEST \u2192 ARROW")), Path.Combine(wdir, "refused-char.RSS"), "8-bit ANSI");
        Refuse("a line break in a rung title", d => d.Edit("t", p => LadderDocument.SetPageTitle(p, fr.F, fr.I, "LINE ONE\nLINE TWO")), Path.Combine(wdir, "refused-title.RSS"), "line break");
        if (ocKeys.Count > 1) Refuse("a shared output description changed on one rung only", d => d.Edit("o", p => p.OutputComments[ocKeys[0]] = (oc.Value.Title, oc.Value.Description + " ONE")), Path.Combine(wdir, "refused-shared.RSS"), "shared by");
        Refuse("a target that already exists", d => d.Edit("c", p => LadderDocument.SetComment(p, fr.F, fr.I, "X")), edPath, "already exists");
        var twin = Path.Combine(wdir, "copy-of-original.RSS");
        if (!File.Exists(twin)) File.WriteAllBytes(twin, src);
        Refuse("a file with the original's hash", d => d.Edit("c", p => LadderDocument.SetComment(p, fr.F, fr.I, "X")), twin, "copy of the original");
        Refuse("a name that is not .RSS", d => { }, Path.Combine(wdir, "refused.txt"), "ending in .RSS");
        C("refused writes (data change, '%', non Latin-1, title line break, shared output text on one rung, existing target, original's hash, not .RSS): plain message, nothing written or overwritten", gOk == gN, $"({gOk}/{gN})");

        C("originals unchanged: sha256 of every swept .RSS before and after gate 6", origHash.All(kv => Sha(kv.Key) == kv.Value), $"({origHash.Count})");
    }

    static IEnumerable<string> Ops(List<LadderElement> els)
    {
        foreach (var e in els)
        {
            if (e is Branch b) { foreach (var l in b.Legs) foreach (var x in Ops(l)) yield return x; }
            else if (e is Instruction i) foreach (var o in i.Operands) yield return o.Text();
        }
    }
}
