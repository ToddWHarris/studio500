// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 2026: Logic imports the RSLogix 500 Documentation Database ASCII Export sidecars (.EAS, .EIC,
// .ERP, .ESG, .NAM) beside an .SLC, keeps them in the .s5l and writes them back on Export (byte for byte when unchanged,
// documented RS500 form when edited). Until the owner's real exports arrive the tests use SYNTHETIC fixtures, built only from
// the documented layouts (Getting Results Guide LG500-GR002J-EN-E, ch. 6, pp. 47-48) with addresses and mnemonics
// taken from each station's own program, in temp copies only. The .NAM fixture is opaque bytes (layout undocumented).
// The real-file gate runs when the real files are in StudioDocDbDir and reports SKIP (never PASS) until then.
using System.Text;
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500.Ladder.Verify;

static class DocDbChecks
{
    /// <summary>Where the owner's real exports go on the box (each station: the .SLC copy plus its five sidecars).</summary>
    public static readonly string StudioDocDbDir = VerifyPaths.Stations + "/eas-20261125";
    static readonly string[] DbExt = [".EAS", ".EIC", ".ERP", ".ESG", ".NAM"];
    const string NL = "\r\n";

    static List<(string Addr, string Mne)> Ops(LadderProgram p) =>
        p.Files.SelectMany(f => f.Rungs).SelectMany(r => r.Elements.SelectMany(LadderDocument.Instructions))
            .Where(i => i.Mnemonic.Length <= 3 && i.Operands.Count > 0)
            .Select(i => (A: i.Operands[0].Text(), i.Mnemonic)).Where(x => x.A.Length is > 0 and <= 39 && !x.A.Contains('"')).Distinct().Take(3).ToList();

    /// <summary>SYNTHETIC fixtures (documented RS500 layouts, GR002J pp. 47-48); every text field says SYNTHETIC.</summary>
    static Dictionary<string, string> Synthetic(LadderProgram p)
    {
        var ops = Ops(p);
        var eas = new StringBuilder(); var eic = new StringBuilder();
        for (int i = 0; i < ops.Count; i++)
        {
            eas.Append($"\"{ops[i].Addr}\",\"0\",\"SYN_{i + 1}\",\"SYNTHETIC TEST\",\"\",\"\",\"\",\"\",\"0\",\"\",\"\",\"0\",\"SYN_GROUP_1\"").Append(NL);
            eic.Append($"\"{ops[i].Addr}\",\"{ops[i].Mne}\",\"SYNTHETIC\",\"TEST ONLY\",\"\",\"\",\"\"").Append(NL);
        }
        return new()
        {
            [".EAS"] = eas.ToString(),
            [".EIC"] = eic.ToString(),
            // Identifier copied in the form of the guide's example; Logic does not interpret it.
            [".ERP"] = "\"RUNG000001-000001\",\"SYNTHETIC PAGE\",\"SYNTHETIC RUNG\\\"" + NL + "\"RUNG000002-000002\",\"\",\"SYNTHETIC RUNG 2\\\"" + NL,
            [".ESG"] = "\"SYN_GROUP_1\",\"SYNTHETIC TEST GROUP (NOT FROM A REAL STATION)\"" + NL,
            [".NAM"] = "SYNTHETIC NAM TEST BYTES: layout not documented, kept raw" + NL,
        };
    }

    static string CopyIn(string orig, string dir)
    {
        Directory.CreateDirectory(dir);
        var c = Path.Combine(dir, Path.GetFileName(orig));
        Studio500.Ladder.Verify.ScratchCopy.Copy(orig, c); File.SetAttributes(c, FileAttributes.Normal);
        return c;
    }

    public static void Run(Action<string, bool, string> check, Action<string> info, string work, string stationDir, DateTime t0)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var root = Path.Combine(work, "docdb");
        Directory.CreateDirectory(root);

        // Format units (documented layouts; no Studio 500 data needed).
        var e1 = DocDatabase.Parse(DocDbKind.Eic, "\"B3/0\",\"XIC\",\"ins comment\",\"\",\"\",\"\",\"\"\r\n");
        C("DocDb: the guide's .EIC example line (GR002J p. 48) reads as 7 fields and rewrites byte for byte", e1.Parsed && e1.Rows.Count == 1 && e1.Rows[0][1] == "XIC" && DocDatabase.WriteRecords(e1) == "\"B3/0\",\"XIC\",\"ins comment\",\"\",\"\",\"\",\"\"\r\n");
        var e2 = DocDatabase.Parse(DocDbKind.Erp, "\"RUNG000002-000002\",\"page title\",\"rung comment\\\"\r\n");
        C("DocDb: the guide's .ERP example line (GR002J p. 48) reads as 3 fields, kept as written (trailing backslash not interpreted)", e2.Parsed && e2.ErpAll[0].Description == "rung comment\\");
        var e3 = DocDatabase.Parse(DocDbKind.Esg, "\"GROUP_NAME\",\"description\"\r\n");
        C("DocDb: the guide's .ESG example line (GR002J p. 48) reads as 2 fields", e3.Parsed && e3.Rows[0][0] == "GROUP_NAME");
        var bad = DocDatabase.Parse(DocDbKind.Eic, "B3/0,XIC,not quoted\r\n");
        var bad2 = DocDatabase.Parse(DocDbKind.Esg, "\"A\",\"B\",\"C\"\r\n");
        var nam = DocDatabase.Parse(DocDbKind.Nam, "anything\r\n");
        C("DocDb: a line not in the known form, a wrong field count, and a .NAM that is not 11-byte NUL-padded records are kept raw (not read, not editable)",
            !bad.Parsed && bad.Issues.Count > 0 && !bad2.Parsed && !nam.Parsed && nam.Issues[0].Contains("kept byte for byte"));

        if (!Directory.Exists(stationDir)) { info($"- SKIP: documentation database station tests need the 8 station SLCs ({stationDir}); they run on the box."); RealGate(check, info, root, t0); return; }
        var slcs = Directory.GetFiles(stationDir, "*.SLC").OrderBy(x => x, StringComparer.Ordinal).ToList();
        var tsv = new StringBuilder("station\tfixtures\tfiles_in\tfiles_out\tidentical\teic\terp\tesg\tnam\tresult\n");
        int ok = 0;
        foreach (var orig in slcs)
        {
            var station = Path.GetFileName(orig).Split(' ')[0];
            var origHash = LogicProjectArchive.Sha256(File.ReadAllBytes(orig));
            var dir = Path.Combine(root, "synthetic", station, "in");
            var copy = CopyIn(orig, dir);
            var baseName = Path.GetFileNameWithoutExtension(copy);
            var fx = Synthetic(LadderApi.LoadSlc(copy, null, null));
            foreach (var (ext, text) in fx) File.WriteAllBytes(Path.Combine(dir, baseName + ext), Encoding.Latin1.GetBytes(text));
            var doc = LadderDocument.ImportSlc(copy, "verify");
            var lp = doc.Project!;
            var s5l = Path.Combine(root, "synthetic", station, "Projects", station + ".s5l");
            doc.SaveProject(s5l, "verify", t0);
            var re = LadderDocument.OpenProject(s5l);
            var res = re.ExportSlc(Path.Combine(root, "synthetic", station, "export"), t0);
            var inputs = new[] { copy }.Concat(DbExt.Select(x => Path.Combine(dir, baseName + x))).ToList();
            int same = 0;
            foreach (var i in inputs)
            {
                var o = res.FirstOrDefault(r => Path.GetFileName(r.Path) == Path.GetFileName(i));
                if (o is not null && File.ReadAllBytes(o.Path).SequenceEqual(File.ReadAllBytes(i))) same++;
            }
            var d = re.Program.Docs.Database;
            bool parsed = d[DocDbKind.Eic].Parsed && d[DocDbKind.Erp].Parsed && d[DocDbKind.Esg].Parsed && !d[DocDbKind.Nam].Parsed;
            bool pass = lp.Sources.Count == 6 && res.Count == 6 && same == 6 && parsed && LogicProjectArchive.Sha256(File.ReadAllBytes(orig)) == origHash;
            if (pass) ok++;
            C($"DocDb SYNTHETIC {station}: Import picks up .EAS .EIC .ERP .ESG .NAM beside the SLC; save .s5l, reopen, export: SLC + 5 sidecars byte-identical ({same} of 6); station original unchanged",
                pass, $"sources {lp.Sources.Count}, exported {res.Count}: {string.Join(", ", res.Select(r => Path.GetExtension(r.Path)))}");
            tsv.Append($"{station}\tSYNTHETIC\t{lp.Sources.Count}\t{res.Count}\t{same}\t{d[DocDbKind.Eic].Rows.Count} rows\t{d[DocDbKind.Erp].Rows.Count} rows\t{d[DocDbKind.Esg].Rows.Count} rows\traw\t{(pass ? "pass" : "FAIL")}\n");
        }
        File.WriteAllText(Path.Combine(work, "docdb-synthetic-roundtrip.tsv"), tsv.ToString());
        C($"DocDb SYNTHETIC GATE: {ok} of {slcs.Count} station copies round-trip the SLC plus all five sidecars byte-identical (synthetic sidecars, not the real exports)", ok == slcs.Count && slcs.Count == 8);

        Edits(check, root, slcs, t0);
        Limits(check, root, slcs, t0);
        RealGate(check, info, root, t0);
    }

    static void Edits(Action<string, bool, string> C0, string root, List<string> slcs, DateTime t0)
    {
        void C(string l, bool c, string d = "") => C0(l, c, d);
        // Edits on a copy of the first station: EIC and ESG in the documented form; EAS keeps its other fields.
        var orig = slcs[0];
        var dir = Path.Combine(root, "edit", "in");
        var copy = CopyIn(orig, dir);
        var bn = Path.GetFileNameWithoutExtension(copy);
        var fx = Synthetic(LadderApi.LoadSlc(copy, null, null));
        foreach (var (ext, text) in fx) File.WriteAllBytes(Path.Combine(dir, bn + ext), Encoding.Latin1.GetBytes(text));
        var doc = LadderDocument.ImportSlc(copy, "verify");
        var eic0 = DocDatabase.InstructionComments(doc.Program.Docs).First();
        var easAddr = doc.Program.Docs.EasFields.Keys.First();
        doc.Edit("docdb test edits (copy)", p =>
        {
            DocDatabase.SetInstructionComment(p, eic0.Address, eic0.Type, ["EDITED", "SYNTHETIC"]);
            DocDatabase.SetSymbolGroup(p, "SYN_GROUP_2", "SYNTHETIC SECOND GROUP");
            LadderDocument.SetAddressDoc(p, easAddr, "SYN_EDITED", ["SYNTHETIC EDIT"]);
        });
        var s5l = Path.Combine(root, "edit", "Projects", "edit.s5l");
        doc.SaveProject(s5l, "verify", t0);
        var re = LadderDocument.OpenProject(s5l);
        var res = re.ExportSlc(Path.Combine(root, "edit", "export1"), t0);
        string Out(string ext) => File.ReadAllText(res.First(r => r.Path.EndsWith(ext, StringComparison.Ordinal)).Path, Encoding.Latin1);
        var eicLines = Out(".EIC").Split(NL); var inLines = fx[".EIC"].Split(NL);
        bool eicOk = eicLines[0] == $"\"{eic0.Address}\",\"{eic0.Type}\",\"EDITED\",\"SYNTHETIC\",\"\",\"\",\"\"" && eicLines.Skip(1).SequenceEqual(inLines.Skip(1));
        C("DocDb edit: a changed instruction comment is written in the documented .EIC form (7 quoted fields); other lines byte-identical; it reads back",
            eicOk && DocDatabase.InstructionComments(LadderDocument.OpenProject(s5l).Program.Docs).First().Lines[0] == "EDITED", eicLines[0]);
        C("DocDb edit: a new symbol group is appended to the .ESG in the documented form", Out(".ESG") == fx[".ESG"] + "\"SYN_GROUP_2\",\"SYNTHETIC SECOND GROUP\"" + NL);
        var easRow = Out(".EAS").Split(NL)[0];
        C("DocDb edit: an edited .EAS row keeps scope, device fields, xref flag and symbol group name (fields 2, 9 to 13)",
            easRow == $"\"{easAddr}\",\"0\",\"SYN_EDITED\",\"SYNTHETIC EDIT\",\"\",\"\",\"\",\"\",\"0\",\"\",\"\",\"0\",\"SYN_GROUP_1\"", easRow);
        C("DocDb edit: with the rung layout unchanged, .ERP and .NAM are exported byte-identical",
            Out(".ERP") == fx[".ERP"] && Out(".NAM") == fx[".NAM"] && re.Project!.LastExportNotes.Count == 0);
        bool refusedQuote = false, refusedLong = false;
        try { DocDatabase.SetInstructionComment(re.Program, eic0.Address, eic0.Type, ["LINE\nBREAK"]); } catch (InvalidOperationException) { refusedQuote = true; }
        try { DocDatabase.SetInstructionComment(re.Program, eic0.Address, eic0.Type, [new string('X', 21)]); } catch (InvalidOperationException) { refusedLong = true; }
        C("DocDb edit: a line break inside an .EIC field and a 21-character comment line (documented maximum 20) are refused", refusedQuote && refusedLong);

        // Rung inserted: the SLC still carries every comment (F2); the parsed .ERP is rewritten (its synthetic records
        // name no real rung, so they are kept as they were).
        int blocksBefore = re.Program.Files.Sum(f => f.Rungs.Count(r => r.SlcHadRungBlock));
        var lf = re.Program.Files.OrderByDescending(f => f.Rungs.Count).First().Number;
        re.Edit("insert (copy)", p => LadderDocument.InsertRung(p, lf, 1, Array.Empty<LadderElement>()));
        var res2 = re.ExportSlc(Path.Combine(root, "edit", "export2"), t0);
        var slc2 = File.ReadAllText(res2[0].Path, Encoding.Latin1);
        int blocksAfter = F2CommentChecks.Rungs(slc2).Count(r => r.Trailer.Contains("ATTACHED TO:RUNG", StringComparison.Ordinal));
        C("DocDb SYNTHETIC: after inserting a rung the .ERP and .NAM are still exported; the SLC keeps every rung comment block",
            res2.Any(r => r.Path.EndsWith(".ERP", StringComparison.Ordinal)) && res2.Any(r => r.Path.EndsWith(".NAM", StringComparison.Ordinal))
            && re.Project!.LastExportNotes.Count == 0 && blocksAfter == blocksBefore, string.Join(" | ", re.Project!.LastExportNotes));

        // A raw (unreadable) .ERP: exported only while the rung layout is unchanged; left out with a note after an insert.
        var xdir = Path.Combine(root, "raw-erp", "in");
        var xc = CopyIn(orig, xdir);
        var rawErp = "RUNG000002-000001,not quoted" + NL;
        File.WriteAllBytes(Path.Combine(xdir, Path.GetFileNameWithoutExtension(xc) + ".ERP"), Encoding.Latin1.GetBytes(rawErp));
        var xd = LadderDocument.ImportSlc(xc, "verify");
        var xres1 = xd.ExportSlc(Path.Combine(root, "raw-erp", "export1"), t0);
        var xlf = xd.Program.Files.OrderByDescending(f => f.Rungs.Count).First().Number;
        xd.Edit("insert (copy)", p => LadderDocument.InsertRung(p, xlf, 1, Array.Empty<LadderElement>()));
        var xres2 = xd.ExportSlc(Path.Combine(root, "raw-erp", "export2"), t0);
        var xs5l = Path.Combine(root, "raw-erp", "Projects", "x.s5l");
        xd.SaveProject(xs5l, "verify", t0);
        var xre = LadderDocument.OpenProject(xs5l);
        var xres3 = xre.ExportSlc(Path.Combine(root, "raw-erp", "export3"), t0);
        C("DocDb raw .ERP: exported byte-identical while the rungs are unchanged; after an insert it is left out with a note, kept in the .s5l, and still left out after reopening",
            xres1.Any(r => r.Path.EndsWith(".ERP", StringComparison.Ordinal) && File.ReadAllText(r.Path, Encoding.Latin1) == rawErp)
            && !xres2.Any(r => r.Path.EndsWith(".ERP", StringComparison.Ordinal)) && xd.Project!.LastExportNotes.Any(n => n.Contains(".ERP left out"))
            && xre.Program.Docs.Database.ContainsKey(DocDbKind.Erp) && !xres3.Any(r => r.Path.EndsWith(".ERP", StringComparison.Ordinal)));

        // Raw-only file: kept and exported byte for byte, not editable.
        var rdir = Path.Combine(root, "raw", "in");
        var rc = CopyIn(orig, rdir);
        var rawEic = "B3/0,XIC,not in the documented form" + NL;
        File.WriteAllBytes(Path.Combine(rdir, Path.GetFileNameWithoutExtension(rc) + ".EIC"), Encoding.Latin1.GetBytes(rawEic));
        var rd = LadderDocument.ImportSlc(rc, "verify");
        bool refused = false;
        try { rd.Edit("raw edit", p => DocDatabase.SetInstructionComment(p, "B3/0", "XIC", ["X"])); } catch (InvalidOperationException) { refused = true; }
        var rres = rd.ExportSlc(Path.Combine(root, "raw", "export"), t0);
        var rOut = rres.FirstOrDefault(r => r.Path.EndsWith(".EIC", StringComparison.Ordinal));
        C("DocDb raw store: an .EIC not in the documented form is kept, exported byte-identical, flagged in the notes and not editable",
            refused && rOut is not null && File.ReadAllText(rOut.Path, Encoding.Latin1) == rawEic && rd.Program.Notes.Any(n => n.Contains(".EIC") && n.Contains("not in the known form")));

        // Station prefix and lowercase extensions, and no sidecars at all.
        var pdir = Path.Combine(root, "prefix", "in");
        var pc = CopyIn(slcs[1], pdir);
        var st = Path.GetFileName(pc).Split(' ')[0];
        var pfx = Synthetic(LadderApi.LoadSlc(pc, null, null));
        foreach (var (ext, text) in pfx) File.WriteAllBytes(Path.Combine(pdir, st + ext.ToLowerInvariant()), Encoding.Latin1.GetBytes(text));
        var found = DocsLoader.FindDatabaseFiles(pc);
        var pd = LadderDocument.ImportSlc(pc, "verify");
        C($"DocDb: {st}.eic/.erp/.esg/.nam (station prefix, lowercase) are picked up like the .EAS rule", found.Count == 4 && pd.Project!.Sources.Count == 6, string.Join(", ", found.Values.Select(Path.GetFileName)));
        var ndir = Path.Combine(root, "none", "in");
        var nc = CopyIn(slcs[2], ndir);
        var nd = LadderDocument.ImportSlc(nc, "verify");
        var nres = nd.ExportSlc(Path.Combine(root, "none", "export"), t0);
        C("DocDb: Import with no sidecars works and Export writes the SLC alone", nres.Count == 1 && nd.Program.Docs.Database.Count == 0);
        C("DocDb: station originals unchanged and read-only after the tests", slcs.All(s => (File.GetAttributes(s) & FileAttributes.ReadOnly) != 0));
    }


    /// <summary>Hard documentation field limits (help and GR002J, plus the owner's bench). Edits cannot
    /// go past the cap. Import of SYNTHETIC over-limit fixtures is flagged in the program notes and not cut;
    /// Export writes the imported bytes and warns.</summary>
    static void Limits(Action<string, bool, string> C0, string root, List<string> slcs, DateTime t0)
    {
        void C(string l, bool c, string d = "") => C0(l, c, d);
        const int lineMax = DocFieldLimits.AddressDescriptionLineMax;
        var longDesc = "LOGIC EXPORT TEST ADDR DESC"; // 27 characters, all in one .EAS field (the edited station A test set)
        C("DocFieldLimits: 20 is per address-description line, not a total (help 199387, GR002J pp. 47-48; bench truncated this 27-character field to 20)",
            longDesc.Length == 27 && DocFieldLimits.StopAtLimit(lineMax, "", longDesc) == "LOGIC EXPORT TEST AD" && DocFieldLimits.StopAtLimit(lineMax, "", longDesc).Length == 20);
        C("DocFieldLimits: StopAtLimit refuses to grow imported over-limit text and allows shortening",
            DocFieldLimits.StopAtLimit(lineMax, longDesc, longDesc + "X") == longDesc
            && DocFieldLimits.StopAtLimit(lineMax, longDesc, "SHORT") == "SHORT"
            && DocFieldLimits.EditorMaxLength(lineMax, longDesc) == 27
            && DocFieldLimits.EditorMaxLength(lineMax, "OK") == 20);
        C("DocFieldLimits: rung comment cap is a different named constant (help 208599/209167: up to 64K; exact integer is an open question)",
            DocFieldLimits.RungCommentMaxChars == 65535
            && DocFieldLimits.RungCommentMaxChars != DocFieldLimits.AddressDescriptionLineMax
            && DocFieldLimits.RungCommentMaxChars != DocFieldLimits.PageTitleMax
            && "LOGIC EXPORT TEST RUNG COMMENT".Length == 30
            && "LOGIC EXPORT TEST RUNG COMMENT".Length <= DocFieldLimits.RungCommentMaxChars);
        C("DocFieldLimits: page title 80, symbol 20, instruction comment 5x20, symbol group 20/80, program file name 10 and description 50",
            DocFieldLimits.PageTitleMax == 80 && DocFieldLimits.SymbolMax == 20
            && DocFieldLimits.InstructionCommentLines == 5 && DocFieldLimits.InstructionCommentLineMax == 20
            && DocFieldLimits.SymbolGroupNameMax == 20 && DocFieldLimits.SymbolGroupDescriptionMax == 80
            && DocFieldLimits.ProgramFileNameMax == 10 && DocFieldLimits.ProgramFileDescriptionMax == 50);

        var orig = slcs[0];
        var work = Path.Combine(root, "limits");
        var p0 = LadderApi.LoadSlc(CopyIn(orig, Path.Combine(work, "api")), null, null);
        var doc0 = new LadderDocument(p0);
        var addr = p0.Docs.EasFields.Keys.FirstOrDefault() ?? "B3:0/0";
        bool threwLine = false, threwLines = false, threwSym = false, threwTitle = false, threwRung = false;
        try { doc0.Edit("x", p => LadderDocument.SetAddressDoc(p, addr, "OK", [new string('X', 21)])); } catch (InvalidOperationException) { threwLine = true; }
        try { doc0.Edit("x", p => LadderDocument.SetAddressDoc(p, addr, "OK", ["a", "b", "c", "d", "e", "f"])); } catch (InvalidOperationException) { threwLines = true; }
        try { doc0.Edit("x", p => LadderDocument.SetAddressDoc(p, addr, new string('S', 21), ["OK"])); } catch (InvalidOperationException) { threwSym = true; }
        int ri = p0.Files.First(f => f.Rungs.Count > 0).Number;
        try { doc0.Edit("x", p => LadderDocument.SetPageTitle(p, ri, 0, new string('T', 81))); } catch (InvalidOperationException) { threwTitle = true; }
        try { doc0.Edit("x", p => LadderDocument.SetComment(p, ri, 0, new string('C', DocFieldLimits.RungCommentMaxChars + 1))); } catch (InvalidOperationException) { threwRung = true; }
        bool accepted30 = false, accepted80 = false;
        doc0.Edit("ok", p => LadderDocument.SetComment(p, ri, 0, "LOGIC EXPORT TEST RUNG COMMENT"));
        accepted30 = doc0.Program.File(ri).Rungs[0].Comment == "LOGIC EXPORT TEST RUNG COMMENT";
        doc0.Edit("ok", p => LadderDocument.SetPageTitle(p, ri, 0, new string('P', 80)));
        accepted80 = (doc0.Program.File(ri).Rungs[0].Title ?? "").Length == 80;
        C("DocFieldLimits: SetAddressDoc / SetPageTitle / SetComment refuse over-limit edits and accept a 30-character rung comment and an 80-character page title",
            threwLine && threwLines && threwSym && threwTitle && threwRung && accepted30 && accepted80);

        // SYNTHETIC over-limit import (labelled). Bytes must be kept; notes must flag; Export must not cut.
        var dir = Path.Combine(work, "over", "in");
        var copy = CopyIn(orig, dir);
        var bn = Path.GetFileNameWithoutExtension(copy);
        var ops = Ops(LadderApi.LoadSlc(copy, null, null));
        var a = ops.Count > 0 ? ops[0].Addr : "B3:0/0";
        var mne = ops.Count > 0 ? ops[0].Mne : "XIC";
        if (mne.Length > 3) mne = mne[..3];
        var eas = $"\"{a}\",\"0\",\"SYN_OL\",\"{longDesc}\",\"\",\"\",\"\",\"\",\"0\",\"\",\"\",\"0\",\"\"" + NL;
        var eic = $"\"{a}\",\"{mne}\",\"{new string('I', 21)}\",\"\",\"\",\"\",\"\"" + NL;
        var esg = $"\"SYN_OVER_LIMIT_NAME_X\",\"{new string('G', 81)}\"" + NL;
        var title81 = new string('Z', 81);
        var erp = $"\"RUNG000003-000066\",\"{title81}\",\"LOGIC EXPORT TEST RUNG COMMENT\"" + NL;
        File.WriteAllBytes(Path.Combine(dir, bn + ".EAS"), Encoding.Latin1.GetBytes(eas));
        File.WriteAllBytes(Path.Combine(dir, bn + ".EIC"), Encoding.Latin1.GetBytes(eic));
        File.WriteAllBytes(Path.Combine(dir, bn + ".ESG"), Encoding.Latin1.GetBytes(esg));
        File.WriteAllBytes(Path.Combine(dir, bn + ".ERP"), Encoding.Latin1.GetBytes(erp));
        var od = LadderDocument.ImportSlc(copy, "verify");
        var notes = od.Program.Notes;
        var flags = DocFieldLimits.FindOverLimit(od.Program);
        bool descKept = od.Program.Docs.Descriptions.TryGetValue(a, out var dl) && dl.Count > 0 && dl[0] == longDesc;
        bool eicKept = DocDatabase.InstructionComments(od.Program.Docs).Any(x => x.Lines[0].Length == 21);
        bool esgKept = DocDatabase.SymbolGroups(od.Program.Docs).Any(x => x.Name.Length == 21 && x.Description.Length == 81);
        bool titleKept = DocDatabase.PageTitlesAndRungDescriptions(od.Program.Docs).Any(x => x.Title.Length == 81);
        bool rungNotFlagged = !flags.Any(f => f.Kind == "rung comment" && f.Length == 30);
        bool flagged = notes.Any(n => n.Contains("over-limit") && n.Contains("not cut") && n.Contains(a))
            && notes.Any(n => n.Contains("instruction comment") && n.Contains("not cut"))
            && notes.Any(n => n.Contains("page title") && n.Contains("not cut"))
            && notes.Any(n => n.Contains("symbol group") && n.Contains("not cut"));
        var ores = od.ExportSlc(Path.Combine(work, "over", "export"), t0);
        string Out(string ext) => File.ReadAllText(ores.First(r => r.Path.EndsWith(ext, StringComparison.Ordinal)).Path, Encoding.Latin1);
        bool bytesKept = Out(".EAS") == eas && Out(".EIC") == eic && Out(".ESG") == esg && Out(".ERP") == erp;
        bool exportWarn = od.Project!.LastExportNotes.Any(n => n.Contains("over-limit") && n.Contains("not cut"));
        C("DocDb SYNTHETIC over-limit import: over-limit text is flagged in the program notes, shown/stored in full (not cut), and Export writes the imported bytes with a warning; a 30-character rung comment is not flagged (help 208599/209167 64K, bench imported it in full)",
            descKept && eicKept && esgKept && titleKept && rungNotFlagged && flagged && bytesKept && exportWarn,
            $"flags {flags.Count}; notes {string.Join(" | ", notes.Where(n => n.Contains("over-limit")).Take(6))}; exportNotes {od.Project!.LastExportNotes.Count}");
    }

    /// <summary>Real-file gate: the owner's RSLogix 500 exports (StudioDocDbDir/STA .../, read-only) beside a COPY of each
    /// station SLC from the SLC folder (matched by base name). Originals are only read.</summary>
    static void RealGate(Action<string, bool, string> C0, Action<string> info, string root, DateTime t0)
    {
        void C(string l, bool c, string d = "") => C0(l, c, d);
        if (!Directory.Exists(StudioDocDbDir) || !Directory.Exists(Studio500.Ladder.Verify.LogicProjectChecks.StudioSlcDir))
        {
            info($"- SKIP: DocDb REAL GATE: the owner's real exports ({StudioDocDbDir}) or the station SLCs are not on this machine. Not passed.");
            return;
        }
        var tsv = new StringBuilder("station\tslc_sha_ok\teas\teic\terp\tesg\tnam\tidentical_of_6\terp_rung_records\terp_address_records\tslc_rung_blocks\tslc_output_blocks\terp_vs_slc_mismatch\twriter_eas\twriter_erp\terp_record_encoding\twriter_nam\tnam_vs_slc_names\tresult\n");
        int pass = 0, n = 0;
        var origHashes = new Dictionary<string, string>();
        foreach (var sd in Directory.GetDirectories(StudioDocDbDir).OrderBy(x => x, StringComparer.Ordinal))
        {
            var side = DbExt.Select(x => Directory.GetFiles(sd).FirstOrDefault(f => Path.GetExtension(f).Equals(x, StringComparison.OrdinalIgnoreCase))).ToList();
            if (side.All(x => x is null)) continue;
            n++;
            var bn = Path.GetFileNameWithoutExtension(side.First(x => x is not null)!);
            var station = bn.Split(' ')[0];
            var slc = Path.Combine(Studio500.Ladder.Verify.LogicProjectChecks.StudioSlcDir, bn + ".SLC");
            foreach (var f in side.Where(x => x is not null).Append(slc)) if (File.Exists(f)) origHashes[f!] = LogicProjectArchive.Sha256(File.ReadAllBytes(f!));
            if (!File.Exists(slc)) { C($"DocDb REAL {station}: matching SLC {bn}.SLC in the station SLC folder", false); continue; }
            var dir = Path.Combine(root, "real", station, "in");
            var copy = CopyIn(slc, dir);
            foreach (var f in side.Where(x => x is not null)) CopyIn(f!, dir);
            var doc = LadderDocument.ImportSlc(copy, "verify");
            var prog = doc.Program;
            var s5l = Path.Combine(root, "real", station, "Projects", station + ".s5l");
            doc.SaveProject(s5l, "verify", t0);
            var re = LadderDocument.OpenProject(s5l);
            var res = re.ExportSlc(Path.Combine(root, "real", station, "export"), t0);
            int same = 0;
            foreach (var i in new[] { copy }.Concat(side.Where(x => x is not null).Select(x => Path.Combine(dir, Path.GetFileName(x!)))))
            {
                var o = res.FirstOrDefault(r => Path.GetFileName(r.Path) == Path.GetFileName(i));
                if (o is not null && File.ReadAllBytes(o.Path).SequenceEqual(File.ReadAllBytes(i))) same++;
            }
            string In(string ext) => File.ReadAllText(Path.Combine(dir, bn + ext), Encoding.Latin1);
            var d = prog.Docs.Database;
            // The writers, run on what was read, give back the real files (used whenever something is edited).
            bool wEas = DocsLoader.WriteEas(prog) == In(".EAS");
            bool wErp = DocDatabase.Generate(prog, DocDbKind.Erp) == In(".ERP");
            var erp = d[DocDbKind.Erp];
            int encOk = erp.ErpAll.Count(r => DocDatabase.ErpEncode(r.Id, r.Title, r.Description) == r.Raw);
            bool wNam = DocDatabase.Generate(prog, DocDbKind.Nam) == In(".NAM");
            var namVsSlc = d[DocDbKind.Nam].NamNames.Select((x, i) => (x, i)).Where(t => prog.FindFile(t.i) is not null && (ProgramFileProperties.Name(prog, t.i) ?? "") != t.x).Count();
            var mism = DocDatabase.ErpVersusSlc(prog);
            int blocks = prog.Files.Sum(f => f.Rungs.Count(r => r.SlcHadRungBlock));
            // An output-attached description is repeated in the .SLC on each rung that uses the output (help 215081),
            // and listed once in the .ERP by address: compare distinct blocks.
            int outBlocks = prog.Files.SelectMany(f => f.Rungs).Where(r => r.SlcOutputBlock is not null).Select(r => r.SlcOutputBlock!.Replace("\r", "")).Distinct().Count();
            var outTitles = prog.Files.SelectMany(f => f.Rungs).Where(r => r.SlcOutputBlock is not null)
                .Select(r => r.SlcOutputBlock!.Replace("\r", "").Split('\n').FirstOrDefault(l => l.StartsWith("TITLE:"))?[6..].Trim() ?? "").Distinct().ToList();
            bool outSubset = outTitles.All(t => erp.ErpAddress.Any(a => a.Title.Trim() == t));
            int rungRecs = erp.ErpAll.Count(r => r.RungRef is not null);
            bool parsed = d.Values.All(x => x.Parsed);
            bool ok = side.All(x => x is not null) && same == 6 && res.Count == 6 && parsed;
            if (ok) pass++;
            C($"DocDb REAL {station}: SLC copy + the owner's .EAS .EIC .ERP .ESG .NAM picked up, saved in .s5l, reopened and exported byte-identical ({same} of 6); all five read (none raw)",
                ok, string.Join(", ", res.Select(r => Path.GetFileName(r.Path))) + " | " + string.Join(" | ", prog.Notes.Where(x => x.Contains(".E") || x.Contains(".NAM"))));
            C($"DocDb REAL {station}: .ERP rung records = .SLC embedded rung blocks at the same File:Rung with the same text ({rungRecs} records, {blocks} blocks, {mism.Count} differ); {erp.ErpAddress.Count} address records cover the {outBlocks} distinct ATTACHED TO:OUTPUT blocks",
                mism.Count == 0 && rungRecs == blocks && outSubset && erp.ErpOrphans.Count == 0, string.Join(", ", mism.Take(5)));
            C($"DocDb REAL {station}: writers rebuild the real files from what was read (.EAS {wEas}, .ERP {wErp}, each .ERP record re-encoded {encOk} of {erp.ErpAll.Count}, .NAM {wNam}); .NAM names = SLC PROJECT names ({namVsSlc} differ)",
                wEas && wErp && encOk == erp.ErpAll.Count && wNam && namVsSlc == 0);
            var over = DocFieldLimits.FindOverLimit(prog);
            C($"DocDb REAL {station}: no documentation field is over its documented limit (Export has no over-limit warning)",
                over.Count == 0 && re.Project!.LastExportNotes.All(n => !n.Contains("over-limit")),
                string.Join(" | ", over.Take(5)));
            tsv.Append($"{station}\t{origHashes[slc] == LogicProjectArchive.Sha256(File.ReadAllBytes(copy))}\t{new FileInfo(Path.Combine(dir, bn + ".EAS")).Length}B {prog.Docs.EasOrder.Count} rows\t{new FileInfo(Path.Combine(dir, bn + ".EIC")).Length}B\t{new FileInfo(Path.Combine(dir, bn + ".ERP")).Length}B\t{new FileInfo(Path.Combine(dir, bn + ".ESG")).Length}B\t{new FileInfo(Path.Combine(dir, bn + ".NAM")).Length}B {d[DocDbKind.Nam].NamNames.Count} names\t{same}\t{rungRecs}\t{erp.ErpAddress.Count}\t{blocks}\t{outBlocks}\t{mism.Count}\t{wEas}\t{wErp}\t{encOk}/{erp.ErpAll.Count}\t{wNam}\t{namVsSlc}\t{(ok ? "pass" : "FAIL")}\n");

            RealEdits(C0, root, station, copy, dir, bn, t0);
        }
        File.WriteAllText(Path.Combine(root, "..", "docdb-real-roundtrip.tsv"), tsv.ToString());
        C($"DocDb REAL GATE: {pass} of {n} stations round-trip the SLC plus all five real sidecars byte-identical (8 needed)", pass == 8 && n == 8);
        C("DocDb REAL: the owner's export files and the station SLCs are unchanged (sha256 before and after) and still read-only",
            origHashes.All(kv => LogicProjectArchive.Sha256(File.ReadAllBytes(kv.Key)) == kv.Value && (File.GetAttributes(kv.Key) & FileAttributes.ReadOnly) != 0));
    }

    /// <summary>Edits on the real copies: insert, delete, move rungs and change a rung comment; the .ERP follows the
    /// rungs and stays in step with the .SLC's embedded blocks; .EAS, .NAM, .EIC, .ESG behave.</summary>
    static void RealEdits(Action<string, bool, string> C0, string root, string station, string copy, string dir, string bn, DateTime t0)
    {
        void C(string l, bool c, string d = "") => C0(l, c, d);
        var doc = LadderDocument.ImportSlc(copy, "verify");
        var p0 = doc.Program;
        var lf = p0.Files.OrderByDescending(f => f.Rungs.Count(r => r.Erp is not null)).First();
        var withErp = lf.Rungs.Where(r => r.Erp is not null).ToList();
        var change = withErp.First(r => !string.IsNullOrEmpty(r.Erp!.Title) || !string.IsNullOrEmpty(r.Erp!.Description));
        var move = withErp.Last(r => r != change);
        var del = lf.Rungs.Last(r => r.Erp is null && !r.SlcHadRungBlock && r.SlcOutputBlock is null);
        var before = p0.Files.SelectMany(f => f.Rungs.Where(r => r.Erp is not null).Select(r => r.Erp!)).ToList();
        var easAddr = p0.Docs.Symbols.Keys.First();
        int renameFile = p0.Files.First(f => f.Number >= 3).Number;
        doc.Edit("real-copy edits", p =>
        {
            var f = p.File(lf.Number);
            LadderDocument.SetComment(p, lf.Number, f.Rungs.IndexOf(change), "VERIFY EDIT ON COPY\nSECOND LINE \"QUOTED\"");
            LadderDocument.InsertRung(p, lf.Number, 1, Array.Empty<LadderElement>());
            LadderDocument.DeleteRung(p, lf.Number, f.Rungs.IndexOf(del));
            LadderDocument.MoveRung(p, lf.Number, f.Rungs.IndexOf(move), 0);
            LadderDocument.SetAddressDoc(p, easAddr, "VERIFY_SYM", ["VERIFY EDIT"]);
            ProgramFileProperties.Rename(p, renameFile, "VERIFYNAME");
        });
        var s5l = Path.Combine(root, "real-edit", station, station + ".s5l");
        doc.SaveProject(s5l, "verify", t0);
        var re = LadderDocument.OpenProject(s5l);
        var res = re.ExportSlc(Path.Combine(root, "real-edit", station, "export"), t0);
        string Out(string ext) => File.ReadAllText(res.First(r => r.Path.EndsWith(ext, StringComparison.Ordinal)).Path, Encoding.Latin1);
        string In(string ext) => File.ReadAllText(Path.Combine(dir, bn + ext), Encoding.Latin1);
        var p = doc.Program;
        var outErp = DocDatabase.Parse(DocDbKind.Erp, Out(".ERP"));
        // Every original rung record is in the export once, numbered by its rung's new position, same text; the
        // re-commented rung's record carries the new text.
        var expected = new List<string>();
        foreach (var f in p.Files.OrderBy(x => x.Number))
            foreach (var r in f.Rungs)
                if (r.Erp is { } e)
                    expected.Add(r == change ? DocDatabase.ErpEncode($"RUNG{f.Number:000000}-{r.Number:000000}", r.Title, r.Comment)
                                             : $"\"RUNG{f.Number:000000}-{r.Number:000000}\"" + e.Raw[(e.Id.Length + 2)..]);
        var gotRung = outErp.ErpAll.Where(r => r.RungRef is not null).Select(r => r.Raw).ToList();
        var gotAddr = outErp.ErpAll.Where(r => r.RungRef is null).Select(r => r.Raw).ToList();
        var inErp = DocDatabase.Parse(DocDbKind.Erp, In(".ERP"));
        bool erpOk = outErp.Parsed && gotRung.SequenceEqual(expected) && gotAddr.SequenceEqual(inErp.ErpAddress.Select(a => a.Raw)) && gotRung.Count == before.Count;
        // Re-import the export: .ERP and .SLC blocks agree again on every rung.
        var rdir = Path.Combine(root, "real-edit", station, "reimport");
        Directory.CreateDirectory(rdir);
        foreach (var r in res) Studio500.Ladder.Verify.ScratchCopy.Copy(r.Path, Path.Combine(rdir, Path.GetFileName(r.Path)));
        var back = LadderDocument.ImportSlc(Path.Combine(rdir, bn + ".SLC"), "verify");
        var mism = DocDatabase.ErpVersusSlc(back.Program);
        var backChanged = back.Program.File(lf.Number).Rungs.First(r => r.Comment == "VERIFY EDIT ON COPY\nSECOND LINE \"QUOTED\"");
        C($"DocDb REAL {station} edits on copy (re-comment, insert at 1, delete, move to 0 in LAD {lf.Number}): every .ERP rung record follows its rung (renumbered, same bytes), the changed one is rewritten, address records unchanged; re-import: .ERP and .SLC blocks agree on every rung",
            erpOk && mism.Count == 0 && backChanged.Erp is not null && back.Program.Notes.All(n => !n.Contains("differ")),
            $"rung records {gotRung.Count} of {before.Count}; mismatches {string.Join(", ", mism.Take(4))}");
        var easIn = In(".EAS").Split("\r\n"); var easOut = Out(".EAS").Split("\r\n");
        int easDiff = easIn.Zip(easOut).Count(z => z.First != z.Second);
        C($"DocDb REAL {station}: an edited symbol changes exactly one .EAS row (order and every other row kept)", easIn.Length == easOut.Length && easDiff == 1);
        var namOut = DocDatabase.Parse(DocDbKind.Nam, Out(".NAM"));
        C($"DocDb REAL {station}: renaming program file {renameFile} rewrites only that .NAM record", namOut.Parsed && namOut.NamNames[renameFile] == "VERIFYNAME"
            && namOut.NamNames.Count == DocDatabase.Parse(DocDbKind.Nam, In(".NAM")).NamNames.Count
            && namOut.NamNames.Where((x, i) => i != renameFile).SequenceEqual(DocDatabase.Parse(DocDbKind.Nam, In(".NAM")).NamNames.Where((x, i) => i != renameFile)));
        C($"DocDb REAL {station}: the empty .EIC and .ESG are written back as empty files", Out(".EIC").Length == 0 && Out(".ESG").Length == 0);
    }
}
