// Copyright (c) Bartlow Enterprises. All rights reserved.
// S5BIN v1 container and clean project folder layout (spec studio500-container-and-layout-spec.md,
// 26 Nov 2026, the owner): golden vector (section 10), tamper refusal, S5PAY rules, Logic .s5l and Machine Sim .s5s
// written as S5BIN, legacy import, the converter, the <Customer>/<Machine>/{original,Logic,Sim,View,Runtime,Exports}
// layout, Launcher New Project and View .s5v. Offline; temp folders only; nothing under ~/Bartlow is written.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Studio500.Core.Studio;
using Studio500.Sim;
using Studio500.IO;

namespace Studio500.Ladder.Verify;

static class S5BinLayoutChecks
{
    public const string GoldenFileSha = "850c3e02342b670d2738ad2680fbe2da3967acac3ab198a5275152015650a257";
    const string GoldenHex =
        "5335303042494e000100020003000000a073086b00000000a073086b00000000" +
        "0102030405060708090a0b0c566e7c871abb27ebd7ba85c64e70099c58000000" +
        "604015e6d973ed99ce3c67d6fe982490a3fc481b7f358a12d2bd807520b8bb11" +
        "b8c7ac588a655e6ccbf5d91bbd54c32ee5b61b0b604ce9afa4d4a701c7f91481" +
        "d15cc7ab32e872faa4d4fe4bac58cd1b99355d15abeba52b";
    const string GoldenJson = "{\"format\":\"studio500.sim\",\"formatVersion\":1,\"name\":\"s5bin-vector-1\"}\n";

    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    static bool Throws<T>(Action a) where T : Exception { try { a(); return false; } catch (T) { return true; } catch { return false; } }

    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        var tmp = Path.Combine(Path.GetTempPath(), "s5bin-verify-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try { Body(C, Info, Src, tmp); }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    static void Body(Action<string, bool, string?> C0, Action<string> Info, Func<string, string> Src, string tmp)
    {
        void C(string l, bool c, string? d = "") => C0(l, c, d);
        Info("S5BIN v1 (spec sections 3 to 5, 10, 11) and the clean project folder layout (section 6)");

        // ---------------- key, golden vector ----------------
        C("spec 4.1: V1Key = SHA256(UTF8(\"Studio500.S5BIN.v1.BartlowEnterprisesLtd.2026\")) = 1411f579...4b0a",
            Convert.ToHexString(S5Bin.V1Key).ToLowerInvariant() == "1411f579b47be606e4136db5b1e0b6835a84a19a160ddd3589fa7afa644e4b0a");
        var json = Encoding.UTF8.GetBytes(GoldenJson);
        var t = DateTimeOffset.FromUnixTimeSeconds(1795716000);
        var nonce = Convert.FromHexString("0102030405060708090a0b0c");
        var pay = S5Bin.BuildPay(new[] { ("sim.json", json) });
        C("spec 10: S5PAY plaintext is 97 bytes, sha256 077f5542...3e64", pay.Length == 97 && Sha(pay) == "077f5542a5bf8f87f7c4fd1af8dfe4ebeb52e6d141084e1fd4d7ddfe067b3e64", pay.Length + " " + Sha(pay));
        var enc = S5Bin.Encode(S5Kind.Sim, new[] { ("sim.json", json) }, t, t, nonce);
        C("spec 10 golden vector: kind 2, flags 3, fixed nonce, Brotli q4 reproduces the 152-byte file, sha256 " + GoldenFileSha,
            enc.Length == 152 && Sha(enc) == GoldenFileSha, enc.Length + " " + Sha(enc));
        C("spec 10: auth tag 566e7c871abb27ebd7ba85c64e70099c at offsets 44..59, PayloadLength 88 at offset 60",
            Convert.ToHexString(enc, 44, 16).ToLowerInvariant() == "566e7c871abb27ebd7ba85c64e70099c" && BitConverter.ToUInt32(enc, 60) == 88);
        var golden = Convert.FromHexString(GoldenHex);
        C("spec 10: the published hex is the same file (independent of the writer)", golden.AsSpan().SequenceEqual(enc) && Sha(golden) == GoldenFileSha);
        var dec = S5Bin.Decode(golden);
        C("spec 10: Read of the golden vector returns kind Sim, CreatedUtc = ModifiedUtc = 1795716000 and sim.json (69 bytes, trailing newline)",
            dec.Kind == S5Kind.Sim && dec.CreatedUtc.ToUnixTimeSeconds() == 1795716000 && dec.ModifiedUtc.ToUnixTimeSeconds() == 1795716000
            && dec.Files.Count == 1 && dec.Files[0].Name == "sim.json" && dec.Files[0].Content.AsSpan().SequenceEqual(json) && json.Length == 69);
        var gpath = Path.Combine(tmp, "golden.s5s");
        File.WriteAllBytes(gpath, golden);
        C("spec 10: S5Bin.Read(path) of the golden .s5s (extension matches kind 2)", S5Bin.Read(gpath).Get("sim.json") is { } gj && gj.AsSpan().SequenceEqual(json));
        int refused = 0;
        for (int i = 0; i < golden.Length; i++)
        {
            var b = (byte[])golden.Clone(); b[i] ^= 0x01;
            if (Throws<InvalidDataException>(() => S5Bin.Decode(b))) refused++;
        }
        C("spec 10: flipping any one byte (each of the 152, header and ciphertext) makes Read throw InvalidDataException", refused == golden.Length, refused + " of " + golden.Length);
        var flipPath = Path.Combine(tmp, "flip.s5s");
        var fb = (byte[])golden.Clone(); fb[100] ^= 0x80; File.WriteAllBytes(flipPath, fb);
        string? flipMsg = null; try { S5Bin.Read(flipPath); } catch (InvalidDataException ex) { flipMsg = ex.Message; }
        C("spec 4.3: a tampered file is refused with \"This Studio 500 file is damaged or is not a valid S5BIN v1 file.\"", flipMsg == S5Bin.DamagedMessage, flipMsg);
        C("spec 4.3: truncated (63 bytes), one extra byte, and an empty file are refused",
            Throws<InvalidDataException>(() => S5Bin.Decode(golden[..63])) && Throws<InvalidDataException>(() => S5Bin.Decode([.. golden, 0])) && Throws<InvalidDataException>(() => S5Bin.Decode([])));
        var v2 = (byte[])golden.Clone(); v2[8] = 2;
        string? v2Msg = null; try { S5Bin.Decode(v2); } catch (InvalidDataException ex) { v2Msg = ex.Message; }
        C("spec 3.3: FormatVersion 2 is refused with the newer-version message", v2Msg == "This file is S5BIN version 2, made by a newer Studio 500. This build reads version 1.", v2Msg);
        var k9 = (byte[])golden.Clone(); k9[10] = 9;
        var f1 = (byte[])golden.Clone(); f1[12] = 1;
        C("spec 3.1 / 3.2: unknown kind 9 and Flags != 3 are refused before decryption", Throws<InvalidDataException>(() => S5Bin.Decode(k9)) && Throws<InvalidDataException>(() => S5Bin.Decode(f1)));

        // ---------------- round trip, S5PAY rules ----------------
        var files = new[] { ("b/two.txt", Encoding.UTF8.GetBytes("two")), ("a.json", Encoding.UTF8.GetBytes("{}")), ("empty", Array.Empty<byte>()) };
        var r1 = S5Bin.Encode(S5Kind.Logic, files, t, t); var r2 = S5Bin.Encode(S5Kind.Logic, files, t, t);
        var d1 = S5Bin.Decode(r1);
        C("round trip: random nonce per write (two writes differ), both read back the same entries sorted ordinally",
            !r1.AsSpan(32, 12).SequenceEqual(r2.AsSpan(32, 12)) && !r1.AsSpan().SequenceEqual(r2)
            && string.Join(",", d1.Files.Select(f => f.Name)) == "a.json,b/two.txt,empty" && S5Bin.Decode(r2).Files.Select(f => f.Content.Length).SequenceEqual(new[] { 2, 3, 0 }));
        C("S5PAY names: ../x, a\\b, /abs, C:x, a//b and an empty name are refused on write",
            new[] { "../x", "a\\b", "/abs", "C:x", "a//b", "", "x/" }.All(n => Throws<InvalidDataException>(() => S5Bin.BuildPay(new[] { (n, new byte[1]) }))));
        C("S5PAY: duplicate names are refused on write", Throws<InvalidDataException>(() => S5Bin.BuildPay(new[] { ("a", new byte[1]), ("a", new byte[2]) })));
        var unsorted = new List<byte>(); unsorted.AddRange("S500PAY\0"u8.ToArray()); unsorted.AddRange(BitConverter.GetBytes((ushort)1)); unsorted.AddRange(BitConverter.GetBytes(2u));
        foreach (var n in new[] { "b", "a" }) { unsorted.AddRange(BitConverter.GetBytes((ushort)1)); unsorted.AddRange(Encoding.UTF8.GetBytes(n)); unsorted.AddRange(BitConverter.GetBytes(0u)); }
        C("S5PAY: a payload with out-of-order entries is refused on read", Throws<InvalidDataException>(() => S5Bin.ParsePay(unsorted.ToArray())));

        // ---------------- Write rules ----------------
        var w = S5Bin.Write(Path.Combine(tmp, "case", "Upper.S5S"), S5Kind.Sim, new[] { ("sim.json", json) });
        C("spec rule 7: Write lowercases the extension (Upper.S5S -> Upper.s5s)", w.EndsWith("Upper.s5s", StringComparison.Ordinal) && File.Exists(w));
        C("spec rule 8: no NAME.ext.tmp is left after an atomic write", !File.Exists(w + ".tmp"));
        C("spec rule 6: Write refuses original/ and originals/ (nothing written)",
            Throws<InvalidOperationException>(() => S5Bin.Write(Path.Combine(tmp, "M", "original", "x.s5l"), S5Kind.Logic, files))
            && Throws<InvalidOperationException>(() => S5Bin.Write(Path.Combine(tmp, "M", "originals", "x.s5s"), S5Kind.Sim, files))
            && !Directory.Exists(Path.Combine(tmp, "M", "original")));
        C("spec section 9: Write refuses OneDrive", Throws<InvalidOperationException>(() => S5Bin.Write(Path.Combine(tmp, "OneDrive - Bartlow", "x.s5s"), S5Kind.Sim, files)));
        C("spec 3.1: Write refuses a kind that does not match the extension (.s5l with kind Sim)", Throws<InvalidOperationException>(() => S5Bin.Write(Path.Combine(tmp, "x.s5l"), S5Kind.Sim, files)));
        var wrongKind = Path.Combine(tmp, "wrong.s5l"); File.WriteAllBytes(wrongKind, golden);
        string? wkMsg = null; try { S5Bin.Read(wrongKind); } catch (InvalidDataException ex) { wkMsg = ex.Message; }
        C("spec 3.1: Read refuses a .s5l whose header says kind 2 (wrong kind or renamed)", wkMsg is not null && wkMsg.Contains("Machine Sim", StringComparison.Ordinal), wkMsg);
        var keep = Path.Combine(tmp, "keep.s5s");
        S5Bin.Write(keep, S5Kind.Sim, new[] { ("sim.json", json) }, createdUtc: t, modifiedUtc: t);
        S5Bin.Write(keep, S5Kind.Sim, new[] { ("sim.json", json) });
        var kp = S5Bin.Read(keep);
        C("spec 3: overwrite keeps CreatedUtc from the previous authentic header and updates ModifiedUtc", kp.CreatedUtc == t && kp.ModifiedUtc > t);
        C("spec 8 Sniff: S5BIN, legacy zip .s5l, JSON, .SLC, .RSS (refused), .CSV",
            S5Bin.Sniff(keep) == S5Sniff.S5BinV1 && S5Bin.Sniff(Path.Combine(tmp, "x.RSS")) == S5Sniff.RefusedRss && SniffText(tmp, "a.sim.json", "{\"x\":1}") == S5Sniff.LegacyJson
            && SniffText(tmp, "a.SLC", "START") == S5Sniff.RsLogixSlc && SniffText(tmp, "a.csv", "a,b") == S5Sniff.Csv);
        C("rule 2: a .s5s does not show the sim JSON to a text editor (no \"studio500.sim\" in the bytes)", !File.ReadAllText(keep, Encoding.Latin1).Contains("studio500.sim", StringComparison.Ordinal));

        // ---------------- Logic .s5l ----------------
        var prog = BlankProgram.Create("ML1400", "S5TEST");
        var lp = LogicProject.FromProgram(prog, "S5TEST");
        var s5l = Path.Combine(tmp, "SampleCo", "MachineA", "Logic", "S5TEST.s5l");
        lp.Save(prog, s5l, "verify");
        var s5lBytes = File.ReadAllBytes(s5l);
        C("Logic Save writes S5BIN v1 kind 1 (magic S500BIN, not a PK zip), readable only through S5Bin",
            s5lBytes.AsSpan(0, 8).SequenceEqual("S500BIN\0"u8) && S5Bin.Read(s5l).Kind == S5Kind.Logic && !Throws<InvalidDataException>(() => LogicProjectArchive.ReadManifest(s5l)));
        C("Logic Save: unzip cannot read it and the bytes hide project.json / the SLC text", Throws<InvalidDataException>(() => ZipFile.OpenRead(s5l).Dispose())
            && !File.ReadAllText(s5l, Encoding.Latin1).Contains("studio500.logicproject", StringComparison.Ordinal));
        var (lp2, prog2) = LogicProject.Open(s5l);
        C("Logic reopen of the S5BIN .s5l: same working SLC, not marked legacy", SlcFormat.Write(prog2) == SlcFormat.Write(prog) && !lp2.OpenedLegacyZip);
        var bak = lp2.Save(prog2, s5l, "verify");
        C("Logic Save over an existing .s5l: backup in Logic/backups/NAME.s5l.YYYYMMDD-HHMMSS.bak, also S5BIN",
            bak is not null && Path.GetFileName(Path.GetDirectoryName(bak)!) == "backups" && S5Bin.Sniff(bak) == S5Sniff.S5BinV1, bak);
        // Legacy zip .s5l (Logic 1.7.x): built from the same entries as the S5BIN file.
        var legacy = Path.Combine(tmp, "SampleCo", "MachineA", "work", "OLD.s5l");
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
        var entries = S5Bin.Read(s5l).Files;
        using (var z = ZipFile.Open(legacy, ZipArchiveMode.Create))
            foreach (var (n, c) in entries) { using var s = z.CreateEntry(n).Open(); s.Write(c); }
        var (lpL, progL) = LogicProject.Open(legacy);
        C("legacy zip .s5l still opens (import / migration), marked OpenedLegacyZip with the status \"Opened a legacy file. Save will write the Studio 500 binary format.\"",
            lpL.OpenedLegacyZip && LogicProjectArchive.LegacyOpenedStatus == "Opened a legacy file. Save will write the Studio 500 binary format.");
        var bakL = lpL.Save(progL, legacy, "verify");
        C("legacy zip .s5l Save: the zip is backed up first, then the file is rewritten as S5BIN v1; working SLC sha256 unchanged",
            bakL is not null && File.ReadAllBytes(bakL).AsSpan(0, 2).SequenceEqual("PK"u8) && S5Bin.Sniff(legacy) == S5Sniff.S5BinV1
            && Sha(LogicProjectArchive.WorkingSlcBytes(legacy)) == Sha(entries.First(e => e.Name.StartsWith("program/", StringComparison.Ordinal) && e.Name.EndsWith(".SLC", StringComparison.Ordinal)).Content));
        var cache = LogicProjectArchive.ExtractWorkingSlc(s5l, Path.Combine(tmp, "cache"));
        C("rule 9: the emulator's plain .SLC comes from the run cache, not the Projects folder", cache.StartsWith(Path.Combine(tmp, "cache"), StringComparison.Ordinal)
            && LogicProjectArchive.RunCacheRoot().Contains(Path.Combine("studio500", "run"), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) && !LogicProjectArchive.RunCacheRoot().Contains(Path.Combine("Bartlow", "Projects"), StringComparison.Ordinal));
        C("LogicProject source no longer creates zip entries (ZipArchive / CreateEntry gone); ReadLegacyZip kept for import",
            !Src("Studio500.Ladder/LogicProject.cs").Contains("ZipArchive", StringComparison.Ordinal) && !Src("Studio500.Ladder/LogicProject.cs").Contains("CreateEntry", StringComparison.Ordinal)
            && Src("Studio500.Core/Studio/LogicProjectArchive.cs").Contains("ReadLegacyZip", StringComparison.Ordinal));
        var orig = Path.Combine(tmp, "SampleCo", "MachineA", "original", "X.s5l");
        C("Logic Save refuses original/", Throws<InvalidOperationException>(() => lp2.Save(prog2, orig, "verify")) && !File.Exists(orig));

        // ---------------- Machine Sim .s5s ----------------
        var simJson = "{\"schema\":\"studio500.sim\",\"version\":1,\"processor\":\"1763-L16BWA\",\"devices\":[],\"rules\":[],\"faults\":[]}\n";
        var doc = SimJson.TryParse(simJson, out var se);
        var simDir = Path.Combine(tmp, "SampleCo", "MachineA", "Sim");
        Directory.CreateDirectory(simDir);
        var s5s = Path.Combine(simDir, "S5TEST.s5s");
        SimJson.Save(doc!, s5s);
        C("Machine Sim Save of a .s5s writes S5BIN v1 kind 2 with a sim.json entry", doc is not null && S5Bin.Read(s5s).Kind == S5Kind.Sim && S5Bin.Read(s5s).Get("sim.json") is not null, string.Join("; ", se));
        var back = SimJson.Load(s5s, out var le);
        C("Machine Sim Load of the S5BIN .s5s gives the same document", back is not null && SimJson.Serialize(back) == SimJson.Serialize(doc!), string.Join("; ", le));
        var plain = Path.Combine(simDir, "PLAIN.s5s"); File.WriteAllText(plain, simJson);
        C("legacy plaintext .s5s still opens (import) and is reported as legacy", SimJson.IsLegacyPlainS5s(plain) && SimJson.Load(plain, out _) is not null);
        SimStationFiles.BackupOnSave(plain); SimJson.Save(SimJson.Load(plain, out _)!, plain);
        C("plaintext .s5s Save: backup to Sim/backups/PLAIN.s5s.YYYYMMDD-HHMMSS.bak, then S5BIN", S5Bin.Sniff(plain) == S5Sniff.S5BinV1
            && Directory.GetFiles(Path.Combine(simDir, "backups")).Any(f => Path.GetFileName(f).StartsWith("PLAIN.s5s.", StringComparison.Ordinal) && f.EndsWith(".bak", StringComparison.Ordinal)));
        var withIo = Path.Combine(simDir, "IO.s5s");
        S5Bin.Write(withIo, S5Kind.Sim, new[] { ("sim.json", Encoding.UTF8.GetBytes(simJson)), ("io-config.json", Encoding.UTF8.GetBytes("{}")) });
        SimJson.Save(doc!, withIo);
        C("Machine Sim Save keeps an io-config.json entry already in the .s5s (spec 5.2)", S5Bin.Read(withIo).Get("io-config.json") is { } io && Encoding.UTF8.GetString(io) == "{}");
        var exp = Path.Combine(tmp, "SampleCo", "MachineA", "Exports", "S5TEST.sim.json");
        Directory.CreateDirectory(Path.GetDirectoryName(exp)!);
        SimJson.Save(doc!, exp);
        C("Export Emulator sim (.sim.json) stays plain JSON (explicit export)", File.ReadAllText(exp).Contains("studio500.sim", StringComparison.Ordinal));
        var emu = SimStationFiles.EmulatorSimPath(s5s, Path.Combine(tmp, "cache"));
        C("emulator path for a .s5s: sim.json authenticated and written to the run cache as STEM.sim.json", emu.StartsWith(Path.Combine(tmp, "cache"), StringComparison.Ordinal)
            && emu.EndsWith("S5TEST.sim.json", StringComparison.Ordinal) && SimJson.Load(emu, out _) is not null);
        var badSim = Path.Combine(simDir, "BAD.s5s"); var bb = File.ReadAllBytes(s5s); bb[70] ^= 4; File.WriteAllBytes(badSim, bb);
        C("a tampered .s5s is refused by Machine Sim and by the emulator path", SimJson.Load(badSim, out var be) is null && be.Any(e => e.Contains("damaged", StringComparison.Ordinal))
            && Throws<InvalidDataException>(() => SimStationFiles.EmulatorSimPath(badSim, Path.Combine(tmp, "cache"))));
        C("SimJson.Save source writes .s5s through S5Bin.Write (not File.WriteAllText)", Src("Studio500.Sim/SimDocument.cs").Contains("S5Bin.Write(path, S5Kind.Sim, entries)", StringComparison.Ordinal));

        // ---------------- converter ----------------
        var conv = S5Convert.Convert(MakeLegacy(tmp, entries), Path.Combine(tmp, "SampleCo", "MachineB", "Logic", "CONV.s5l"));
        C("converter: legacy zip .s5l -> S5BIN .s5l, every entry read back byte for byte, working SLC sha256 printed",
            conv.Kind == S5Kind.Logic && S5Bin.Sniff(conv.Output) == S5Sniff.S5BinV1 && conv.Entries.Count == entries.Count && conv.KeySha256 == Sha(entries.First(e => e.Name.EndsWith(".SLC") && e.Name.StartsWith("program/")).Content));
        var sj = Path.Combine(tmp, "conv", "SAMPLE-101.sim.json"); Directory.CreateDirectory(Path.GetDirectoryName(sj)!); File.WriteAllText(sj, simJson);
        var cs = S5Convert.Convert(sj, null);
        C("converter: NAME.sim.json -> NAME.s5s beside it (sim.json = source bytes)", cs.Output.EndsWith("SAMPLE-101.s5s", StringComparison.Ordinal) && S5Bin.Read(cs.Output).Get("sim.json")!.AsSpan().SequenceEqual(File.ReadAllBytes(sj)));
        C("converter: never overwrites, refuses .RSS, refuses original/, refuses an S5BIN input",
            Throws<InvalidOperationException>(() => S5Convert.Convert(sj, null)) && Throws<InvalidOperationException>(() => S5Convert.Convert(TouchFile(tmp, "x.RSS"), null))
            && Throws<InvalidOperationException>(() => S5Convert.Convert(sj, Path.Combine(tmp, "M2", "original", "a.s5s"))) && Throws<InvalidOperationException>(() => S5Convert.Convert(cs.Output, Path.Combine(tmp, "z.s5s"))));
        var inPlace = Path.Combine(tmp, "conv", "PLAIN2.s5s"); File.WriteAllText(inPlace, simJson);
        var ci = S5Convert.Convert(inPlace, null, inPlace: true);
        C("converter --in-place: plaintext .s5s backed up to backups/ then rewritten as S5BIN", ci.Backup is not null && File.ReadAllText(ci.Backup).Contains("studio500.sim", StringComparison.Ordinal) && S5Bin.Sniff(inPlace) == S5Sniff.S5BinV1);
        C("CLI: Studio500.Client s5bin convert | info | verify", Src("Studio500.Client/Program.cs").Contains("args[0] == \"s5bin\"", StringComparison.Ordinal)
            && Src("Studio500.Client/S5BinCommand.cs").Contains("case \"convert\"", StringComparison.Ordinal) && Src("Studio500.Client/S5BinCommand.cs").Contains("case \"verify\"", StringComparison.Ordinal));

        // ---------------- layout ----------------
        var projects = Path.Combine(tmp, "Projects");
        var machine = ProjectLayout.MachineDir(projects, "SampleCo", "STA 9");
        ProjectLayout.EnsureSkeleton(machine);
        C("spec 6: skeleton original/, Logic/, Sim/, View/, Runtime/, Exports/ under <Projects>/<Customer>/<Machine>/",
            ProjectLayout.Subfolders.SequenceEqual(new[] { "original", "Logic", "Sim", "View", "Runtime", "Exports" }) && ProjectLayout.Subfolders.All(s => Directory.Exists(Path.Combine(machine, s))));
        C("spec 6: customer / machine names: empty, .., slashes and \"original\" are refused",
            ProjectLayout.NameProblem("", "machine") is not null && ProjectLayout.NameProblem("..", "machine") is not null && ProjectLayout.NameProblem("a/b", "machine") is not null && ProjectLayout.NameProblem("original", "machine") is not null && ProjectLayout.NameProblem("STATION A", "machine") is null);
        var origSlc = Path.Combine(machine, "original", "STA9.SLC");
        C("Save As default for a program from <Machine>/original/ is <Machine>/Logic/NAME.s5l",
            LogicProject.DefaultProjectPath(projects, "STA9", origSlc) == Path.Combine(machine, "Logic", "STA9.s5l"));
        C("Save As default for the retired work/ folder is also <Machine>/Logic/", LogicProject.DefaultProjectPath(projects, "STA9", Path.Combine(machine, "work", "STA9.SLC")) == Path.Combine(machine, "Logic", "STA9.s5l"));
        C("Save As default with no machine folder is <Projects>/Testing/NAME/Logic/NAME.s5l", LogicProject.DefaultProjectPath(projects, "Demo") == Path.Combine(projects, "Testing", "Demo", "Logic", "Demo.s5l")
            && LogicProject.DefaultProjectPath(projects, "Demo", "/elsewhere/Demo.SLC") == Path.Combine(projects, "Testing", "Demo", "Logic", "Demo.s5l"));
        var now = new DateTime(2026, 11, 26, 14, 5, 6);
        C("Export default for a project in Logic/ is <Machine>/Exports/YYYYMMDD-HHMMSS (never original/)",
            LogicProject.DefaultExportFolder(Path.Combine(machine, "Logic", "STA9.s5l"), now) == Path.Combine(machine, "Exports", "20261126-140506"));
        C("MachineDirOf: Logic/, Sim/, View/, Runtime/, Exports/ and their backups/ map to the machine; other folders do not",
            ProjectLayout.MachineDirOf(Path.Combine(machine, "Sim", "a.s5s")) == machine && ProjectLayout.MachineDirOf(Path.Combine(machine, "Logic", "backups", "a.bak")) == machine
            && ProjectLayout.MachineDirOf(Path.Combine(machine, "original", "a.SLC")) is null);
        var created = LogicProject.CreateInMachine(machine, "STA9", "ML1400", null, null, "verify");
        C("Launcher New Project (Logic): <Machine>/Logic/NAME.s5l written as S5BIN kind 1; a second create is refused",
            created == Path.Combine(machine, "Logic", "STA9.s5l") && S5Bin.Read(created).Kind == S5Kind.Logic && Throws<InvalidOperationException>(() => LogicProject.CreateInMachine(machine, "STA9", "ML1400", null, null, "verify")));
        var simA = Path.Combine(machine, "Sim", "STA9.s5s"); SimJson.Save(doc!, simA);
        File.WriteAllText(Path.Combine(machine, "Sim", "STA9-io-config.json"), "{}");
        C("Machine Sim default for Logic/STA9.s5l is <Machine>/Sim/STA9.s5s (and ListSims looks in Sim/)",
            SimStationFiles.ExistingDefaultSim(created) == simA && SimStationFiles.ListSims(created).FirstOrDefault() == simA && SimStationFiles.DefaultSimPath(created) == simA);
        C("io-config for Logic/STA9.s5l is found in <Machine>/Sim/", SimStationFiles.IoConfigPath(created) == Path.Combine(machine, "Sim", "STA9-io-config.json"));
        C("Machine Sim Save of a .sim.json opened from original/ or work/ targets <Machine>/Sim/STEM.s5s",
            SimStationFiles.NativeSaveTarget(Path.Combine(machine, "work", "STA9-faults.sim.json"), null) == Path.Combine(machine, "Sim", "STA9-faults.s5s"));
        var view = HmiLaunch.CreateViewProject("STA9", machine, "STA9", "127.0.0.1:44838");
        var vp = S5Bin.Read(view);
        C("Launcher New Project (View): <Machine>/View/NAME.s5v, S5BIN kind 3 with manifest.json (folder \".\"), station.json, tags, alarms, users, screens/10-overview.json",
            view == Path.Combine(machine, "View", "STA9.s5v") && vp.Kind == S5Kind.View
            && string.Join(",", vp.Files.Select(f => f.Name)) == "alarms.json,manifest.json,screens/10-overview.json,station.json,tags.json,users.json"
            && Encoding.UTF8.GetString(vp.Get("manifest.json")!).Contains("\"folder\": \".\"", StringComparison.Ordinal)
            && Encoding.UTF8.GetString(vp.Get("manifest.json")!).Contains("View project format 1", StringComparison.Ordinal));
        C("New View Project writes no NAME.hmi.json or NAME/ sidecar; refuses an existing .s5v, 0.0.0.0 and port 44819",
            !Directory.EnumerateFileSystemEntries(Path.Combine(machine, "View")).Any(e => e.EndsWith(".hmi.json", StringComparison.Ordinal) || Directory.Exists(e))
            && Throws<InvalidOperationException>(() => HmiLaunch.CreateViewProject("STA9", machine, null, "127.0.0.1:44838"))
            && Throws<ArgumentException>(() => HmiLaunch.CreateViewProject("V2", machine, null, "0.0.0.0:4840")) && Throws<ArgumentException>(() => HmiLaunch.CreateViewProject("V3", machine, null, "127.0.0.1:44819")));
        C("View .s5v is given only to View 0.3.12 or later; an older View 0.3.11.3+da60627 is told why and not started",
            !HmiLaunch.ViewOpensS5v("0.3.11.3+da60627") && HmiLaunch.ViewOpensS5v("0.3.12.0") && HmiLaunch.ViewOpensS5v("0.4.0") && !HmiLaunch.ViewOpensS5v(null)
            && HmiLaunch.ViewNeedsS5vMessage("x.s5v", "0.3.11.3").Contains("was not started", StringComparison.Ordinal));
        var disc = string.Join("|", new[] { S5Kind.Logic, S5Kind.Sim, S5Kind.View }.Select(k => string.Join(",", ProjectLayout.Discover(projects, k).Select(Path.GetFileName))));
        C("spec 6 discovery: *.s5l in Logic/, *.s5s in Sim/, *.s5v in View/ for every <Customer>/<Machine>/", disc == "STA9.s5l|STA9.s5s|STA9.s5v", disc);
        C("New Project leaves original/ empty (read-only customer source is never written)", !Directory.EnumerateFileSystemEntries(Path.Combine(machine, "original")).Any());

        // ---------------- wiring and wording ----------------
        var npd = Src("Studio500.Launcher/NewProjectDialog.cs");
        C("Launcher New Logic Project: Customer and Machine fields, LogicProject.CreateInMachine, no .s5proj.json",
            npd.Contains("LogicProject.CreateInMachine(", StringComparison.Ordinal) && npd.Contains("Label(\"Customer\")", StringComparison.Ordinal) && !npd.Contains("StudioProject.CreateFolder", StringComparison.Ordinal));
        var vpd = Src("Studio500.Launcher/ViewProjectDialog.cs");
        C("View picker lists View/*.s5v (ProjectLayout.Discover) and New View Project writes the .s5v", vpd.Contains("ProjectLayout.Discover(ProjectsFolder.Current(), Studio500.IO.S5Kind.View)", StringComparison.Ordinal)
            && vpd.Contains("HmiLaunch.CreateViewProject(name, machine,", StringComparison.Ordinal));
        var lw = Src("Studio500.Launcher/LauncherWindow.cs");
        C("Launcher: every View launch path checks ViewCanOpen (.s5v version gate, .s5r never edited)", lw.Split("ViewCanOpen(path)").Length - 1 >= 3);
        C("WorkCopy refusals no longer tell the user to save into work/", !Src("Studio500.Ladder/WorkCopy.cs").Contains("Save As into the work copy", StringComparison.Ordinal));
        var newFiles = new[] { "Studio500.Format/S5Bin.cs", "Studio500.Core/Studio/ProjectLayout.cs", "Studio500.Core/Studio/S5Convert.cs", "Studio500.Client/S5BinCommand.cs", "Studio500.Ladder.Verify/S5BinLayoutChecks.cs" };
        C("no em dash in the S5BIN / layout sources", newFiles.All(f => !Src(f).Contains('\u2014')), string.Join(",", newFiles.Where(f => Src(f).Contains('\u2014'))));
    }

    static S5Sniff SniffText(string dir, string name, string text) { var p = Path.Combine(dir, "sniff-" + name); File.WriteAllText(p, text); return S5Bin.Sniff(p); }
    static string TouchFile(string dir, string name) { var p = Path.Combine(dir, name); File.WriteAllText(p, "x"); return p; }
    static string MakeLegacy(string dir, IReadOnlyList<(string Name, byte[] Content)> entries)
    {
        var p = Path.Combine(dir, "legacy-conv", "LEG.s5l");
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        using var z = ZipFile.Open(p, ZipArchiveMode.Create);
        foreach (var (n, c) in entries) { using var s = z.CreateEntry(n).Open(); s.Write(c); }
        return p;
    }
}
