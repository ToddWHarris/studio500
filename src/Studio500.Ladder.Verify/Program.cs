// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio500.Ladder.Verify: reproduces ladder-viewer/verify_model.py in C# and tests offline editing.
// Usage: Studio500.Ladder.Verify --rev0 <dir with BENCH_R0*.SLC/.EAS/_RUNGS.txt> --image <upload dir> [--image <dir>]
//        [--pv <PV_ML1200dh.SLC>] [--r2-compiler <COMPILER_ObjectData.bin>] [--r2-rss <BENCH_R0_ONLINETEST_r2.RSS>]
//        [--dl-base <upload dir>]... [--capture-i <reassembled capture i dir> --capture-i-base <upload dir>] [--out <report dir>]
//        [--rung-image <upload-style dir, e.g. RSS-derived rss-r2>]...  (section 11: SYS 0 rebuild for rung changes)
//        [--layout-image <rss-r4-lad4 / rss-r4-n9>]...  (section 12: layout changes; needs --rung-image .../rss-r4 as the base)
// Exit code 0 when every check passes. Reads files only; writes only into --out. No network.
using System.Security.Cryptography;
using System.Text;
using Studio500.Ladder;
using Studio500.Core;
using Studio500.Core.Plc;
using Studio500.Ladder.Verify;
using Studio500.Core.Security;
using Studio500.Core.Logging;
using Ins = Studio500.Ladder.Instruction;

var argv = Environment.GetCommandLineArgs();
if (argv.Contains("--version") || argv.Contains("-V"))
{
    Console.WriteLine(VerifyRevision.VersionText());
    return 0;
}
if (argv.Contains("--help") || argv.Contains("-h"))
{
    Console.WriteLine(VerifyRevision.HelpText());
    return 0;
}

// Section 25 quick modes (5 Dec 2026): --dtm (offline section 25 only) and --dtm-online PORT (127.0.0.1 emulator only).
if (argv.Contains("--dtm") || argv.Contains("--dtm-online"))
    return DtmQuick.Run(argv);
var simOnly = Environment.GetCommandLineArgs().Contains("--sim") && Arg("--rev0") is null;
var emuOnly = Environment.GetCommandLineArgs().Contains("--emu-writes") && Arg("--rev0") is null;
var bench1400Only = Environment.GetCommandLineArgs().Contains("--bench-1400") && Arg("--rev0") is null;
var rssOnly = Environment.GetCommandLineArgs().Contains("--rss") && Arg("--rev0") is null;
var reportsOnly = Environment.GetCommandLineArgs().Contains("--reports") && Arg("--rev0") is null;
var cgrOnly = Environment.GetCommandLineArgs().Contains("--compare-goto") && Arg("--rev0") is null;
var ml1400Only = Environment.GetCommandLineArgs().Contains("--ml1400-upload") && Arg("--rev0") is null;
var rev0 = Arg("--rev0") ?? (emuOnly || simOnly || bench1400Only || rssOnly || reportsOnly || Arg("--online-edit-e2e") is not null || cgrOnly || ml1400Only ? "" : throw new ArgumentException("--rev0 required"));
var images = Args("--image");
var pv = Arg("--pv");
var r2Compiler = Arg("--r2-compiler"); var r2Rss = Arg("--r2-rss");
var dlBases = Args("--dl-base"); var capI = Arg("--capture-i"); var capIBase = Arg("--capture-i-base");
var rungImgs = Args("--rung-image");
var layoutImgs = Args("--layout-image");
var outDir = Path.GetFullPath(Arg("--out") ?? Path.Combine(Path.GetTempPath(), "studio500-ladder-verify"));
Directory.CreateDirectory(outDir);
var report = new List<string> { "# Studio500.Ladder verification (C#, offline)", "",
    $"Run {DateTime.Now:yyyy-MM-dd h:mm:ss tt} local time. Inputs are files only; no PLC contact.", "" };
bool okAll = true;
void Check(string label, bool cond, string detail = "")
{
    okAll &= cond;
    var line = $"- {(cond ? "PASS" : "FAIL")}: {label}{(detail.Length > 0 ? " " + detail : "")}";
    report.Add(line); Console.WriteLine(line);
}
void Info(string s) { report.Add(s); Console.WriteLine(s); }

if (simOnly)
{
    Info("## 20. Machine Sim v1 (Studio500.Sim): validator, evaluator, templates, JSON (fake host, deterministic time)"); Info("");
    SimChecks.Run((l, c, d) => Check(l, c, d), Info);
    string? root19 = null;
    for (var d19 = new DirectoryInfo(AppContext.BaseDirectory); d19 is not null; d19 = d19.Parent)
        if (File.Exists(Path.Combine(d19.FullName, "src", "Studio500.sln"))) { root19 = d19.FullName; break; }
    Info(""); Info("## 20b. presence sim (station A example)"); Info("");
    FaultInjectionChecks.Run((l, c, d) => Check(l, c, d), Info, root19);
    Ml1400Checks.Run((l, c, d) => Check(l, c, d), Info, outDir);
    BehaviorChecks.Run((l, c, d) => Check(l, c, d), Info);
    Info(""); Info("## 20c. Launcher: Machine Sim admin port (running emulator's actual port, or a clear message)"); Info("");
    MachineSimPortChecks.Run((l, c, d) => Check(l, c, d), Info, root19);
    Info(""); Info("## 20d. ML1400 download write lock: allowed Channel 1 address is a per-user setting (default unset = blocked)"); Info("");
    Ml1400Channel1SettingChecks.Run((l, c, d) => Check(l, c, d), Info, root19);
    Info(""); Info("## 20e. plc-connections.json lives in the per-user config folder (one-time migration from the old location)"); Info("");
    PlcConnectionsLocationChecks.Run((l, c, d) => Check(l, c, d), Info);
    Info(""); Info("## 20f. Machine Sim has its own icon (Launcher tile, Inno shortcut, .deb desktop entry)"); Info("");
    MachineSimIconChecks.Run((l, c, d) => Check(l, c, d), Info, root19);
    Info(""); Info("## 20g. Operator panel: OptoTouch START style and cosmetic no PLC I/O items"); Info("");
    OperatorPanelChecks.Run((l, c, d) => Check(l, c, d));
    Info("");
    Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
    File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
    return okAll ? 0 : 1;
}

if (Arg("--online-edit-e2e") is string oeTarget)
{
    Info("## 24. Logic 1.17.0 online edits: target policy and the RSLogix 500 flow end to end on the loopback emulator"); Info("");
    OnlineEditTargetChecks.Policy((l, c, d) => Check(l, c, d ?? ""), Info);
    var hp = oeTarget.Split(':');
    try { OnlineEditTargetChecks.EndToEnd((l, c, d) => Check(l, c, d ?? ""), Info, hp[0], int.Parse(hp[1]), Arg("--slc") ?? throw new ArgumentException("--slc required"), outDir); }
    catch (Exception ex) { Check("24 e2e: ran without an unexpected exception", false, ex.GetType().Name + ": " + ex.Message); }
    Info("");
    Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
    File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
    return okAll ? 0 : 1;
}

if (emuOnly)
{
    Info("## Emulator dry-run of each send path (127.0.0.1 only, never the bench)");
    EmuWriteCheck.Run((l, c) => Check(l, c), Info);
    Info("");
    Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
    File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
    return okAll ? 0 : 1;
}

if (bench1400Only)
{
    Info("## Bench MicroLogix 1400 as-found capture (2 Dec 2026): directory parse, rung CRC, write-switch allowlist. Files only, no PLC contact.");
    Bench1400CaptureChecks.Run((l, c, d) => Check(l, c, d), Info);
    Info("");
    Info("## Cap1 RSLogix 500 download (2 Dec 2026): 1400 encoder and 1766 DownloadPlan, byte-compare to the capture. Files only, no PLC contact.");
    Cap1EncodeChecks.Run((l, c, d) => Check(l, c, d), Info);
    Cap2EncodeChecks.Run((l, c, d) => Check(l, c, d), Info);
    Info("");
    Info("## ST/Indirect 1400 test (23 Dec 2026): BinaryCodec1400 encode/decode against rss-0904.RSS COMPILER. Files only, no PLC contact.");
    StIndirect1400Checks.Run((l, c, d) => Check(l, c, d), Info);
    Info("");
    Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
    File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
    return okAll ? 0 : 1;
}

if (ml1400Only)
{
    Info("## 27. ML1400 upload reader (ml1400-upload-20261205)"); Info("");
    Ml1400UploadChecks.Run((l, c, d) => Check(l, c, d ?? ""), Info, Arg("--ml1400-extra"), Arg("--ml1400-rss"), Path.Combine(outDir, "ml1400"));
    Info("");
    Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
    File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
    return okAll ? 0 : 1;
}

if (cgrOnly && Arg("--make-variant2") is { } mkVariant2)
{
    CompareGapChecks.MakeVariantGaps(Arg("--from") ?? throw new ArgumentException("--from <.s5l> required"), mkVariant2);
    Console.WriteLine("wrote " + mkVariant2);
    return 0;
}
if (cgrOnly && Arg("--make-variant") is { } mkVariant)
{
    CompareGotoRecoveryChecks.MakeVariant(Arg("--from") ?? throw new ArgumentException("--from <.s5l> required"), mkVariant);
    Console.WriteLine("wrote " + mkVariant);
    return 0;
}
if (cgrOnly)
{
    Info("## 26. Tools > Compare, Search > Goto (Ctrl+G), .s5l auto-backup and crash recovery (compare-goto-20261205)"); Info("");
    CompareGotoRecoveryChecks.Run((l, c, d) => Check(l, c, d), Info, Arg("--compare-upload"), Arg("--compare-rss"));
    Info("");
    Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
    File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
    return okAll ? 0 : 1;
}

if (reportsOnly)
{
    Info("## 21za. Reports (PDF) and documentation CSV / .EAS / .ERP import and export"); Info("");
    string? repoRootR = null;
    for (var dR = new DirectoryInfo(AppContext.BaseDirectory); dR is not null; dR = dR.Parent)
        if (Directory.Exists(Path.Combine(dR.FullName, "src", "Studio500.Ladder")) && Directory.Exists(Path.Combine(dR.FullName, "samples"))) { repoRootR = dR.FullName; break; }
    ReportChecks.Run((l, c, d) => Check(l, c, d), Info, repoRootR, outDir);
    Info("");
    Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
    File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
    return okAll ? 0 : 1;
}

if (rssOnly)
{
    Info("## 23. .RSS in Logic (RssReader, RssWriter): golden, sweep, damaged files, document, complete read, writing a new .RSS"); Info("");
    RssReadChecks.Run((l, c, d) => Check(l, c, d), Info, outDir);
    Info(""); Info("## 24. AND, OR, XOR, NOT, NEG, ABS, SQR, TOD, FRD, SCP, CPT; ST and M operands; SLC 500 OSR (141 .RSS rungs)"); Info("");
    InstrChecks.Run((l, c, d) => Check(l, c, d), Info, outDir);
    Info("");
    Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
    File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
    return okAll ? 0 : 1;
}

string Eas = Path.Combine(rev0, "BENCH_R0.EAS"), Rtx = Path.Combine(rev0, "BENCH_R0_RUNGS.txt");
Documentation Docs() => DocsLoader.Load(Eas, Rtx);
var slcNames = new[] { "BENCH_R0_ML1100.SLC", "BENCH_R0.SLC" };
var slc = slcNames.ToDictionary(n => n, n => SlcFormat.Load(Path.Combine(rev0, n), Eas, Rtx));
var imgs = images.ToDictionary(d => d, d => BinaryCodec.LoadImage(d, Docs()));
var refp = slc["BENCH_R0_ML1100.SLC"];

Info("## 1. Loaders produce the same program logic"); Info("");
Check("BENCH_R0_ML1100.SLC and BENCH_R0.SLC give identical logic", Canon.Logic(slc["BENCH_R0.SLC"]) == Canon.Logic(refp));
Check("SLC processor text", refp.Processor == "Bul.1763     MicroLogix 1100 Series B", $"(`{refp.Processor}`)");
{
    var st = LadderApi.Timers(refp);
    Check("SLC TON time base from the operand text", st.Count == 2 && st.All(t => t.TimeBase == "0.01" && t.Source == TimeBaseSource.SlcText && t.Opcode is null && t.CtlTimeBase == "0.01"),
        "(" + string.Join("; ", st.Select(t => $"{t.Address} {t.TimeBase} s")) + ")");
}
foreach (var (k, p) in imgs)
{
    Check($"SLC model == binary model, {k}", Canon.Logic(p) == Canon.Logic(refp),
        $"({p.Files.Sum(f => f.Rungs.Count)} rungs in {p.Files.Count} files; END rung in each binary file: {p.Files.All(f => f.HasEndRung)})");
    foreach (var f in refp.Files)
    {
        var bf = p.File(f.Number);
        foreach (var (ra, rb) in f.Rungs.Zip(bf.Rungs))
        {
            string ta = Canon.RungMnemonic(ra, refp), tb = Canon.RungMnemonic(rb, p);
            if (ta != tb) Info($"  - INFO {k}, LAD {f.Number} rung {ra.Number}: SLC `{ta}` vs binary `{tb}`");
        }
    }
    var tms = LadderApi.Timers(p);
    Check($"binary TON time base from the opcode, {k}", tms.Count == 2 && tms.All(t => t.TimeBase == "0.01" && t.Seconds == 0.01 && t.Source == TimeBaseSource.Opcode && t.Opcode == 0x0F),
        "(" + string.Join("; ", tms.Select(t => $"{t.Address} {t.TimeBase} s opcode 0x{t.Opcode:X2}")) + ")");
    var t4 = p.Data["T4"].Words; var c5 = p.Data["C5"].Words;
    Check($"presets T4:0/T4:1/C5:0 = 100/400/10, {k}", t4[1] == 100 && t4[4] == 400 && c5[1] == 10);
    Check($"program name from SYS 0 = SLC PROJECT name, {k}", p.Name == refp.Name, $"({p.Name})");
}

Info(""); Info("## 2. Rung checksum (CRC-16/ARC over the word-swapped body)"); Info("");
int nOk = 0, nAll = 0;
foreach (var d in images)
    foreach (var fn in Directory.GetFiles(d, "*_type22_*").Order())
        foreach (var (raw, cs) in BinaryCodec.SplitRungs(File.ReadAllBytes(fn))) { nAll++; if (BinaryCodec.RungChecksum(raw.AsSpan(6)) == cs) nOk++; }
Check($"computed checksum equals stored checksum on {nOk}/{nAll} rungs", nOk == nAll && nAll > 0);
var ins64239 = Convert.FromHexString("0006892f160039080103b04f0f002f080103b04f0e00");
Check("online-edit insert rung (capture g frame 64239) checksum 0x2F89", BinaryCodec.RungChecksum(ins64239.AsSpan(6)) == 0x2F89);
Check("Python reference rung_checksum is the same CRC (END rung body 0C 02 -> header csum 0x6501)",
    BinaryCodec.EncodeEndRung().SequenceEqual(Convert.FromHexString("000601650800" + "0c02")));

Info(""); Info("## 3. Serializer round trip"); Info("");
foreach (var (k, p) in imgs)
{
    foreach (var f in p.Files)
    {
        var blob = File.ReadAllBytes(Directory.GetFiles(k, $"file{f.Number:00}_type22*")[0]);
        var raws = BinaryCodec.SplitRungs(blob);
        int same = f.Rungs.Select((r, i) => BinaryCodec.EncodeRung(r.Elements, p.AddressMap!).SequenceEqual(raws[i].Raw)).Count(x => x);
        bool endOk = BinaryCodec.EncodeEndRung().SequenceEqual(raws[^1].Raw);
        Check($"{Path.GetFileName(k)} LAD {f.Number}: binary model -> bytes identical for {same}/{f.Rungs.Count} rungs + END {endOk}", same == f.Rungs.Count && endOk);
        var whole = BinaryCodec.EncodeLadderFile(f, p.AddressMap!);
        Check($"{Path.GetFileName(k)} LAD {f.Number}: whole file {whole.Length} B identical, SHA256 {Convert.ToHexString(SHA256.HashData(whole))[..16].ToLowerInvariant()}...", whole.SequenceEqual(blob));
        Check($"{Path.GetFileName(k)} LAD {f.Number}: SLC model -> bytes (pointers from this image) identical",
            BinaryCodec.EncodeLadderFile(refp.File(f.Number), p.AddressMap!).SequenceEqual(blob));
    }
}
foreach (var n in slcNames)
{
    var orig = File.ReadAllBytes(Path.Combine(rev0, n));
    var w = Encoding.Latin1.GetBytes(SlcFormat.Write(slc[n]));
    Check($"SLC writer reproduces {n} byte for byte ({orig.Length} B)", w.SequenceEqual(orig), w.SequenceEqual(orig) ? "" : $"(wrote {w.Length} B, first diff at {FirstDiff(w, orig)})");
}
{
    var orig = File.ReadAllBytes(Rtx);
    var title = Encoding.Latin1.GetString(orig).Split("\r\n")[0];
    var w = Encoding.Latin1.GetBytes(DocsLoader.WriteRungsTxt(refp, title));
    Check($"RUNGS.txt writer reproduces BENCH_R0_RUNGS.txt byte for byte ({orig.Length} B)", w.SequenceEqual(orig), w.SequenceEqual(orig) ? "" : $"(first diff at {FirstDiff(w, orig)})");
}

Info(""); Info("## 4. Rendering (same layout rules as ladder_render.py)"); Info("");
foreach (var (tag, p) in new[] { ("slc", refp) }.Concat(imgs.Select((kv, i) => ($"bin{i}", kv.Value))))
{
    var lay = new LadderLayout(LadderLayout.ModelLookup(p));
    var sb = new StringBuilder();
    foreach (var f in p.Files)
    {
        foreach (var r in f.Rungs) sb.Append($"LAD {f.Number} RUNG {r.Number}\n").Append(LadderLayout.ToSvg(lay.Rung(r.Number, r.Elements, p))).Append('\n');
        sb.Append($"LAD {f.Number} END\n").Append(LadderLayout.ToSvg(lay.EndRung(f.Rungs.Count))).Append('\n');
    }
    var path = Path.Combine(outDir, $"cs-render-{tag}.txt");
    File.WriteAllText(path, sb.ToString());
    Info($"- wrote {path} ({p.Files.Sum(f => f.Rungs.Count + 1)} rung drawings; compare with ladder-viewer/compare_cs_render.py)");
}

Info(""); Info("## 5. Verify function on the unedited program"); Info("");
foreach (var (tag, p, map) in new[] { ("SLC", refp, imgs.Values.FirstOrDefault()?.AddressMap) }.Concat(imgs.Select(kv => (Path.GetFileName(kv.Key), kv.Value, kv.Value.AddressMap))))
{
    var iss = ProgramVerifier.Verify(p, map);
    Check($"{tag}: Verify finds 0 errors and 0 warnings (time base known from text or opcode)", iss.All(i => i.Severity == Severity.Info), $"({iss.Count(i => i.Severity == Severity.Error)} errors, {iss.Count(i => i.Severity == Severity.Warning)} warnings, {iss.Count(i => i.Severity == Severity.Info)} info)");
    if (p.SourceKind == ProgramSourceKind.BinaryUpload)
        Check($"{tag}: Verify text shows the TON time base from the opcode", iss.Count(i => i.Message.Contains("time base 0.01 s (from opcode 0x0F)")) == 2);
    foreach (var i in iss) Info("    - " + i);
}

Info(""); Info("## 6. Offline edit test on a copy (open, edit, save, reload, verify, re-render)"); Info("");
{
    var work = Path.Combine(outDir, "edit-test"); Directory.CreateDirectory(work);
    var src = Path.Combine(work, $"BENCH_R0_ML1100_copy_{DateTime.Now:yyyyMMdd-HHmmss}.SLC");
    ScratchCopy.Copy(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"), src);
    var doc = new LadderDocument(SlcFormat.Load(src, Eas, Rtx)) { BinaryMap = imgs.Values.FirstOrDefault()?.AddressMap, BinaryMapSource = images.FirstOrDefault() };
    var before = Canon.Logic(doc.Program);
    // a) insert a rung after rung 16 of LAD 2: XIC B3:0/3 OTE B3:1/1 (B3 has 2 elements; both exist)
    doc.Edit("Insert rung", p => LadderDocument.InsertRung(p, 2, 17,
        SlcFormat.ParseRungText("XIC B3:0/3 OTE B3:1/1"), "Editor test: copy of heartbeat to B3:1/1"));
    Check("insert rung: LAD 2 now has 18 rungs, numbered 0..17", doc.Program.File(2).Rungs.Count == 18 && doc.Program.File(2).Rungs[17].Number == 17);
    // b) insert an instruction (XIO B11:0/2 after the XIC) and edit an operand
    doc.Edit("Insert XIO", p => { var r = p.File(2).Rungs[17]; LadderDocument.InsertInstruction(r, r.Elements[0], new Instruction("XIO", new[] { SlcFormat.ParseOperand("B11:0/2") })); });
    doc.Edit("Edit operand", p => { var r = p.File(2).Rungs[17]; ((Instruction)r.Elements[2]).Operands[0] = SlcFormat.ParseOperand("B3:1/2"); });
    Check("rung 17 text", Canon.RungMnemonic(doc.Program.File(2).Rungs[17], doc.Program) == "SOR XIC B3:0/3 XIO B11:0/2 OTE B3:1/2 EOR", Canon.RungMnemonic(doc.Program.File(2).Rungs[17], doc.Program));
    // c) timer preset change and comment edit
    doc.Edit("Preset", p => LadderDocument.SetPresetAccum(p, SlcFormat.ParseOperand("T4:0"), 150, 0));
    doc.Edit("Comment", p => LadderDocument.SetComment(p, 2, 4, "Test: T4:0 1.50 s on-delay on effective input 2"));
    // d) delete rung 3 then undo it; redo then undo again
    doc.Edit("Delete rung", p => LadderDocument.DeleteRung(p, 2, 3));
    Check("delete rung: 17 rungs, comments renumbered", doc.Program.File(2).Rungs.Count == 17 && doc.Program.File(2).Rungs[3].Comment == "Test: T4:0 1.50 s on-delay on effective input 2");
    doc.Undo();
    Check("undo restores rung 3", doc.Program.File(2).Rungs.Count == 18 && Canon.RungMnemonic(doc.Program.File(2).Rungs[3], doc.Program) == "SOR XIC B12:0/5 MOV 0 N7:0 EOR");
    doc.Redo(); Check("redo deletes it again", doc.Program.File(2).Rungs.Count == 17);
    doc.Undo();
    // e) invalid operand is caught by Verify
    var bad = doc.Program.Clone();
    ((Instruction)bad.File(2).Rungs[17].Elements[2]).Operands[0] = SlcFormat.ParseOperand("B3:9/0");
    var badIss = ProgramVerifier.Verify(bad);
    Check("Verify flags B3:9/0 (beyond B3 size)", badIss.Any(i => i.Severity == Severity.Error && i.Message.Contains("beyond B3 size")));
    var bad2 = doc.Program.Clone();
    ((Instruction)bad2.File(2).Rungs[17].Elements[0]).Operands[0] = SlcFormat.ParseOperand("N9:0/0");
    Check("Verify flags N9:0/0 (no such file)", ProgramVerifier.Verify(bad2).Any(i => i.Severity == Severity.Error && i.Message.Contains("does not exist")));
    var bad3 = doc.Program.Clone();
    bad3.File(2).Rungs[3].Elements[1] = new Instruction("MOV", new[] { SlcFormat.ParseOperand("0"), SlcFormat.ParseOperand("5") });
    Check("Verify flags MOV with a constant destination", ProgramVerifier.Verify(bad3).Any(i => i.Severity == Severity.Error && i.Message.Contains("destination must be an address")));
    var bad4 = doc.Program.Clone();
    bad4.File(2).Rungs[5].Elements[0] = new Instruction("XIC", new[] { SlcFormat.ParseOperand("N7:0") });
    Check("Verify flags XIC on a word address", ProgramVerifier.Verify(bad4).Any(i => i.Severity == Severity.Error && i.Message.Contains("bit address expected")));
    // f) save: refuses the source path and an existing file; default name is timestamped
    bool refusedSrc = false, refusedExisting = false;
    try { doc.SaveAsSlc(src); } catch (InvalidOperationException) { refusedSrc = true; }
    var existing = Path.Combine(work, "exists.SLC"); File.WriteAllText(existing, "x");
    try { doc.SaveAsSlc(existing); } catch (InvalidOperationException) { refusedExisting = true; }
    Check("Save As refuses the source file and any existing file", refusedSrc && refusedExisting);
    var target = LadderDocument.DefaultSaveName(src, DateTime.Now);
    Check("default Save As name is new and timestamped", target != src && !File.Exists(target) && target.Contains("_edit_"), Path.GetFileName(target));
    var (saved, side) = doc.SaveAsSlc(target);
    Check("source copy unchanged after save", File.ReadAllBytes(src).SequenceEqual(File.ReadAllBytes(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"))));
    // g) reload and compare
    var re = SlcFormat.Load(saved, Eas, side);
    Check("reloaded logic equals the edited logic", Canon.Logic(re) == Canon.Logic(doc.Program) && Canon.Logic(re) != before);
    Check("reloaded T4:0 preset 150", re.Data["T4"].Words[1] == 150);
    Check("reloaded rung comments equal the edited comments (from the sidecar)",
        re.Files.SelectMany(f => f.Rungs.Select(r => r.Comment)).SequenceEqual(doc.Program.Files.SelectMany(f => f.Rungs.Select(r => r.Comment))));
    var reIss = ProgramVerifier.Verify(re, doc.BinaryMap);
    Check("Verify on the reloaded file: 0 errors", reIss.All(i => i.Severity != Severity.Error), $"({reIss.Count(i => i.Severity == Severity.Warning)} warnings)");
    foreach (var i in reIss.Where(i => i.Severity != Severity.Info)) Info("    - " + i);
    var lay = new LadderLayout(LadderLayout.ModelLookup(re));
    var svg = LadderLayout.ToSvg(lay.Rung(17, re.File(2).Rungs[17].Elements, re));
    File.WriteAllText(Path.Combine(outDir, "cs-render-edited-rung17.svg"), svg);
    Check("re-render of the new rung", svg.Contains(">B11:0<") && svg.Contains(">B3:1<"));
    // h) embedded comments option round trip
    var emb = Path.Combine(work, $"embedded_{DateTime.Now:HHmmss}.SLC");
    doc.SaveAsSlc(emb, new SlcFormat.WriteOptions { EmbedRungComments = true });
    var reEmb = SlcFormat.Load(emb);
    Check("embedded comment blocks (PV_ML1200dh.SLC format) round trip without a sidecar",
        reEmb.Files.SelectMany(f => f.Rungs.Select(r => r.Comment)).SequenceEqual(doc.Program.Files.SelectMany(f => f.Rungs.Select(r => r.Comment))) && Canon.Logic(reEmb) == Canon.Logic(re));
    // i) binary export: works for the 12 opcodes, refuses others
    if (doc.BinaryMap is not null)
    {
        var bdir = doc.ExportBinary(Path.Combine(work, $"bin-export-{DateTime.Now:HHmmss}"));
        var lad2 = File.ReadAllBytes(Path.Combine(bdir, "file02_type22_lad2.bin"));
        var orig2 = File.ReadAllBytes(Directory.GetFiles(images[0], "file02_type22*")[0]);
        Check("binary export of the edited program writes LAD 2 with valid rung checksums",
            BinaryCodec.SplitRungs(lad2).All(x => BinaryCodec.RungChecksum(x.Raw.AsSpan(6)) == x.Checksum) && lad2.Length == orig2.Length + 30, $"({lad2.Length} B vs {orig2.Length} B unedited)");
        var unedited = new LadderDocument(SlcFormat.Load(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"))) { BinaryMap = doc.BinaryMap, BinaryMapSource = images[0] };
        var udir = unedited.ExportBinary(Path.Combine(work, $"bin-export-unedited-{DateTime.Now:HHmmss}"));
        var exportTxt = File.ReadAllText(Path.Combine(bdir, "export-report.txt"));
        Check("rung-bytes export still says review only, not a downloadable image, never sent",
            exportTxt.Contains("OFFLINE REVIEW ONLY") && exportTxt.Contains("They are not a downloadable image") && exportTxt.Contains("were not sent anywhere"));
        Check("binary export of the unedited SLC equals the uploaded LAD 2 and LAD 3 bytes",
            File.ReadAllBytes(Path.Combine(udir, "file02_type22_lad2.bin")).SequenceEqual(orig2) &&
            File.ReadAllBytes(Path.Combine(udir, "file03_type22_lad3.bin")).SequenceEqual(File.ReadAllBytes(Directory.GetFiles(images[0], "file03_type22*")[0])));
        doc.Edit("OTL", p => p.File(2).Rungs[17].Elements[2] = new Instruction("OTL", new[] { SlcFormat.ParseOperand("B3:1/2") }));
        string? msg = null;
        try { doc.ExportBinary(Path.Combine(work, $"bin-export-otl-{DateTime.Now:HHmmss}")); } catch (NotObservedException ex) { msg = ex.Message; }
        Check("binary export refuses OTL (not one of the 12 observed opcodes)", msg is not null && msg.Contains("OTL"), msg?.Split('\n').Last() ?? "");
        doc.Edit("XIC B3:5", p => p.File(2).Rungs[17].Elements[2] = new Instruction("OTE", new[] { SlcFormat.ParseOperand("B3:5/0") }));
        msg = null;
        try { doc.ExportBinary(Path.Combine(work, $"bin-export-b35-{DateTime.Now:HHmmss}")); } catch (NotObservedException ex) { msg = ex.Message; }
        Check("binary export refuses an element the image does not have (B3:5)", msg is not null && msg.Contains("beyond the file size"), msg?.Split('\n').Last() ?? "");
    }
}

Info(""); Info("## 7. TON time base: encode, refusals, CTL bits 8/9"); Info("");
{
    var amap0 = imgs.Values.First().AddressMap!;
    Ins Ton(string tb) => new("TON", new[] { SlcFormat.ParseOperand("T4:0") }, new() { ["time_base"] = tb });
    Check("encode TON 0.01 / 0.001 / 1.0 -> opcode 0x0F / 0xA7 / 0x56 (qualifier 96 04 unchanged)",
        Convert.ToHexString(BinaryCodec.EncodeElements(new[] { Ton("0.01") }, amap0)) == "0F089604B44F0000" &&
        Convert.ToHexString(BinaryCodec.EncodeElements(new[] { Ton("0.001") }, amap0)) == "A7089604B44F0000" &&
        Convert.ToHexString(BinaryCodec.EncodeElements(new[] { Ton("1.0") }, amap0)) == "56089604B44F0000");
    Check("decode A7 / 56 TON bytes -> time base 0.001 / 1.0 from the opcode", new[] { ("A7089604B44F0000", "0.001", 0.001), ("56089604B44F0000", "1.0", 1.0) }.All(x =>
        BinaryCodec.DecodeRungBody(Convert.FromHexString(x.Item1), amap0)![0] is Instruction i && i.TimeBase == x.Item2 && LadderApi.TimeBaseSeconds(i) == x.Item3 && i.TimeBaseSource == TimeBaseSource.Opcode));
    string? Refused(Func<object> f) { try { f(); return null; } catch (NotObservedException ex) { return ex.Message; } }
    var mTof = Refused(() => BinaryCodec.EncodeElements(new[] { new Ins("TOF", new[] { SlcFormat.ParseOperand("T4:0") }, new() { ["time_base"] = "0.01" }) }, amap0));
    var mRto = Refused(() => BinaryCodec.EncodeElements(new[] { new Ins("RTO", new[] { SlcFormat.ParseOperand("T4:0") }, new() { ["time_base"] = "0.01" }) }, amap0));
    Check("binary encode refuses TOF and RTO (opcodes not observed)", mTof?.Contains("TOF and RTO processor opcodes have not been observed") == true && mRto?.StartsWith("RTO") == true, $"({mTof})");
    var mNull = Refused(() => BinaryCodec.EncodeElements(new[] { new Ins("TON", new[] { SlcFormat.ParseOperand("T4:0") }, new() { ["time_base"] = null }) }, amap0));
    Check("binary encode refuses a TON with an unknown time base (no guessing)", mNull?.Contains("time base unknown") == true, $"({mNull})");
    var mOp = Refused(() => BinaryCodec.DecodeRungBody(Convert.FromHexString("EE089604B44F0000"), amap0)!);
    Check("decode refuses an unobserved opcode and names TOF/RTO as unsupported", mOp?.Contains("opcode 0xee") == true && mOp.Contains("TOF and RTO"), $"({mOp})");
    Check("T status bits stay EN/TT/DN = 15/14/13; bits 8/9 are not status", FileTypes.BitNames['T'].Keys.Order().SequenceEqual(new[] { 13, 14, 15 }));
    Check("CTL bits 8/9 helpers: 0x0100 -> 0.001, 0x0200 -> 1.0, 0xC000 -> 0.01; set keeps EN/TT",
        LadderApi.TimerCtlTimeBase(0x0100) == "0.001" && LadderApi.TimerCtlTimeBase(0x0200) == "1.0" && LadderApi.TimerCtlTimeBase(0xC000) == "0.01" &&
        FileTypes.WithTimerCtlTimeBase(0xC000, "0.001") == 0xC100 && FileTypes.WithTimerCtlTimeBase(0xC100, "1.0") == 0xC200 && FileTypes.WithTimerCtlTimeBase(0xC200, "0.01") == 0xC000);
    var pm = refp.Clone(); pm.Data["T4"].Words[0] = 0x0100;
    var mis = ProgramVerifier.Verify(pm, amap0).Where(i => i.Message.Contains("bits 8/9")).ToList();
    Check("Verify warns (not errors) when CTL bits 8/9 disagree with the instruction time base", mis.Count == 1 && mis[0].Severity == Severity.Warning, mis.Count > 0 ? $"({mis[0].Message})" : "");
}

if (r2Compiler is not null)
{
    Info(""); Info("## 8. BENCH_R0_ONLINETEST_r2 compiled image (0.01, 0.001 and 1.0 s TONs)"); Info("");
    if (r2Rss is not null)
    {
        var h = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(r2Rss)));
        Check("r2 RSS SHA256 starts E2CA3588 and ends 0CE6", h.StartsWith("E2CA3588") && h.EndsWith("0CE6"), $"({h[..8]}...{h[^4..]})");
    }
    var d = File.ReadAllBytes(r2Compiler);
    Info($"- input {r2Compiler} ({d.Length} B, COMPILER ObjectData stream extracted from the r2 RSS by the team's dump.py)");
    // Data-file directory: 10-byte entries (lead, type, size u16, addr u16, tail 4), same layout as SYS 0. File 0 is O (type 0x82).
    int dir = -1;
    for (int i = 0; i + 30 < d.Length; i++) if (d[i + 1] == 0x82 && d[i + 11] == 0x83 && d[i + 21] == 0x84) { dir = i; break; }
    var ents = new List<DirectoryEntry>();
    for (int f = 0; dir >= 0 && dir + 10 * f + 10 <= d.Length; f++)
    {
        var e = d.AsSpan(dir + 10 * f, 10);
        if (!BinaryCodec.TypeLetter.ContainsKey(e[1]) && e[1] != 0x81) break;
        ents.Add(new DirectoryEntry(2, f, e[1], BitConverter.ToUInt16(e[2..]), BitConverter.ToUInt16(e[4..]), e[0], Convert.ToHexString(e[6..10]).ToLowerInvariant()));
    }
    var t4e = ents.FirstOrDefault(e => e.Type == 0x86);
    Check("r2 directory found: T4 is 10 elements (60 B) at 0x4FB4", t4e is { Size: 60, Addr: 0x4FB4, File: 4 }, $"(at stream offset 0x{dir:X}, {ents.Count} entries: {string.Join(" ", ents.Select(e => $"{(BinaryCodec.TypeLetter.TryGetValue(e.Type, out var c) ? c : '-')}{e.File}@{e.Addr:X4}/{e.Size}"))})");
    var amap = new AddressMap(ents);
    // Ladder files: chains of valid rungs ending in the END rung.
    var chains = new List<(int Off, int Len)>();
    for (int i = 0; i + 8 <= d.Length; i++)
    {
        int j = i; bool end = false;
        while (j + 6 <= d.Length && d[j] == 0 && d[j + 1] == 6)
        {
            int len = BitConverter.ToUInt16(d, j + 4);
            if (len < 8 || j + len > d.Length || BinaryCodec.RungChecksum(d.AsSpan(j + 6, len - 6)) != BitConverter.ToUInt16(d, j + 2)) break;
            j += len;
            if (len == 8 && d[j - 2] == 0x0C && d[j - 1] == 0x02) { end = true; break; }
        }
        if (end) { chains.Add((i, j - i)); i = j - 1; }
    }
    Check("r2 image holds 2 ladder files with valid rung checksums", chains.Count == 2, "(" + string.Join(", ", chains.Select(c => $"0x{c.Off:X}+{c.Len} B")) + ")");
    if (chains.Count == 2 && t4e is not null)
    {
        var blobs = chains.Select(c => d.AsSpan(c.Off, c.Len).ToArray()).ToArray();
        int csAll = blobs.Sum(b => BinaryCodec.SplitRungs(b).Count), csOk = blobs.Sum(b => BinaryCodec.SplitRungs(b).Count(x => BinaryCodec.RungChecksum(x.Raw.AsSpan(6)) == x.Checksum));
        Check($"r2 rung checksums {csOk}/{csAll} (memo: 26/26)", csOk == 26 && csAll == 26);
        var files = blobs.Select((b, n) => BinaryCodec.LoadLadderFile(b, n + 2, amap)).ToList();
        Check("r2 LAD 2 = 20 rungs + END, LAD 3 = 4 rungs + END", files[0].Rungs.Count == 20 && files[1].Rungs.Count == 4 && files.All(f => f.HasEndRung));
        // Data: the T4 words, located by the memo's T4:0/T4:1 words; the files O0..B12 lie in address order around it.
        int t4off = d.AsSpan().IndexOf(Convert.FromHexString("00006400000000C090015A00"));
        var data = new Dictionary<string, DataFile>();
        if (t4off >= 0)
            foreach (var e in amap.DataEntries.Where(e => e.Type != 0x84))
            {
                int o = t4off + e.Addr - 0x4FB4; if (o < 0 || o + e.Size > d.Length) continue;
                var w = new int[e.Size / 2]; for (int k = 0; k < w.Length; k++) w[k] = BitConverter.ToUInt16(d, o + 2 * k);
                char c = BinaryCodec.TypeLetter[e.Type]; data[$"{c}{e.File}"] = new DataFile(c, e.File, w);
            }
        Info($"- data words: T4 found at stream offset 0x{t4off:X}; files O, I, B3, T4, C5, R6, N7, F8, B10, B11, B12 read in address order from there. S2 (0x4CC0) is not in that block and is left out.");
        var r2 = new LadderProgram("BENCH_R0 r2 (compiled image)", null, files, data) { Source = r2Compiler, SourceKind = ProgramSourceKind.BinaryUpload, Directory = ents, AddressMap = amap };
        var tm = LadderApi.Timers(r2);
        foreach (var t in tm) Info($"  - LAD {t.File} rung {t.Rung}: {t.Mnemonic} {t.Address} time base {t.TimeBase} s ({t.Seconds?.ToString(System.Globalization.CultureInfo.InvariantCulture)}), opcode 0x{t.Opcode:X2}, CTL 0x{t.Ctl:X4}, CTL bits 8/9 say {t.CtlTimeBase}");
        var want = new (string A, string Tb, double S, byte Op)[] { ("T4:3", "0.01", 0.01, 0x0F), ("T4:4", "0.001", 0.001, 0xA7), ("T4:5", "1.0", 1.0, 0x56), ("T4:0", "0.01", 0.01, 0x0F), ("T4:1", "0.01", 0.01, 0x0F) };
        Check("r2 TON time bases from the opcode: T4:3 0.01, T4:4 0.001, T4:5 1.0, T4:0 0.01, T4:1 0.01",
            tm.Count == 5 && tm.Zip(want).All(x => x.First.Address == x.Second.A && x.First.TimeBase == x.Second.Tb && x.First.Seconds == x.Second.S && x.First.Opcode == x.Second.Op && x.First.Source == TimeBaseSource.Opcode));
        Check("r2 rungs 1 to 3 read as in the RSS operand text", Canon.RungMnemonic(files[0].Rungs[1], r2) == "SOR TON T4:3 0.01 100 0 EOR" &&
            Canon.RungMnemonic(files[0].Rungs[2], r2) == "SOR TON T4:4 0.001 1000 0 EOR" && Canon.RungMnemonic(files[0].Rungs[3], r2) == "SOR TON T4:5 1.0 0 0 EOR",
            $"(`{Canon.RungMnemonic(files[0].Rungs[2], r2)}`, `{Canon.RungMnemonic(files[0].Rungs[3], r2)}`)");
        Check("r2 T4 data: PRE/ACC/CTL match the memo (T4:1 400/90/0xC000, T4:4 1000/0/0x0100, T4:5 0/0/0x0200)", data.TryGetValue("T4", out var t4d) &&
            t4d.ElementWords(1).SequenceEqual(new[] { 0xC000, 400, 90 }) && t4d.ElementWords(4).SequenceEqual(new[] { 0x0100, 1000, 0 }) && t4d.ElementWords(5).SequenceEqual(new[] { 0x0200, 0, 0 }));
        Check("r2 CTL bits 8/9 agree with the opcode time base on every TON (secondary check)", tm.All(t => t.CtlTimeBase == t.TimeBase));
        bool rt = files.Zip(blobs).All(x => BinaryCodec.EncodeLadderFile(x.First, amap).SequenceEqual(x.Second));
        Check("r2 round trip: decoded model -> bytes identical for LAD 2 and LAD 3 (opcode chosen from the time base)", rt);
        var iss = LadderApi.Verify(r2);
        var errs = iss.Where(i => i.Severity == Severity.Error).ToList();
        Check("r2 Verify: no errors except S file references (S2 not loaded in this test), no CTL bits 8/9 warnings, opcode time base shown",
            errs.All(i => i.Message.Contains("S:") || i.Message.Contains("S2")) && !iss.Any(i => i.Message.Contains("bits 8/9")) &&
            iss.Count(i => i.Message.Contains("(from opcode 0xA7)")) == 1 && iss.Count(i => i.Message.Contains("(from opcode 0x56)")) == 1,
            $"({errs.Count} errors, {iss.Count(i => i.Severity == Severity.Warning)} warnings, {iss.Count(i => i.Severity == Severity.Info)} info)");
        foreach (var i in iss) Info("    - " + i);
        r2.SlcHeaderText = refp.SlcHeaderText;   // header template: BENCH_R0_ML1100.SLC, as the editor's Save As does for uploads
        var slcText = SlcFormat.Write(r2);
        var slcPath = Path.Combine(outDir, "r2-from-compiled-image.SLC"); File.WriteAllText(slcPath, slcText, Encoding.Latin1);
        var back = SlcFormat.Load(slcPath);
        var tb2 = LadderApi.Timers(back);
        Check("r2 Save As .SLC and reload: same logic, time bases now from the SLC text and equal to the opcode ones",
            Canon.Logic(back) == Canon.Logic(r2) && tb2.Count == 5 && tb2.Zip(tm).All(x => x.First.TimeBase == x.Second.TimeBase && x.First.Source == TimeBaseSource.SlcText),
            $"(wrote {slcPath})");
        var back2 = BinaryCodec.EncodeLadderFile(back.File(2), amap).SequenceEqual(blobs[0]) && BinaryCodec.EncodeLadderFile(back.File(3), amap).SequenceEqual(blobs[1]);
        Check("r2 SLC text model -> bytes identical to the compiled image (A7 and 56 written from 0.001 and 1.0)", back2);
    }
}

if (dlBases.Count > 0 || capI is not null)
{
    Info(""); Info("## 10. Download file image (LadderApi.BuildDownloadImage, offline)"); Info("");
    string Key(int f, int t) => $"{f:00}/{t:X2}";
    Dictionary<string, byte[]> ReadTyped(string dir) => Directory.GetFiles(dir, "file*_type*.bin").ToDictionary(
        n => Key(int.Parse(Path.GetFileName(n)[4..6]), Convert.ToInt32(Path.GetFileName(n).Split('_')[1][4..], 16)), File.ReadAllBytes);
    List<string>? capOrder = capI is null ? null : File.ReadAllLines(Path.Combine(capI, "write-order.txt"))
        .Select(l => l.Split(' ')[1]).Select(n => Key(int.Parse(n[4..6]), Convert.ToInt32(n.Split('_')[1][4..], 16))).ToList();
    string? Refusal(Func<object> f) { try { f(); return null; } catch (DownloadImageException ex) { return string.Join(" | ", ex.Reasons); } }
    foreach (var b in dlBases)
    {
        var tag = Path.GetFileName(Path.TrimEndingDirectorySeparator(b));
        var p = LadderApi.LoadUpload(b);
        var img = LadderApi.BuildDownloadImage(p, b);
        var up = ReadTyped(b);
        int same = img.Files.Count(f => up.TryGetValue(Key(f.File, f.Type), out var u) && u.AsSpan().SequenceEqual(f.Bytes));
        var left = up.Keys.Except(img.Files.Select(f => Key(f.File, f.Type))).Order().ToList();
        Check($"{tag}: upload -> download image, {same}/{img.Files.Count} files byte-identical to the upload; left out {string.Join(" ", left)}",
            img.Files.Count == 30 && same == 30 && left.SequenceEqual(new[] { "00/48", "00/4A" }) && img.DataDifferences.Count == 0,
            $"(ladder {img.Files.Count(f => f.Source == DownloadFileSource.EncodedLadder)}, data {img.Files.Count(f => f.Source == DownloadFileSource.DataTable)}, base copy {img.Files.Count(f => f.Source == DownloadFileSource.BaseCopy)}; checksum 0x{img.ProgramChecksum:X4})");
        if (capOrder is not null)
            Check($"{tag}: file order equals the capture i write order (first write of each file)", img.Files.Select(f => Key(f.File, f.Type)).SequenceEqual(capOrder));
    }
    if (capI is not null && capIBase is not null)
    {
        var cap = ReadTyped(capI);
        var img = LadderApi.BuildDownloadImage(LadderApi.LoadUpload(capIBase), capIBase);
        var diff = new List<string>(); var identical = new List<string>();
        foreach (var f in img.Files)
        {
            if (!cap.TryGetValue(Key(f.File, f.Type), out var c)) { diff.Add($"{f.Name} not in capture i"); continue; }
            if (c.AsSpan().SequenceEqual(f.Bytes)) { identical.Add(Key(f.File, f.Type)); continue; }
            var offs = Enumerable.Range(0, Math.Min(c.Length, f.Bytes.Length)).Where(i => c[i] != f.Bytes[i]).ToList();
            diff.Add($"{f.Name}: {offs.Count} byte(s) differ at [{string.Join(",", offs)}] (capture i {Convert.ToHexString(offs.Select(i => c[i]).ToArray())}, image {Convert.ToHexString(offs.Select(i => f.Bytes[i]).ToArray())})");
        }
        var mustMatch = new[] { "00/02", "00/24", "02/22", "03/22", "00/47", "01/49", "00/60", "01/69", "02/61", "03/6C" };
        var runtime = new[] { "00/82", "02/84", "03/85", "04/86", "00/E0", "03/E2", "04/E3", "05/EC" };
        Check($"capture i vs image from {Path.GetFileName(capIBase)}: SYS 0, 0x24, LAD 2, LAD 3 and the program companion files byte-identical ({identical.Count}/30 files identical)",
            mustMatch.All(identical.Contains) && cap.Count == 30);
        Check("capture i vs image: the only differences are run-time data (O0, S2, B3, T4 ACC, E0, E2, E3, EC; the upload was taken after an hour of running)",
            img.Files.Select(f => Key(f.File, f.Type)).Except(identical).All(runtime.Contains));
        foreach (var d in diff) Info("    - " + d);
        // .SLC route: the program RSLogix downloaded, from the .SLC, on the post-download upload as base.
        var slcP = SlcFormat.Load(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"));
        var r0 = Refusal(() => LadderApi.BuildDownloadImage(slcP, capIBase));
        Check("BENCH_R0_ML1100.SLC without base data: refused, O0/I1/S2 (and any other file the .SLC lacks) named", r0 is not null && r0.Contains("no data for S2") && r0.Contains("useBaseForMissingDataFiles"), $"({r0})");
        var si = LadderApi.BuildDownloadImage(slcP, capIBase, useBaseForMissingDataFiles: true);
        var siBase = si.Files.Where(f => f.Source == DownloadFileSource.BaseCopy && BinaryCodec.TypeLetter.ContainsKey(f.Type)).Select(f => f.Name).ToList();
        int slcSame = si.Files.Count(f => cap.TryGetValue(Key(f.File, f.Type), out var c) && c.AsSpan().SequenceEqual(f.Bytes));
        Check($".SLC + base data: ladder files equal capture i ({slcSame}/30 files identical to what RSLogix wrote)",
            si.Find(2, 0x22)!.Bytes.AsSpan().SequenceEqual(cap["02/22"]) && si.Find(3, 0x22)!.Bytes.AsSpan().SequenceEqual(cap["03/22"]) && si.Find(0, 0x02)!.Bytes.AsSpan().SequenceEqual(cap["00/02"]),
            $"(data copied from the base: {string.Join(", ", siBase)}; data differences vs base: {string.Join("; ", si.DataDifferences)})");
        foreach (var f in si.Files.Where(f => cap.TryGetValue(Key(f.File, f.Type), out var c) && !c.AsSpan().SequenceEqual(f.Bytes)))
        {
            var c = cap[Key(f.File, f.Type)];
            var offs = Enumerable.Range(0, Math.Min(c.Length, f.Bytes.Length)).Where(i => c[i] != f.Bytes[i]).ToList();
            Info($"    - .SLC image vs capture i, {f.Name} ({f.Source}): bytes [{string.Join(",", offs)}] capture i {Convert.ToHexString(offs.Select(i => c[i]).ToArray())}, image {Convert.ToHexString(offs.Select(i => f.Bytes[i]).ToArray())}");
        }
    }
    var r4 = dlBases.LastOrDefault();
    if (r4 is not null)
    {
        var tag = Path.GetFileName(Path.TrimEndingDirectorySeparator(r4));
        LadderProgram Fresh() => LadderApi.LoadUpload(r4);
        Info($"- refusal tests on {tag}:");
        var p1 = Fresh(); var ins = LadderApi.Walk(p1.File(2).Rungs[1].Elements).First().Ins; ins.Mnemonic = ins.Mnemonic == "XIO" ? "XIC" : "XIO";
        var m1 = Refusal(() => LadderApi.BuildDownloadImage(p1, r4));
        Check("edited rung (XIO <-> XIC on LAD 2 rung 1): refused, LAD 2 differs and SYS 0 tail/checksum cannot be rebuilt", m1?.Contains("LAD 2 encodes to") == true && m1.Contains("program checksum"), $"({m1})");
        var p2 = Fresh(); var ton = LadderApi.Walk(p2.File(2).Rungs[1].Elements).Select(x => x.Ins).First(i => i.Mnemonic == "TON"); ton.Mnemonic = "TOF";
        var m2 = Refusal(() => LadderApi.BuildDownloadImage(p2, r4));
        Check("TOF in the program: refused (opcode not observed)", m2?.Contains("TOF and RTO processor opcodes have not been observed") == true, $"({m2})");
        var p3 = Fresh(); p3.Data["T4"].Words.AddRange(new[] { 0, 0, 0 });
        var m3 = Refusal(() => LadderApi.BuildDownloadImage(p3, r4));
        Check("T4 grown by one element: refused (layout change)", m3?.Contains("data file T4 is 66 B but the base image has 60 B") == true, $"({m3})");
        var p4 = Fresh(); p4.Data["N9"] = new DataFile('N', 9, new[] { 0 });
        var m4 = Refusal(() => LadderApi.BuildDownloadImage(p4, r4));
        Check("new data file N9: refused", m4?.Contains("data file N9 is not in the base image") == true, $"({m4})");
        var p5 = Fresh(); p5.Name = "OTHER";
        var m5 = Refusal(() => LadderApi.BuildDownloadImage(p5, r4));
        Check("different program name: refused (SYS 0 is reused)", m5?.Contains("program name OTHER differs") == true, $"({m5})");
        if (images.Count > 0)
        {
            var m6 = Refusal(() => LadderApi.BuildDownloadImage(LadderApi.LoadUpload(images[0]), r4));
            Check("Rev0 program on the R4 base: refused (different ladder files and data layout)", m6 is not null && m6.Contains("LAD 2 encodes to"), $"({m6!.Split(" | ").Length} reasons)");
        }
        var m7 = Refusal(() => LadderApi.BuildDownloadImage(Fresh(), Path.Combine(outDir, "no-such-upload")));
        Check("missing base folder: refused", m7?.Contains("does not exist") == true);
        var p8 = Fresh(); p8.Data["T4"].Words[3 * 3 + 1] = 3001;
        var img8 = LadderApi.BuildDownloadImage(p8, r4);
        Check("preset change T4:3 PRE 3000 -> 3001: built; only T4 differs from the base, listed in DataDifferences",
            img8.DataDifferences.SequenceEqual(new[] { "T4:3 word 1: 0x0BB8 -> 0x0BB9" }) &&
            img8.Files.Where(f => !(f.File == 4 && f.Type == 0x86)).All(f => f.Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(r4, f.Name)))),
            $"({string.Join("; ", img8.DataDifferences)})");
        var dir = img8.WriteFolder(Path.Combine(outDir, $"dl-image-{DateTime.Now:HHmmss}"));
        bool refusedExisting = false; try { img8.WriteFolder(dir); } catch (InvalidOperationException) { refusedExisting = true; }
        var txt = File.ReadAllText(Path.Combine(dir, "download-image.txt"));
        Check("WriteFolder writes 30 typed files + download-image.txt to a new folder, refuses an existing one",
            Directory.GetFiles(dir, "file*.bin").Length == 30 && refusedExisting && txt.Contains("OFFLINE") && txt.Contains("Nothing was sent anywhere"), dir);
    }
}

if (rungImgs.Count > 0)
{
    Info(""); Info("## 11. SYS 0 rebuild for rung changes (Sys0Image, BuildDownloadImage allowRungChanges, offline)"); Info("");
    string? Refusal11(Func<object> f) { try { f(); return null; } catch (DownloadImageException ex) { return string.Join(" | ", ex.Reasons); } }
    byte[] Rd(string d, string pat) => File.ReadAllBytes(Directory.GetFiles(d, pat).Single());
    Dictionary<int, byte[]> Lads(string d) => Directory.GetFiles(d, "file*_type22_*.bin").ToDictionary(f => int.Parse(Path.GetFileName(f)[4..6]), File.ReadAllBytes);
    var all11 = rungImgs.Concat(images).Concat(dlBases).Distinct().ToList();
    foreach (var d in all11)
    {
        var s0 = Rd(d, "file00_type02_*.bin"); var t24 = Rd(d, "file00_type24_*.bin");
        int stored = s0[0x2A] | s0[0x2B] << 8;
        var probs = Sys0Image.CheckConsistent(s0, t24, Lads(d));
        Check($"{Path.GetFileName(d)}: checksum 0x{stored:X4} = Sys0Image.ProgramChecksum(seed 0x04EC), LAD tails, 0x24 tail and end words all reproduce",
            probs.Count == 0 && Sys0Image.ProgramChecksum(s0, Sys0Image.BenchSeed) == stored && Sys0Image.DeriveSeed(s0) == Sys0Image.BenchSeed, string.Join("; ", probs));
    }
    // Cross rebuilds: program from Y, base X (same data layout), allowRungChanges. Everything must equal Y byte for byte.
    var byName = rungImgs.ToDictionary(d => Path.GetFileName(Path.TrimEndingDirectorySeparator(d)), d => d);
    var groups = new[] { new[] { "rss-r2", "rss-r3", "rss-r4" } };
    // r1 autosave holds the capture-g online-edit rung still pending (header 5A 06, LAD 3 rung 4), so it is checked raw.
    if (byName.TryGetValue("rss-r1-autosave-BAK003", out var r1a) && byName.TryGetValue("rss-r0-BENCH_R0", out var r0r))
    {
        var lad3 = Rd(r1a, "file03_type22_*.bin"); int k5a = -1;
        for (int i = 0; i < lad3.Length; i += lad3[i + 4] | lad3[i + 5] << 8) if (lad3[i] == 0x5A) k5a = i;
        var asm = (byte[])lad3.Clone(); if (k5a >= 0) asm[k5a] = 0x00;
        var lads0 = Lads(r0r);
        var (_, _, ckPending, _) = Sys0Image.Rebuild(Rd(r0r, "file00_type02_*.bin"), Rd(r0r, "file00_type24_*.bin"), new Dictionary<int, byte[]> { [2] = lads0[2], [3] = lad3 });
        var (_, _, ckAsm, _) = Sys0Image.Rebuild(Rd(r0r, "file00_type02_*.bin"), Rd(r0r, "file00_type24_*.bin"), new Dictionary<int, byte[]> { [2] = lads0[2], [3] = asm });
        var (sPend, tPend, _, _) = Sys0Image.Rebuild(Rd(r0r, "file00_type02_*.bin"), Rd(r0r, "file00_type24_*.bin"), new Dictionary<int, byte[]> { [2] = lads0[2], [3] = lad3 });
        Check($"r0 base + r1-autosave LAD 3 (pending 5A rung at byte {k5a}): rebuilt SYS 0 and 0x24 byte-identical to the r1 autosave image (checksum 0x{ckPending:X4})",
            ckPending == 0x5931 && sPend.AsSpan().SequenceEqual(Rd(r1a, "file00_type02_*.bin")) && tPend.AsSpan().SequenceEqual(Rd(r1a, "file00_type24_*.bin")));
        Check($"same with that rung assembled (header 5A -> 00): checksum 0x{ckAsm:X4} = the Assemble word RSLogix sent in capture g (0xF727)", ckAsm == 0xF727);
    }
    foreach (var g in groups)
        foreach (var x in g) foreach (var y in g)
        {
            if (x == y || !byName.ContainsKey(x) || !byName.ContainsKey(y)) continue;
            var X = byName[x]; var Y = byName[y];
            var img = LadderApi.BuildDownloadImage(LadderApi.LoadUpload(Y), X, false, allowRungChanges: true);
            var diffs = img.Files.Where(f => !f.Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(Y, f.Name)))).Select(f => f.Name).ToList();
            Check($"rebuild {y} from {x}'s base + {y}'s ladder: all {img.Files.Count} files byte-identical to {y} (checksum 0x{img.ProgramChecksum:X4})",
                diffs.Count == 0 && img.Files.Count == 30, diffs.Count > 0 ? "(differ: " + string.Join(", ", diffs) + ")" : "");
        }
    var plcR4 = dlBases.LastOrDefault();
    if (plcR4 is not null)
        foreach (var y in new[] { "rss-r2", "rss-r3" }.Where(byName.ContainsKey))
        {
            var Y = byName[y];
            var img = LadderApi.BuildDownloadImage(LadderApi.LoadUpload(Y), plcR4, false, allowRungChanges: true);
            var keys = new[] { "file00_type02_sys.bin", "file00_type24_type24.bin", "file02_type22_lad2.bin", "file03_type22_lad3.bin" };
            bool same = keys.All(k => img.Files.Single(f => f.Name == k).Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(Y, k))));
            Check($"rebuild {y} on the PLC r4 upload base: SYS 0, 0x24, LAD 2, LAD 3 byte-identical to {y} (checksum 0x{img.ProgramChecksum:X4})", same);
        }
    if (plcR4 is not null)
    {
        var dflt = Refusal11(() => LadderApi.BuildDownloadImage(LadderApi.LoadUpload(byName.GetValueOrDefault("rss-r3") ?? plcR4), plcR4));
        Check("without allowRungChanges the r3 ladder on the r4 base is still refused", byName.ContainsKey("rss-r3") && dflt?.Contains("LAD 2 encodes to") == true);
        // synthetic edit: duplicate LAD 2 rung 4 at the end of LAD 2 (grows LAD 2, moves LAD 3)
        var pe = LadderApi.LoadUpload(plcR4);
        var src = pe.File(2).Rungs[4];
        var cpy = LadderApi.LoadUpload(plcR4).File(2).Rungs[4];
        pe.File(2).Rungs.Insert(pe.File(2).Rungs.Count, cpy);
        for (int i = 0; i < pe.File(2).Rungs.Count; i++) pe.File(2).Rungs[i].Number = i;
        var ie = LadderApi.BuildDownloadImage(pe, plcR4, false, allowRungChanges: true);
        var dir11 = ie.WriteFolder(Path.Combine(outDir, $"rung-edit-image-{DateTime.Now:HHmmss}"));
        var re = LadderApi.LoadUpload(dir11);
        var ns0 = ie.Find(0, 0x02)!.Bytes; var nt = ie.Find(0, 0x24)!.Bytes;
        var nl = ie.Files.Where(f => f.Type == 0x22).ToDictionary(f => f.File, f => f.Bytes);
        Check($"synthetic edit (LAD 2 rung 4 duplicated, +{nl[2].Length - File.ReadAllBytes(Path.Combine(plcR4, "file02_type22_lad2.bin")).Length} B): built, rebuilt SYS 0 passes CheckConsistent, written folder reloads with the same logic",
            Sys0Image.CheckConsistent(ns0, nt, nl).Count == 0 && Canon.Logic(re) == Canon.Logic(pe) && ie.Files.Count(f => f.Source == DownloadFileSource.Rebuilt) == 2,
            $"(checksum 0x{ie.ProgramChecksum:X4}, {dir11})");
        // corrupt base checksum -> refused
        var bad = Path.Combine(outDir, $"bad-base-{DateTime.Now:HHmmss}"); Directory.CreateDirectory(bad);
        foreach (var f in Directory.GetFiles(plcR4, "file*.bin")) { var cpf = Path.Combine(bad, Path.GetFileName(f)); ScratchCopy.Copy(f, cpf); File.SetAttributes(cpf, FileAttributes.Normal); } // scratch copy must be writable even when the sample folder is read-only
        var bs = File.ReadAllBytes(Path.Combine(bad, "file00_type02_sys.bin")); bs[0x2A] ^= 1; File.WriteAllBytes(Path.Combine(bad, "file00_type02_sys.bin"), bs);
        var mb = Refusal11(() => LadderApi.BuildDownloadImage(LadderApi.LoadUpload(byName.GetValueOrDefault("rss-r3") ?? plcR4), bad, false, allowRungChanges: true));
        Check("base whose stored checksum does not fit the BENCH_R0 seed: refused with allowRungChanges", mb?.Contains("seed") == true, $"({mb})");
        // growth limit
        var pg = LadderApi.LoadUpload(plcR4);
        for (int k = 0; k < 60; k++) pg.File(2).Rungs.Insert(0, LadderApi.LoadUpload(plcR4).File(2).Rungs[4]);
        for (int i = 0; i < pg.File(2).Rungs.Count; i++) pg.File(2).Rungs[i].Number = i;
        var mg = Refusal11(() => LadderApi.BuildDownloadImage(pg, plcR4, false, allowRungChanges: true));
        Check("ladder growth over the 1024 B tool limit: refused", mg?.Contains("limit") == true, $"({mg})");
    }
}

if (layoutImgs.Count > 0)
{
    Info(""); Info("## 12. Layout changes: add a program file, add a data file, resize a data table (Sys0Layout, allowLayoutChanges, offline)"); Info("");
    string? Ref12(Func<object> f) { try { f(); return null; } catch (DownloadImageException ex) { return string.Join(" | ", ex.Reasons); } }
    string? FindF(string d, int file, int type) => Directory.GetFiles(d, $"file{file:00}_type*.bin").FirstOrDefault(f => Path.GetFileName(f).StartsWith($"file{file:00}_type{type:x2}", StringComparison.OrdinalIgnoreCase));
    byte[] R12(string d, int file, int type) => File.ReadAllBytes(FindF(d, file, type)!);
    var r4 = rungImgs.FirstOrDefault(d => Path.GetFileName(Path.TrimEndingDirectorySeparator(d)) == "rss-r4");
    if (r4 is null) { Check("section 12 needs --rung-image .../rss-r4", false); }
    else
    {
        foreach (var d in layoutImgs.Prepend(r4).Concat(dlBases.TakeLast(1)))
        {
            var s0 = R12(d, 0, 2); var t24 = R12(d, 0, 0x24);
            var lads = Directory.GetFiles(d, "file*_type22_*.bin").ToDictionary(f => int.Parse(Path.GetFileName(f)[4..6]), File.ReadAllBytes);
            var p1 = Sys0Image.CheckConsistent(s0, t24, lads); var p2 = Sys0Layout.CheckBase(s0, t24);
            Check($"{Path.GetFileName(d)}: SYS 0 {s0.Length} B, checksum 0x{s0[0x2A] | s0[0x2B] << 8:X4}: seed 0x{Sys0Image.DeriveSeed(s0):X4}, 0x24 counts seed 0x{Sys0Layout.CountsSeed(s0, t24):X4}; tails, 0x24 words 3/4/6/7/8/10/12/13 and the packing rules hold",
                p1.Count == 0 && p2.Count == 0 && Sys0Image.DeriveSeed(s0) == Sys0Image.BenchSeed && Sys0Layout.CountsSeed(s0, t24) == 0, string.Join("; ", p1.Concat(p2)));
        }
        // Acceptance: R4 base + the edit, compared with the RSLogix compiled stream of each save.
        foreach (var target in layoutImgs)
        {
            var tn = Path.GetFileName(Path.TrimEndingDirectorySeparator(target));
            var p = LadderApi.LoadUpload(r4);
            string edit;
            if (tn.Contains("lad4")) { p.Files.Add(new ProgramFile(4, "SEEDTEST", Array.Empty<Rung>(), hasEndRung: true)); edit = "add empty LAD 4"; }
            else if (tn.Contains("n9")) { p.Data["N9"] = new DataFile('N', 9, new[] { 0 }); edit = "add N9 (1 element, value 0)"; }
            else { Check($"{tn}: unknown layout target", false); continue; }
            var layoutOnly = LadderApi.BuildDownloadImage(p, r4, false, allowRungChanges: true, allowLayoutChanges: true);
            var tfiles = Directory.GetFiles(target, "file*_type*.bin").ToList();
            bool IsData(int t) => t is >= 0x82 and <= 0x8A;
            var nonData = layoutOnly.Files.Where(f => !IsData(f.Type)).ToList();
            var ndDiff = nonData.Where(f => FindF(target, f.File, f.Type) is not string tf || !File.ReadAllBytes(tf).AsSpan().SequenceEqual(f.Bytes)).Select(f => f.Name).ToList();
            Check($"{tn}: r4 base + {edit}: SYS 0, 0x24, every ladder file and every other non-data file byte-identical to RSLogix ({nonData.Count} files, checksum 0x{layoutOnly.ProgramChecksum:X4}); {layoutOnly.Files.Count} files vs {tfiles.Count} in the save",
                ndDiff.Count == 0 && layoutOnly.Files.Count == tfiles.Count, ndDiff.Count > 0 ? "(differ: " + string.Join(", ", ndDiff) + ")" : "");
            // Data words: RSLogix re-saved some offline values (S2 clock, T4 ACC); copy those words from the save, then everything must match.
            var copied = new List<string>();
            foreach (var f in layoutOnly.Files.Where(f => IsData(f.Type)))
            {
                var tb = R12(target, f.File, f.Type);
                if (tb.Length == f.Bytes.Length && !tb.AsSpan().SequenceEqual(f.Bytes))
                {
                    var key = $"{BinaryCodec.TypeLetter[f.Type]}{f.File}";
                    p.Data[key] = new DataFile(BinaryCodec.TypeLetter[f.Type], f.File, Enumerable.Range(0, tb.Length / 2).Select(w => tb[2 * w] | tb[2 * w + 1] << 8));
                    copied.Add($"{key} ({Enumerable.Range(0, tb.Length).Count(i => tb[i] != f.Bytes[i])} B)");
                }
            }
            var img = LadderApi.BuildDownloadImage(p, r4, false, allowRungChanges: true, allowLayoutChanges: true);
            var diffs = img.Files.Where(f => FindF(target, f.File, f.Type) is not string tf || !File.ReadAllBytes(tf).AsSpan().SequenceEqual(f.Bytes)).Select(f => f.Name).ToList();
            Check($"{tn}: with the save's offline data values copied ({string.Join(", ", copied.DefaultIfEmpty("none"))}), all {img.Files.Count} files byte-identical to RSLogix (checksum 0x{img.ProgramChecksum:X4})",
                diffs.Count == 0 && img.Files.Count == tfiles.Count, diffs.Count > 0 ? "(differ: " + string.Join(", ", diffs) + ")" : "");
            var dirw = img.WriteFolder(Path.Combine(outDir, $"layout-{tn}-{DateTime.Now:HHmmss}"));
            var re = LadderApi.LoadUpload(dirw);
            Check($"{tn}: written image folder reloads with the same logic and data keys", Canon.Logic(re) == Canon.Logic(p) && re.Data.Keys.ToHashSet().SetEquals(p.Data.Keys), dirw);
            // Without the flag it is refused.
            var r0 = Ref12(() => LadderApi.BuildDownloadImage(p, r4, false, allowRungChanges: true));
            Check($"{tn}: without allowLayoutChanges the same edit is refused", r0 is not null, $"({r0?[..Math.Min(r0.Length, 140)]})");
            // Reverse (remove the file) is refused: no ground truth.
            var rv = Ref12(() => LadderApi.BuildDownloadImage(LadderApi.LoadUpload(r4), target, false, allowRungChanges: true, allowLayoutChanges: true));
            Check($"{tn}: removing the added file (r4 program on the {tn} base) is refused", rv?.Contains("removing") == true, $"({rv})");
        }
        // Data-table resize (no RSLogix save of a resize yet): grow N7 by one element, then shrink back to r4.
        {
            var p = LadderApi.LoadUpload(r4);
            var n7 = p.Data["N7"]; p.Data["N7"] = new DataFile('N', 7, n7.Words.Append(0x1234));
            var g = LadderApi.BuildDownloadImage(p, r4, false, allowRungChanges: true, allowLayoutChanges: true);
            var gd = g.WriteFolder(Path.Combine(outDir, $"layout-n7-grow-{DateTime.Now:HHmmss}"));
            var gs = g.Find(0, 2)!.Bytes; var gt = g.Find(0, 0x24)!.Bytes;
            var glads = g.Files.Where(f => f.Type == 0x22).ToDictionary(f => f.File, f => f.Bytes);
            var re = LadderApi.LoadUpload(gd);
            Check($"N7 grown 2 -> 4 B on r4: SYS 0 stays {gs.Length} B, rebuilt image passes CheckConsistent and the packing rules, reloads with the same logic (checksum 0x{g.ProgramChecksum:X4})",
                gs.Length == 412 && Sys0Image.CheckConsistent(gs, gt, glads).Count == 0 && Sys0Layout.CheckBase(gs, gt).Count == 0 && Canon.Logic(re) == Canon.Logic(p) && re.Data["N7"].Words.Count == n7.Words.Count + 1);
            var back = LadderApi.BuildDownloadImage(LadderApi.LoadUpload(r4), gd, false, allowRungChanges: true, allowLayoutChanges: true);
            var bd = back.Files.Where(f => FindF(r4, f.File, f.Type) is not string tf || !File.ReadAllBytes(tf).AsSpan().SequenceEqual(f.Bytes)).Select(f => f.Name).ToList();
            Check($"N7 shrunk back to 2 B on that base: all {back.Files.Count} files byte-identical to r4 (checksum 0x{back.ProgramChecksum:X4})", bd.Count == 0 && back.ProgramChecksum == 0xBAD3, bd.Count > 0 ? "(differ: " + string.Join(", ", bd) + ")" : "");
            // LAD4 + N9 together, then remove nothing: consistency only.
            var pb = LadderApi.LoadUpload(r4); pb.Files.Add(new ProgramFile(4, null, Array.Empty<Rung>(), true)); pb.Data["N9"] = new DataFile('N', 9, new[] { 7 });
            var both = LadderApi.BuildDownloadImage(pb, r4, false, allowRungChanges: true, allowLayoutChanges: true);
            var bs = both.Find(0, 2)!.Bytes; var bt = both.Find(0, 0x24)!.Bytes;
            Check($"LAD 4 and N9 added together: {both.Files.Count} files, SYS 0 {bs.Length} B, consistent (checksum 0x{both.ProgramChecksum:X4})",
                both.Files.Count == 32 && bs.Length == 422 && Sys0Image.CheckConsistent(bs, bt, both.Files.Where(f => f.Type == 0x22).ToDictionary(f => f.File, f => f.Bytes)).Count == 0 && Sys0Layout.CheckBase(bs, bt).Count == 0);
            // Refusals with no ground truth.
            var ps = LadderApi.LoadUpload(r4); ps.Data["S2"] = new DataFile('S', 2, ps.Data["S2"].Words.Append(0));
            var m1 = Ref12(() => LadderApi.BuildDownloadImage(ps, r4, false, true, true));
            Check("S2 resize (file below SYS 0) refused", m1?.Contains("below SYS 0") == true, $"({m1})");
            var pa = LadderApi.LoadUpload(r4); pa.Data["N14"] = new DataFile('N', 14, new[] { 0 });
            var m2 = Ref12(() => LadderApi.BuildDownloadImage(pa, r4, false, true, true));
            Check("N14 (skipping slot 13; only the next slot N13 is proven, R4_NEWSLOT) refused", m2?.Contains("past the") == true, $"({m2})");
            var pl = LadderApi.LoadUpload(r4); pl.Files.Add(new ProgramFile(6, null, Array.Empty<Rung>(), true));
            var m3 = Ref12(() => LadderApi.BuildDownloadImage(pl, r4, false, true, true));
            Check("LAD 6 (skipping LAD 4/5) refused", m3?.Contains("only appending") == true, $"({m3})");
            var pt = LadderApi.LoadUpload(r4); pt.Data["F10"] = new DataFile('F', 10, new[] { 0, 0 });
            var m4 = Ref12(() => LadderApi.BuildDownloadImage(pt, r4, false, true, true));
            Check("F10 over the existing B10 slot refused", m4 is not null, $"({m4})");
        }
    }
}

Info(""); Info("## 13. Empty rungs, branch editing, typed addresses (editor, 2026-11-23)"); Info("");
{
    var work = Path.Combine(outDir, "empty-rung-test"); Directory.CreateDirectory(work);
    var src = Path.Combine(work, $"BENCH_R0_ML1100_copy_{DateTime.Now:yyyyMMdd-HHmmss}.SLC");
    ScratchCopy.Copy(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"), src);
    var doc = new LadderDocument(SlcFormat.Load(src, Eas, Rtx)) { BinaryMap = imgs.Values.FirstOrDefault()?.AddressMap };
    int n0 = doc.Program.File(2).Rungs.Count;
    var logic0 = Canon.Logic(doc.Program);
    // Insert rung below rung 3 = index 4, no text
    int at = LadderDocument.InsertIndex(n0, 3, below: true);
    Check("Insert rung below rung 3 goes to index 4; above goes to 3; nothing selected goes to the end",
        at == 4 && LadderDocument.InsertIndex(n0, 3, false) == 3 && LadderDocument.InsertIndex(n0, -1, true) == n0 && LadderDocument.InsertIndex(n0, n0, true) == n0);
    doc.Edit("Insert rung below", p => LadderDocument.InsertRung(p, 2, at, Array.Empty<LadderElement>()));
    var er = doc.Program.File(2).Rungs[at];
    Check("empty rung inserted (no elements), rungs renumbered", doc.Program.File(2).Rungs.Count == n0 + 1 && er.Elements.Count == 0 && er.Number == at
        && doc.Program.File(2).Rungs.Select(r => r.Number).SequenceEqual(Enumerable.Range(0, n0 + 1)));
    var lay = new LadderLayout(LadderLayout.ModelLookup(doc.Program)).Rung(er.Number, er.Elements, doc.Program);
    Check("empty rung lays out: rails plus one wire, no instruction hit regions", lay.Hits.Count == 0 && lay.Prims.OfType<LinePrim>().Any() && lay.Height > 0);
    var iss = ProgramVerifier.Verify(doc.Program, doc.BinaryMap).Where(i => i.File == 2 && i.Rung == at).ToList();
    Check("Verify: empty rung is a warning (RSLogix may not accept it), not an error",
        iss.Any(i => i.Severity == Severity.Warning && i.Message == ProgramVerifier.EmptyRungWarning) && iss.All(i => i.Severity != Severity.Error), $"({string.Join("; ", iss.Select(i => i.Message))})");
    // binary refusals
    string? EncMsg(Func<object> f) { try { f(); return null; } catch (NotObservedException ex) { return ex.Message; } }
    Check("binary encode refuses an empty rung", EncMsg(() => BinaryCodec.EncodeRung(er.Elements, doc.BinaryMap!)) == BinaryCodec.EmptyRungUnsupported);
    if (doc.BinaryMap is not null)
    {
        var em = EncMsg(() => doc.ExportBinary(Path.Combine(work, $"bin-empty-{DateTime.Now:HHmmss}")));
        Check("Export rung bytes refuses the empty rung by number", em?.Contains($"rung {at}") == true && em.Contains("empty rung"), $"({em?.Split('\n').LastOrDefault()})");
    }
    if (dlBases.Count > 0)
    {
        var dp = LadderApi.LoadUpload(dlBases[0]);
        LadderDocument.InsertRung(dp, 2, 1, Array.Empty<LadderElement>());
        string? D(Func<object> f) { try { f(); return null; } catch (DownloadImageException ex) { return string.Join(" | ", ex.Reasons); } }
        var d1 = D(() => LadderApi.BuildDownloadImage(dp, dlBases[0]));
        var d2 = D(() => LadderApi.BuildDownloadImage(dp, dlBases[0], false, true));
        Check("BuildDownloadImage refuses a program with an empty rung (default and allowRungChanges)", d1 is not null && d2?.Contains("empty rung") == true, $"({d2})");
    }
    // palette into the empty rung
    Ins I(string m, params string[] a) => new(m, a.Select(SlcFormat.ParseOperand));
    var xic = I("XIC", "B3:0/0"); var ote = I("OTE", "B3:1/0");
    doc.Edit("Insert XIC", _ => LadderDocument.PlaceInstruction(er, null, null, xic));
    doc.Edit("Insert OTE", _ => LadderDocument.PlaceInstruction(er, xic, null, ote));
    var xio = I("XIO", "B3:0/1");
    doc.Edit("Insert XIO", _ => LadderDocument.PlaceInstruction(er, xic, null, xio));
    Check("palette into the empty rung: XIC, then OTE after it, then XIO after the XIC",
        Canon.RungMnemonic(er, doc.Program) == "SOR XIC B3:0/0 XIO B3:0/1 OTE B3:1/0 EOR", Canon.RungMnemonic(er, doc.Program));
    doc.Undo(); doc.Undo(); doc.Undo();
    Check("undo three times: the rung is empty again", doc.Program.File(2).Rungs[at].Elements.Count == 0);
    doc.Redo(); doc.Redo(); doc.Redo();
    er = doc.Program.File(2).Rungs[at];
    Check("redo three times: XIC XIO OTE back", Canon.RungMnemonic(er, doc.Program) == "SOR XIC B3:0/0 XIO B3:0/1 OTE B3:1/0 EOR");
    doc.Undo(); doc.Undo(); doc.Undo(); doc.Undo();
    Check("undo the insert too: program equals the original", Canon.Logic(doc.Program) == logic0 && doc.Program.File(2).Rungs.Count == n0);
    doc.Redo();
    // Save As .SLC with the empty rung: SOR EOR, and it reloads as an empty rung
    var tgt = Path.Combine(work, $"empty_rung_{DateTime.Now:HHmmss}.SLC");
    var (slcE, _) = doc.SaveAsSlc(tgt);
    var txt = File.ReadAllText(slcE);
    var re = SlcFormat.Load(slcE);
    Check("Save As writes the empty rung as SOR EOR and it reloads as an empty rung",
        txt.Contains($"% Rung: {at} %\r\nSOR EOR ") || txt.Contains($"% Rung: {at} %\nSOR EOR "), "");
    Check("reloaded program equals the edited one (empty rung kept)", Canon.Logic(re) == Canon.Logic(doc.Program) && re.File(2).Rungs[at].Elements.Count == 0);
    Check("edit rung as text with empty text gives an empty rung", SlcFormat.ParseRungText("", typed: true).Count == 0 && SlcFormat.ParseRungText("SOR EOR", typed: true).Count == 0);
    Check("EmptyPlaces lists the empty rung for the Save As warning", LadderDocument.EmptyPlaces(doc.Program).Any(x => x.Contains($"rung {at:0000}: empty rung")));

    // branches
    var br = doc.Program.File(2).Rungs[at];
    var bx = I("XIC", "B3:0/0"); var bo = I("OTE", "B3:1/0");
    doc.Edit("fill", _ => { LadderDocument.PlaceInstruction(br, null, null, bx); LadderDocument.PlaceInstruction(br, bx, null, bo); });
    Branch? b = null;
    doc.Edit("Branch around selection", _ => b = LadderDocument.WrapInBranch(br, bx));
    Check("Branch around selection: 2 legs, the XIC on leg 1, leg 2 empty",
        Canon.RungMnemonic(br, doc.Program) == "SOR BST XIC B3:0/0 NXB BND OTE B3:1/0 EOR" && b!.Legs.Count == 2 && b.Legs[1].Count == 0, Canon.RungMnemonic(br, doc.Program));
    var bi = ProgramVerifier.Verify(doc.Program).Where(i => i.File == 2 && i.Rung == at).ToList();
    Check("Verify warns on the empty leg; binary encode refuses it",
        bi.Any(i => i.Severity == Severity.Warning && i.Message == ProgramVerifier.EmptyLegWarning) && EncMsg(() => BinaryCodec.EncodeRung(br.Elements, doc.BinaryMap!)) == BinaryCodec.EmptyLegUnsupported);
    var re2 = SlcFormat.ParseRungText(string.Join(" ", Canon.Tokens(br.Elements, doc.Program)));
    Check("empty leg survives the SLC text round trip (BST XIC NXB BND)", re2.Count == 2 && re2[0] is Branch rb && rb.Legs.Count == 2 && rb.Legs[1].Count == 0);
    var lx = new LadderLayout(LadderLayout.ModelLookup(doc.Program)).Rung(br.Number, br.Elements, doc.Program);
    Check("layout: the empty leg and the branch rails have hit regions", lx.Hits.Any(h => ReferenceEquals(h.Element, b) && h.Leg == 1) && lx.Hits.Count(h => ReferenceEquals(h.Element, b) && h.Leg is null) == 2);
    var lxio = I("XIO", "B3:0/2");
    doc.Edit("Insert XIO", _ => LadderDocument.PlaceInstruction(br, b, 1, lxio));
    Check("palette into the selected empty leg", Canon.RungMnemonic(br, doc.Program) == "SOR BST XIC B3:0/0 NXB XIO B3:0/2 BND OTE B3:1/0 EOR", Canon.RungMnemonic(br, doc.Program));
    Check("the 2-leg branch with both legs filled encodes", EncMsg(() => BinaryCodec.EncodeRung(br.Elements, doc.BinaryMap!)) is null);
    int leg = -1;
    doc.Edit("Add branch leg", _ => leg = LadderDocument.AddBranchLeg(br, b!));
    Check("Add branch leg: 3 legs, the new one empty", leg == 2 && b!.Legs.Count == 3 && b.Legs[2].Count == 0);
    Check("binary encode refuses the 3-leg branch (only 2-leg observed)", EncMsg(() => BinaryCodec.EncodeRung(br.Elements, doc.BinaryMap!))?.Contains("other than 2 legs") == true);
    var lxic = I("XIC", "B3:0/3");
    doc.Edit("Insert XIC", _ => LadderDocument.PlaceInstruction(br, b, 2, lxic));
    doc.Edit("Delete branch leg", _ => LadderDocument.DeleteBranchLeg(br, b!, 2));
    Check("Delete branch leg 3: back to 2 legs", Canon.RungMnemonic(br, doc.Program) == "SOR BST XIC B3:0/0 NXB XIO B3:0/2 BND OTE B3:1/0 EOR");
    doc.Edit("Delete XIO", _ => LadderDocument.DeleteElement(br, lxio));
    Check("deleting the only instruction on a leg removes that leg and flattens the branch", Canon.RungMnemonic(br, doc.Program) == "SOR XIC B3:0/0 OTE B3:1/0 EOR", Canon.RungMnemonic(br, doc.Program));
    doc.Undo();
    br = doc.Program.File(2).Rungs[at];
    Check("undo brings the branch back", Canon.RungMnemonic(br, doc.Program) == "SOR BST XIC B3:0/0 NXB XIO B3:0/2 BND OTE B3:1/0 EOR");
    var b2 = (Branch)br.Elements[0];
    doc.Edit("Add leg", _ => LadderDocument.AddBranchLeg(br, b2));
    doc.Edit("Delete XIO", _ => LadderDocument.DeleteElement(br, b2.Legs[1][0]));
    Check("deleting an instruction keeps other empty legs the user made",
        Canon.RungMnemonic(br, doc.Program) == "SOR BST XIC B3:0/0 NXB BND OTE B3:1/0 EOR", Canon.RungMnemonic(br, doc.Program));
    doc.Edit("Delete leg", _ => LadderDocument.DeleteBranchLeg(br, b2, 1));
    Check("Delete branch leg on a 2-leg branch flattens it", Canon.RungMnemonic(br, doc.Program) == "SOR XIC B3:0/0 OTE B3:1/0 EOR");

    // output rule (item 11, 3:26 PM: outputs never in series; nothing to the right of an output; parallel output legs allowed)
    var orung = doc.Program.File(2).Rungs[at];
    string? Refuse(Action a) { try { a(); return null; } catch (InvalidOperationException ex) { return ex.Message; } }
    var o2 = I("OTE", "B3:1/1");
    var rr = Refuse(() => doc.Edit("Insert OTE", _ => LadderDocument.PlaceInstruction(orung, orung.Elements[^1], null, o2)));
    orung = doc.Program.File(2).Rungs[at];
    Check("item 11: palette refuses an output in series after the output, rung unchanged", rr?.Contains("to the right of output OTE B3:1/0") == true && Canon.RungMnemonic(orung, doc.Program) == "SOR XIC B3:0/0 OTE B3:1/0 EOR", $"({rr})");
    var rx = Refuse(() => doc.Edit("Insert XIC", _ => LadderDocument.PlaceInstruction(orung, orung.Elements[1], null, I("XIC", "B3:0/5"))));
    orung = doc.Program.File(2).Rungs[at];
    Check("item 11: palette refuses an input to the right of the output", rx?.Contains("no instruction can be to the right of an output instruction") == true && orung.Elements.Count == 2, $"({rx})");
    var rw = Refuse(() => doc.Edit("Branch", _ => LadderDocument.WrapInBranch(doc.Program.File(2).Rungs[at], doc.Program.File(2).Rungs[at].Elements[1])));
    orung = doc.Program.File(2).Rungs[at];
    var pb = orung.Elements.OfType<Branch>().FirstOrDefault();
    var rp = pb is null ? "no branch" : Refuse(() => doc.Edit("Insert OTE on leg 2", _ => { var r2 = doc.Program.File(2).Rungs[at]; LadderDocument.PlaceAt(r2, r2.Elements.OfType<Branch>().First().Legs[1], 0, I("OTE", "B3:1/1")); }));
    orung = doc.Program.File(2).Rungs[at];
    Check("item 11: branch around the output, then an output on the new leg, is allowed (parallel outputs, help 201309)",
        rw is null && rp is null && Canon.RungMnemonic(orung, doc.Program) == "SOR XIC B3:0/0 BST OTE B3:1/0 NXB OTE B3:1/1 BND EOR", $"({rw} | {rp} | {Canon.RungMnemonic(orung, doc.Program)})");
    var rafter = Refuse(() => doc.Edit("Insert XIC after branch", _ => { var r2 = doc.Program.File(2).Rungs[at]; LadderDocument.PlaceAt(r2, r2.Elements, r2.Elements.Count, I("XIC", "B3:0/6")); }));
    Check("item 11: drop to the right of a branch that holds outputs is refused", rafter?.Contains("to the right of output") == true, $"({rafter})");
    doc.Undo(); doc.Undo();
    orung = doc.Program.File(2).Rungs[at];
    var series = new List<LadderElement> { I("XIC", "B3:0/0"), I("OTE", "B3:1/0"), I("OTE", "B3:1/1") };
    var after = new List<LadderElement> { I("XIC", "B3:0/0"), I("OTE", "B3:1/0"), I("XIO", "B3:0/1") };
    var osr = new List<LadderElement> { I("XIC", "B3:0/0"), I("OSR", "B3:2/0", "B3:2/1"), I("OTE", "B3:1/0") };
    var legSeries = new List<LadderElement> { I("XIC", "B3:0/0"), new Branch(new[] { new List<LadderElement> { I("OTE", "B3:1/0"), I("OTE", "B3:1/1") }, new List<LadderElement> { I("OTE", "B3:1/2") } }) };
    Check("item 11: CheckOutputs: outputs in series and an input after an output are RightOfOutput (also inside a leg); OSR before OTE is fine; XIC only = NoOutput",
        RungRules.CheckOutputs(series).Problem == OutputRuleProblem.RightOfOutput && RungRules.CheckOutputs(after).Problem == OutputRuleProblem.RightOfOutput
        && RungRules.CheckOutputs(legSeries).Problem == OutputRuleProblem.RightOfOutput && RungRules.CheckOutputs(osr).Ok
        && RungRules.CheckOutputs(new List<LadderElement> { I("XIC", "B3:0/0") }).Problem == OutputRuleProblem.NoOutput);
    var pr = doc.Program.Clone(); pr.File(2).Rungs[at].Elements.Clear(); pr.File(2).Rungs[at].Elements.AddRange(series);
    var pi = ProgramVerifier.Verify(pr).Where(i => i.File == 2 && i.Rung == at).ToList();
    Check("item 11: Verify: output followed by OTE on the same leg is an Error (the program still loads)", pi.Any(i => i.Severity == Severity.Error && i.Message == RungRules.InvalidOutputPosition));
    var l3 = doc.Program.File(3).Rungs[0];
    var li = ProgramVerifier.Verify(doc.Program).Where(i => i.File == 3 && i.Rung == 0).ToList();
    Check("item 11: BENCH_R0 LAD 3 rung 0 (BST OTU NXB OTU BND) passes: parallel outputs on separate legs, no Info note",
        Canon.RungMnemonic(l3, doc.Program) == "SOR XIC S:1/15 BST OTU B11:0/0 NXB OTU B11:0/1 BND EOR" && RungRules.CheckOutputs(l3.Elements).Ok && li.All(i => i.Severity != Severity.Error && !i.Message.Contains("parallel branch legs")),
        $"({string.Join("; ", li.Select(i => i.Severity + " " + i.Message))})");

    // rung health (red/black shading)
    {
        var hp = doc.Program.Clone();
        int ei = hp.File(2).Rungs.Count; LadderDocument.InsertRung(hp, 2, ei, Array.Empty<LadderElement>());
        var h0 = RungHealth.Problems(hp, 2);
        Check("health: a new empty rung is red until an output is added", h0.ContainsKey(ei) && h0[ei].Any(x => x.Contains("add an output")));
        var hr = hp.File(2).Rungs[ei];
        LadderDocument.PlaceInstruction(hr, null, null, I("XIC", "B3:0/0"));
        Check("health: inputs only is still red", RungHealth.Problems(hp, 2).ContainsKey(ei));
        LadderDocument.PlaceInstruction(hr, null, null, I("OTE", "B3:1/0"));
        Check("health: an output at the right end makes it black", !RungHealth.Problems(hp, 2).ContainsKey(ei));
        hr.Elements[1] = I("OTE", "B3:9/0");
        Check("health: a rung-level Verify error (B3:9 beyond size) makes it red", RungHealth.Problems(hp, 2)[ei].Any(x => x.Contains("beyond B3 size")));
        hr.Elements[1] = I("OTL", "B3:1/0");
        Check("health: not encodable (OTL, no observed opcode) is red only with a binary map loaded",
            !RungHealth.Problems(hp, 2).ContainsKey(ei) && (doc.BinaryMap is null || RungHealth.Problems(hp, 2, doc.BinaryMap).ContainsKey(ei)));
        var h3 = RungHealth.Problems(hp, 3);
        Check("health: BENCH LAD 3 rung 0 (two parallel OTUs on separate legs) is black under the item 11 rule", !h3.ContainsKey(0));
        Check("health: the unedited BENCH LAD 2 rungs are all black", !RungHealth.Problems(doc.Program, 2).Keys.Any(k => k != at));
    }
    // wrapping long rungs
    {
        var wp = doc.Program.Clone();
        var many = Enumerable.Range(0, 12).Select(k => (LadderElement)I(k % 2 == 0 ? "XIC" : "XIO", $"B3:0/{k}")).ToList();
        var br3 = new Branch(new[] { new List<LadderElement> { I("XIC", "B3:1/2") }, new List<LadderElement> { I("XIO", "B3:1/3") } });
        many.Insert(6, br3); many.Add(I("OTE", "B3:1/0"));
        var wl = new LadderLayout(LadderLayout.ModelLookup(wp));
        var one = wl.Rung(0, many, wp);
        var wr = wl.Rung(0, many, wp, 900);
        Check("wrap: a 14-element rung wider than 900 wraps into continuation lines within 900", one.Width > 900 && wr.Width <= 900 && wr.Lines.Count >= 2, $"(one line {one.Width:0}, wrapped {wr.Width:0} x {wr.Lines.Count} lines)");
        var bh = wr.Hits.Where(h => ReferenceEquals(h.Element, br3)).ToList();
        var rails = bh.Where(h => h.Leg is null).ToList();
        Check("wrap: the branch stays whole on one line (both rails start on the same line wire)", rails.Count == 2 && rails.All(h => wr.Lines.Any(l => Math.Abs(l.Y - (h.Y + 9)) < 0.01)) && rails[0].Y == rails[1].Y);
        Check("wrap: every instruction still has a hit region, the output on the last line at the right",
            many.Where(e => e is Instruction).All(e => wr.Hits.Any(h => ReferenceEquals(h.Element, e)))
            && wr.Hits.Where(h => ReferenceEquals(h.Element, many[^1]) && !h.IsDescription).OrderByDescending(h => h.W * h.H).First().Y > wr.Lines[0].Y);
        var fit = wl.Rung(0, many.Take(3).Append(many[^1]).ToList(), wp, 900);
        Check("wrap: a short rung stays on one line, drawn within the width", fit.Lines.Count <= 1 && fit.Width <= 900 && wl.Rung(0, many.Take(3).Append(many[^1]).ToList(), wp, 2000).Lines.Count == 0);
        Check("drop gaps: an empty rung and an empty leg have insert points", wl.Rung(0, new List<LadderElement>(), wp).Gaps.Count == 1
            && wl.Rung(0, new List<LadderElement> { new Branch(new[] { new List<LadderElement> { I("XIC", "B3:0/0") }, new List<LadderElement>() }), I("OTE", "B3:1/0") }, wp).Gaps.Any(g => g.Owner.Count == 0));
    }

    // typed addresses
    Check("lowercase addresses are normalized: b3:0/0 -> B3:0/0, t4:0.acc -> T4:0.ACC, t4:0/dn -> T4:0/DN, n7:0 -> N7:0",
        SlcFormat.ParseOperand("b3:0/0").Text() == "B3:0/0" && SlcFormat.ParseOperand("t4:0.acc").Text() == "T4:0.ACC"
        && SlcFormat.ParseOperand("t4:0/dn").Text() == "T4:0/DN" && SlcFormat.ParseOperand("n7:0").Text() == "N7:0",
        $"({SlcFormat.ParseOperand("t4:0.acc").Text()}, {SlcFormat.ParseOperand("t4:0/dn").Text()})");
    var xspec = InstructionTable.Get("XIC");
    Check("bit operand typed as b3:0.0: specific slash message, not converted",
        SlcFormat.TypedOperandHint("b3:0.0", xspec.Roles[0]) == "bit addresses use a slash: B3:0/0 (word 0, bit 0)"
        && SlcFormat.TypedOperandHint("B3:2.5", xspec.Roles[0]) == "bit addresses use a slash: B3:2/5 (word 2, bit 5)"
        && SlcFormat.TypedOperandHint("B3:0/0", xspec.Roles[0]) is null && SlcFormat.TypedOperandHint("N7:0.1", InstructionTable.Get("MOV").Roles[1]) is null,
        $"({SlcFormat.TypedOperandHint("b3:0.0", xspec.Roles[0])})");
    string? PMsg(string t) { try { SlcFormat.ParseRungText(t, typed: true); return null; } catch (FormatException ex) { return ex.Message; } }
    Check("rung text: lowercase accepted (xic b3:0/0 ote b3:1/0)", Canon.Tokens(SlcFormat.ParseRungText("xic b3:0/0 ote b3:1/0", typed: true), doc.Program).SequenceEqual(new[] { "XIC", "B3:0/0", "OTE", "B3:1/0" }));
    Check("rung text: xic b3:0.0 refused with the slash message", PMsg("xic b3:0.0 ote b3:1/0")?.Contains("bit addresses use a slash: B3:0/0 (word 0, bit 0)") == true, $"({PMsg("xic b3:0.0 ote b3:1/0")})");
    var cst = new Operand(OperandKind.Constant, Value: "abc");
    var mb = ProgramVerifier.CheckOperand(doc.Program, 2, xspec, xspec.Roles[0], cst, true);
    var tspec = InstructionTable.Get("TON"); var mt = ProgramVerifier.CheckOperand(doc.Program, 2, tspec, tspec.Roles[0], cst, true);
    var mspec = InstructionTable.Get("MOV"); var mm = ProgramVerifier.CheckOperand(doc.Program, 2, mspec, mspec.Roles[1], cst, true);
    Check("generic error gives an example per operand type (bit B3:0/0, timer T4:0, word N7:0)",
        mb.Any(x => x.Item2 == "must be an address, for example B3:0/0") && mt.Any(x => x.Item2 == "must be an address, for example T4:0") && mm.Any(x => x.Item2 == "destination must be an address, for example N7:0"),
        $"({mb.FirstOrDefault().Item2}; {mt.FirstOrDefault().Item2}; {mm.FirstOrDefault().Item2})");
    var mw = ProgramVerifier.CheckOperand(doc.Program, 2, xspec, xspec.Roles[0], SlcFormat.ParseOperand("B3:0.0"), true);
    Check("B3:0.0 reaching Verify (word form) says bit expected with the B3:0/0 example", mw.Any(x => x.Item2.Contains("bit address expected, for example B3:0/0")));
}

Info(""); Info("## 14. Address guidance, symbols and descriptions (editor, 2026-11-23)"); Info("");
{
    var ap = SlcFormat.Load(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"), Eas, Rtx);
    var xic = InstructionTable.Get("XIC"); var mov = InstructionTable.Get("MOV"); var ton = InstructionTable.Get("TON");
    List<string> C(InstructionSpec sp, int k, string t) => AddressAssist.Completions(ap, 2, sp, sp.Roles[k], t).Select(c => c.Insert).ToList();
    var cB = C(xic, 0, "b"); var cB3 = C(xic, 0, "B3:"); var cB30 = C(xic, 0, "b3:0/");
    Check("completions (bit): typing b lists the B files, B3: lists elements as B3:n/, B3:0/ lists bits 0-15",
        cB.Contains("B3:") && cB.All(x => x.StartsWith("B")) && cB3.SequenceEqual(new[] { "B3:0/", "B3:1/" }) && cB30.SequenceEqual(Enumerable.Range(0, 16).Select(b => $"B3:0/{b}")),
        $"(b: {string.Join(" ", cB.Take(8))}; B3: {string.Join(" ", cB3)})");
    var cT = C(xic, 0, "T4:0/");
    Check("completions (bit): timer status bits EN TT DN", cT.SequenceEqual(new[] { "T4:0/EN", "T4:0/TT", "T4:0/DN" }), $"({string.Join(" ", cT)})");
    var cN = C(mov, 1, "N7:"); var cTw = C(mov, 1, "t4:0.");
    Check("completions (word): N7: lists words, T4:0. lists .PRE and .ACC; no bits offered",
        cN.Count > 0 && cN.All(x => !x.Contains('/')) && cTw.SequenceEqual(new[] { "T4:0.PRE", "T4:0.ACC" }), $"({string.Join(" ", cN.Take(5))}; {string.Join(" ", cTw)})");
    var cTon = C(ton, 0, "");
    Check("completions (timer): only T files offered", cTon.Count > 0 && cTon.All(x => x.StartsWith("T")), $"({string.Join(" ", cTon)})");
    var sym = ap.Docs.Symbols.First(kv => kv.Key.StartsWith("B", StringComparison.Ordinal) && kv.Key.Contains('/'));
    var cs = AddressAssist.Completions(ap, 2, xic, xic.Roles[0], sym.Value[..3].ToLowerInvariant());
    Check("completions: symbols are offered and insert their address", cs.Any(c => c.Insert == sym.Key && c.Display.StartsWith(sym.Value)), $"({sym.Value} = {sym.Key})");
    Check("a typed symbol resolves to its address (any case)", AddressAssist.ResolveSymbol(ap, sym.Value.ToLowerInvariant()) == sym.Key);
    var v = AddressAssist.ValidateSymbol;
    Check("symbol rules (RSLogix 500 help 199698): length 20, characters, numerals, I/O/S digit, letter underscore, suffixes, unique",
        v(ap, "B3:1/9", "GOOD_NAME_1").Count == 0 && v(ap, "B3:1/9", "ABCDEFGHIJKLMNOPQRSTU").Any(x => x.Message.Contains("up to 20"))
        && v(ap, "B3:1/9", "HAS SPACE").Any() && v(ap, "B3:1/9", "A-B").Any() && v(ap, "B3:1/9", "1234").Any(x => x.Message.Contains("all numerals"))
        && v(ap, "B3:1/9", "12H").Any() && v(ap, "B3:1/9", "O5").Any() && v(ap, "B3:1/9", "N_OVEN").Any() && v(ap, "B3:1/9", "PUMP_DN").Any(x => x.Message.Contains("_DN"))
        && v(ap, "B3:1/9", sym.Value.ToLowerInvariant()).Any(x => x.Message.Contains("already used")) && v(ap, sym.Key, sym.Value).Count == 0,
        string.Join("|", new[] { "GOOD_NAME_1", "ABCDEFGHIJKLMNOPQRSTU", "HAS SPACE", "A-B", "1234", "12H", "O5", "N_OVEN", "PUMP_DN", sym.Value.ToLowerInvariant() }.Select(x => x + ":" + v(ap, "B3:1/9", x).Count)) + $"|own:{v(ap, sym.Key, sym.Value).Count}");
    Check("description rules (help 199387): up to 5 lines of 20 characters",
        AddressAssist.ValidateDescription(new[] { "12345678901234567890" }).Count == 0 && AddressAssist.ValidateDescription(new[] { "123456789012345678901" }).Any()
        && AddressAssist.ValidateDescription(new[] { "a", "b", "c", "d", "e", "f" }).Any());
    var adoc = new LadderDocument(ap);
    adoc.Edit("Docs", p => LadderDocument.SetAddressDoc(p, "B3:1/9", "new_sym", new[] { "Line one", "Line two" }));
    var info = LadderLayout.ModelLookup(adoc.Program)("B3:1/9");
    Check("SetAddressDoc: symbol stored in capitals, description lines, shown by the canvas lookup", info?.Symbol == "NEW_SYM" && info.Descriptions.SequenceEqual(new[] { "Line one", "Line two" }));
    adoc.Undo();
    Check("undo removes the documentation edit", !adoc.Program.Docs.Symbols.ContainsKey("B3:1/9"));
    adoc.Redo();
    Check("redo puts it back", adoc.Program.Docs.Symbols.GetValueOrDefault("B3:1/9") == "NEW_SYM");
    var work = Path.Combine(outDir, "docs-test"); Directory.CreateDirectory(work);
    var (dslc, _) = adoc.SaveAsSlc(Path.Combine(work, $"docs_{DateTime.Now:HHmmss}.SLC"));
    var reDocs = DocsLoader.Load(adoc.LastEasPath, null);
    Check("Save As writes an .EAS sidecar that reads back the same symbols and descriptions",
        adoc.LastEasPath is not null && reDocs.Symbols.Count == adoc.Program.Docs.Symbols.Count && reDocs.Symbols.All(kv => adoc.Program.Docs.Symbols[kv.Key] == kv.Value)
        && reDocs.Descriptions.All(kv => adoc.Program.Docs.Descriptions[kv.Key].SequenceEqual(kv.Value)) && reDocs.DataFileComments.Count == adoc.Program.Docs.DataFileComments.Count,
        $"({Path.GetFileName(adoc.LastEasPath)}, {reDocs.Symbols.Count} symbols)");
    var origRows = File.ReadAllLines(Eas).Where(l => !l.StartsWith("\"DFILE", StringComparison.Ordinal)).Take(5).ToList();
    var newRows = File.ReadAllLines(adoc.LastEasPath!);
    Check("the .EAS rows use the BENCH_R0.EAS 13-column layout (first rows byte-identical)", origRows.All(r => newRows.Contains(r)));
    Check("UsageCount counts the instructions that use an address", AddressAssist.UsageCount(ap, "T4:0") >= 1);
    // live autofill
    {
        var af = new DocAutofill();
        var docAddr = sym.Key; var (ds, dd) = AddressAssist.ExactDocs(ap, docAddr);
        af.AddressChanged(ap, docAddr);
        Check("autofill: a valid address with docs fills Symbol and Description", af.Symbol == ds && af.Description == string.Join("\r\n", dd) && af.Hint is null);
        af.AddressChanged(ap, "B3:1/15");
        bool cleared = AddressAssist.ExactDocs(ap, "B3:1/15").Symbol.Length > 0 || (af.Symbol == "" && af.Description == "");
        Check("autofill: changing to an address with no docs clears the auto-filled values", cleared);
        af.UserEdited("MY_OWN", "typed by me");
        af.AddressChanged(ap, docAddr);
        Check("autofill: the user's own text is not overwritten; an 'existing doc' hint is offered", af.Symbol == "MY_OWN" && af.Hint?.StartsWith("existing doc: " + ds) == true, $"({af.Hint})");
        af.UseExisting();
        Check("autofill: [Use] takes the existing doc", af.Symbol == ds && af.Hint is null && af.Edit(ap) is null);
        af.UserEdited("NEW_NAME_X", "line 1\r\nline 2");
        var e = af.Edit(ap);
        Check("autofill: Edit() returns the doc change for the dialog to apply", e is { } ee && ee.Address == docAddr && ee.Symbol == "NEW_NAME_X" && ee.Description.SequenceEqual(new[] { "line 1", "line 2" }));
        af.AddressChanged(ap, null);
        Check("autofill: an invalid address keeps the fields", af.Symbol == "NEW_NAME_X");
    }
}

Info(""); Info("## 15. Rung edit mode, drop helpers and per-processor instruction lists (editor, 2026-11-23)"); Info("");
{
    // per-processor lists (from the RM tables of contents; never assumed)
    var bp = SlcFormat.Load(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"), Eas, Rtx);
    Check("processor: the bench .SLC (Bul.1763) is ML1100", InstructionSets.ProcessorOf(bp) == "ML1100", $"({bp.Processor})");
    var notIn1100 = InstructionTable.All.Keys.Where(m => !InstructionSets.InList("ML1100", m)).ToList();
    var notIn1400 = InstructionTable.All.Keys.Where(m => !InstructionSets.InList("ML1400", m)).ToList();
    // 7 Dec 2026: CPT is MicroLogix 1400 only (1766-RM001J p.156; not in 1763-RM001D), so the rule is now "in the
    // processor list of at least one of the two", and Supports() greys CPT out on ML1100 (checked below).
    var inNeither = InstructionTable.All.Keys.Where(m => !InstructionSets.InList("ML1100", m) && !InstructionSets.InList("ML1400", m)).ToList();
    Check("every mnemonic in the editor table is in the 1763-RM001D or 1766-RM001J instruction list; ML1100-only gaps are CPT only",
        inNeither.Count == 0 && notIn1100.SequenceEqual(new[] { "CPT" }), inNeither.Count == 0 ? $"({InstructionTable.All.Count} mnemonics; not in 1763-RM001D: {string.Join(" ", notIn1100)})" : "(in neither: " + string.Join(" ", inNeither) + ")");
    Check("Supports: CPT on ML1100 no (1763-RM001D has no CPT)", !InstructionSets.Supports(bp, "CPT", out _));
    Info($"- INFO: editor-table mnemonics not in the 1766-RM001J list: {(notIn1400.Count == 0 ? "none" : string.Join(" ", notIn1400))}");
    Check("Supports: XIC on ML1100 yes", InstructionSets.Supports(bp, "XIC", out _));
    var unk = bp.Clone(); unk.Processor = null; unk.Data.Remove("S2");
    Check("Supports: an unknown processor supports nothing and says why", !InstructionSets.Supports(unk, "XIC", out var why0) && why0.Contains("not known"), $"({why0})");
    unk.ProcessorOverride = "ML1400";
    Check("Supports: the user's processor choice is used", InstructionSets.ProcessorOf(unk) == "ML1400" && InstructionSets.Supports(unk, "XIC", out _));
    Check("ML1400 list has math the ML1100 list lacks (SIN in 1766-RM001J, not in 1763-RM001D)", InstructionSets.InList("ML1400", "SIN") && !InstructionSets.InList("ML1100", "SIN"));
    foreach (var (d, ip) in imgs)
        Info($"- INFO: upload {Path.GetFileName(Path.TrimEndingDirectorySeparator(d))}: processor {InstructionSets.ProcessorOf(ip) ?? "unknown"} ({InstructionSets.ProcessorSource(ip)})" +
             (ip.Data.TryGetValue("S2", out var s2) && s2.Words.Count > 57 ? $", S:57 = {s2.Words[57]}" : ", no S:57"));

    // rung edit session
    var ed = new LadderDocument(bp);
    string R(LadderProgram q, int i) => Canon.RungMnemonic(q.File(2).Rungs[i], q);
    var before0 = R(ed.Program, 0); int n0 = ed.Program.File(2).Rungs.Count;
    var se = RungEditSession.Start(ed, 2, 0);
    se.Change("Insert XIO", (q, r) => LadderDocument.PlaceAt(r, r.Elements, 0, new Instruction("XIO", new[] { SlcFormat.ParseOperand("B3:0/5") })));
    Check("rung edit: the change is in the edit copy only", R(se.Work, 0) != before0 && R(ed.Program, 0) == before0 && se.Dirty);
    Check("rung edit: undo inside the edit", se.Undo() && R(se.Work, 0) == before0 && se.Redo() && R(se.Work, 0) != before0);
    var outs = se.Rung.Elements.OfType<Instruction>().Where(i => RungRules.IsOutput(i)).ToList();
    se.Change("remove outputs", (q, r) => { foreach (var o in outs) LadderDocument.DeleteElement(r, r.Elements.OfType<Instruction>().First(i => i.Mnemonic == o.Mnemonic && RungRules.IsOutput(i))); });
    string? refused = null; try { se.Accept(); } catch (InvalidOperationException ex) { refused = ex.Message; }
    Check("Accept refuses a rung with no output", refused?.Contains("needs an output instruction") == true && R(ed.Program, 0) == before0, $"({refused?.Split('\n')[1]})");
    se.Undo();
    int undoBefore = ed.CanUndo ? 1 : 0;
    se.Accept();
    var after0 = R(ed.Program, 0);
    Check("Accept commits the rung as one undo step", after0.StartsWith("SOR XIO B3:0/5 ", StringComparison.Ordinal) && ed.UndoLabel == "Rung 0000 edit", $"({after0})");
    ed.Undo();
    Check("one Undo restores the whole rung", R(ed.Program, 0) == before0);
    var sc = RungEditSession.Start(ed, 2, 1); var b1 = R(ed.Program, 1);
    sc.Change("Insert XIO", (q, r) => LadderDocument.PlaceAt(r, r.Elements, 0, new Instruction("XIO", new[] { SlcFormat.ParseOperand("B3:0/5") })));
    Check("Cancel (dropping the session) leaves the document as it was", R(ed.Program, 1) == b1 && ed.Program.File(2).Rungs.Count == n0 && !ed.CanUndo);
    var sn = RungEditSession.StartNew(ed, 2, 1);
    Check("a new rung exists only in the edit copy", sn.IsNew && ed.Program.File(2).Rungs.Count == n0 && sn.Work.File(2).Rungs.Count == n0 + 1 && sn.Rung.Elements.Count == 0);
    refused = null; try { sn.Accept(); } catch (InvalidOperationException ex) { refused = ex.Message; }
    Check("Accept refuses an empty new rung", refused is not null && ed.Program.File(2).Rungs.Count == n0);
    sn.Change("XIC", (q, r) => LadderDocument.PlaceAt(r, r.Elements, 0, new Instruction("XIC", new[] { SlcFormat.ParseOperand("B3:0/0") })));
    sn.Change("OTE", (q, r) => LadderDocument.PlaceAt(r, r.Elements, 1, new Instruction("OTE", new[] { SlcFormat.ParseOperand("B3:0/1") })));
    string? second = null;
    try { sn.Change("OTE 2", (q, r) => LadderDocument.PlaceAt(r, r.Elements, 2, new Instruction("OTE", new[] { SlcFormat.ParseOperand("B3:0/2") }))); } catch (InvalidOperationException ex) { second = ex.Message; }
    Check("PlaceAt refuses a second output and leaves the rung", second is not null && Canon.RungMnemonic(sn.Rung, sn.Work) == "SOR XIC B3:0/0 OTE B3:0/1 EOR", $"({second})");
    sn.Accept();
    Check("Accept of a new rung inserts it and renumbers", ed.Program.File(2).Rungs.Count == n0 + 1 && R(ed.Program, 1) == "SOR XIC B3:0/0 OTE B3:0/1 EOR" && ed.Program.File(2).Rungs[n0].Number == n0);
    // docs merge: a symbol set during the edit reaches the document on Accept, not before
    var sd = RungEditSession.Start(ed, 2, 1);
    sd.Change("Doc", (q, r) => LadderDocument.SetAddressDoc(q, "B3:0/1", "EDIT_SYM", new[] { "from edit" }));
    Check("docs changed in the edit are not in the document before Accept", ed.Program.Docs.Symbols.GetValueOrDefault("B3:0/1") != "EDIT_SYM");
    sd.Accept();
    Check("Accept merges the edit's symbol and description", ed.Program.Docs.Symbols.GetValueOrDefault("B3:0/1") == "EDIT_SYM" && ed.Program.Docs.Descriptions.GetValueOrDefault("B3:0/1")?.FirstOrDefault() == "from edit");

    // branch end, operand drop
    var bx = new LadderDocument(SlcFormat.Load(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"), Eas, Rtx));
    var sb = RungEditSession.StartNew(bx, 2, 0);
    sb.Change("text", (q, r) => r.Elements.AddRange(SlcFormat.ParseRungText("BST XIC B3:0/0 NXB XIC B3:0/1 BND XIC B3:0/2 OTE B3:0/3")));
    sb.Change("right", (q, r) => LadderDocument.MoveBranchEnd(r, r.Elements.OfType<Branch>().First(), true));
    Check("Move branch end right takes the next instruction into the branch", Canon.RungMnemonic(sb.Rung, sb.Work) == "SOR BST XIC B3:0/0 XIC B3:0/2 NXB XIC B3:0/1 BND OTE B3:0/3 EOR", Canon.RungMnemonic(sb.Rung, sb.Work));
    string? rr = null; try { sb.Change("right", (q, r) => LadderDocument.MoveBranchEnd(r, r.Elements.OfType<Branch>().First(), true)); } catch (InvalidOperationException ex) { rr = ex.Message; }
    Check("item 11: Move branch end right may take the output into leg 0 (an output on a branch leg with nothing to its right is allowed)",
        rr is null && Canon.RungMnemonic(sb.Rung, sb.Work) == "SOR BST XIC B3:0/0 XIC B3:0/2 OTE B3:0/3 NXB XIC B3:0/1 BND EOR", $"({rr}) {Canon.RungMnemonic(sb.Rung, sb.Work)}");
    sb.Change("left", (q, r) => LadderDocument.MoveBranchEnd(r, r.Elements.OfType<Branch>().First(), false));
    sb.Change("left", (q, r) => LadderDocument.MoveBranchEnd(r, r.Elements.OfType<Branch>().First(), false));
    Check("Move branch end left puts it back", Canon.RungMnemonic(sb.Rung, sb.Work) == "SOR BST XIC B3:0/0 NXB XIC B3:0/1 BND XIC B3:0/2 OTE B3:0/3 EOR");
    var xic = sb.Rung.Elements.OfType<Instruction>().First(i => i.Mnemonic == "XIC");
    var bad = LadderDocument.CheckOperandDrop(sb.Work, 2, xic, 0, "T4:0");
    Check("address drop: a timer word on XIC is refused with the reason", bad is not null, $"({bad})");
    Check("address drop: a bit fits XIC", LadderDocument.CheckOperandDrop(sb.Work, 2, xic, 0, "B3:0/7") is null);
    sb.Change("drop", (q, r) => LadderDocument.SetOperand(r, r.Elements.OfType<Instruction>().First(i => i.Mnemonic == "XIC"), 0, "B3:0/7"));
    Check("SetOperand replaces the operand", Canon.RungMnemonic(sb.Rung, sb.Work).StartsWith("SOR XIC B3:0/7 OTE", StringComparison.Ordinal) || Canon.RungMnemonic(sb.Rung, sb.Work).Contains("XIC B3:0/7"), Canon.RungMnemonic(sb.Rung, sb.Work));
    // S2 STATUS decode (read-only), from an upload
    var withS2 = imgs.Values.FirstOrDefault(q => q.Data.ContainsKey("S2"));
    if (withS2 is not null)
    {
        var tabsS = StatusFile.Decode(withS2.Data["S2"]);
        Check("S2 STATUS: the 10 RSLogix tabs in order, then the Studio 500 Clock tab (Logic 1.7.4)", tabsS.Select(t => t.Name).SequenceEqual(StatusFile.AllTabNames) && StatusFile.AllTabNames.Take(10).SequenceEqual(StatusFile.TabNames), string.Join(", ", tabsS.Select(t => t.Name)));
        var procTab = tabsS.First(t => t.Name == "Proc").Items.First(i => i.Address == "S:57");
        Check("S2 STATUS Proc: S:57 OS Catalog Number reads 1100 (the owner's screenshot shows 1100)", procTab.Value.StartsWith("1100 ", StringComparison.Ordinal), $"({procTab.Value})");
        var mode = tabsS[0].Items[0].Value;
        Check("S2 STATUS Main: the processor mode decodes to a 1763-RM001D mode name", StatusFile.Modes.Values.Any(m => mode.StartsWith(m, StringComparison.Ordinal)), $"({mode})");
        Info("- INFO: S2 Main tab: " + string.Join("; ", tabsS[0].Items.Select(i => $"{i.Label} {i.Address} = {i.Value}")));
    }
    Check("S2 STATUS without an S2 file shows 'not in the file', never a made-up value", StatusFile.Decode(null).SelectMany(t => t.Items).All(i => i.Value == "not in the file"));
    var allIns = bp.Files.SelectMany(f => f.Rungs).SelectMany(r => r.Elements).SelectMany(LadderDocument.Instructions).Count();
    Check("Instructions() walks branches (count matches the SLC text tokens)", allIns == bp.Files.SelectMany(f => f.Rungs).Sum(r => Canon.RungMnemonic(r, bp).Split(' ').Count(w => InstructionTable.All.ContainsKey(w))), $"({allIns})");
}


Info(""); Info("## 11. Offline data table edits (round-trip of each file type)"); Info("");
{
    var work = Path.Combine(outDir, "data-edit"); Directory.CreateDirectory(work);
    var doc = new LadderDocument(slc["BENCH_R0_ML1100.SLC"].Clone());
    Check("N7:0 starts at 0 in BENCH_R0", doc.Program.Data["N7"].Words[0] == 0);
    doc.Edit("N7:0", p => { var e = DataTableEdit.TryApply(p, "N7", 0, "Value", "42", DataRadix.Decimal); if (e is not null) throw new InvalidOperationException(e); });
    Check("N7:0 = 42 after a decimal edit", FileTypes.S16(doc.Program.Data["N7"].Words[0]) == 42);
    Check("a data-table edit marks the project dirty", doc.Dirty);
    doc.Undo();
    Check("undo restores N7:0 to 0", doc.Program.Data["N7"].Words[0] == 0);
    doc.Redo();
    Check("redo restores N7:0 to 42", FileTypes.S16(doc.Program.Data["N7"].Words[0]) == 42);
    Check("N7:0 rejects 32768 (outside 16-bit signed)", DataTableEdit.TryApply(doc.Program.Clone(), "N7", 0, "Value", "32768", DataRadix.Decimal) is string en && en.Contains("16-bit", StringComparison.Ordinal));
    {
        var c = doc.Program.Clone();
        var err = DataTableEdit.TryApply(c, "N7", 0, "Value", "FFFF", DataRadix.Hex);
        Check("N7:0 hex FFFF is -1", err is null && FileTypes.S16(c.Data["N7"].Words[0]) == -1);
        err = DataTableEdit.TryApply(c, "N7", 0, "Value", "0000000000000010", DataRadix.Binary);
        Check("N7:0 binary 10 is 2", err is null && FileTypes.S16(c.Data["N7"].Words[0]) == 2);
        err = DataTableEdit.TryApply(c, "N7", 0, "Value", "17", DataRadix.Octal);
        Check("N7:0 octal 17 is 15", err is null && FileTypes.S16(c.Data["N7"].Words[0]) == 15);
    }
    doc.Edit("T4:0 PRE/ACC", p =>
    {
        var e1 = DataTableEdit.TryApply(p, "T4", 0, "PRE", "150", DataRadix.Decimal);
        var e2 = DataTableEdit.TryApply(p, "T4", 0, "ACC", "3", DataRadix.Decimal);
        var e3 = DataTableEdit.TryApply(p, "T4", 0, "EN", "1", DataRadix.Decimal);
        if (e1 is not null || e2 is not null || e3 is not null) throw new InvalidOperationException(e1 ?? e2 ?? e3 ?? "");
    });
    var t4 = doc.Program.Data["T4"].ElementWords(0);
    Check("T4:0 PRE=150 ACC=3 EN=1", FileTypes.S16(t4[1]) == 150 && FileTypes.S16(t4[2]) == 3 && ((t4[0] >> 15) & 1) == 1, $"ctl=0x{t4[0]:X4} pre={FileTypes.S16(t4[1])} acc={FileTypes.S16(t4[2])}");
    Check("T4:0 Base rejects 0.5", DataTableEdit.TryApply(doc.Program.Clone(), "T4", 0, "Base", "0.5", DataRadix.Decimal) is string eb && eb.Contains("0.001", StringComparison.Ordinal));
    doc.Edit("T4:0 Base 0.001", p => { var e = DataTableEdit.TryApply(p, "T4", 0, "Base", "0.001", DataRadix.Decimal); if (e is not null) throw new InvalidOperationException(e); });
    Check("T4:0 Base 0.001 sets CTL bit 8 and the TON time_base", FileTypes.TimeBaseFromTimerCtl(doc.Program.Data["T4"].Words[0]) == "0.001"
        && doc.Program.Files.SelectMany(f => f.Rungs).SelectMany(r => ProgramVerifier.Walk(r.Elements)).Any(x => InstructionTable.Get(x.Ins.Mnemonic).IsTimer && x.Ins.Operands[0].Text() == "T4:0" && x.Ins.Params.TryGetValue("time_base", out var tb) && tb == "0.001"));
    Check("a bit rejects 2", DataTableEdit.TryApply(doc.Program.Clone(), "T4", 0, "DN", "2", DataRadix.Decimal) is string ebit && ebit.Contains("0 or 1", StringComparison.Ordinal));
    // B3 bit grid (Binary radix): column b0 is bit 0 of word 0
    {
        var c = doc.Program.Clone();
        var err = DataTableEdit.TryApply(c, "B3", 0, "b0", "1", DataRadix.Binary);
        Check("B3:0/0 accepts 1", err is null && (c.Data["B3"].Words[0] & 1) == 1);
    }
    {
        var c = doc.Program.Clone();
        var err = DataTableEdit.TryApply(c, "C5", 0, "PRE", "25", DataRadix.Decimal);
        err ??= DataTableEdit.TryApply(c, "C5", 0, "CU", "1", DataRadix.Decimal);
        var w = c.Data["C5"].ElementWords(0);
        Check("C5:0 PRE=25 CU=1", err is null && FileTypes.S16(w[1]) == 25 && ((w[0] >> 15) & 1) == 1);
    }
    var saved = Path.Combine(work, "bench-data-edit.SLC");
    var (slcPath, _) = doc.SaveAsSlc(saved);
    var re = SlcFormat.Load(slcPath);
    var rt4 = re.Data["T4"].ElementWords(0);
    Check("BENCH T4 and N7 values round-trip through Save As / Load", FileTypes.S16(re.Data["N7"].Words[0]) == 42 && FileTypes.S16(rt4[1]) == 150 && FileTypes.S16(rt4[2]) == 3 && FileTypes.TimeBaseFromTimerCtl(rt4[0]) == "0.001");

    // Types not in BENCH_R0: add F, L, ST, A, R, O, I, S and round-trip an SLC write.
    var extra = slc["BENCH_R0_ML1100.SLC"].Clone();
    extra.Data["F8"] = new DataFile("F", 8, new int[2]);
    extra.Data["L9"] = new DataFile("L", 9, new int[2]);
    extra.Data["ST10"] = new DataFile("ST", 10, new int[42]);
    extra.Data["A11"] = new DataFile("A", 11, new int[1]);
    extra.Data["R6"] = new DataFile("R", 6, new int[3]);
    extra.Data["O0"] = new DataFile("O", 0, new int[2]);
    extra.Data["I1"] = new DataFile("I", 1, new int[2]);
    extra.Data["S2"] = new DataFile("S", 2, new int[16]);
    foreach (var n in new[] { "F8:0", "L9:0", "ST10:0", "A11:0", "R6:0", "O:0", "I:0", "S:0" })
        extra.DataOrder.Add(n);
    void Must(string? err) { if (err is not null) throw new InvalidOperationException(err); }
    Must(DataTableEdit.TryApply(extra, "F8", 0, "Value", "1.5", DataRadix.Decimal));
    Must(DataTableEdit.TryApply(extra, "L9", 0, "Value", "-123456", DataRadix.Decimal));
    Must(DataTableEdit.TryApply(extra, "ST10", 0, "DATA", "Hello", DataRadix.Decimal));
    Must(DataTableEdit.TryApply(extra, "A11", 0, "Value", "AB", DataRadix.Ascii));
    Must(DataTableEdit.TryApply(extra, "R6", 0, "LEN", "8", DataRadix.Decimal));
    Must(DataTableEdit.TryApply(extra, "R6", 0, "POS", "3", DataRadix.Decimal));
    Must(DataTableEdit.TryApply(extra, "R6", 0, "EN", "1", DataRadix.Decimal));
    Must(DataTableEdit.TryApply(extra, "O0", 0, "Value", "7", DataRadix.Decimal));
    Must(DataTableEdit.TryApply(extra, "I1", 1, "Value", "9", DataRadix.Decimal));
    Must(DataTableEdit.TryApply(extra, "S2", 1, "Value", "6", DataRadix.Decimal)); // Remote Run mode bits
    Check("F8:0 holds 1.5", Math.Abs(DataTableEdit.GetFloat(extra.Data["F8"].ElementWords(0)) - 1.5f) < 1e-6);
    Check("L9:0 holds -123456", DataTableEdit.GetLong(extra.Data["L9"].ElementWords(0)) == -123456);
    Check("ST10:0 holds Hello / LEN 5", DataTableEdit.GetString(extra.Data["ST10"].ElementWords(0)) == "Hello" && extra.Data["ST10"].Words[0] == 5);
    Check("A11:0 ASCII AB", DataTableEdit.FormatSigned16(extra.Data["A11"].Words[0], DataRadix.Ascii) == "AB");
    Check("R6:0 LEN=8 POS=3 EN=1", FileTypes.S16(extra.Data["R6"].Words[1]) == 8 && FileTypes.S16(extra.Data["R6"].Words[2]) == 3 && ((extra.Data["R6"].Words[0] >> 15) & 1) == 1);
    Check("O:0.0 = 7 and I:0.1 = 9 (offline image)", extra.Data["O0"].Words[0] == 7 && extra.Data["I1"].Words[1] == 9);
    Check("S:1 = 6 (Remote Run)", extra.Data["S2"].Words[1] == 6);
    Check("F8:0 rejects a non-float", DataTableEdit.TryApply(extra.Clone(), "F8", 0, "Value", "xyz", DataRadix.Decimal) is not null);
    Check("L9:0 rejects a value past 32-bit signed", DataTableEdit.TryApply(extra.Clone(), "L9", 0, "Value", "9999999999", DataRadix.Decimal) is not null);
    Check("ST10:0 rejects a 83-character string", DataTableEdit.TryApply(extra.Clone(), "ST10", 0, "DATA", new string('x', 83), DataRadix.Decimal) is not null);
    var extraPath = Path.Combine(work, "all-types.SLC");
    File.WriteAllText(extraPath, SlcFormat.Write(extra));
    var loaded = SlcFormat.Load(extraPath);
    bool haveAll = new[] { "F8", "L9", "ST10", "A11", "R6", "O0", "I1", "S2" }.All(loaded.Data.ContainsKey);
    Check("F, L, ST, A, R, O, I, S all parse back from the SLC DATA section", haveAll,
        haveAll ? "" : ("missing " + string.Join(", ", new[] { "F8", "L9", "ST10", "A11", "R6", "O0", "I1", "S2" }.Where(k => !loaded.Data.ContainsKey(k)))
            + (loaded.UnparsedDataSections.Count > 0 ? "; unparsed " + string.Join(", ", loaded.UnparsedDataSections.Select(u => u.Name)) : "")));
    Check("F8:0 / L9:0 / ST10:0 / A11:0 / R6:0 / O / I / S values round-trip",
        haveAll
        && Math.Abs(DataTableEdit.GetFloat(loaded.Data["F8"].ElementWords(0)) - 1.5f) < 1e-6
        && DataTableEdit.GetLong(loaded.Data["L9"].ElementWords(0)) == -123456
        && DataTableEdit.GetString(loaded.Data["ST10"].ElementWords(0)) == "Hello"
        && DataTableEdit.FormatSigned16(loaded.Data["A11"].Words[0], DataRadix.Ascii) == "AB"
        && FileTypes.S16(loaded.Data["R6"].Words[1]) == 8 && FileTypes.S16(loaded.Data["R6"].Words[2]) == 3
        && loaded.Data["O0"].Words[0] == 7 && loaded.Data["I1"].Words[1] == 9 && loaded.Data["S2"].Words[1] == 6);
}

Info(""); Info("## 12. Save overwrites the source only after a timestamped .bak"); Info("");
{
    var work = Path.Combine(outDir, "save-bak-test"); Directory.CreateDirectory(work);
    var srcCopy = Path.Combine(work, "save-bak-src.SLC");
    ScratchCopy.Copy(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"), srcCopy, overwrite: true);
    var original = File.ReadAllBytes(srcCopy);
    var sdoc = new LadderDocument(SlcFormat.Load(srcCopy));
    Check("CurrentPath is the opened .SLC", sdoc.CurrentPath == Path.GetFullPath(srcCopy));
    sdoc.Edit("N7:0 and T4:0 PRE", p =>
    {
        var e1 = DataTableEdit.TryApply(p, "N7", 0, "Value", "42", DataRadix.Decimal);
        var e2 = DataTableEdit.TryApply(p, "T4", 0, "PRE", "150", DataRadix.Decimal);
        if (e1 is not null) throw new InvalidOperationException(e1);
        if (e2 is not null) throw new InvalidOperationException(e2);
    });
    Check("document is dirty after a data edit", sdoc.Dirty);
    var when = new DateTime(2026, 11, 23, 19, 30, 0);
    var expectedBak = LadderDocument.BackupPath(srcCopy, when);
    var (saved, bak, _) = sdoc.Save(now: when);
    Check("Save writes a timestamped .bak next to the source", bak == expectedBak && File.Exists(bak!), bak ?? "no bak");
    Check("the .bak is a byte-for-byte copy of the original source", bak is not null && File.ReadAllBytes(bak).SequenceEqual(original));
    Check("Save writes the edited DATA into the .SLC and clears Dirty", !sdoc.Dirty && saved == Path.GetFullPath(srcCopy));
    var reloaded = SlcFormat.Load(saved);
    Check("reopened file has N7:0 = 42 and T4:0.PRE = 150",
        FileTypes.S16(reloaded.Data["N7"].Words[0]) == 42 && reloaded.Data["T4"].Words[1] == 150);
    int baksBefore = Directory.GetFiles(work, "save-bak-src.SLC.*.bak").Length;
    sdoc.Edit("N7:0 again", p =>
    {
        var e = DataTableEdit.TryApply(p, "N7", 0, "Value", "43", DataRadix.Decimal);
        if (e is not null) throw new InvalidOperationException(e);
    });
    var (_, bak2, _) = sdoc.Save();
    int baksAfter = Directory.GetFiles(work, "save-bak-src.SLC.*.bak").Length;
    Check("a second Save does not write another .bak", bak2 is null && baksAfter == baksBefore);
    Check("second Save updates N7:0 to 43", FileTypes.S16(SlcFormat.Load(saved).Data["N7"].Words[0]) == 43);
}

Info(""); Info("## 13. Read-only online poll plan and power flow (no PLC)"); Info("");
{
    var pref = refp;
    var plan = OnlinePollPlan.For(pref);
    var n7 = plan.Where(i => i.Key == "N7").ToList();
    Check("online poll of N7 is a single word at N7:0, not a 10-word block",
        n7.Count == 1 && n7[0].Count == 1 && n7[0].LibName == "N7:0" && !n7[0].Record);
    var t4 = plan.Where(i => i.Key == "T4").ToList();
    Check("online poll of T4 reads each timer as a 3-word record",
        t4.Count == pref.Data["T4"].ElementCount && t4.All(i => i.Count == 3 && i.Record) && t4[0].LibName == "T4:0");
    Check("poll plan never requests more N7 words than the file has",
        n7.All(i => i.DestIndex + i.Count <= pref.Data["N7"].Words.Count));
    var s2 = plan.Where(i => i.Key == "S2").ToList();
    Check("S2 status words (S:1, S:6, S:15 and the rest) are polled as one S2:0 block, always named S2: (libplctag rejects S:1)",
        s2.Any(i => i.LibName == "S2:0" && i.DestIndex == 0 && i.Count >= 16)
        && s2.All(i => i.LibName.StartsWith("S2:", StringComparison.Ordinal)));
    string monSrc = File.ReadAllText(Path.Combine(VerifyPaths.FindSrcRoot(), "Studio500.Desktop", "OnlineMonitor.cs"));
    Check("if the PLC refuses the S2 block, the monitor falls back to 16-word chunks, then S2:1, S2:6, S2:15 one by one",
        monSrc.Contains("start += 16") && monSrc.Contains("new[] { 1, 6, 15 }"));

    var live = new LiveTable();
    live.SetFile("B3", new[] { 1 }); // bit 0 on
    var xic = new Instruction("XIC", new[] { SlcFormat.ParseOperand("B3:0/0") });
    var xio = new Instruction("XIO", new[] { SlcFormat.ParseOperand("B3:0/1") });
    var ote = new Instruction("OTE", new[] { SlcFormat.ParseOperand("B3:0/2") });
    var hot = PowerFlow.Energized(new List<LadderElement> { xic, xio, ote }, live);
    Check("XIC conducts when the bit is 1, XIO conducts when the bit is 0, OTE is energized",
        hot.Contains(xic) && hot.Contains(xio) && hot.Contains(ote));
    live.SetFile("B3", new[] { 0 });
    hot = PowerFlow.Energized(new List<LadderElement> { xic, xio, ote }, live);
    Check("XIC is off when the bit is 0, so the rest of the series has no power-in",
        !hot.Contains(xic) && !hot.Contains(xio) && !hot.Contains(ote));
    live.SetFile("N7", new[] { 5 });
    var les = new Instruction("LES", new[] { SlcFormat.ParseOperand("N7:0"), SlcFormat.ParseOperand("10") });
    Check("LES N7:0 10 is true when N7:0 is 5", PowerFlow.Truth(les, live) == true);

    // Online timer/counter boxes: Accum, Preset and EN/DN stubs come from the live read, not the .SLC.
    var tonRung = pref.Files.SelectMany(f => f.Rungs).FirstOrDefault(r => r.Elements.OfType<Instruction>().Any(i => i.Mnemonic == "TON"));
    Check("reference program has a TON rung for the live box check", tonRung is not null);
    if (tonRung is not null)
    {
        var ton = tonRung.Elements.OfType<Instruction>().First(i => i.Mnemonic == "TON");
        var top = ton.Operands[0];
        int[] docW = pref.Data[top.DataKey].ElementWords(top.Element);
        int liveAcc = (docW[2] + 1234) % 30000 == docW[2] ? docW[2] + 1 : (docW[2] + 1234) % 30000;
        var tl = new LiveTable { Online = true };
        tl.SetWord(top.DataKey, top.Element * 3 + 0, 0xA000); // EN on, TT off, DN on
        tl.SetWord(top.DataKey, top.Element * 3 + 1, docW[1]);
        tl.SetWord(top.DataKey, top.Element * 3 + 2, liveAcc);
        string AccText(RungDrawing rd) => string.Join("|", rd.Prims.OfType<TextPrim>().Select(t => t.Text));
        var off = new LadderLayout(LadderLayout.ModelLookup(pref)).Rung(tonRung.Number, tonRung.Elements, pref, 0);
        var on = new LadderLayout(LadderLayout.ModelLookup(pref, tl)) { Live = tl }.Rung(tonRung.Number, tonRung.Elements, pref, 0);
        Check($"offline {top.Text()} box shows the .SLC Accum ({FileTypes.S16(docW[2])}) and has no live stubs",
            AccText(off).Contains(FileTypes.S16(docW[2]) + "<") && off.Status.Count == 0);
        Check($"online {top.Text()} box shows the live Accum ({liveAcc}), not the .SLC value",
            AccText(on).Contains(liveAcc + "<") && !AccText(off).Contains(liveAcc + "<"));
        Check("online EN and DN stubs are lit from control word bits 15 and 13",
            on.Status.Count == 2 && on.Status.Any(x => x.Stub == "EN" && x.On == true) && on.Status.Any(x => x.Stub == "DN" && x.On == true));
        tl.SetWord(top.DataKey, top.Element * 3 + 0, 0x8000); // EN on, DN off
        var on2 = new LadderLayout(LadderLayout.ModelLookup(pref, tl)) { Live = tl }.Rung(tonRung.Number, tonRung.Elements, pref, 0);
        Check("DN stub goes dark when the live DN bit clears while EN stays lit",
            on2.Status.Any(x => x.Stub == "EN" && x.On == true) && on2.Status.Any(x => x.Stub == "DN" && x.On == false));
        var empty = new LiveTable { Online = true };
        var on3 = new LadderLayout(LadderLayout.ModelLookup(pref, empty)) { Live = empty }.Rung(tonRung.Number, tonRung.Elements, pref, 0);
        Check("before the first timer read, the box falls back to the .SLC Accum and stubs are unknown (not lit)",
            AccText(on3).Contains(FileTypes.S16(docW[2]) + "<") && on3.Status.All(x => x.On is null));
    }

    // Every data-table and status view is live while online, file image only offline (S2 finding).
    var noS2 = pref.Clone(); noS2.Data.Remove("S2");
    Check("online poll reads the whole S2 file (66 words) as one block even when the .SLC has no S2 DATA",
        OnlinePollPlan.For(noS2).Any(i => i.Key == "S2" && i.LibName == "S2:0" && i.Count == StatusFile.WordCount && !i.Record));
    var lv = new LiveTable { Online = true, PlcIp = "192.0.2.250", Port = 44818, PollMs = 400, Utc = DateTime.UtcNow };
    lv.SetWord("S2", 15, 1);
    Check("a live word that was never read is null, not a padding zero (S2:4 unread after only S2:15 came back)",
        lv.GetWord("S2", 4) is null && lv.GetWord("S2", 15) == 1 && lv.IsRead("S2", 15) && !lv.IsRead("S2", 4));
    Check("S2 STATUS online shows 'not read from the PLC' for an unread word, never a file value",
        StatusFile.DecodeLive(lv).First(t => t.Name == "Main").Items.First(i => i.Address == "S:4").Value == "not read from the PLC");
    var s2w = new short[StatusFile.WordCount]; s2w[1] = 0x0026; s2w[4] = 0x1234;
    lv.SetWords("S2", 0, s2w);
    string Clk() => StatusFile.DecodeLive(lv).First(t => t.Name == "Main").Items.First(i => i.Address == "S:4").Value;
    string c1 = Clk(); s2w[4] = 0x1235; lv.SetWords("S2", 0, s2w); string c2 = Clk();
    Check("S2 STATUS Main tab Free Running Clock follows each live S:4 read", c1 == "0001001000110100" && c2 == "0001001000110101", c1 + " -> " + c2);
    Check("S2 STATUS online decodes all 11 tabs (10 RSLogix + Clock) from live words", StatusFile.DecodeLive(lv).Count == 11
        && StatusFile.DecodeLive(lv).All(t => t.Items.All(i => i.Value != "not read from the PLC")));
    Check("S2 STATUS online mode comes from live S:1 (0x0026 = Remote Run)", StatusFile.DecodeLive(lv)[0].Items[0].Value.StartsWith("Remote Run", StringComparison.Ordinal));
    var n7f = pref.Data["N7"];
    var nv = LiveView.Compose(n7f, lv, out int un0, out var ns0);
    Check("data window online before its file is read: file image, labeled not read yet", ns0 == LiveSource.NotReadYet && un0 == n7f.Words.Count
        && LiveView.DataBanner(ns0, un0, n7f.Words.Count, lv).Contains("has not been read from the PLC yet"));
    lv.SetWord("N7", 0, 777);
    nv = LiveView.Compose(n7f, lv, out un0, out ns0);
    Check("data window online after the read: live words, banner says live from the PLC",
        nv.Words[0] == 777 && (ns0 == LiveSource.Live || ns0 == LiveSource.PartlyLive) && LiveView.DataBanner(ns0, un0, n7f.Words.Count, lv).StartsWith("Live from the PLC at 192.0.2.250:44818, read every 400 ms", StringComparison.Ordinal));
    var offv = LiveView.Compose(n7f, null, out _, out var offs);
    Check("data window offline: the file image, unchanged", offs == LiveSource.File && ReferenceEquals(offv, n7f));
    var notOn = new LiveTable { Online = false }; notOn.SetWord("N7", 0, 5);
    Check("a live table that is not online is never shown (Go Offline falls back to the file)", LiveView.Compose(n7f, notOn, out _, out var no2) == n7f && no2 == LiveSource.File);
    Check("Force window online: Forces Enabled/Installed from live S:1/5 and S:1/6", LiveView.ForcesText(lv) == "Forces Enabled (S:1/5) Yes, Forces Installed (S:1/6) No.");
    lv.ClearFiles();
    Check("Go Online / Go Offline clear the live table (no stale words from another PLC)", lv.GetWord("N7", 0) is null && lv.ReadCount("S2") == 0);
}

if (pv is not null && File.Exists(pv))
{
    Info(""); Info("## 9. Robustness: Rockwell demo PV_ML1200dh.SLC (load only)"); Info("");
    try
    {
        var p = SlcFormat.Load(pv);
        Info($"- INFO: loaded {p.Files.Count} files, {p.Files.Sum(f => f.Rungs.Count)} rungs, {p.Docs.RungComments.Count} embedded comments");
    }
    catch (FormatException ex) { Info($"- INFO: not loadable by this port (expected, instructions outside the table): {ex.Message}"); }
}

Info(""); Info("## 14. Ladder zoom (50-300%, keep-point scroll math)"); Info("");
{
    Check("zoom clamps 40% up to 50%", LadderZoom.Clamp(0.4) == 0.5 && LadderZoom.Percent(0.4) == 50);
    Check("zoom clamps 350% down to 300%", LadderZoom.Clamp(3.5) == 3.0 && LadderZoom.Percent(3.5) == 300);
    Check("zoom 100% and 150% and 200% stay as set",
        LadderZoom.Clamp(1) == 1 && LadderZoom.Percent(1) == 100
        && LadderZoom.Clamp(1.5) == 1.5 && LadderZoom.Percent(1.5) == 150
        && LadderZoom.Clamp(2) == 2 && LadderZoom.Percent(2) == 200);
    Check("Zoom In steps of 0.1 stay in range",
        LadderZoom.Add(1.0, 0.1) == 1.1 && LadderZoom.Add(2.95, 0.1) == 3.0 && LadderZoom.Add(0.5, -0.1) == 0.5);
    // Content point 200 at offset 50, zoom 1 -> 2: new offset 250 keeps the point 150 px from the left of the viewport.
    var (x, y) = LadderZoom.KeepPoint(50, 10, 200, 80, 1, 2);
    Check("keep-point scroll: zoom 100% to 200% around (200,80) holds the viewport pixel",
        x == 250 && y == 90);
    var (x2, y2) = LadderZoom.KeepPoint(250, 90, 400, 160, 2, 1);
    Check("keep-point scroll: zoom 200% back to 100% is the inverse", x2 == 50 && y2 == 10);
}

Info(""); Info("## 15. RSLogix 500 Comms menu and online-bar drop-downs (labels only)"); Info("");
{
    // Superseded by the owner RSLogix capture 2026-11-24 3:45 PM; exact order and text are checked in section 20h.
    Check("Comms menu: read-only items are System Comms..., Who Active Go Online, Go Offline, Upload..., Histogram (capture 3:45 PM)",
        RsLogixMenus.Comms.Where(i => !i.IsSeparator && !i.Write).Select(i => i.Name).SequenceEqual(new[] {
            "System Comms...", "Who Active Go Online", "Go Offline", "Upload...", "Histogram" }));
    Check("Download..., Mode (Program, Run, Test Single ..., Test Continuous), Clear Fault, Clear Processor Memory, EEPROM... are write-gated",
        RsLogixMenus.Flatten(RsLogixMenus.Comms).Where(i => i.Write).Select(i => i.Name).Distinct()
            .All(n => new[] { "Download...", "Mode", "Program", "Run", "Test Single ...", "Test Continuous",
                "Clear Fault", "Clear Processor Memory", "EEPROM...", "Store to EEPROM", "Load from EEPROM" }.Contains(n))
        && RsLogixMenus.Comms.First(i => i.Name == "Download...").Write
        && RsLogixMenus.Comms.First(i => i.Name == "Clear Fault").Write);
    Check("write item labels say they ask for confirmation and are write-logged (Logic 1.7.8: no editor login; no person's name as a role)",
        RsLogixMenus.Comms.First(i => i.Name == "Download...").Label.Contains(RsLogixMenus.WriteGate)
        && RsLogixMenus.WriteGate == "asks for confirmation and is recorded in the write log" && DataTableEdit.OnlineWriteGate == "asks for confirmation and is recorded in the write log"
        && PlcWriteSwitch.Gate == "requires Engineer login");
    {
        string srcRoot = VerifyPaths.FindSrcRoot();
        var personNameHashes = new HashSet<string> { "fb0f00141e6ce1aebe2c0236cac48142a91a92c37bae31bb01e2a064c2dda69b", "4991c47202960c5755d6886af261b0d8f6ccc929551d867a6f557a9353d4f1c5", "47612b3175fece07f6c3e91992412c5b16ca88a9068cb72fecbcf653eb5ffcd7", "0a99b793f44bcc55fc977083c87520a1f1379ec0928dc4b24e21604ba27b5e46", "780c6faf706432f560758546bd25cb371a01c98ef8a5da609e478f1c1338c092", "cb6af909d62da685d06f86f9943884743430e2d9a1db4e7a1c76aa1d5da49635", "0eada4db74da7b4c343b540b8e342dd969545cce2612489cdfa8057f7631f1c5", "49dc32d144254d01d855278512b3136d081d8b3e48635d1d2da759d7257432b2" }; // SHA-256 of lower-case first or last names, so this file does not publish them
        var hits = new List<string>();
        foreach (var dir in new[] { "Studio500.Desktop", "Studio500.Ladder", "Studio500.Core", "Studio500.Config", "Studio500.Launcher", "Studio500.Server", "Studio500.Sim" })
        {
            var d = Path.Combine(srcRoot, dir);
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains("/bin/") && !f.Contains("/obj/")))
            {
                int ln = 0;
                foreach (var line in File.ReadLines(f))
                {
                    ln++;
                    // No person's name anywhere in the app sources (strings, tooltips, dialogs or comments).
                    foreach (System.Text.RegularExpressions.Match wm in System.Text.RegularExpressions.Regex.Matches(line, "[A-Za-z]+"))
                        if (personNameHashes.Contains(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(wm.Value.ToLowerInvariant()))).ToLowerInvariant()))
                        { hits.Add(Path.GetFileName(f) + ":" + ln); break; }
                }
            }
        }
        Check("no UI string, tooltip, dialog or comment in the app sources names a person", hits.Count == 0, string.Join(", ", hits.Take(8)));
    }
    Check("mode drop-down has Go Online, Go Offline, Upload, Download, Program, Run, Test modes, and Goto Error",
        RsLogixMenus.ModeDrop.Select(i => i.Name).SequenceEqual(new[] {
            "Go Online", "Go Offline", "Upload", "Download", "Program", "Run",
            "Test Continuous", "Test Single Scan", "Test Single", "Goto Error" }));
    Check("forces drop-down is Enable Forces, Disable Forces, and Remove All Forces, all write-gated",
        RsLogixMenus.ForcesDrop.Select(i => i.Name).SequenceEqual(new[] { "Enable Forces", "Disable Forces", "Remove All Forces" })
        && RsLogixMenus.ForcesDrop.All(i => i.Write));
}


Info(""); Info("## 16. Bench write policy, 0xA9/0xAB frames, write-only log (no PLC contact)"); Info("");
{
    var eng = new[] { UserStore.EngineerRole };
    var op = new[] { UserStore.OperatorRole };
    // Writable set: T and C .PRE only. The older loopback B10/B11 and bench-lifted-list checks are replaced.
    Check("loopback Operator may write T4:0.PRE (writable set)",
        PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, op, "T4:0.PRE", out _));
    Check("loopback allows internal B-file bits (B3:19/2) for emulator Toggle Bit, and still blocks I/O/S/N7/F and B words",
        PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, op, "B3:19/2", out _)
        && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, op, "N7:0", out var p1)
        && p1.Contains("writable set", StringComparison.OrdinalIgnoreCase)
        && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, op, "B3:19", out _)
        && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, op, "I:0/0", out _)
        && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, op, "O:0/0", out _)
        && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, op, "S:1/5", out _));
    {
        var prevAccess = PlcAccessSettings.PathOverride;
        var tmpAccess = Path.Combine(Path.GetTempPath(), "s5-verify-allow-" + Environment.ProcessId + ".json");
        try
        {
            File.WriteAllText(tmpAccess, """{"allowedWriteIps":["192.0.2.250"]}""");
            PlcAccessSettings.PathOverride = tmpAccess;
            Check("bench IP no longer allows N7, S or B11:0/1 data writes (writable set), but allows C5:0.PRE",
                !PlcWriteSwitch.CanSend("192.0.2.250", PlcWriteKind.DataWrite, op, "N7:0", out _)
                && !PlcWriteSwitch.CanSend("192.0.2.250", PlcWriteKind.DataWrite, op, "S:1/5", out _)
                && !PlcWriteSwitch.CanSend("192.0.2.250", PlcWriteKind.DataWrite, op, "B11:0/1", out _)
                && PlcWriteSwitch.CanSend("192.0.2.250", PlcWriteKind.DataWrite, op, "C5:0.PRE", out _));
        }
        finally { PlcAccessSettings.PathOverride = prevAccess; try { File.Delete(tmpAccess); } catch { } }
    }
    Check("a non-bench, non-loopback IP is refused",
        !PlcWriteSwitch.CanSend("192.0.2.10", PlcWriteKind.DataWrite, op, "T4:0.PRE", out _));
    Check("0.0.0.0 is refused",
        !PlcWriteSwitch.CanSend("0.0.0.0", PlcWriteKind.ModeChange, eng, null, out var z) && z.Contains("0.0.0.0"));
    Check("not logged in is monitor only",
        !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.DataWrite, Array.Empty<string>(), "T4:0.PRE", out _));
    Check("Operator cannot change mode or online-edit; Engineer can",
        !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.ModeChange, op, null, out _)
        && !PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.OnlineEdit, op, null, out _)
        && PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.ModeChange, eng, null, out _)
        && PlcWriteSwitch.CanSend("127.0.0.1", PlcWriteKind.OnlineEdit, eng, null, out _));
    var open = PcccCommands.OnlineEditA9(0x0100, OnlineEditDryRun.BurstOpenData);
    Check("0xA9 is 2-address-field: FNC A9, size 6, file 0, type 0x65, elem 0, then 01 01 01 00 11 00",
        open[4] == 0xA9 && open[5] == 6 && open[6] == 0 && open[7] == 0x65 && open[8] == 0
        && open[9] == 0x01 && open[10] == 0x01 && open[11] == 0x01 && open[12] == 0x00 && open[13] == 0x11 && open[14] == 0x00);
    var (mask, val) = PcccCommands.BitMasks(0, true);
    var ab = PcccCommands.MaskedBitWrite(1, 11, 0x85, 0, 0, mask, val);
    Check("0xAB masked bit write is FNC AB, size 2, then mask/value for bit 0 = 1",
        ab[4] == 0xAB && ab[5] == 2 && mask == 1 && val == 1);
    var mode = PcccCommands.ModeChange(2, PcccCommands.OperandRun);
    Check("0x80 Run is CMD 0x0F FNC 0x80 operand 0x06",
        mode[0] == 0x0F && mode[4] == 0x80 && mode[5] == 0x06);
    var dir = Path.Combine(outDir, "write-log-test");
    Directory.CreateDirectory(dir);
    WriteCommandLog.Configure(dir, true, 1000, 3);
    WriteCommandLog.Write("127.0.0.1", "mode", "unit test", mode, "4f00", sent: true);
    var log = Path.Combine(dir, WriteCommandLog.FileName);
    Check("write log records a command line and not a read",
        File.Exists(log) && File.ReadAllText(log).Contains("SENT mode", StringComparison.Ordinal)
        && !File.ReadAllText(log).Contains("0xA2", StringComparison.Ordinal));
    WriteCommandLog.SetEnabled(false);
    var before = File.ReadAllText(log);
    WriteCommandLog.Write("127.0.0.1", "mode", "should not appear", mode, null, sent: true);
    Check("write log can be turned off", File.ReadAllText(log) == before);
    WriteCommandLog.SetEnabled(true);
}


Info(""); Info("## 17. PLC connection store (offline, no PLC contact)"); Info("");
{
    var seed = PlcConnectionStore.Seed();
    Check("seed has an example PLC at placeholder 192.0.2.10 and Emulator at 127.0.0.1 only; emulator is selected",
        seed.Drivers.SelectMany(d => d.Stations).Count() == 2
        && PlcConnectionStore.FindStation(seed, "bench-ml1100") is { Ip: "192.0.2.10", ProcessorType: "ML1100" }
        && PlcConnectionStore.FindStation(seed, "emulator-127") is { Ip: "127.0.0.1" }
        && seed.SelectedId == PlcConnectionStore.SeedEmulatorId);
    Check("aliases bench/plc and emulator/emu resolve to the seeded stations",
        PlcConnectionStore.FindStation(seed, "bench")?.Id == PlcConnectionStore.SeedBenchId
        && PlcConnectionStore.FindStation(seed, "plc")?.Id == PlcConnectionStore.SeedBenchId
        && PlcConnectionStore.FindStation(seed, "emulator")?.Id == PlcConnectionStore.SeedEmulatorId
        && PlcConnectionStore.FindStation(seed, "emu")?.Id == PlcConnectionStore.SeedEmulatorId);
    Check("ValidateIp accepts a specific host and loopback, refuses 0.0.0.0, broadcast, multicast, and invented names",
        PlcConnectionStore.ValidateIp("192.0.2.250") is null
        && PlcConnectionStore.ValidateIp("127.0.0.1") is null
        && PlcConnectionStore.ValidateIp("0.0.0.0") is string z && z.Contains("0.0.0.0")
        && PlcConnectionStore.ValidateIp("255.255.255.255") is not null
        && PlcConnectionStore.ValidateIp("224.0.0.1") is not null
        && PlcConnectionStore.ValidateIp("BenchPLC") is string nameErr && nameErr.Contains("invented", StringComparison.OrdinalIgnoreCase));
    var other = new PlcStation { Name = "Line 2", Ip = "192.0.2.10", Port = 44818, ProcessorType = "ML1100" };
    Check("new stations default to the read-only write-policy text; only 192.0.2.250 is the bench write target",
        !PlcConnectionStore.IsBenchWriteTarget(other)
        && PlcConnectionStore.WritePolicyText(other).StartsWith("Read-only", StringComparison.Ordinal)
        && !PlcConnectionStore.IsBenchWriteTarget(PlcConnectionStore.FindStation(seed, "bench")!)
        && PlcConnectionStore.WritePolicyText(PlcConnectionStore.FindStation(seed, "emulator")!).Contains("Loopback", StringComparison.Ordinal));
    Check("ValidateStation requires a name and a valid IP, and does not invent a processor type",
        PlcConnectionStore.ValidateStation(new PlcStation { Name = "", Ip = "10.0.0.1" }) is not null
        && PlcConnectionStore.ValidateStation(new PlcStation { Name = "X", Ip = "not-an-ip" }) is not null
        && PlcConnectionStore.ValidateStation(new PlcStation { Name = "X", Ip = "10.0.0.1", ProcessorType = "ControlLogix" }) is string pt
        && pt.Contains("invent", StringComparison.OrdinalIgnoreCase));
    var dir = Path.Combine(outDir, "connections-test");
    Directory.CreateDirectory(dir);
    var path = Path.Combine(dir, "plc-connections.json");
    var loaded = PlcConnectionStore.LoadOrSeed(path);
    Check("LoadOrSeed writes a local JSON seed and reloads the same two stations",
        File.Exists(path)
        && loaded.SelectedId == PlcConnectionStore.SeedEmulatorId
        && PlcConnectionStore.FindStation(loaded, "bench") is not null
        && PlcConnectionStore.FindStation(loaded, "emulator") is not null);
    PlcConnectionStore.Select(loaded, "bench");
    PlcConnectionStore.Save(loaded, path);
    var again = PlcConnectionStore.LoadOrSeed(path);
    Check("selected target is remembered in the local JSON",
        again.SelectedId == PlcConnectionStore.SeedBenchId);

    // Launch Studio500.Server the way run-server.sh does: --connections <file> --offline.
    // --validate is added so the process exits after loading the config (no listen, no PLC).
    // The bug was that the connections file was treated as a project config.
    var launchDir = Path.Combine(outDir, "server-connections-args");
    Directory.CreateDirectory(launchDir);
    var connPath = Path.Combine(launchDir, "plc-connections.json");
    var setupPath = Path.Combine(launchDir, "setup.json");
    File.WriteAllText(setupPath,
        "{\n  \"projectName\": \"ArgParseCheck\",\n  \"server\": {\n    \"endpointUrl\": \"opc.tcp://127.0.0.1:14841/Studio500\",\n    \"listenAddress\": \"127.0.0.1\",\n    \"usersFile\": \"users.json\",\n    \"auditLogDirectory\": \"logs\"\n  },\n  \"machines\": []\n}\n");
    var list = PlcConnectionStore.LoadOrSeed(connPath);
    var emu = PlcConnectionStore.FindStation(list, PlcConnectionStore.SeedEmulatorId);
    if (emu is not null) emu.TagMapFile = "setup.json";
    PlcConnectionStore.Select(list, PlcConnectionStore.SeedEmulatorId);
    PlcConnectionStore.Save(list, connPath);
    var here = AppContext.BaseDirectory;
    var tfm = new DirectoryInfo(here.TrimEnd(Path.DirectorySeparatorChar)).Name;
    var configName = new DirectoryInfo(Path.GetFullPath(Path.Combine(here, ".."))).Name;
    var serverDll = Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "Studio500.Server", "bin", configName, tfm, "Studio500.Server.dll"));
    if (!File.Exists(serverDll))
        serverDll = Path.Combine(here, "Studio500.Server.dll");
    var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
    var dotnet = !string.IsNullOrEmpty(root) ? Path.Combine(root, "dotnet") : "dotnet";
    string launchOut = "", launchErr = "";
    int launchExit = -1;
    bool launched = false;
    if (File.Exists(serverDll))
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = dotnet,
            WorkingDirectory = launchDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(serverDll);
        psi.ArgumentList.Add("--connections");
        psi.ArgumentList.Add(connPath);
        psi.ArgumentList.Add("--offline");
        psi.ArgumentList.Add("--validate");
        using var proc = System.Diagnostics.Process.Start(psi);
        if (proc is not null)
        {
            var so = proc.StandardOutput.ReadToEndAsync();
            var se = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(20000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
            }
            launchOut = so.GetAwaiter().GetResult();
            launchErr = se.GetAwaiter().GetResult();
            launchExit = proc.HasExited ? proc.ExitCode : -1;
            launched = true;
        }
    }
    var combined = launchOut + "\n" + launchErr;
    Check("run-server.sh style --connections plc-connections.json --offline does not treat the connections file as a project config",
        launched
        && launchExit == 0
        && combined.Contains("Config OK", StringComparison.Ordinal)
        && !combined.Contains("projectName is required", StringComparison.Ordinal),
        launched ? ("exit " + launchExit + ": " + combined.Trim()) : ("server dll missing: " + serverDll));
}


Info(""); Info("## 18. Indirect and indexed addresses (offline, no PLC contact)"); Info("");
{
    Operand P(string s) => SlcFormat.ParseOperand(s);
    string Rt(string s) { var t = P(s).Text(); return t; }
    Check("N7:[N10:0] round-trips and marks the element pointer",
        Rt("N7:[N10:0]") == "N7:[N10:0]" && P("N7:[N10:0]").ElementPtr!.Text() == "N10:0" && P("N7:[N10:0]").IsIndirect);
    Check("N[N10:1]:5 round-trips as a file pointer",
        Rt("N[N10:1]:5") == "N[N10:1]:5" && P("N[N10:1]:5").FilePtr!.Text() == "N10:1" && P("N[N10:1]:5").Element == 5);
    Check("B3/[N10:2] is the bit-only form (1763-RM001D p.86)",
        Rt("B3/[N10:2]") == "B3/[N10:2]" && P("B3/[N10:2]").BitOnly && P("B3/[N10:2]").BitPtr!.Text() == "N10:2");
    Check("B3:[N7:1]/[N7:12] combines element and bit pointers (RSLogix help 199357)",
        Rt("B3:[N7:1]/[N7:12]") == "B3:[N7:1]/[N7:12]"
        && P("B3:[N7:1]/[N7:12]").ElementPtr!.Text() == "N7:1"
        && P("B3:[N7:1]/[N7:12]").BitPtr!.Text() == "N7:12");
    Check("N[N10:0]:[N25:0] is file and element indirection (1763-RM001D p.86)",
        Rt("N[N10:0]:[N25:0]") == "N[N10:0]:[N25:0]");
    Check("I1:[N7:0].0 is input slot indirection (1763-RM001D p.86)",
        Rt("I1:[N7:0].0") == "I1:[N7:0].0" && P("I1:[N7:0].0").ElementPtr!.Text() == "N7:0" && P("I1:[N7:0].0").Word == 0);
    Check("#N7:2 keeps the indexed prefix (S:24, RSLogix help 199356)",
        Rt("#N7:2") == "#N7:2" && P("#N7:2").HashPrefix && !P("#N7:2").IsIndirect && P("#N7:2").Element == 2);
    Check("#N[N50:100]:10 is indexed file-indirect",
        Rt("#N[N50:100]:10") == "#N[N50:100]:10" && P("#N[N50:100]:10").HashPrefix && P("#N[N50:100]:10").FilePtr!.Text() == "N50:100");
    Check("B3/[C5:0.ACC] accepts a sub-element pointer (RSLogix Address Display example)",
        Rt("B3/[C5:0.ACC]") == "B3/[C5:0.ACC]" && P("B3/[C5:0.ACC]").BitPtr!.Text() == "C5:0.ACC");
    Check("direct addresses are unchanged (B3:0/0, T4:0.ACC, T4:0/DN, N7:0)",
        Rt("b3:0/0") == "B3:0/0" && Rt("t4:0.acc") == "T4:0.ACC" && Rt("t4:0/dn") == "T4:0/DN" && Rt("n7:0") == "N7:0");

    DataFile F(char t, int n, params int[] w) => new(t, n, w);
    var data = new Dictionary<string, DataFile>(StringComparer.Ordinal)
    {
        ["N7"] = F('N', 7, new int[20]),
        ["N10"] = F('N', 10, 15, 7, 5),
        ["N25"] = F('N', 25, 0),
        ["N50"] = F('N', 50, new int[101]),
        ["B3"] = F('B', 3, new int[8]),
        ["B25"] = F('B', 25, 5),
        ["C5"] = F('C', 5, 0, 0, 55),
        ["S2"] = F('S', 2, new int[32]),
        ["I1"] = F('I', 1, 0, 0),
    };
    data["N50"].Words[100] = 11;
    data["S2"].Words[24] = 3;
    var prog = new LadderProgram("IND", "Bul.1763     MicroLogix 1100 Series B",
        new[] { new ProgramFile(2, "MAIN", new List<Rung>()) }, data);

    var r1 = AddressDisplay.Resolve(P("N7:[N10:0]"), prog);
    Check("N7:[N10:0] with N10:0=15 resolves to N7:15 (1763-RM001D p.84)",
        r1.Ok && r1.Target is not null && r1.Target.Text() == "N7:15"
        && r1.Pointers.Any(x => x.Pointer == "N10:0" && x.Value == "15"));
    var r2 = AddressDisplay.Resolve(P("N[N10:1]:5"), prog);
    Check("N[N10:1]:5 with N10:1=7 resolves to N7:5",
        r2.Ok && r2.Target!.Text() == "N7:5");
    var r3 = AddressDisplay.Resolve(P("B3/[B25:0]"), prog);
    Check("B3/[B25:0] with B25:0=5 resolves to B3:0/5 (bit-only form)",
        r3.Ok && r3.Target!.Text() == "B3:0/5");
    var r4 = AddressDisplay.Resolve(P("#N7:2"), prog);
    Check("#N7:2 with S:24=3 resolves to N7:5",
        r4.Ok && r4.Target!.Text() == "N7:5" && r4.Pointers.Any(x => x.Pointer == "S:24" && x.Value == "3"));
    data["N10"].Words[0] = 400;
    var rBad = AddressDisplay.Resolve(P("N7:[N10:0]"), prog);
    Check("online-style out-of-range is flagged when N10:0 is beyond N7 (1763-RM001D p.84 tip)",
        !rBad.Ok && rBad.Error is not null && rBad.Error.Contains("beyond", StringComparison.OrdinalIgnoreCase)
        && rBad.Target is not null && rBad.Target.Element == 400);
    data["N10"].Words[0] = 15;
    var sBan = ProgramVerifier.CheckOperand(prog, 2, InstructionTable.Get("MOV"), OperandRole.Dest, P("S:[N10:0]"), slcNoIo: false);
    Check("S:[N10:0] is refused: 1763-RM001D p.84 cannot use indirect addressing with S files",
        sBan.Any(x => x.Item1 == Severity.Error && x.Item2.Contains("S", StringComparison.Ordinal) && x.Item2.Contains("indirect", StringComparison.OrdinalIgnoreCase)));

    var prev = AddressDisplay.Mode;
    try
    {
        AddressDisplay.Mode = IndirectDisplayMode.AsWritten;
        Check("As written keeps N7:[N10:0]", AddressDisplay.Format(P("N7:[N10:0]"), prog) == "N7:[N10:0]");
        AddressDisplay.Mode = IndirectDisplayMode.DisplayValueForIndirectAddress;
        Check("Display Value for Indirect Address shows N7:[15] (RSLogix help 224320)",
            AddressDisplay.Format(P("N7:[N10:0]"), prog) == "N7:[15]");
        AddressDisplay.Mode = IndirectDisplayMode.ResolvedAddress;
        Check("Resolved address shows N7:15", AddressDisplay.Format(P("N7:[N10:0]"), prog) == "N7:15");
        data["N7"].Words[15] = 42;
        AddressDisplay.Mode = IndirectDisplayMode.ResolvedValue;
        Check("Resolved value shows the value at N7:15", AddressDisplay.Format(P("N7:[N10:0]"), prog) == "42");
        var tip = AddressDisplay.Tip(P("N7:[N10:0]"), prog);
        Check("tooltip lists the pointer, its value, the resolved address, and the live value",
            tip.Contains("N7:[N10:0]", StringComparison.Ordinal) && tip.Contains("N10:0 = 15", StringComparison.Ordinal)
            && tip.Contains("N7:15", StringComparison.Ordinal) && tip.Contains("42", StringComparison.Ordinal));
    }
    finally { AddressDisplay.Mode = prev; }

    var refused = "";
    try
    {
        var dummyMap = new AddressMap(Array.Empty<DirectoryEntry>());
        BinaryCodec.EncodeElements(new[] { new Instruction("MOV", new[] { P("N7:[N10:0]"), P("N7:0") }) }, dummyMap);
    }
    catch (Exception ex) { refused = ex.Message; }
    Check("binary export refuses an indirect address (no observed encoding, not invented)",
        refused.Length > 0 && refused.Contains("indirect", StringComparison.OrdinalIgnoreCase));
}

if (Args("--emu-writes").Count > 0 || Environment.GetCommandLineArgs().Contains("--emu-writes"))
{
    Info(""); Info("## 16b. Emulator dry-run of each send path (127.0.0.1 only, never the bench)"); Info("");
    EmuWriteCheck.Run((l, c) => Check(l, c), Info);
}


Info(""); Info("## 17. Download plan, shared users, upload folder, S2 defaults, Channel Configuration"); Info("");
{
    // Fixture folders come from the command line (run-verify.sh passes --capture-i, --capture-i-base and --dl-base);
    // the box paths are only a fallback, so the laptop does not fail on /workspace paths (11/24).
    string boxFixtures = VerifyPaths.Bench + "/PcccDownload/Fixtures";
    var imageDir = Path.GetFullPath(capI is not null && Directory.Exists(capI) ? capI : Path.Combine(boxFixtures, "capture-i-image"));
    // capture-i-requests.txt sits next to the capture-i image folder (box: PcccDownload/Fixtures; laptop: Studio500/verify-extra).
    var reqFile = Path.Combine(Path.GetDirectoryName(imageDir.TrimEnd('/', '\\')) ?? ".", "capture-i-requests.txt");
    if (!File.Exists(reqFile)) reqFile = Path.Combine(boxFixtures, "capture-i-requests.txt");
    Info($"Fixtures: capture-i image {imageDir}; requests {reqFile}");
    if (Directory.Exists(imageDir) && File.Exists(reqFile))
    {
        var files = DownloadPlan.LoadFolderInDirectoryOrder(imageDir);
        var plan = DownloadPlan.Build(files);
        var got = plan.Select(s => DownloadPlan.RequestKey(s.Request)).ToList();
        var want = File.ReadAllLines(reqFile).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        int n = Math.Min(got.Count, want.Count);
        int first = -1;
        for (int i = 0; i < n; i++) if (got[i] != want[i]) { first = i; break; }
        Check("DownloadPlan.Build matches capture-i-requests.txt (TNS-zeroed, " + want.Count + " requests)",
            first < 0 && got.Count == want.Count,
            first >= 0 ? $"(first diff at {first}: got {got[first]} want {want[first]}; counts {got.Count}/{want.Count})"
                       : $"(token {DownloadPlan.Token(plan)}, {got.Count} requests)");
        var t49 = DownloadPlan.Find(files, 1, 0x49);
        var capCh = ChannelConfigImage.TryFromUploadFolder(imageDir, "ML1100");
        bool capIpOk = capCh is not null && capCh.ImageIpv4Decoded
            && PlcAccessSettings.TryParseIpv4(capCh.Channel1.IpAddress, out var capOct)
            && capOct[3] == 250
            && t49 is not null && DownloadPlan.Channel1ContainsIp(t49.Value.Bytes, capOct[0], capOct[1], capOct[2], capOct[3]);
        Check("capture-i type 0x49 contains Channel 1 IP (.250, word-swapped)", capIpOk, capCh?.Channel1.IpAddress ?? "");
        Check("Channel1ContainsIp is false for a different address",
            t49 is not null && !DownloadPlan.Channel1ContainsIp(t49.Value.Bytes, 192, 0, 2, 1));
    }
    else
        Check("capture-i fixtures are present for DownloadPlan", false, imageDir + " / " + reqFile);

    var notUpload = LadderApi.NotUploadFolderMessage("/tmp");
    Check("IsUploadFolder is false for a non-upload path and the message is clear",
        !LadderApi.IsUploadFolder("/tmp") && !LadderApi.IsUploadFolder(null)
        && notUpload.Contains("upload", StringComparison.OrdinalIgnoreCase)
        && notUpload.Contains("file00_type02", StringComparison.OrdinalIgnoreCase));
    if (Directory.Exists(imageDir))
        Check("IsUploadFolder is true for capture-i-image", LadderApi.IsUploadFolder(imageDir));

    var blank = BlankProgram.Create("ML1100", "NewDemo");
    Check("New Project ML1100 has documented S2 defaults labeled default (offline)",
        blank.S2IsOfflineDefault && blank.Data.TryGetValue("S2", out var s2off) && s2off.Words.Count == StatusFile.WordCount);
    var tabs = StatusFile.Decode(blank.Data["S2"], blank.S2IsOfflineDefault);
    var mainVals = string.Join(" | ", tabs.SelectMany(t => t.Items.Select(r => r.Value)));
    Check("offline S2 values are labeled default (offline) and S:1 is not decoded as Remote Download In Progress",
        mainVals.Contains("default (offline)", StringComparison.Ordinal)
        && !mainVals.Contains("Remote Download In Progress", StringComparison.Ordinal));
    var cfg = ChannelConfig.OfflineDefaults("ML1100");
    Check("Channel 1 Ethernet defaults match 1763-UM001G Table 48 (BOOTP enabled, DHCP off, IP undefined)",
        cfg.Channel1.BootpEnable && !cfg.Channel1.DhcpEnable && cfg.Channel1.IpAddress == "0.0.0.0"
        && cfg.Channel0.BaudRate.Contains("19.2") && cfg.Channel0.SourceId == 1 && cfg.Channel0.ErrorDetection == "CRC");
    var cfg14 = ChannelConfig.OfflineDefaults("ML1400");
    Check("Channel 1 SNMP default is off on ML1100 and on for ML1400, per the user manuals",
        !cfg.Channel1.SnmpServerEnable && cfg14.Channel1.SnmpServerEnable && cfg14.Channel1.NumberOfPages == 1);
    Check("project defaults are labeled as defaults and do not claim a processor IP",
        cfg.Source == ChannelConfigSource.ProjectDefaults && !cfg.ImageIpv4Decoded
        && cfg.SourceHeader.Contains("project defaults", StringComparison.OrdinalIgnoreCase));
    // Upload folder with a type 0x49 file: --capture-i-base, then each --dl-base, then the box path, then the capture-i image.
    static bool Has49(string? d) => d is not null && Directory.Exists(d) && File.Exists(Path.Combine(d, "file01_type49_t49.bin"));
    var liveCh = new[] { capIBase }.Concat(dlBases).Append(VerifyPaths.Bench + "/PcccUpload/live/20261122-230839")
        .FirstOrDefault(Has49) ?? imageDir;
    Info($"Fixtures: type 0x49 upload folder {liveCh}");
    if (Directory.Exists(liveCh))
    {
        var fromFolder = ChannelConfigImage.TryFromUploadFolder(liveCh, "ML1100");
        Check("type 0x49 from an upload folder decodes Channel 1 IP (.250) and mask 255.255.255.0",
            fromFolder is not null && fromFolder.ImageIpv4Decoded
            && PlcAccessSettings.TryParseIpv4(fromFolder.Channel1.IpAddress, out var chOct) && chOct[3] == 250
            && fromFolder.Channel1.SubnetMask == "255.255.255.0"
            && fromFolder.Source == ChannelConfigSource.LastUpload
            && fromFolder.SourceHeader.Contains("last upload", StringComparison.OrdinalIgnoreCase),
            fromFolder?.Channel1.IpAddress ?? "");
        if (LadderApi.IsUploadFolder(liveCh))
        {
            var loaded = LadderApi.LoadUpload(liveCh);
            Check("LoadUpload attaches ChannelConfig from the 0x49 image",
                loaded.ChannelConfig is { ImageIpv4Decoded: true } attached
                && PlcAccessSettings.TryParseIpv4(attached.Channel1.IpAddress, out var lOct) && lOct[3] == 250);
        }
    }
    else
        Check("an upload folder fixture with type 0x49 is present", false);
    Check("a new project does not invent a processor Channel 1 IP",
        blank.ChannelConfig is null || (!blank.ChannelConfig.ImageIpv4Decoded && blank.ChannelConfig.Channel1.IpAddress == "0.0.0.0"));
    Check("LoadSlc does not invent a processor Channel 1 IP",
        refp.ChannelConfig is null || !refp.ChannelConfig.ImageIpv4Decoded);
    // One Studio500.Server per port, and libplctag never rewritten in place (Mint crash 11/24 9:53 AM).
    {
        string rt = Path.Combine(Path.GetTempPath(), "studio500-verify-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rt);
        int lp = Studio500.Core.Config.ListenBind.FreeTcpPort();
        using (var first = Studio500.Core.Config.ServerInstanceLock.TryAcquire(System.Net.IPAddress.Loopback, lp, "/tmp/a.json", out var m1, rt))
        {
            var second = Studio500.Core.Config.ServerInstanceLock.TryAcquire(System.Net.IPAddress.Loopback, lp, "/tmp/a.json", out var m2, rt);
            Check("server single instance: a second lock on the same port is refused with 'already running' and the first pid",
                first is not null && second is null && m2 is not null && m2.Contains("already running") && m2.Contains($"pid {Environment.ProcessId}"), m2 ?? m1 ?? "");
        }
        var again = Studio500.Core.Config.ServerInstanceLock.TryAcquire(System.Net.IPAddress.Loopback, lp, "/tmp/a.json", out _, rt);
        Check("server single instance: the lock is free again once the first instance is gone", again is not null);
        again?.Dispose();
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); listener.Start();
        int busyPort = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var noLockButBusy = Studio500.Core.Config.ServerInstanceLock.TryAcquire(System.Net.IPAddress.Loopback, busyPort, "/tmp/b.json", out var m3, rt);
        Check("server single instance: a port already listening (an older server with no lock) is refused by the bind probe",
            noLockButBusy is null && m3 is not null && m3.Contains("already in use"), m3 ?? "");
        noLockButBusy?.Dispose(); listener.Stop();
        try { Directory.Delete(rt, true); } catch { }

        Check("libplctag: ForceExtractLibrary is off once Studio500.Core loads (no in-place rewrite of libplctag.so)",
            !libplctag.NativeImport.plctag.ForceExtractLibrary);
        string nd = Path.Combine(Path.GetTempPath(), "studio500-verify-native-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(nd);
        string r1 = PlctagNative.Prepare(nd), soPath = Path.Combine(nd, PlctagNative.LibraryFor()?.FileName ?? "libplctag.so");
        var t1 = File.Exists(soPath) ? File.GetLastWriteTimeUtc(soPath) : default;
        System.Threading.Thread.Sleep(20);
        string r2 = PlctagNative.Prepare(nd);
        Check("libplctag: Prepare installs the library once and leaves an identical file alone",
            r1 == "installed" && r2 == "present" && File.GetLastWriteTimeUtc(soPath) == t1, r1 + " / " + r2);
        File.WriteAllBytes(soPath, new byte[] { 1, 2, 3, 4 });
        byte[] seen;
        using (var old = new FileStream(soPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            string r3 = PlctagNative.Prepare(nd);
            seen = new byte[4]; old.ReadExactly(seen);
            if (OperatingSystem.IsWindows())
                // Windows refuses to rename over a file another handle holds open: Prepare must not throw, must leave the old file as it is and say so.
                Check("libplctag (Windows): a different file that is open elsewhere is left as is, not a crash; the open handle still sees the old bytes",
                    (r3.StartsWith("left as is", StringComparison.Ordinal) || r3 == "replaced (rename)") && seen.SequenceEqual(new byte[] { 1, 2, 3, 4 }), r3);
            else
            Check("libplctag: a different file is replaced by rename, so a process that has the old file open still sees it unchanged",
                r3 == "replaced (rename)" && seen.SequenceEqual(new byte[] { 1, 2, 3, 4 }) && new FileInfo(soPath).Length > 4, r3);
        }
        try { Directory.Delete(nd, true); } catch { }
    }

    // Server --set-user / --reset-password with no terminal (11/24: ReadKey threw InvalidOperationException on Mint).
    var pwLine = UserStore.ReadPassword("[verify] password prompt (redirected): ", true, new StringReader("abcdefgh\r\n"));
    Check("password prompt with stdin redirected reads one line instead of Console.ReadKey",
        Encoding.UTF8.GetString(pwLine) == "abcdefgh");
    string? pwErr = null;
    try { UserStore.ReadPassword("[verify] password prompt (empty stdin): ", true, new StringReader("")); }
    catch (PasswordInputException ex) { pwErr = ex.Message; }
    Check("password prompt with no terminal and empty stdin stops with a clear message (terminal, stdin or --password-env)",
        pwErr is not null && pwErr.Contains("terminal") && pwErr.Contains("--password-env"), pwErr ?? "(no exception)");
    var shortDir = Path.Combine(Path.GetTempPath(), "studio500-ch49-verify-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(shortDir);
    File.WriteAllBytes(Path.Combine(shortDir, "file01_type49_t49.bin"), new byte[10]);
    var shortCfg = ChannelConfigImage.TryFromUploadFolder(shortDir, "ML1100");
    Check("a short type 0x49 does not invent a Channel 1 IP",
        shortCfg is null || (!shortCfg.ImageIpv4Decoded && shortCfg.Channel1.IpAddress == "0.0.0.0"));
    try { Directory.Delete(shortDir, true); } catch { /* own temp */ }
    var swap = new byte[] { 0x00, 0xc0, 0xfa, 0x02 };
    Check("word-swapped IPv4 00 c0 fa 02 decodes as 192.0.2.250",
        ChannelConfigImage.TryReadWordSwappedIpv4(swap, 0, out var swapIp) && swapIp == "192.0.2.250");

    var prevUsers = Environment.GetEnvironmentVariable("STUDIO500_USERS_FILE");
    var prevLegacy = Environment.GetEnvironmentVariable("STUDIO500_USERS_FILE");
    var tmp = Path.Combine(Path.GetTempPath(), "studio500-users-verify-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tmp);
    var usersPath = Path.Combine(tmp, "users.json");
    try
    {
        Environment.SetEnvironmentVariable("STUDIO500_USERS_FILE", null);
        Environment.SetEnvironmentVariable("STUDIO500_USERS_FILE", usersPath);
        var resolved = UsersLocation.Resolve();
        Check("STUDIO500_USERS_FILE override is honored and is not under bin",
            resolved == Path.GetFullPath(usersPath) && !UsersLocation.IsUnderBin(resolved));
        Check("a path under bin/Release is rejected by IsUnderBin",
            UsersLocation.IsUnderBin(Path.Combine(tmp, "bin", "Release", "net10.0", "users.json")));
        var pass = System.Text.Encoding.UTF8.GetBytes("twelvechars1!");
        var code = UserStore.CreateFirstUser(usersPath, "first-engineer", pass);
        var file = UserStore.Load(usersPath);
        Check("first user is Engineer and a recovery code is issued once",
            file.Users.Count == 1 && file.Users[0].Roles.Contains(UserStore.EngineerRole)
            && UserStore.IsRecoveryCodeFormat(code) && !string.IsNullOrWhiteSpace(file.Users[0].RecoveryHash));
        var roles = UserStore.Authenticate(usersPath, "first-engineer", pass);
        Check("first user authenticates", roles is not null && roles.Contains(UserStore.EngineerRole));
        var newPass = System.Text.Encoding.UTF8.GetBytes("twelvechars2!");
        var rotated = UserStore.ResetWithRecovery(usersPath, "first-engineer", code, newPass, out var recErr);
        Check("Forgot password rotates the recovery code",
            recErr is null && rotated is not null && rotated != code && UserStore.Authenticate(usersPath, "first-engineer", newPass) is not null);
        var again = UserStore.ResetWithRecovery(usersPath, "first-engineer", code, System.Text.Encoding.UTF8.GetBytes("twelvechars3!"), out var reusedErr);
        Check("the old recovery code cannot be reused", again is null && reusedErr is not null);
        var cli = UserStore.ResetPasswordLocal(usersPath, "first-engineer", System.Text.Encoding.UTF8.GetBytes("twelvechars4!"));
        Check("CLI reset issues a new recovery code", UserStore.IsRecoveryCodeFormat(cli) && cli != rotated);
        var auditPath = Path.Combine(tmp, "user-audit.log");
        var audit = File.Exists(auditPath) ? File.ReadAllText(auditPath) : "";
        Check("user-audit.log records create and reset and contains no password or recovery code",
            audit.Contains("created-first-user", StringComparison.Ordinal)
            && audit.Contains("reset-password-recovery", StringComparison.Ordinal)
            && audit.Contains("reset-password-cli", StringComparison.Ordinal)
            && !audit.Contains("twelvechars", StringComparison.Ordinal)
            && !UserAccountLog.LooksSecret(audit)
            && !audit.Contains(code, StringComparison.Ordinal) && !audit.Contains(cli, StringComparison.Ordinal));
        try { UserStore.CreateFirstUser(usersPath, "other", pass); Check("Create first user fails when a user already exists", false); }
        catch (InvalidOperationException) { Check("Create first user fails when a user already exists", true); }

        var pwPath = Path.Combine(tmp, "pwlen-users.json");
        try
        {
            UserStore.CreateFirstUser(pwPath, "len-test", System.Text.Encoding.UTF8.GetBytes("seven!!"));
            Check("a 7-character password is rejected", false);
        }
        catch (ArgumentException ex)
        {
            Check("a 7-character password is rejected",
                ex.Message.Contains("8", StringComparison.Ordinal) && !File.Exists(pwPath));
        }
        var code8 = UserStore.CreateFirstUser(pwPath, "len-test", System.Text.Encoding.UTF8.GetBytes("eight!!!"));
        Check("an 8-character password is accepted",
            UserStore.IsRecoveryCodeFormat(code8)
            && UserStore.Authenticate(pwPath, "len-test", System.Text.Encoding.UTF8.GetBytes("eight!!!")) is not null);
    }
    finally
    {
        Environment.SetEnvironmentVariable("STUDIO500_USERS_FILE", prevUsers);
        Environment.SetEnvironmentVariable("STUDIO500_USERS_FILE", prevLegacy);
    }

    string? FindBeside(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            var a = Path.Combine(dir.FullName, "Studio500.Launcher", "bin", "Release", "net10.0", name);
            if (File.Exists(a)) return a;
            var b = Path.Combine(dir.FullName, "src", "Studio500.Launcher", "bin", "Release", "net10.0", name);
            if (File.Exists(b)) return b;
        }
        return null;
    }
    var launchDll = FindBeside("Studio500.Launcher.dll");
    if (launchDll is not null && File.Exists(launchDll))
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = "\"" + launchDll + "\" --resolve",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = System.Diagnostics.Process.Start(psi);
        string output = proc is null ? "" : proc.StandardOutput.ReadToEnd() + proc.StandardError.ReadToEnd();
        proc?.WaitForExit(15000);
        int codeExit = proc?.ExitCode ?? -1;
        // No Studio 500 Emulator app on this machine (the box has none): the launcher honestly prints an empty emulator= and exits non-zero. That is an environment gap, not a launcher defect, so it is a SKIP, never a pass.
        bool emulatorAppMissing = output.Split('\n').Any(l => l.Trim() == "emulator=");
        if (emulatorAppMissing)
            Info("- SKIP: launcher --resolve emulator= (no Studio 500 Emulator app on this machine; run this check where the emulator is installed) " + output.Replace("\n", " | "));
        else
        Check("launcher --resolve prints desktop=, server= and emulator= and exits 0 when all exist",
            codeExit == 0
            && output.Contains("desktop=", StringComparison.Ordinal)
            && output.Contains("server=", StringComparison.Ordinal)
            && output.Contains("emulator=", StringComparison.Ordinal)
            && output.Split('\n').Any(l => l.StartsWith("desktop=") && l.Length > "desktop=".Length && File.Exists(l.Trim()["desktop=".Length..]))
            && output.Split('\n').Any(l => l.StartsWith("server=") && l.Length > "server=".Length && File.Exists(l.Trim()["server=".Length..]))
            && output.Split('\n').Any(l => l.StartsWith("emulator=") && l.Length > "emulator=".Length && File.Exists(l.Trim()["emulator=".Length..])),
            output.Replace("\n", " | "));
    }
    else
        Info("- SKIP: launcher --resolve (Studio500.Launcher Release dll not built yet; checked after the launcher build)");
}



Info(""); Info("## 18. Palette drop onto a rung in Edit mode (PlaceAt, undo)"); Info("");
{
    var p0 = BlankProgram.Create("ML1100", "DropTest");
    var doc = new LadderDocument(p0);
    var sess = RungEditSession.Start(doc, 2, 0);
    Check("New Project LAD 2 rung 0 starts empty and is in a RungEditSession", sess.Rung.Elements.Count == 0 && !sess.Dirty);
    var xic = new Ins("XIC", new[] { SlcFormat.ParseOperand("B3:0/0") });
    var ote = new Ins("OTE", new[] { SlcFormat.ParseOperand("B3:0/1") });
    sess.Change("Drop XIC", (_, r) => LadderDocument.PlaceAt(r, r.Elements, 0, xic));
    Check("palette drop of XIC at gap 0 on the edit rung", sess.Rung.Elements.Count == 1 && sess.Rung.Elements[0] is Ins xi && xi.Mnemonic == "XIC" && sess.Dirty && sess.UndoLabel == "Drop XIC");
    sess.Change("Drop OTE", (_, r) => LadderDocument.PlaceAt(r, r.Elements, 1, ote));
    Check("palette drop of OTE at the next gap", Canon.RungMnemonic(sess.Rung, sess.Work) == "SOR XIC B3:0/0 OTE B3:0/1 EOR", Canon.RungMnemonic(sess.Rung, sess.Work));
    string? secondOut = null;
    try { sess.Change("Drop OTE 2", (_, r) => LadderDocument.PlaceAt(r, r.Elements, 2, new Ins("OTE", new[] { SlcFormat.ParseOperand("B3:0/2") }))); }
    catch (InvalidOperationException ex) { secondOut = ex.Message; }
    Check("palette drop refuses a second output and Change rolls the rung back",
        secondOut is not null && secondOut.Contains("output", StringComparison.OrdinalIgnoreCase)
        && Canon.RungMnemonic(sess.Rung, sess.Work) == "SOR XIC B3:0/0 OTE B3:0/1 EOR"
        && sess.UndoLabel == "Drop OTE", $"({secondOut})");
    sess.Undo();
    Check("undo removes the dropped OTE", sess.Rung.Elements.Count == 1 && sess.Rung.Elements[0] is Ins a && a.Mnemonic == "XIC" && sess.UndoLabel == "Drop XIC");
    sess.Undo();
    Check("second undo restores the empty rung (drop is undone)", sess.Rung.Elements.Count == 0 && !sess.Dirty);
    sess.Redo(); sess.Redo();
    Check("redo twice restores XIC then OTE", Canon.RungMnemonic(sess.Rung, sess.Work) == "SOR XIC B3:0/0 OTE B3:0/1 EOR");
    sess.Accept();
    Check("Accept commits the dropped rung as one document undo step",
        Canon.RungMnemonic(doc.Program.File(2).Rungs[0], doc.Program) == "SOR XIC B3:0/0 OTE B3:0/1 EOR" && doc.CanUndo);
    doc.Undo();
    Check("document undo after Accept restores the empty New Project rung", doc.Program.File(2).Rungs[0].Elements.Count == 0);
}

Info(""); Info("## 19. Ladder description and rung comment editing, Save sidecar round-trip (editor, 2026-11-24)"); Info("");
{
    Check("ParentAddress: bit, I/O bit, timer bit and timer member, word has none",
        AddressAssist.ParentAddress("B3:0/5") == "B3:0"
        && AddressAssist.ParentAddress("I:0.0/3") == "I:0.0"
        && AddressAssist.ParentAddress("T4:0/DN") == "T4:0"
        && AddressAssist.ParentAddress("T4:0.PRE") == "T4:0"
        && AddressAssist.ParentAddress("N7:0") is null
        && AddressAssist.ParentAddress("B3:0") is null);

    var work = Path.Combine(outDir, "ladder-docs-test"); Directory.CreateDirectory(work);
    var src = Path.Combine(work, "docs-edit.SLC");
    ScratchCopy.Copy(Path.Combine(rev0, "BENCH_R0_ML1100.SLC"), src);
    if (File.Exists(Eas)) ScratchCopy.Copy(Eas, Path.ChangeExtension(src, ".EAS"));
    if (File.Exists(Rtx)) ScratchCopy.Copy(Rtx, Path.Combine(work, Path.GetFileNameWithoutExtension(src) + "_RUNGS.txt"));
    var originalEas = File.Exists(Path.ChangeExtension(src, ".EAS")) ? File.ReadAllBytes(Path.ChangeExtension(src, ".EAS")) : Array.Empty<byte>();
    var ddoc = new LadderDocument(SlcFormat.Load(src, Path.ChangeExtension(src, ".EAS"), Path.Combine(work, "docs-edit_RUNGS.txt")));

    // B3:0/1 already has docs in BENCH_R0.EAS, so the inherit tests use bits we clear first.
    ddoc.Edit("Word doc", p =>
    {
        LadderDocument.SetAddressDoc(p, "B3:0/14", null, null);
        LadderDocument.SetAddressDoc(p, "B3:0/15", null, null);
        LadderDocument.SetAddressDoc(p, "B3:0", "WORD_SYM", new[] { "Word line 1", "Word line 2" });
    });
    var inh = AddressAssist.ResolvedDocs(ddoc.Program, "B3:0/14");
    var exactBit = AddressAssist.ExactDocs(ddoc.Program, "B3:0/14");
    var look = LadderLayout.ModelLookup(ddoc.Program)("B3:0/14");
    Check("a bit with no docs of its own inherits the word symbol and description",
        inh.Inherited && inh.From == "B3:0" && inh.Symbol == "WORD_SYM" && inh.Description.SequenceEqual(new[] { "Word line 1", "Word line 2" })
        && exactBit.Symbol.Length == 0 && exactBit.Description.Count == 0
        && look is not null && look.Inherited && look.Symbol == "WORD_SYM");
    Check("the inherited symbol on the canvas is tagged (word)", AddressAssist.InheritedTag("B3:0/14") == " (word)" && AddressAssist.InheritedTag("T4:0/DN") == " (element)");

    ddoc.Edit("Bit override", p => LadderDocument.SetAddressDoc(p, "B3:0/14", "BIT_SYM", new[] { "Bit only" }));
    var over = AddressAssist.ResolvedDocs(ddoc.Program, "B3:0/14");
    var look2 = LadderLayout.ModelLookup(ddoc.Program)("B3:0/14");
    Check("SetAddressDoc on the bit overrides the inherited word documentation",
        !over.Inherited && over.Symbol == "BIT_SYM" && over.Description.SequenceEqual(new[] { "Bit only" })
        && look2 is not null && !look2.Inherited && look2.Symbol == "BIT_SYM");

    // Symbol-only override still inherits the word description.
    ddoc.Edit("Bit symbol only", p => LadderDocument.SetAddressDoc(p, "B3:0/15", "BIT_ONLY", Array.Empty<string>()));
    var part = AddressAssist.ResolvedDocs(ddoc.Program, "B3:0/15");
    Check("a bit symbol override still inherits the word description",
        part.Inherited && part.From == "B3:0" && part.Symbol == "BIT_ONLY" && part.Description.SequenceEqual(new[] { "Word line 1", "Word line 2" }));

    ddoc.Undo(); // bit symbol only
    ddoc.Undo(); // bit override
    var afterUndo = AddressAssist.ResolvedDocs(ddoc.Program, "B3:0/14");
    Check("undo removes the bit override and the inherited word docs return",
        afterUndo.Inherited && afterUndo.Symbol == "WORD_SYM" && ddoc.Dirty);

    var commentBefore = ddoc.Program.File(2).Rungs[0].Comment;
    ddoc.Edit("Rung comment", p => LadderDocument.SetComment(p, 2, 0, "Ladder doc test comment"));
    Check("SetComment stores the rung comment on the rung and in Docs",
        ddoc.Program.File(2).Rungs[0].Comment == "Ladder doc test comment"
        && ddoc.Program.Docs.RungComments[(2, 0)] == "Ladder doc test comment");
    ddoc.Undo();
    Check("undo restores the previous rung comment",
        (ddoc.Program.File(2).Rungs[0].Comment ?? "") == (commentBefore ?? ""));
    ddoc.Redo();

    var when = new DateTime(2026, 11, 24, 8, 55, 0);
    var (saved, bak, side) = ddoc.Save(now: when);
    Check("Save writes a timestamped .bak of the original .SLC before overwriting",
        bak is not null && File.Exists(bak) && File.Exists(side) && ddoc.LastEasPath is not null && !ddoc.Dirty, bak ?? "no bak");
    Check("Save backs up the original .EAS as well",
        originalEas.Length == 0 || Directory.GetFiles(work, "docs-edit.EAS.*.bak").Length >= 1);
    var reDocs = DocsLoader.Load(ddoc.LastEasPath, side);
    var reProg = SlcFormat.Load(saved, ddoc.LastEasPath, side);
    Check("Save .EAS round-trip: word docs, bit override absence, and symbols match",
        reDocs.Symbols["B3:0"] == "WORD_SYM" && reDocs.Descriptions["B3:0"].SequenceEqual(new[] { "Word line 1", "Word line 2" })
        && !reDocs.Symbols.ContainsKey("B3:0/14")
        && AddressAssist.ResolvedDocs(reProg, "B3:0/14").Inherited
        && AddressAssist.ResolvedDocs(reProg, "B3:0/14").Symbol == "WORD_SYM");
    Check("Save _RUNGS.txt round-trip keeps the edited rung comment",
        reProg.File(2).Rungs[0].Comment == "Ladder doc test comment");
}

Info(""); Info("## 20. Machine Sim v1 (Studio500.Sim): validator, evaluator, templates, JSON (fake host, deterministic time)"); Info("");
SimChecks.Run((l, c, d) => Check(l, c, d), Info);
Info(""); Info("## 20b. MicroLogix 1400 model, the suite side (1766 catalogs, embedded analog, identity guard, Logic catalog)"); Info("");
Ml1400Checks.Run((l, c, d) => Check(l, c, d), Info, outDir);
Info(""); Info("## Input behavior wizard (Machine Sim)"); Info("");
BehaviorChecks.Run((l, c, d) => Check(l, c, d), Info);
Info(""); Info("## 20c. Batch 2: PLC identity, download prompts, EMULATOR indicator, comms icon and loss"); Info("");
Batch2Checks.Run((l, c, d) => Check(l, c, d), Info, refp);
Info(""); Info("## 20d. Batch 2: CLR, function file operands, 1400 SLC import and save (8 station SLCs, read-only)"); Info("");
Batch2Checks.RunImport((l, c, d) => Check(l, c, d), Info, outDir);
Info(""); Info("## 20e. Batch 2: force entry (item 9), Data File Properties (item 10), data table edit and Toggle Bit (item 14)"); Info("");
Batch3Checks.Run((l, c, d) => Check(l, c, d), Info, refp, outDir);
Info(""); Info("## 20f. Batch 2: program file rename and properties (item 13, offline only)"); Info("");
Batch3Checks.RunItem13((l, c, d) => Check(l, c, d), Info, outDir);
Info(""); Info("## 20g. Batch 2: output rule (item 11): nothing to the right of an output; parallel output legs allowed"); Info("");
Batch3Checks.RunItem11((l, c, d) => Check(l, c, d), Info, refp);
Info(""); Info("## 20h. Batch 2: mode wording, Comms menu, download prompts, Save Program As..., progress (items 8 and 4)"); Info("");
Batch3Checks.RunItem8((l, c, d) => Check(l, c, d), Info);
Info(""); Info("## 20i. Logic 1.6.3: Clear Fault, Clear Processor Memory, cleared-PLC project tree"); Info("");
Batch3Checks.RunItem163((l, c, d) => Check(l, c, d), Info);
Info(""); Info("## 20j. Logic 1.6.4: station A round trip, Save As work copy, download popup, forces, captured clear memory"); Info("");
Batch164Checks.Run((l, c, d) => Check(l, c, d), Info, outDir);

Info(""); Info("## 20k. Logic 1.6.8: step-through (test modes, extras greyed unless emulator, sequence blocking)"); Info("");
StepThroughChecks.Run((l, c, d) => Check(l, c, d), Info, outDir);

Info(""); Info("## 21. Studio 500 Launcher 1.1.1 (offline: revision, release notes, sample, recents)"); Info("");
{
    string? RepoRootGuess()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Studio500.sln")) ||
                File.Exists(Path.Combine(dir.FullName, "Studio500.sln")))
            {
                if (string.Equals(dir.Name, "src", StringComparison.OrdinalIgnoreCase) && dir.Parent is not null)
                    return dir.Parent.FullName;
                return dir.FullName;
            }
        }
        return null;
    }
    var root = RepoRootGuess();
    var notes = root is null ? null : Path.Combine(root, "docs", "studio500-release-notes.md");
    if (notes is not null && File.Exists(notes))
    {
        var text = File.ReadAllText(notes);
        Check("release notes file exists and names Logic 1.3.0, Server 1.0.2, Machine Sim v1, Launcher 1.1.0 and Launcher 1.1.1",
            text.Contains("Logic 1.3.0", StringComparison.Ordinal)
            && text.Contains("Server 1.0.2", StringComparison.Ordinal)
            && text.Contains("Machine Sim v1", StringComparison.Ordinal)
            && text.Contains("Launcher 1.1.0", StringComparison.Ordinal)
            && text.Contains("Launcher 1.1.1", StringComparison.Ordinal));
        Check("release notes do not contain typographic dashes",
            !text.Contains('\u2014') && !text.Contains('\u2013'));
    }
    else Info("- SKIP: docs/studio500-release-notes.md not found next to the repo");

    var sampleSlc = root is null ? null : Path.Combine(root, "samples", "BENCH_R0", "BENCH_R0_ML1100.SLC");
    var rev0Slc = string.IsNullOrWhiteSpace(rev0) ? null : Path.Combine(rev0, "BENCH_R0_ML1100.SLC");
    if (sampleSlc is not null && File.Exists(sampleSlc) && rev0Slc is not null && File.Exists(rev0Slc))
    {
        var a = File.ReadAllBytes(sampleSlc);
        var b = File.ReadAllBytes(rev0Slc);
        Check("samples/BENCH_R0/BENCH_R0_ML1100.SLC is a byte-identical copy of the rev0 bench program",
            a.SequenceEqual(b), sampleSlc);
        var eas = Path.Combine(Path.GetDirectoryName(sampleSlc)!, "BENCH_R0_ML1100.EAS");
        var rtx = Path.Combine(Path.GetDirectoryName(sampleSlc)!, "BENCH_R0_ML1100_RUNGS.txt");
        Check("sample EAS and RUNGS copies sit next to the sample SLC and match rev0",
            File.Exists(eas) && File.Exists(rtx)
            && File.ReadAllBytes(eas).SequenceEqual(File.ReadAllBytes(Path.Combine(rev0, "BENCH_R0.EAS")))
            && File.ReadAllBytes(rtx).SequenceEqual(File.ReadAllBytes(Path.Combine(rev0, "BENCH_R0_RUNGS.txt"))));
        var work = Path.Combine(outDir, "launcher-sample-copy");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        foreach (var f in new[] { sampleSlc, eas, rtx })
            ScratchCopy.Copy(f, Path.Combine(work, Path.GetFileName(f)));
        var loaded = SlcFormat.Load(Path.Combine(work, "BENCH_R0_ML1100.SLC"), Path.Combine(work, "BENCH_R0_ML1100.EAS"), Path.Combine(work, "BENCH_R0_ML1100_RUNGS.txt"));
        Check("the copied sample SLC loads in the shared ladder model",
            loaded.Files.Any(f => f.Number == 2),
            loaded.Processor ?? "");
    }
    else Info("- SKIP: BENCH_R0 sample or --rev0 SLC not found");

    var prevRecent = Studio500.Core.Studio.RecentStore.PathOverride;
    try
    {
        var recPath = Path.Combine(outDir, "launcher-recent-test.json");
        if (File.Exists(recPath)) File.Delete(recPath);
        Studio500.Core.Studio.RecentStore.PathOverride = recPath;
        var slcPath = Path.Combine(outDir, "recent-demo.SLC");
        Studio500.Core.Studio.RecentStore.Record(slcPath, Studio500.Core.Studio.RecentKind.Logic);
        Studio500.Core.Studio.RecentStore.SetPinned(slcPath, true);
        var items = Studio500.Core.Studio.RecentStore.Ordered();
        var hit = items.FirstOrDefault(i => string.Equals(i.Path, Path.GetFullPath(slcPath), StringComparison.OrdinalIgnoreCase));
        Check("RecentStore records name path last-opened and pin",
            hit is not null && hit.Pinned && hit.OpenedUtc != default
            && Path.GetFileName(hit.Path) == "recent-demo.SLC"
            && Studio500.Core.Studio.RecentStore.FormatOpened(hit.OpenedUtc).Length > 0);
    }
    finally { Studio500.Core.Studio.RecentStore.PathOverride = prevRecent; }

    if (root is not null)
    {
        var win = Path.Combine(root, "src", "Studio500.Launcher", "LauncherWindow.cs");
        if (File.Exists(win))
        {
            var src = File.ReadAllText(win);
            Check("launcher window has no developer-note captions",
                !src.Contains("Working name. All labels come from the central product-name constant.", StringComparison.Ordinal)
                && !src.Contains("Desktop shortcuts for each application stay where they are.", StringComparison.Ordinal));
            Check("launcher window is compact and has Create, Open, Explore, a Recent Projects list (last opened shown per row), and From Upload",
                (src.Contains("Width = LauncherBounds.DefaultWidth", StringComparison.Ordinal)
                    || src.Contains("Width = 860", StringComparison.Ordinal))
                && src.Contains("Column(\"Create\"", StringComparison.Ordinal)
                && src.Contains("Column(\"Open\"", StringComparison.Ordinal)
                && src.Contains("Column(\"Explore\"", StringComparison.Ordinal)
                && src.Contains("Recent Projects", StringComparison.Ordinal)
                && src.Contains("From Upload", StringComparison.Ordinal)
                && src.Contains("StartLogicUpload", StringComparison.Ordinal)
                && src.Contains("RecentStore.FormatOpened", StringComparison.Ordinal));
            Check("launcher C# sources have no typographic dashes",
                !src.Contains('\u2014') && !src.Contains('\u2013'));
        }
        else Info("- SKIP: LauncherWindow.cs not next to the repo");
    }

    string? FindLaunchDll()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            foreach (var rel in new[]
            {
                Path.Combine("Studio500.Launcher", "bin", "Release", "net10.0", "Studio500.Launcher.dll"),
                Path.Combine("src", "Studio500.Launcher", "bin", "Release", "net10.0", "Studio500.Launcher.dll"),
            })
            {
                var cand = Path.Combine(dir.FullName, rel);
                if (File.Exists(cand)) return cand;
            }
        }
        return null;
    }
    var dll = FindLaunchDll();
    if (dll is not null)
    {
        var psiV = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = "\"" + dll + "\" --version",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var procV = System.Diagnostics.Process.Start(psiV);
        string outV = procV is null ? "" : procV.StandardOutput.ReadToEnd() + procV.StandardError.ReadToEnd();
        procV?.WaitForExit(15000);
        Check("launcher --version prints 1.2.x or 1.3.x and does not start a window",
            (procV?.ExitCode ?? -1) == 0 && System.Text.RegularExpressions.Regex.IsMatch(outV, @"Launcher 1\.[23]\.[0-9]+"),
            outV.Replace("\n", " | "));
    }
    else Info("- SKIP: Studio500.Launcher Release dll not built yet; --version checked after the launcher build");
}


Info(""); Info("## 21b. Logic 1.6.9 / Launcher 1.1.2: HMI tile, FindHmi, endpoint arguments"); Info("");
{
    string? RepoRootGuess21b()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Studio500.sln")) ||
                File.Exists(Path.Combine(dir.FullName, "Studio500.sln")))
            {
                if (string.Equals(dir.Name, "src", StringComparison.OrdinalIgnoreCase) && dir.Parent is not null)
                    return dir.Parent.FullName;
                return dir.FullName;
            }
        }
        return null;
    }
    var root21b = RepoRootGuess21b();
    HmiLaunchChecks.Run((l, c, d) => Check(l, c, d), Info, outDir, root21b);

    Info(""); Info("## 21c. Logic 1.6.10 / Launcher 1.1.3 / Server 1.0.3: splash, lock, View, tray, Projects folder"); Info("");
    ToggleBitMenuChecks.Run((l, c, d) => Check(l, c, d), Info, Environment.GetEnvironmentVariable("STUDIO500_TOGGLE_SLC"));
    SplashLockChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);

    Info(""); Info("## 21d. Logic 1.7.0: native project (.s5l), import / export round trip gate"); Info("");
    LogicProjectChecks.Run((l, c, d) => Check(l, c, d), Info, outDir, root21b);

    Info(""); Info("## 21f. Logic 1.7.1: Download to a loopback emulator (admin /program/load)"); Info("");
    EmulatorDownloadChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);

    Info(""); Info("## 21f2. Logic 1.12.0: online edits (edit zones, Accept / Test / Untest / Assemble / Cancel, 1400 and 1100)"); Info("");
    OnlineEditChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);

    Info(""); Info("## 21e. Device Browser browse drivers: EtherNet/IP Driver auto browse (List Identity, chosen interface only) and Ethernet devices host list"); Info("");
    BrowseChecks.Run((l, c, d) => Check(l, c, d), Info, outDir);

    Info(""); Info("## 21g. Retest fixes: Host Name port, Go Online fail fast and Close, Device Browser, writable set"); Info("");
    RetestChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    SimEmu112Checks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21h. Part 2 fixes: Operator Station inputs only, Clock tab, New View Project, project folder layout"); Info("");
    Part2FixChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21i. Logic 1.7.6 / Launcher 1.1.9: Cross Reference, New Project Logic or View, Launcher focus"); Info("");
    XrefLauncherChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21j. S5BIN v1 container and clean project folder layout (spec studio500-container-and-layout-spec.md, 26 Nov 2026)"); Info("");
    S5BinLayoutChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21k. Logic 1.7.7 / Launcher 1.1.10 / Server 1.0.4 / Emulator 1.1.5: running indicator, View launch, Cross Reference tab, station A sim"); Info("");
    StatusIndicatorChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21l. Logic 1.7.8 / Launcher 1.1.11: Start Station, STATIONS list, trimmed loopback confirmations, no editor login"); Info("");
    UxStreamlineChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21m. Logic 1.7.9 / Launcher 1.1.12 / Server 1.0.5: Save / Don't Save / Cancel, Cross Reference, run-state files, Recent Files, Close Project"); Info("");
    GuardRecentChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21n. Logic 1.7.10 / Launcher 1.1.13: Studio 500 Project Picker"); Info("");
    PickerChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21n2. Open issues 5 Dec 2026 (branch open-issues-20261205): D04 version message, D07 Setup config path and case de-dupe"); Info("");
    OpenIssuesChecks.Run((l, c, d) => Check(l, c, d), Info);
    Info(""); Info("## 21o. Logic 1.7.10 / Launcher 1.1.13: clean process exit when the main window closes"); Info("");
    ExitChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21p. Logic 1.7.11 / Emulator 1.1.6: arrow keys, Cross Reference element focus, momentary hold time, Run / Stop sim, Emulator program name"); Info("");
    V8Checks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21q. Launcher 1.2.0 / Server 1.1.0 (versions current): Server status window, tag-map fallback, log wrap"); Info("");
    ServerStatusChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    ServerStatusChecksGui(root21b);
    Info(""); Info("## 21r. Logic 1.8.0 / Launcher 1.2.0 / Emulator 1.2.0 / Server 1.1.0: Siemens TIA Portal V15.1 palette"); Info("");
    TiaThemeChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21s. Punch list to (started)"); Info("");
    PunchListChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21t. Server 1.1.2 / Launcher 1.2.3: Server shows a tray icon and stops when the Launcher exits"); Info("");
    ServerAutoCloseChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21u. Logic 1.12.1 / Verify 1.2.13: RSLogix force frames confirmed, Remove All confirm, Enable/Disable greyed"); Info("");
    ForceCaptureChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21v. Logic 1.12.2 / Verify 1.2.14: I/O bit right-click force menu; chrome uses S2:1 0x26 / 0x66"); Info("");
    OperandForceMenuChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21w. Logic 1.12.3 / Verify 1.2.15 (station A example): presence toggles per station, 500 ms cylinder feedback, part missing overrides"); Info("");
    FaultInjectionChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21x. Setup consolidation (Dec 2026): Topics, PLC List, Admin Settings, I/O Sim under Emulator, Setup retired, Verify Project, Add Reference Manual"); Info("");
    SetupConsolidationChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21y. Logic 1.14.0: ladder editor groundwork, User tab editing, project links, machine folder check"); Info("");
    LogicEditorChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21z. Trend window and Histogram: read-only trending, pens, CSV, project save, live emulator run"); Info("");
    TrendChecks.RunOffline((l, c, d) => Check(l, c, d), Info, root21b, Arg("--trend-slc"));
    if (Arg("--trend-emu") is { } trendEmu) TrendChecks.RunLiveEmulator((l, c, d) => Check(l, c, d), Info, trendEmu, int.Parse(Arg("--trend-admin") ?? "0"), Arg("--trend-slc") ?? "");
    else Info("- SKIP: live trend checks (no --trend-emu HOST:PORT given; run Studio500.Trend.Check or pass --trend-emu --trend-admin --trend-slc)");
    Info(""); Info("## 21aa. RSLinx Classic (OPC DA) comms path: selectable path, topic syntax, plain refusals, read-only, fake OPC server"); Info("");
    RsLinxChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 21za. Logic 1.19.0 proposed: reports (PDF), documentation CSV / .EAS / .ERP import and export with preview"); Info("");
    ReportChecks.Run((l, c, d) => Check(l, c, d), Info, root21b, outDir);
    Info(""); Info("## 24. Logic 1.17.0: online edit target policy (emulator or allow-listed catalog/serial, empty by default)"); Info("");
    OnlineEditTargetChecks.Policy((l, c, d) => Check(l, c, d ?? ""), Info);
    Info(""); Info("## 25. Data table monitor Columns / Usage, Force List, Search Find / Replace "); Info("");
    DtmFindChecks.Run((l, c, d) => Check(l, c, d), Info, root21b);
    Info(""); Info("## 26. Tools > Compare, Search > Goto (Ctrl+G), .s5l auto-backup and crash recovery (compare-goto-20261205)"); Info("");
    CompareGotoRecoveryChecks.Run((l, c, d) => Check(l, c, d), Info, Arg("--compare-upload"), Arg("--compare-rss"));
    Info(""); Info("## 27. ML1400 upload reader (ml1400-upload-20261205)"); Info("");
    Ml1400UploadChecks.Run((l, c, d) => Check(l, c, d ?? ""), Info, Arg("--ml1400-extra"), Arg("--ml1400-rss"), Path.Combine(outDir, "ml1400"));



    string? FindLaunchDll21b()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            foreach (var rel in new[]
            {
                Path.Combine("Studio500.Launcher", "bin", "Release", "net10.0", "Studio500.Launcher.dll"),
                Path.Combine("src", "Studio500.Launcher", "bin", "Release", "net10.0", "Studio500.Launcher.dll"),
            })
            {
                var cand = Path.Combine(dir.FullName, rel);
                if (File.Exists(cand)) return cand;
            }
        }
        return null;
    }
    var launchDll21b = FindLaunchDll21b();
    if (launchDll21b is not null && File.Exists(launchDll21b))
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = "\"" + launchDll21b + "\" --resolve",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = System.Diagnostics.Process.Start(psi);
        string output = proc is null ? "" : proc.StandardOutput.ReadToEnd() + proc.StandardError.ReadToEnd();
        proc?.WaitForExit(15000);
        int codeExit = proc?.ExitCode ?? -1;
        bool hasHmiLine = output.Split('\n').Any(l => l.StartsWith("hmi=", StringComparison.Ordinal) || l.TrimStart().StartsWith("hmi=", StringComparison.Ordinal));
        // Exit code stays based on desktop, server, and emulator only, even when hmi= is empty.
        // No emulator app on this machine: the exit code is non-zero for that reason, so SKIP (never a pass).
        if (output.Split('\n').Any(l => l.Trim() == "emulator="))
            Info("- SKIP: 1.6.9 launcher --resolve hmi= (no Studio 500 Emulator app on this machine, so --resolve exits non-zero by design) " + output.Replace("\n", " | "));
        else
        Check("1.6.9: launcher --resolve prints an hmi= line and still exits 0 when desktop, server and emulator exist (empty hmi is allowed)",
            codeExit == 0 && hasHmiLine,
            output.Replace("\n", " | "));
    }
    else Info("- SKIP: launcher --resolve hmi= (Studio500.Launcher Release dll not built yet)");
}

Info(""); Info("## 22. Logic I/O Configuration (cited 1762 catalog, slots, SLOTS.SLC round-trip, no Other)"); Info("");
{
    string? RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Studio500.sln")) || File.Exists(Path.Combine(dir.FullName, "Studio500.sln")))
            {
                if (string.Equals(dir.Name, "src", StringComparison.OrdinalIgnoreCase) && dir.Parent is not null)
                    return dir.Parent.FullName;
                return dir.FullName;
            }
        }
        return VerifyPaths.FindRepoRoot();
    }
    string? FindSlots()
    {
        var root = RepoRoot();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var cand in new[]
        {
            root is null ? null : Path.Combine(root, "verify-extra", "SLOTS.SLC"),
            VerifyPaths.Bench + "/captures/expansion-slots-20261124/SLOTS.SLC",
            string.IsNullOrEmpty(home) ? null : Path.Combine(home, "Bartlow", "bench", "captures", "expansion-slots-20261124", "SLOTS.SLC"),
        })
            if (cand is not null && File.Exists(cand)) return cand;
        return null;
    }

    var catOk = Studio500.Expansion.ExpansionCatalog.TryLoad(out var cat, out var catErr);
    Check("expansion catalog loads (JSON + markdown current table)", catOk && cat is not null && cat.Modules.Count == 18, catErr ?? cat?.LoadedFrom ?? "");
    if (catOk && cat is not null)
    {
        Check("catalog has maxModules 4 for 1763 and 7 for 1766",
            cat.Controller("1763") is { MaxModules: 4, SlotMin: 1, SlotMax: 4 }
            && cat.Controller("1766") is { MaxModules: 7, SlotMin: 1, SlotMax: 7 });
        var cards1100 = cat.CardsAvailable("1763");
        var cards1400 = cat.CardsAvailable("1766");
        Check("both controllers offer the same 18 named 1762 modules and never include Other - Requires I/O Card Type ID",
            cards1100.Count == 18 && cards1400.Count == 18
            && cards1100.Select(m => m.Catalog).OrderBy(s => s).SequenceEqual(cards1400.Select(m => m.Catalog).OrderBy(s => s))
            && cards1100.All(m => !Studio500.Expansion.ExpansionCatalog.IsOtherOption(m.Catalog))
            && (cat.OtherOptionName is null || !cards1100.Any(m => string.Equals(m.Catalog, cat.OtherOptionName, StringComparison.OrdinalIgnoreCase))));
        Check("catalog configWords: IF4/OF4/IF2OF2 are 8, IR4/IT4 are 5, IQ16 is 0, and Other is not a module",
            cat.Module("1762-IF4")?.ConfigWords == 8 && cat.Module("1762-OF4")?.ConfigWords == 8
            && cat.Module("1762-IF2OF2")?.ConfigWords == 8 && cat.Module("1762-IR4")?.ConfigWords == 5
            && cat.Module("1762-IT4")?.ConfigWords == 5 && cat.Module("1762-IQ16")?.ConfigWords == 0
            && cat.Module("Other - Requires I/O Card Type ID") is null);
        Check("IT4 configWords note flags the G_FILE 8 vs 5 conflict and the catalog keeps 5",
            cat.Module("1762-IT4") is { ConfigWords: 5, ConfigWordsNote: { } note }
            && note.Contains("G_FILE 8", StringComparison.Ordinal) && note.Contains("5", StringComparison.Ordinal));
        Check("every catalog module is in the Sim module catalog with matching inWords/outWords",
            cat.Modules.All(m => Studio500.Sim.SimModuleCatalog.TryGet(m.Catalog, out var spec) && spec.Inputs.Length == m.InWords && spec.Outputs.Length == m.OutWords),
            string.Join(", ", cat.Modules.Where(m => !Studio500.Sim.SimModuleCatalog.TryGet(m.Catalog, out var spec) || spec.Inputs.Length != m.InWords || spec.Outputs.Length != m.OutWords).Select(m => m.Catalog)));

        var blank1100 = BlankProgram.Create("ML1100", "IOCFG1100");
        var cfg1100 = IoConfiguration.FromProgram(blank1100, cat);
        Check("an empty 1100 project has slot 0 only and a max of 4 expansion slots",
            cfg1100.Bulletin == "1763" && cfg1100.MaxModules == 4 && cfg1100.ExpansionCount == 0 && cfg1100.CanAdd);
        string? addErr = null;
        foreach (var m in cat.CardsAvailable("1763").Take(4))
            addErr ??= cfg1100.Add(m.Catalog);
        var fifth = cat.CardsAvailable("1763").Skip(4).First();
        var fifthErr = cfg1100.Add(fifth.Catalog);
        Check("1100 accepts 4 expansion cards and refuses a fifth with the slot limit",
            addErr is null && cfg1100.ExpansionCount == 4 && !cfg1100.CanAdd
            && fifthErr is not null && fifthErr.Contains("at most 4", StringComparison.Ordinal), fifthErr ?? "");
        Check("UI sources and catalog text have no typographic dashes",
            !File.ReadAllText(Path.Combine(RepoRoot() ?? ".", "src", "Studio500.Desktop", "IoConfigurationWindow.cs")).Contains('\u2014')
            && !File.ReadAllText(Path.Combine(RepoRoot() ?? ".", "src", "Studio500.Ladder", "IoSlotConfig.cs")).Contains('\u2014')
            && !cfg1100.PowerBudgetNote().Contains('\u2014') && !cfg1100.PowerBudgetNote().Contains('\u2013'));

        var blank1400 = BlankProgram.Create("ML1400", "IOCFG1400");
        var cfg1400 = IoConfiguration.FromProgram(blank1400, cat);
        string? e1400 = null;
        var list1400 = cat.CardsAvailable("1766").ToList();
        for (int i = 0; i < 7; i++) e1400 ??= cfg1400.Add(list1400[i].Catalog);
        var eighth = cfg1400.Add(list1400[7].Catalog);
        Check("1400 offers 7 expansion slots, ready for the 1400 model, and refuses an eighth",
            cfg1400.Bulletin == "1766" && cfg1400.MaxModules == 7 && e1400 is null && cfg1400.ExpansionCount == 7
            && eighth is not null && eighth.Contains("at most 7", StringComparison.Ordinal), eighth ?? "");
        var json1400 = cfg1400.ToSimIoConfigJson("1766-L32BWAA");
        Check("the 1400 project with 7 cards exports a sim ioConfig the Sim accepts on 1766-L32BWAA (slots 1 to 7)",
            Studio500.Sim.SimIoLayout.TryFromJson(json1400, out var sim1400, out var sim1766)
            && sim1400!.Expansion.Count == 7 && sim1400.MaxSlot == 7, sim1766 ?? "");

        // Every card the list can produce is accepted by the Sim on an 1100 project (one module at a time).
        var refused = new List<string>();
        foreach (var m in cat.CardsAvailable("1763"))
        {
            if (!Studio500.Sim.SimIoLayout.TryCreate("1763-L16BWA", new[] { new Studio500.Sim.SimExpansionModule(1, m.Catalog) }, out var lay, out var err)
                || lay!.Slot(1) is not { } info || info.InputWords != m.InWords || info.OutputWords != m.OutWords)
                refused.Add(m.Catalog + (err is null ? "" : ": " + err));
        }
        Check("the Sim accepts every module Current Cards Available can produce (1100, inWords/outWords from the catalog)",
            refused.Count == 0, string.Join("; ", refused));

        var otherErr = cfg1100.Replace(1, "Other - Requires I/O Card Type ID");
        Check("Add/Replace refuse Other - Requires I/O Card Type ID",
            otherErr is not null && otherErr.Contains("not a module catalog", StringComparison.Ordinal), otherErr ?? "");
    }

    var slotsPath = FindSlots();
    if (slotsPath is null) Info("- SKIP: SLOTS.SLC not found (verify-extra or bench captures)");
    else
    {
        var loaded = SlcFormat.Load(slotsPath);
        var cfg = IoConfiguration.FromProgram(loaded);
        Check("SLOTS.SLC loads four expansion modules in slots 1-4: IQ16, OB16, IT4, OF4",
            cfg.Bulletin == "1763" && cfg.ExpansionCount == 4
            && cfg.ExpansionSlots.Select(s => s.Catalog).SequenceEqual(new[] { "1762-IQ16", "1762-OB16", "1762-IT4", "1762-OF4" })
            && cfg.Slots.First(s => s.Number == 1) is { InWords: 1, OutWords: 0, ConfigWords: null }
            && cfg.Slots.First(s => s.Number == 2) is { InWords: 0, OutWords: 1 }
            && cfg.Slots.First(s => s.Number == 3) is { InWords: 6, OutWords: 0, ConfigWords: 8 }
            && cfg.Slots.First(s => s.Number == 4) is { InWords: 2, OutWords: 4, ConfigWords: 8 },
            slotsPath);
        Check("IT4 G_FILE 8 is kept and flagged; it is not silently overwritten with the catalog 5",
            cfg.Slots.First(s => s.Number == 3) is { Catalog: "1762-IT4", ConfigWords: 8, ConfigConflict: true }
            && (cfg.It4ConflictNote() ?? "").Contains("G_FILE 8", StringComparison.Ordinal)
            && (cfg.It4ConflictNote() ?? "").Contains("five configuration words", StringComparison.Ordinal));
        // Apply with no edits, write, reload.
        var work = Path.Combine(outDir, "io-config-slots-roundtrip");
        Directory.CreateDirectory(work);
        var copy = loaded.Clone();
        cfg.ApplyTo(copy);
        var written = Path.Combine(work, "SLOTS-roundtrip.SLC");
        File.WriteAllText(written, SlcFormat.Write(copy));
        var reloaded = SlcFormat.Load(written);
        var cfg2 = IoConfiguration.FromProgram(reloaded);
        Check("SLOTS.SLC I/O Configuration round-trips: same catalogs, SCAN_IN/SCAN_OUT, and IT4 G_FILE 8",
            cfg2.ExpansionSlots.Select(s => (s.Number, s.Catalog, s.InWords, s.OutWords, s.ConfigWords)).SequenceEqual(
                cfg.ExpansionSlots.Select(s => (s.Number, s.Catalog, s.InWords, s.OutWords, s.ConfigWords)))
            && cfg2.Slots.First(s => s.Number == 3).ConfigWords == 8
            && cfg2.Slots.First(s => s.Number == 3).ConfigConflict
            && reloaded.GetIoImage('I', 0)?.Count == 6
            && reloaded.GetIoImage('I', 1)?.Count == 1
            && reloaded.GetIoImage('O', 2)?.Count == 1
            && reloaded.GetIoImage('I', 3)?.Count == 6
            && reloaded.GetIoImage('I', 4)?.Count == 2
            && reloaded.GetIoImage('O', 4)?.Count == 4
            && reloaded.GetIoImage('O', 1) is null
            && reloaded.GetIoImage('I', 2) is null);
        var json = cfg.ToSimIoConfigJson("1763-L16BWA");
        Check("SLOTS.SLC exports a sim ioConfig that loads (IQ16, OB16, IT4, OF4) and matches slots-ioconfig.json modules",
            Studio500.Sim.SimIoLayout.TryFromJson(json, out var fromSlots, out var jsErr)
            && fromSlots is not null
            && fromSlots.Expansion.Select(m => (m.Slot, m.Catalog)).SequenceEqual(new[] { (1, "1762-IQ16"), (2, "1762-OB16"), (3, "1762-IT4"), (4, "1762-OF4") }),
            jsErr ?? json);
        var root = RepoRoot();
        var sampleIo = root is null ? null : Path.Combine(root, "sim-samples", "slots-ioconfig.json");
        if (sampleIo is not null && File.Exists(sampleIo))
        {
            Check("sim-samples/slots-ioconfig.json still loads and agrees with the SLOTS export",
                Studio500.Sim.SimIoLayout.TryFromJson(File.ReadAllText(sampleIo), out var fromSample, out var se)
                && fromSample is not null && fromSlots is not null
                && fromSample.Expansion.Select(m => (m.Slot, m.Catalog)).SequenceEqual(fromSlots.Expansion.Select(m => (m.Slot, m.Catalog))), se ?? "");
        }
        else Info("- SKIP: sim-samples/slots-ioconfig.json not next to the repo");

        // Remove slot 2, slots must pack: IT4 becomes 2, OF4 becomes 3, IT4 G_FILE stays 8.
        var packed = IoConfiguration.FromProgram(loaded.Clone());
        var remErr = packed.Remove(2);
        packed.ApplyTo(copy = loaded.Clone());
        var packedCfg = IoConfiguration.FromProgram(copy);
        Check("removing a middle slot packs the remaining cards and keeps the IT4 G_FILE 8",
            remErr is null && packedCfg.ExpansionCount == 3
            && packedCfg.Slots.First(s => s.Number == 1).Catalog == "1762-IQ16"
            && packedCfg.Slots.First(s => s.Number == 2) is { Catalog: "1762-IT4", ConfigWords: 8, ConfigConflict: true }
            && packedCfg.Slots.First(s => s.Number == 3).Catalog == "1762-OF4", remErr ?? "");
    }
}

Info(""); Info("## 23. .RSS in Logic (RssReader, RssWriter): golden, sweep, damaged files, document, complete read, writing a new .RSS"); Info("");
RssReadChecks.Run((l, c, d) => Check(l, c, d), Info, outDir);
Info(""); Info("## 24. AND, OR, XOR, NOT, NEG, ABS, SQR, TOD, FRD, SCP, CPT; ST and M operands; SLC 500 OSR (141 .RSS rungs)"); Info("");
InstrChecks.Run((l, c, d) => Check(l, c, d), Info, outDir);

Info(""); Info($"**Overall: {(okAll ? "all checks passed" : "some checks FAILED")}**");
File.WriteAllText(Path.Combine(outDir, "verify-report-cs.md"), string.Join("\n", report) + "\n");
return okAll ? 0 : 1;

string? Arg(string n) { var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
List<string> Args(string n) { var a = Environment.GetCommandLineArgs(); var o = new List<string>(); for (int i = 0; i < a.Length - 1; i++) if (a[i] == n) o.Add(a[i + 1]); return o; }
static int FirstDiff(byte[] a, byte[] b) { int n = Math.Min(a.Length, b.Length); for (int i = 0; i < n; i++) if (a[i] != b[i]) return i; return n; }

void ServerStatusChecksGui(string? repoRoot)
{
    if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")))
    {
        Info("- SKIP: no DISPLAY; real-window Server status check not run");
        return;
    }
    string? dll = null;
    if (!string.IsNullOrWhiteSpace(repoRoot))
    {
        foreach (var rel in new[]
        {
            Path.Combine(repoRoot, "src", "Studio500.Server.Tray", "bin", "Release", "net10.0", "Studio500.Server.Tray.dll"),
            Path.Combine(repoRoot, "src", "Studio500.Server.Tray", "bin", "Debug", "net10.0", "Studio500.Server.Tray.dll"),
        })
            if (File.Exists(rel)) { dll = rel; break; }
    }
    if (dll is null)
    {
        Info("- SKIP: Studio500.Server.Tray Release dll not built yet; --check-status is run after the tray build");
        return;
    }
    var psi = new System.Diagnostics.ProcessStartInfo
    {
        FileName = "dotnet",
        Arguments = "\"" + dll + "\" --check-status",
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
    };
    using var proc = System.Diagnostics.Process.Start(psi);
    if (proc is null) { Check("Server status real-window --check-status started", false); return; }
    var outTask = proc.StandardOutput.ReadToEndAsync();
    var errTask = proc.StandardError.ReadToEndAsync();
    if (!proc.WaitForExit(90000))
    {
        try { proc.Kill(entireProcessTree: true); } catch { }
        Check("Server status real-window --check-status finished within 90 s", false);
        return;
    }
    var text = outTask.Result + errTask.Result;
    Check("Server status real-window --check-status: PASS (centered, Start, Running + PID + endpoint + log + 2x2 + real sessions, Restart, Stop, clean UI exit)",
        proc.ExitCode == 0 && text.Contains("server-status-check: PASS", StringComparison.Ordinal),
        text.Replace("\n", " | "));
}

