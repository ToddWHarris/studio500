// Copyright (c) Bartlow Enterprises. All rights reserved.
// Section 24 (7 Dec 2026): AND, OR, XOR, NOT, NEG, ABS, SQR, TOD, FRD, SCP, CPT, ST and M0/M1 operands, SLC 500 OSR.
// Ground truth: RSLogix 500's own .SLC exports on the box (UNTITLED_R1.SLC, PV_*.SLC) and the manuals cited in
// InstructionTable.cs. The 141-rung measure is the .RSS rungs Logic could not hold before this change
// (rss-full-read-20261207 sweep) plus rungs whose .RSS body is not verified.
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Studio500.Ladder.Rss;

namespace Studio500.Ladder.Verify;

public static class InstrChecks
{
    static readonly string Cap = VerifyPaths.Lab + "/weekend-20261205/capture-20261205/";
    static readonly string Demos = VerifyPaths.References + "/samples-rockwell/rockwell-install/panelbuilder32-3.83.01/Demos/";
    static readonly string Samples = VerifyPaths.References + "/samples-rockwell/rockwell-install/rslogix-500-english-samples/";
    public static readonly string UntitledSlc = Cap + "UNTITLED_R1.SLC";
    static readonly string[] New = { "AND", "OR", "XOR", "NOT", "NEG", "ABS", "SQR", "TOD", "FRD", "SCP", "CPT" };

    /// <summary>The 9 .RSS files whose rungs make up the 141, and RSLogix's export of the same project where one exists
    /// (Same = false: export of this very file; true: export of another save of the same project).</summary>
    static readonly (string Rss, string? Slc, bool Same)[] Files =
    {
        (Cap + "UNTITLED_r1.RSS", UntitledSlc, false),
        (Cap + "UNTITLED_R1A.RSS", UntitledSlc, true),
        (Cap + "UNTITLED_R1_BAK003.RSS", UntitledSlc, true),
        (Demos + "Slc500/PV_Enet.RSS", Demos + "Slc500/PV_ENET.SLC", false),
        (Demos + "Slc500/PV_DH.RSS", Demos + "Slc500/PV_DH.SLC", false),
        (Demos + "Slc500/PV_DNet.RSS", Demos + "Slc500/PV_DNET.SLC", false),
        (Demos + "MicroLogix/Pv_ml1000dh.rss", Demos + "MicroLogix/PV_ML1000dh.SLC", false),
        (Samples + "IC500DMO.RSS", null, false),
        (Samples + "Example_for_1769_ASCII.RSS", null, false),
    };

    static string Sha(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();

    public static void Run(Action<string, bool, string> check, Action<string> info, string outDir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);

        // ---------- 1. specs ----------
        info("### 1. Instruction table");
        foreach (var m in New)
        {
            var s = InstructionTable.All.TryGetValue(m, out var sp) ? sp : null;
            C($"{m}: in the table, verified, output box, palette", s is not null && s.Side == InstructionSide.Output
                && s.Kind == DrawKind.Box && s.InPalette, s is null ? "missing" : $"{s.Manual} p.{s.RmPage}");
        }
        C("operand counts: AND/OR/XOR 3, NOT/NEG/ABS/SQR/TOD/FRD 2, SCP 6, CPT Dest + Expression",
            New.All(m => InstructionTable.Get(m).SlcArgs == m switch { "AND" or "OR" or "XOR" => 3, "SCP" => 6, _ => 2 })
            && InstructionTable.Get("CPT").Roles.Length == 1 && InstructionTable.Get("CPT").HasExpression);
        C("palette tabs list all 11 (Compute/Math, Move/Logical)", New.All(m => InstructionSets.Tabs.Any(t => t.Mnemonics.Contains(m))));
        C("ML1100 has no CPT (1763-RM001D); ML1400 has all 11 (1766-RM001J)",
            !InstructionSets.InList("ML1100", "CPT") && New.All(m => InstructionSets.InList("ML1400", m)));

        // ---------- 2. RSLogix export forms ----------
        info(""); info("### 2. .SLC text: parse and re-emit equals RSLogix's export (UNTITLED_R1.SLC, PV_*.SLC)");
        if (!File.Exists(UntitledSlc)) { info("- SKIP: " + UntitledSlc + " is not on this machine"); }
        else
        {
            var lines = File.ReadAllLines(UntitledSlc, Encoding.Latin1).Where(l => l.StartsWith("SOR ", StringComparison.Ordinal)).ToList();
            foreach (var m in New)
            {
                var hits = lines.Where(l => l.Split(' ').Contains(m)).ToList();
                int same = hits.Count(l => ReEmit(l) == l.TrimEnd());
                C($"{m}: every UNTITLED_R1.SLC rung using it re-emits byte for byte", hits.Count > 0 && same == hits.Count,
                    $"({same}/{hits.Count}) e.g. {hits.FirstOrDefault()}");
            }
        }
        var pv = Demos + "Slc500/PV_ENET.SLC";
        if (File.Exists(pv))
        {
            var osr = File.ReadAllLines(pv, Encoding.Latin1).Where(l => l.StartsWith("SOR ", StringComparison.Ordinal) && Regex.IsMatch(l, @" OSR \S+ (?!\S+:)")).ToList();
            C("SLC 500 OSR with one operand (PV_ENET.SLC, 1747-RM001G p.2-5): loads as an input and re-emits",
                osr.Count > 0 && osr.All(l => ReEmit(l) == l.TrimEnd()
                    && SlcFormat.ParseRungText(l).OfType<Instruction>().Where(i => i.Mnemonic == "OSR").All(i => i.Operands.Count == 1 && InstructionTable.For(i).Side == InstructionSide.Input)),
                $"({osr.Count} rungs)");
        }
        var ml = SlcFormat.ParseRungText("SOR XIC B3:0/0 OSR B3:0/1 B3:0/2 EOR").OfType<Instruction>().Single(i => i.Mnemonic == "OSR");
        C("MicroLogix OSR keeps Storage Bit and Output Bit (1763-RM001D p.164)", ml.Operands.Count == 2 && InstructionTable.For(ml).Side == InstructionSide.Output);

        // ---------- 3. ST, M and CPT text ----------
        info(""); info("### 3. ST and M0/M1 operands, CPT Expression");
        bool Ok(string t) { try { return SlcFormat.ParseOperand(t).Kind == OperandKind.NamedFile; } catch (FormatException) { return false; } }
        C("ST forms accepted: ST9:0, ST9:3.LEN, ST9:0.DATA[0], ST9:0.DATA[40], ST255:255, #ST9:0 (1766-RM001J Table 142)",
            new[] { "ST9:0", "ST9:3.LEN", "ST9:0.DATA[0]", "ST9:0.DATA[40]", "ST255:255", "#ST9:0" }.All(Ok));
        C("ST out of range refused: ST2:0 (file 3-255), ST9:256, ST9:0.DATA[41], ST9:0/1",
            !new[] { "ST2:0", "ST9:256", "ST9:0.DATA[41]", "ST9:0/1" }.Any(Ok));
        C("M forms accepted: M0:1.0, M1:30.3/15, #M1:1.0 (1747-RM001G p.E-20); M2:1.0, M0:0.0, M0:31.0 refused",
            new[] { "M0:1.0", "M1:30.3/15", "#M1:1.0" }.All(Ok) && !new[] { "M2:1.0", "M0:0.0", "M0:31.0" }.Any(Ok));
        var st = SlcFormat.ParseOperand("ST9:2.DATA[3]");
        C("ST9:2.DATA[3] text round trips", st.Text() == "ST9:2.DATA[3]", st.Text());

        var cptLine = "SOR CPT N7:2  N7:0 + N7:1  EOR";
        var cpt = SlcFormat.ParseRungText(cptLine).OfType<Instruction>().Single();
        C("CPT keeps the Expression verbatim and re-emits RSLogix's two-space form", cpt.Expression == " N7:0 + N7:1 " && ReEmit(cptLine) == cptLine, cpt.Expression ?? "");
        C("CPT Expression words: Table 99 accepted, an unknown word refused, unbalanced '(' refused",
            Throws(() => CptExpression.Check("N7:0 FOO N7:1")) && Throws(() => CptExpression.Check("(N7:0 + N7:1"))
            && !Throws(() => CptExpression.Check("(N7:0 + N7:1) * SQR N7:2 ** 2 AND N7:3")));
        C("typed CPT text without RSLogix's two spaces is refused with a clear message", Throws(() => SlcFormat.ParseRungText("SOR CPT N7:2 N7:0 + N7:1 EOR")));
        C("CptExpression.Stored writes one space before and after and single spaces inside", CptExpression.Stored("  N7:0   +  N7:1 ") == " N7:0 + N7:1 ");

        // ---------- 4. Verify (ProgramVerifier) rules ----------
        info(""); info("### 4. Verify rules");
        var p = BlankProgram.Create("ML1400", "instr");
        List<(Severity, string)> Chk(string rung) => ProgramVerifier.CheckInstruction(p, 2, SlcFormat.ParseRungText(rung).OfType<Instruction>().Single(), false);
        C("AND 1 3 N7:0: both sources constants is an error (1763-RM001D p.212)", Chk("SOR AND 1 3 N7:0 EOR").Any(x => x.Item1 == Severity.Error && x.Item2.Contains("both be constants")));
        C("AND N7:0 255 N7:0: no error", !Chk("SOR AND N7:0 255 N7:0 EOR").Any(x => x.Item1 == Severity.Error), string.Join("; ", Chk("SOR AND N7:0 255 N7:0 EOR").Select(x => x.Item2)));
        C("NEG M1:1.0 N7:0 on a MicroLogix 1400: M files are an error", Chk("SOR NEG M1:1.0 N7:0 EOR").Any(x => x.Item1 == Severity.Error && x.Item2.Contains("M0/M1")));
        C("CPT N7:2 with an unknown Expression word is an error", ProgramVerifier.CheckInstruction(p, 2,
            new Instruction("CPT", new[] { SlcFormat.ParseOperand("N7:2") }, new() { ["expression"] = " N7:0 FOO 1 " }), false).Any(x => x.Item1 == Severity.Error));
        C("one-operand OSR on a MicroLogix 1400 is an error", Chk("SOR OSR B3:0/1 OTE B3:0/2 EOR".Replace(" OTE B3:0/2", "")).Any(x => x.Item1 == Severity.Error && x.Item2.Contains("OSR with one operand")));
        var lay = new LadderLayout(LadderLayout.ModelLookup(p)).Rung(0, SlcFormat.ParseRungText(cptLine), p);
        C("ladder drawing: CPT box shows the Expression text", lay.Prims.OfType<TextPrim>().Any(t => t.Text.Contains("N7:0 + N7:1")));
        var xr = CrossReference.AllOperands(cpt).Select(o => o.Text()).ToList();
        C("cross reference sees the CPT Expression operands", xr.Contains("N7:0") && xr.Contains("N7:1") && xr.Contains("N7:2"), string.Join(",", xr));

        // ---------- 5. the 141 rungs ----------
        info(""); info("### 5. The 141 .RSS rungs (9 files): load, re-emit, and match RSLogix's export");
        var work = Path.Combine(outDir, "instr-141"); Directory.CreateDirectory(work);
        var present = Files.Where(f => File.Exists(f.Rss)).ToList();
        if (present.Count < Files.Length) { info($"- SKIP: {Files.Length - present.Count} of the 9 .RSS files are not on this machine"); return; }
        var before = present.ToDictionary(f => f.Rss, f => Sha(f.Rss));
        int n = 0, load = 0, rt = 0, exN = 0, exOk = 0, sameN = 0, sameOk = 0, nvN = 0;
        var log = new StringBuilder();
        foreach (var (rss, slc, same) in present)
        {
            var copy = Path.Combine(work, Path.GetFileName(rss));
            if (File.Exists(copy)) File.SetAttributes(copy, FileAttributes.Normal);
            File.Copy(rss, copy, true); File.SetAttributes(copy, FileAttributes.ReadOnly);
            var proj = RssReader.Read(copy);
            var exp = slc is not null && File.Exists(slc) ? ExportRungs(slc) : null;
            foreach (var f in proj.Files)
                foreach (var rg in f.Rungs)
                {
                    bool nv = !rg.BodyVerified || rg.NotVerified.Count > 0;
                    if (!nv && !IsTarget(rg.Text)) continue;
                    n++;
                    if (nv) { nvN++; log.Append($"NOT VERIFIED {Path.GetFileName(rss)} LAD {f.Number} R{rg.Index}: {string.Join("; ", rg.NotVerified)}\n"); continue; }
                    string back;
                    try { back = ReEmit(rg.Text); } catch (Exception ex) when (ex is FormatException or InvalidOperationException) { log.Append($"NOT LOADED {Path.GetFileName(rss)} LAD {f.Number} R{rg.Index}: {ex.Message}\n"); continue; }
                    load++;
                    if (back == rg.Text) rt++; else log.Append($"RT DIFF {Path.GetFileName(rss)} LAD {f.Number} R{rg.Index}\n  {rg.Text}\n  {back}\n");
                    if (exp is not null && exp.TryGetValue((f.Number, rg.Index), out var line))
                    {
                        bool ok = line.TrimEnd() == back;
                        if (same) { sameN++; if (ok) sameOk++; } else { exN++; if (ok) exOk++; }
                        if (!ok) log.Append($"SLC DIFF {Path.GetFileName(rss)} LAD {f.Number} R{rg.Index}\n  {line}\n  {back}\n");
                    }
                }
        }
        File.WriteAllText(Path.Combine(work, "instr-141-log.txt"), log.ToString());
        info($"- {n} target rungs: {load} load, {rt} re-emit the .RSS text byte for byte; RSLogix export of the same file {exOk}/{exN}; export of another save of the same project {sameOk}/{sameN}; {nvN} not loaded (body not verified: opcodes not proven against an RSLogix export); details {Path.Combine(work, "instr-141-log.txt")}");
        C("141 target rungs found (rungs with the 11 instructions, ST/M operands or one-operand OSR, plus unverified bodies)", n == 141, $"({n})");
        C("136 of the 141 load and re-emit the .RSS text byte for byte; the other 5 are the unverified IC500DMO bodies", load == 136 && rt == 136 && nvN == 5, $"(load {load}, rt {rt}, not verified {nvN})");
        C("every target rung with an RSLogix export matches it byte for byte (same file 21, other save of the same project 24)",
            exN == 21 && exOk == 21 && sameN == 24 && sameOk == 24, $"(same file {exOk}/{exN}, same project {sameOk}/{sameN})");
        var r1 = RssImport.Load(Path.Combine(work, "UNTITLED_r1.RSS"));
        C("UNTITLED_r1.RSS now opens complete and its .SLC is RSLogix's export byte for byte",
            r1.Complete && r1.Slc.SlcText == File.ReadAllText(UntitledSlc, Encoding.Latin1), r1.Complete ? "" : string.Join("; ", r1.Missing.Take(2)));
        C("the 9 original .RSS files are unchanged (sha256 before and after)", present.All(f => Sha(f.Rss) == before[f.Rss]));
    }

    static bool Throws(Action a) { try { a(); return false; } catch (FormatException) { return true; } }

    /// <summary>Parse an RSLogix rung line and write it back the way Logic exports it.</summary>
    static string ReEmit(string line)
    {
        var extra = new List<SlcFormat.InlineParams>();
        var els = SlcFormat.ParseRungText(line, extra);
        var p = new LadderProgram("x", null, new List<ProgramFile>(), new Dictionary<string, DataFile>());
        foreach (var ip in extra)
        {
            var key = ip.Target.DataKey;
            if (!p.Data.TryGetValue(key, out var df)) p.Data[key] = df = new DataFile(ip.Target.FileType, ip.Target.FileNumber, new int[0]);
            while (df.Words.Count < (ip.Target.Element + 1) * 3) df.Words.Add(0);
            df.Words[ip.Target.Element * 3 + 1] = ip.Preset & 0xFFFF; df.Words[ip.Target.Element * 3 + 2] = ip.Accum & 0xFFFF;
        }
        return "SOR " + string.Join(" ", Canon.Tokens(els, p)) + " EOR";
    }

    static readonly Regex NamedRx = new(@"^#?(ST\d+:|M[01]:)", RegexOptions.Compiled);

    /// <summary>A rung the base branch could not hold: one of the 11 instructions, an ST or M operand, or OSR with one operand.</summary>
    static bool IsTarget(string text)
    {
        var t = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < t.Length; i++)
        {
            if (New.Contains(t[i]) || NamedRx.IsMatch(t[i])) return true;
            if (t[i] == "OSR" && i + 2 < t.Length && !Regex.IsMatch(t[i + 2], @"^#?[A-Z]+\d*:")) return true;
        }
        return false;
    }

    static Dictionary<(int, int), string> ExportRungs(string path)
    {
        var d = new Dictionary<(int, int), string>(); int lad = -1, rung = -1;
        foreach (var l in File.ReadAllLines(path, Encoding.Latin1))
        {
            if (l.StartsWith("LADDER ", StringComparison.Ordinal)) { lad = int.Parse(l.Substring(7).Trim()); rung = -1; continue; }
            var m = Regex.Match(l, @"^% Rung: (\d+) %$");
            if (m.Success) { rung = int.Parse(m.Groups[1].Value); continue; }
            if (l.StartsWith("SOR ", StringComparison.Ordinal) && lad >= 0 && rung >= 0 && !d.ContainsKey((lad, rung))) d[(lad, rung)] = l;
        }
        return d;
    }
}
