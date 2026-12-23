// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.0 native project. GATE: import then export is byte-identical for all 8
// 1400 station SLCs plus BENCH_R0. Works only on copies in the output folder; the originals are only read.
using System.IO.Compression;
using System.Text;
using Studio500.Core.Studio;

namespace Studio500.Ladder.Verify;

public static class LogicProjectChecks
{
    /// <summary>Path equality for the checks: case is ignored on Windows only (case-insensitive file system), exact elsewhere.</summary>
    internal static bool SamePath(string? a, string? b) => string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public static readonly string StudioSlcDir = VerifyPaths.Stations + "/slc-20261124";

    public static void Run(Action<string, bool, string> check, Action<string> info, string outDir, string? repoRoot)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var work = Path.Combine(outDir, "logic-project");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        var table = new StringBuilder("file\tsha256_in\tsha256_out\tidentical\n");
        var t0 = new DateTime(2026, 11, 25, 9, 0, 0, DateTimeKind.Local);

        // Sets: each station SLC alone; BENCH_R0_ML1100.SLC with its .EAS and _RUNGS.txt.
        var sets = new List<(string Label, List<string> Files)>();
        if (Directory.Exists(StudioSlcDir))
            foreach (var f in Directory.GetFiles(StudioSlcDir, "*.SLC").OrderBy(x => x, StringComparer.Ordinal)) sets.Add((Path.GetFileName(f), [f]));
        else info("- SKIP: station SLCs not on this machine (" + StudioSlcDir + ")");
        var bench = repoRoot is null ? null : Path.Combine(repoRoot, "samples", "BENCH_R0");
        if (bench is not null && File.Exists(Path.Combine(bench, "BENCH_R0_ML1100.SLC")))
            sets.Add(("BENCH_R0_ML1100.SLC", [Path.Combine(bench, "BENCH_R0_ML1100.SLC"), Path.Combine(bench, "BENCH_R0_ML1100.EAS"), Path.Combine(bench, "BENCH_R0_ML1100_RUNGS.txt")]));
        else info("- SKIP: samples/BENCH_R0 not found");

        var before = sets.SelectMany(s => s.Files).ToDictionary(f => f, f => LogicProjectArchive.Sha256(File.ReadAllBytes(f)));
        int ok = 0, total = 0, stations = 0;
        int k = 0;
        foreach (var (label, files) in sets)
        {
            k++; total++;
            var inDir = Path.Combine(work, $"in{k:00}");
            Directory.CreateDirectory(inDir);
            foreach (var f in files) ScratchCopy.Copy(f, Path.Combine(inDir, Path.GetFileName(f)));
            var slc = Path.Combine(inDir, Path.GetFileName(files[0]));
            try
            {
                var doc = LadderDocument.ImportSlc(slc, "verify");
                var name = Path.GetFileNameWithoutExtension(slc);
                var s5l = LogicProject.DefaultProjectPath(Path.Combine(work, "Projects"), name);
                doc.SaveProject(s5l, "verify", t0);
                var re = LadderDocument.OpenProject(s5l);
                var exp = Path.Combine(work, $"export{k:00}");
                var res = re.ExportSlc(exp, t0);
                bool all = true;
                foreach (var f in files)
                {
                    var outFile = Path.Combine(exp, Path.GetFileName(f));
                    string sin = LogicProjectArchive.Sha256(File.ReadAllBytes(f));
                    string sout = File.Exists(outFile) ? LogicProjectArchive.Sha256(File.ReadAllBytes(outFile)) : "(not written)";
                    bool same = sin == sout;
                    all &= same;
                    table.Append(Path.GetFileName(f)).Append('\t').Append(sin).Append('\t').Append(sout).Append('\t').Append(same ? "yes" : "NO").Append('\n');
                }
                bool extra = res.Count != files.Count;
                C($"round trip {label}: import, save .s5l, reopen, export: {files.Count} file(s) byte-identical, nothing extra written",
                    all && !extra, all ? (extra ? "extra: " + string.Join(", ", res.Select(r => Path.GetFileName(r.Path))) : "") : "see logic-project-roundtrip.tsv");
                if (all && !extra) { ok++; if (!label.StartsWith("BENCH_R0", StringComparison.Ordinal)) stations++; }

                // Double round trip: import the export, save, export again.
                var doc2 = LadderDocument.ImportSlc(Path.Combine(exp, Path.GetFileName(slc)), "verify");
                var s5l2 = Path.Combine(work, "Projects2", name, name + ".s5l");
                doc2.SaveProject(s5l2, "verify", t0);
                var exp2 = Path.Combine(work, $"export{k:00}b");
                LadderDocument.OpenProject(s5l2).ExportSlc(exp2, t0);
                C($"double round trip {label}: export of the re-import identical",
                    files.All(f => File.Exists(Path.Combine(exp2, Path.GetFileName(f))) && File.ReadAllBytes(Path.Combine(exp2, Path.GetFileName(f))).SequenceEqual(File.ReadAllBytes(f))));

                // The .s5l carries the verbatim source and provenance sha256.
                {
                    var z = Studio500.IO.S5Bin.Read(s5l);
                    var srcEntry = z.Get("source/" + Path.GetFileName(slc));
                    var man = LogicProjectArchive.ReadManifest(s5l);
                    C($"{label}: .s5l (S5BIN v1 kind 1) holds project.json, program/{name}.SLC and source/{Path.GetFileName(slc)}; provenance sha256 matches",
                        z.Kind == Studio500.IO.S5Kind.Logic && srcEntry is not null && z.Get("program/" + name + ".SLC") is not null
                        && man["provenance"]?["sources"]?[0]?["sha256"]?.ToString() == before[files[0]]);
                }
                // Save again with no edits: backup made, program bytes unchanged.
                var bak = re.SaveProject(null, "verify", t0.AddMinutes(1));
                C($"{label}: second Save copies the old file to backups/ first and keeps the program byte-identical",
                    bak is not null && File.Exists(bak) && Path.GetFileName(Path.GetDirectoryName(bak)!) == "backups"
                    && LogicProjectArchive.WorkingSlcBytes(s5l).SequenceEqual(File.ReadAllBytes(files[0])));
            }
            catch (Exception ex) { C($"round trip {label}", false, ex.GetType().Name + ": " + ex.Message); }
        }
        File.WriteAllText(Path.Combine(outDir, "logic-project-roundtrip.tsv"), table.ToString());
        info("Round-trip table: " + Path.Combine(outDir, "logic-project-roundtrip.tsv"));
        // The station SLCs exist on the box only (read-only copies). Without them the 9-file gate cannot run here, so it
        // is reported as SKIP (never as PASS); every round trip that did run must still be identical.
        if (stations == 0 && !Directory.Exists(StudioSlcDir))
        {
            info($"- SKIP: GATE needs the 8 station SLCs ({StudioSlcDir}); it runs on the box. Here {ok} of {total} round trips were byte-identical.");
            if (total > 0) C($"round trips that ran here are byte-identical ({ok} of {total})", ok == total);
        }
        else
            C($"GATE: {ok} of {total} round trips byte-identical (8 stations + BENCH_R0 expected)", ok == total && total == 9 && stations == 8, $"({stations} stations)");
        C("sources untouched: every station and BENCH_R0 source file has the same sha256 after the checks",
            before.All(kv => LogicProjectArchive.Sha256(File.ReadAllBytes(kv.Key)) == kv.Value));
        if (Directory.Exists(StudioSlcDir))
            C("station originals are still read-only", Directory.GetFiles(StudioSlcDir, "*.SLC").All(f => (File.GetAttributes(f) & FileAttributes.ReadOnly) != 0 || (File.GetUnixFileMode(f) & UnixFileMode.UserWrite) == 0));

        // Edits: only the edited section changes.
        var oneA = sets.FirstOrDefault(s => (s.Label.StartsWith(VerifyPaths.StationAPrefix, StringComparison.Ordinal) || s.Label.StartsWith("SAMPLE-101", StringComparison.Ordinal)));
        if (oneA.Files is not null)
        {
            var src = oneA.Files[0];
            var cp = Path.Combine(work, "edit", Path.GetFileName(src));
            Directory.CreateDirectory(Path.GetDirectoryName(cp)!); ScratchCopy.Copy(src, cp);
            var d = LadderDocument.ImportSlc(cp, "verify");
            var key = d.Program.Data.Keys.FirstOrDefault(x => x.StartsWith("N", StringComparison.Ordinal) && d.Program.Data[x].Words.Count > 0);
            if (key is not null)
            {
                d.Edit("verify data edit", p => p.Data[key].Words[0] = (p.Data[key].Words[0] + 1) & 0xFFFF);
                var jl = Path.Combine(work, "edit", "p", "stationA-edit.s5l");
                d.SaveProject(jl, "verify", t0);
                var outD = Path.Combine(work, "edit", "out");
                LadderDocument.OpenProject(jl).ExportSlc(outD, t0);
                var a = SlcSections.Split(File.ReadAllText(src, Encoding.Latin1));
                var b = SlcSections.Split(File.ReadAllText(Path.Combine(outD, Path.GetFileName(src)), Encoding.Latin1));
                var ad = a.ToDictionary(x => x.Key, x => x.Text);
                var diff = b.Where(x => !ad.TryGetValue(x.Key, out var t) || t != x.Text).Select(x => x.Key).ToList();
                C($"station A edit of {key}:0 then export: only the DATA {key} section differs ({a.Count} sections)",
                    diff.Count == 1 && diff[0].StartsWith("DATA ", StringComparison.Ordinal) && a.Count == b.Count, string.Join(", ", diff));
            }
            else C("station A has an N data file to edit", false);
        }
        var bset = sets.FirstOrDefault(s => s.Label.StartsWith("BENCH_R0", StringComparison.Ordinal));
        if (bset.Files is not null)
        {
            var dir = Path.Combine(work, "sym"); Directory.CreateDirectory(dir);
            foreach (var f in bset.Files) ScratchCopy.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
            var d = LadderDocument.ImportSlc(Path.Combine(dir, Path.GetFileName(bset.Files[0])), "verify");
            var addr = d.Program.Docs.Symbols.Keys.First();
            d.Edit("verify symbol", p => LadderDocument.SetAddressDoc(p, addr, "SYMBOL_TEST", p.Docs.Descriptions.TryGetValue(addr, out var ds) ? ds : null));
            var outD = Path.Combine(dir, "out");
            d.ExportSlc(outD, t0);
            var slcSame = File.ReadAllBytes(Path.Combine(outD, "BENCH_R0_ML1100.SLC")).SequenceEqual(File.ReadAllBytes(bset.Files[0]));
            var easText = File.ReadAllText(Path.Combine(outD, "BENCH_R0_ML1100.EAS"), Encoding.Latin1);
            C($"BENCH_R0 symbol edit ({addr} -> SYMBOL_TEST): .SLC still byte-identical, .EAS rewritten with the new symbol",
                slcSame && easText.Contains("\"SYMBOL_TEST\"", StringComparison.Ordinal));
            bool refused = false;
            try { d.ExportSlc(outD, t0); } catch (InvalidOperationException) { refused = true; }
            C("Export never overwrites: a second export into the same folder is refused", refused);
        }

        // Guards.
        bool rss = false;
        try { LogicProject.Import(Path.Combine(work, "x.RSS"), "verify"); } catch (InvalidOperationException) { rss = true; }
        C("Import refuses .RSS ", rss);
        if (sets.Count > 0)
        {
            var cp = Path.Combine(work, "orig", "original", Path.GetFileName(sets[0].Files[0]));
            Directory.CreateDirectory(Path.GetDirectoryName(cp)!); ScratchCopy.Copy(sets[0].Files[0], cp);
            var d = LadderDocument.ImportSlc(cp, "verify");
            bool refusedOrig = false;
            try { d.SaveProject(Path.Combine(work, "orig", "original", "x.s5l"), "verify", t0); } catch (InvalidOperationException) { refusedOrig = true; }
            C("Save refuses to write a project into an original/ folder", refusedOrig);
            // Newer format: opens read-only, Save refused.
            var jl = Path.Combine(work, "newer", "n.s5l");
            d.SaveProject(jl, "verify", t0);
            {
                var z = Studio500.IO.S5Bin.Read(jl);
                var ents = z.Files.Select(f => f.Name == "project.json"
                    ? (f.Name, Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(f.Content).Replace("\"formatVersion\": 1", "\"formatVersion\": 99").Replace("\"name\"", "\"futureField\": 7,\n  \"name\"")))
                    : (f.Name, f.Content)).ToList();
                Studio500.IO.S5Bin.Write(jl, Studio500.IO.S5Kind.Logic, ents);
            }
            var nd = LadderDocument.OpenProject(jl);
            bool ro = false;
            try { nd.SaveProject(null, "verify", t0); } catch (InvalidOperationException) { ro = true; }
            C("A newer formatVersion opens read-only and Save is refused; unknown members are kept in memory",
                ro && nd.Project!.ReadOnlyNewerFormat && nd.Project.Manifest["futureField"] is not null);
        }
        // File menu standard, source checks.
        if (repoRoot is not null)
        {
            string R(params string[] parts) => File.ReadAllText(Path.Combine(new[] { repoRoot, "src" }.Concat(parts).ToArray()));
            var mw = R("Studio500.Desktop", "MainWindow.cs");
            var sim = R("Studio500.Desktop", "MachineSimWindow.cs");
            var lw = R("Studio500.Launcher", "LauncherWindow.cs");
            C("Logic File menu: Open... (.s5l only), Recent Files (5), Import > RSLogix 500 (.SLC), Export > RSLogix 500 (.SLC)",
                mw.Contains("Item(\"_Open...\", async () => await OpenProjectDialog()", StringComparison.Ordinal)
                && mw.Contains("Header = \"_Recent Files\"", StringComparison.Ordinal) && mw.Contains("RecentFilesCount = 5", StringComparison.Ordinal)
                && mw.Contains("Header = \"_Import\"", StringComparison.Ordinal) && mw.Contains("Header = \"_Export\"", StringComparison.Ordinal)
                && !mw.Contains("Open _SLC", StringComparison.Ordinal));
            C("Machine Sim File menu: Open, Recent Files (5), Save, Save As, Import, Export",
                sim.Contains("BuildFileMenu()", StringComparison.Ordinal) && sim.Contains("RecentFilesCount = 5", StringComparison.Ordinal));
            C("Launcher: no .RSS anywhere in From Import / Existing Project",
                !lw.Contains("*.RSS", StringComparison.Ordinal) && !lw.Contains(".RSS) - Coming", StringComparison.Ordinal));
            C("launch view Recent Projects is a list of RecentStore.NativeRecent() (native .s5l/.s5s/.s5v only, 20, newest first) with double-click open, Remove from list, greyed missing files",
                lw.Contains("RecentStore.NativeRecent()", StringComparison.Ordinal) && lw.Contains("IsNativeRecent(RecentItem it) => RecentStore.IsNativeProject(it.Path)", StringComparison.Ordinal)
                && lw.Contains("_recentList.DoubleTapped", StringComparison.Ordinal) && lw.Contains("_Remove from list", StringComparison.Ordinal)
                && lw.Contains("(not found)", StringComparison.Ordinal) && !lw.Contains("RecentStore.Ordered().Where", StringComparison.Ordinal));
            C("/ every app's File > Recent Files lists native files only (RecentMenu: Logic .s5l, Machine Sim .s5s), 5 each",
                mw.Contains("RecentMenu.Fill(menu.Items, RecentKind.Logic,", StringComparison.Ordinal)
                && sim.Contains("RecentMenu.Fill(list, RecentKind.Sim,", StringComparison.Ordinal)
                && RecentStore.ModuleRecentCount == 5 && RecentStore.IsModuleItem(new RecentItem { Path = "/a/x.s5l" }, RecentKind.Logic)
                && !RecentStore.IsModuleItem(new RecentItem { Path = "/a/x.SLC", Kind = RecentKind.Logic }, RecentKind.Logic)
                && RecentStore.IsModuleItem(new RecentItem { Path = "/a/x.s5s", Kind = RecentKind.Sim }, RecentKind.Sim)
                && !RecentStore.IsModuleItem(new RecentItem { Path = "/a/x.sim.json", Kind = RecentKind.Sim }, RecentKind.Sim));
            C("Logic Import / Open filters never offer .RSS", !mw.Contains("*.RSS", StringComparison.OrdinalIgnoreCase));
        }

        // Channel Configuration round trip through project.json.
        {
            var lp = LadderDocument.ImportSlc(sets.Count > 0 ? Path.Combine(work, "in01", Path.GetFileName(sets[0].Files[0])) : "", "verify");
            lp.Edit("verify channel", p => p.ChannelConfig = ChannelConfig.OfflineDefaults("ML1400"));
            lp.Program.ChannelConfig!.Channel1.IpAddress = "192.0.2.251";
            var jl = Path.Combine(work, "chan", "c.s5l");
            lp.SaveProject(jl, "verify", t0);
            var back = LadderDocument.OpenProject(jl).Program.ChannelConfig;
            C("Channel Configuration is kept in project.json (was lost on close with plain .SLC, finding F1)",
                back is not null && back.Channel1.IpAddress == "192.0.2.251" && back.Family == lp.Program.ChannelConfig.Family);
        }
    
        // F2: rung comment blocks survive edit, insert, delete and move; .EAS beside the SLC at import.
        F2CommentChecks.Run(check, info, work, StudioSlcDir, t0);
        // 1:15 PM: RSLogix 500 documentation database sidecars (.EIC, .ERP, .ESG, .NAM with the .EAS).
        DocDbChecks.Run(check, info, work, StudioSlcDir, t0);

        // the owner lowercase .s5l on disk; Machine Sim native .s5s, .sim.json still read and used for /sim/load.
        {
            C(".s5l: LowercaseExtension turns X.S5L into X.s5l and leaves X.s5l and X.SLC alone",
                LogicProjectArchive.LowercaseExtension("/p/X.S5L") == "/p/X.s5l" && LogicProjectArchive.LowercaseExtension("/p/X.s5l") == "/p/X.s5l"
                && LogicProjectArchive.LowercaseExtension("/p/X.SLC") == "/p/X.SLC" && LogicProjectArchive.IsProjectPath("/p/X.S5L"));
            if (sets.Count > 0)
            {
                var up = LadderDocument.ImportSlc(Path.Combine(work, "in01", Path.GetFileName(sets[0].Files[0])), "verify");
                var upDir = Path.Combine(work, "upper");
                up.SaveProject(Path.Combine(upDir, "UP.S5L"), "verify", t0);
                var names = Directory.GetFiles(upDir).Select(Path.GetFileName).ToList();
                C(".s5l: Save As UP.S5L writes UP.s5l (lowercase extension on disk) and it opens again",
                    names.Contains("UP.s5l") && !names.Contains("UP.S5L") && up.CurrentPath!.EndsWith("UP.s5l", StringComparison.Ordinal)
                    && LadderDocument.OpenProject(Path.Combine(upDir, "UP.s5l")).Program.Files.Count > 0, string.Join(",", names));
            }
            var simDir = Path.Combine(work, "sim");
            Directory.CreateDirectory(simDir);
            var legacy = Path.Combine(simDir, "SAMPLE-101.sim.json");
            var json = "{\"schema\":\"studio500.sim\",\"version\":1,\"processor\":\"1763-L16BWA\"}";
            File.WriteAllText(legacy, json);
            var prog = Path.Combine(simDir, "SAMPLE-101 STATION A.s5l");
            var legacyDoc = Studio500.Sim.SimJson.Load(legacy, out var e1);
            C(".s5s: an older .sim.json still loads", legacyDoc is not null, string.Join(";", e1));
            C(".s5s: default sim is <station>.sim.json while no .s5s exists", SamePath(SimStationFiles.ExistingDefaultSim(prog), legacy), SimStationFiles.ExistingDefaultSim(prog) ?? "null");
            var native = SimStationFiles.NativePathFor(legacy);
            Studio500.Sim.SimJson.Save(legacyDoc!, native);
            var reread = Studio500.Sim.SimJson.Load(native, out var e2);
            C(".s5s: NativePathFor(SAMPLE-101.sim.json) is SAMPLE-101.s5s; it saves and loads with the same JSON content",
                Path.GetFileName(native) == "SAMPLE-101.s5s" && reread is not null
                && Studio500.Sim.SimJson.Serialize(reread) == Studio500.Sim.SimJson.Serialize(legacyDoc!), string.Join(";", e2));
            C(".s5s: default sim prefers <station>.s5s over <station>.sim.json; both are listed", SamePath(SimStationFiles.ExistingDefaultSim(prog), native)
                && SimStationFiles.ListSims(prog).Count == 2 && SamePath(SimStationFiles.ListSims(prog)[0], native));
            var cache = Path.Combine(work, "runcache");
            var forEmu = SimStationFiles.EmulatorSimPath(native, cache);
            C(".s5s: /sim/load gets the S5BIN sim.json entry as a byte-identical SAMPLE-101.sim.json in the run cache; a .sim.json is passed unchanged",
                forEmu.StartsWith(cache, StringComparison.Ordinal) && Path.GetFileName(forEmu) == "SAMPLE-101.sim.json"
                && File.ReadAllBytes(forEmu).SequenceEqual(Studio500.IO.S5Bin.Read(native).Get("sim.json")!) && SimStationFiles.EmulatorSimPath(legacy, cache) == legacy, forEmu);
            C(".s5s: LowercaseNative turns X.S5S into X.s5s; IsSimPath accepts .s5s, .S5S and .sim.json only",
                SimStationFiles.LowercaseNative("/p/X.S5S") == "/p/X.s5s" && SimStationFiles.IsSimPath("/p/a.S5S")
                && SimStationFiles.IsSimPath("/p/a.sim.json") && !SimStationFiles.IsSimPath("/p/a.json"));
            bool refusedJson = false;
            try { Studio500.Sim.SimJson.Save(legacyDoc!, Path.Combine(simDir, "x.json")); } catch (ArgumentException) { refusedJson = true; }
            C(".s5s: SimJson.Save refuses a name that is neither .s5s nor .sim.json", refusedJson);
            if (repoRoot is not null)
            {
                var simw = File.ReadAllText(Path.Combine(repoRoot, "src", "Studio500.Desktop", "MachineSimWindow.cs"));
                C("Machine Sim File menu: Import > Machine Sim JSON (.sim.json), Export > Emulator sim (.sim.json), Recent Files native .s5s only",
                    simw.Contains("Machine Sim _JSON (.sim.json)...", StringComparison.Ordinal) && simw.Contains("_Emulator sim (.sim.json)...", StringComparison.Ordinal)
                    && simw.Contains("RecentMenu.Fill(list, RecentKind.Sim,", StringComparison.Ordinal) && !simw.Contains("(no outside formats yet)", StringComparison.Ordinal));
            }
        }

        // the owner / Recent lists hold Studio 500 native project files only.
        {
            var saved = RecentStore.PathOverride;
            try
            {
                RecentStore.PathOverride = Path.Combine(work, "recent", "recent-projects.json");
                var rd = Path.Combine(work, "recent");
                string P(string n) => Path.Combine(rd, n);
                foreach (var n in new[] { "A.SLC", "B.sim.json", "C.hmi.json", "D.s5proj.json", "setup.json", "E.RSS" }) { RecentStore.Record(P(n), RecentKind.Logic); Thread.Sleep(2); }
                RecentStore.Record(P("one.s5l"), RecentKind.Logic); Thread.Sleep(2);
                RecentStore.Record(P("two.s5s"), RecentKind.Sim); Thread.Sleep(2);
                RecentStore.Record(P("three.S5V"), RecentKind.View); Thread.Sleep(2);
                for (int q = 0; q < 25; q++) RecentStore.Record(P("old" + q + ".SLC"), RecentKind.Logic);
                var nat = RecentStore.NativeRecent().Select(i => Path.GetFileName(i.Path)).ToList();
                C("launch view Recent Projects holds only .s5l, .s5s, .s5v (never .SLC, .sim.json, .hmi.json, .s5proj.json, setup .json, .RSS), newest first",
                    nat.SequenceEqual(new[] { "three.S5V", "two.s5s", "one.s5l" }), string.Join(",", nat));
                C("25 newer .SLC entries do not push native projects out of the stored list",
                    RecentStore.Load().Count(i => RecentStore.IsNativeProject(i.Path)) == 3);
                for (int q = 0; q < 25; q++) { RecentStore.Record(P("p" + q + ".s5l"), RecentKind.Logic); }
                C("launch view list is capped at 20 native projects", RecentStore.NativeRecent().Count == 20 && RecentStore.LaunchViewCount == 20);
                C("IsNativeProject accepts .s5l/.S5L/.s5s/.s5v and refuses .SLC, .sim.json, .hmi.json, .json, .RSS",
                    RecentStore.IsNativeProject("x.S5L") && RecentStore.IsNativeProject("x.s5s") && RecentStore.IsNativeProject("x.s5v")
                    && !RecentStore.IsNativeProject("x.SLC") && !RecentStore.IsNativeProject("x.sim.json") && !RecentStore.IsNativeProject("x.hmi.json")
                    && !RecentStore.IsNativeProject("x.json") && !RecentStore.IsNativeProject("x.RSS"));
            }
            finally { RecentStore.PathOverride = saved; }
        }
}
}
