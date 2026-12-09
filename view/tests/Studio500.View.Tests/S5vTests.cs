using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>s5v: 0.3.12 View project (.s5v, kind 3), compiled runtime (.s5r, kind 4) and S5BIN .s5l reading.
/// Migrate of the repo Sample-Station (its 20 files packed byte-identical, the legacy files only read), Open / Save
/// round trip with backups, Compile (validate first, runtime.json, hashes, lossless content), runtime load, Designer
/// refusal of .s5r, lossless Runtime Restore (.s5v -> .s5r -> .s5v), Logic/ link base, and a .s5l re-packed as S5BIN kind 1. Temp folders only.
/// Usage: Studio500.View.Tests s5v [projectFolder] [path.s5l]</summary>
static class S5vTests
{
    static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    static string Sha(string f) => Hex(SHA256.HashData(File.ReadAllBytes(f)));
    static string TreeSha(string dir) => string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
        .OrderBy(x => x, StringComparer.Ordinal).Select(f => Path.GetRelativePath(dir, f) + " " + Sha(f)));
    static Exception? Try(Action a) { try { a(); return null; } catch (Exception e) { return e; } }

    public static void Run(Action<bool, string> Check, string projectFolder, string s5l1a)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-s5v-" + Guid.NewGuid().ToString("N")[..8]);
        var oldCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Path.Combine(root, "cache"));
        var shipped = Path.GetFullPath(Path.Combine(projectFolder, ".."));
        var legacyMan = Path.Combine(shipped, "Sample-Station.hmi.json");
        var legacyDir = Path.Combine(shipped, "Sample-Station");
        var before = TreeSha(legacyDir) + Sha(legacyMan);
        try
        {
            var machine = Path.Combine(root, "Projects", "Plant", "MACHINE 1");
            foreach (var d in new[] { "original", "Logic", "Sim", "View" }) Directory.CreateDirectory(Path.Combine(machine, d));
            var s5v = Path.Combine(machine, "View", "Sample-Station.s5v");

            // ---- Migrate
            var (mp, n) = ViewFile.Migrate(legacyMan, s5v);
            Check(mp == s5v && File.Exists(s5v), "--migrate Sample-Station.hmi.json --out View/Sample-Station.s5v writes the .s5v");
            var pay = S5Bin.Read(s5v);
            var legacyFiles = Directory.GetFiles(legacyDir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Check(pay.Kind == S5Kind.View && n == legacyFiles.Count + 1 && pay.Files.Count == n, $"kind 3, {n} entries = manifest.json + the {legacyFiles.Count} legacy folder files");
            foreach (var f in legacyFiles.Where(f => !(pay.Get(Path.GetRelativePath(legacyDir, f).Replace('\\', '/')) is byte[] b0 && b0.SequenceEqual(File.ReadAllBytes(f)))))
                Console.WriteLine("  differs or missing: " + Path.GetRelativePath(legacyDir, f) + "  entries: " + string.Join(",", pay.Files.Select(x => x.Name)));
            int same = legacyFiles.Count(f => pay.Get(Path.GetRelativePath(legacyDir, f).Replace('\\', '/')) is byte[] b && b.SequenceEqual(File.ReadAllBytes(f)));
            Check(same == legacyFiles.Count && legacyFiles.Count == 19, $"all {same}/19 Sample-Station/ folder files packed byte-identical (station, tags, alarms, users, help, states, flags, sequences, 9 screens, 2 popups); with the manifest that is the 20 Sample-Station files");
            var man = JsonNode.Parse(pay.Get("manifest.json")!)!.AsObject();
            var legacyNode = JsonNode.Parse(File.ReadAllText(legacyMan))!.AsObject();
            Check((string?)man["folder"] == "." && man.Where(kv => kv.Key != "folder").All(kv => JsonNode.DeepEquals(kv.Value, legacyNode[kv.Key])) && man.Count == legacyNode.Count, "manifest.json = Sample-Station.hmi.json with \"folder\": \".\"");
            var raw = Encoding.Latin1.GetString(File.ReadAllBytes(s5v));
            Check(raw.StartsWith("S500BIN\0") && !raw.Contains("Sample-Station") && !raw.Contains("tags.json") && !raw.Contains("\"station\""), "the .s5v on disk is not readable text (no names, no JSON)");
            Check(TreeSha(legacyDir) + Sha(legacyMan) == before, "--migrate did not touch the legacy source");
            Check(Directory.GetFileSystemEntries(Path.Combine(machine, "View")).Length == 1, "View/ holds only Sample-Station.s5v (no sidecar tree)");
            var ex = Try(() => ViewFile.Migrate(legacyMan, s5v));
            Check(ex is IOException && ex.Message.Contains("never overwrites"), "--migrate refuses an existing --out");
            ex = Try(() => ViewFile.Migrate(s5v, Path.Combine(root, "x.s5v")));
            Check(ex is ArgumentException, "--migrate refuses a .s5v source");
            ex = Try(() => ViewFile.Migrate(legacyMan, Path.Combine(root, "x.hmi.json")));
            Check(ex is ArgumentException, "--migrate refuses an --out that is not .s5v");
            var mf = ViewFile.Migrate(legacyDir, Path.Combine(root, "from-folder.s5v"));
            Check(S5Bin.Read(mf.Path).Files.Count == n, "--migrate also takes the project folder");

            // ---- Open
            var sp = StationProject.Open(s5v);
            Check(sp.Tags.Count == 60 && sp.Screens.Count == 11 && sp.Alarms.Count == 5 && sp.Validate().Count == 0, "StationProject.Open(.s5v): 60 tags, 11 screens/popups, 5 alarm defs, 0 errors");
            Check(sp.ContainerPath == s5v && sp.Folder.StartsWith(Path.Combine(root, "cache", "studio500", "run")) && sp.LoadNotes.Count == 0, "unpacked into the run cache ($XDG_CACHE_HOME/studio500/run), no load notes");
            var e = EditableProject.Load(s5v);
            Check(e.S5vPath == s5v && !e.Legacy && e.Screens.Count == 11 && e.Tags.Count == 60 && e.LinkBase == Path.Combine(machine, "View"), "EditableProject.Load(.s5v): S5vPath set, not legacy, link base = View/");
            var le = EditableProject.Load(legacyMan);
            Check(le.Legacy && le.S5vPath is null && ViewFile.LegacyOpenedNote == "Opened a legacy file. Save will write the Studio 500 binary format.", "a legacy .hmi.json opens as Legacy (status: \"Opened a legacy file. Save will write the Studio 500 binary format.\")");

            // ---- Save round trip
            var created = pay.CreatedUtc;
            Thread.Sleep(1100);
            e.Manifest.Title = "SAMPLE STATION (edited)";
            e.Station.Title = "SAMPLE STATION (edited)";
            var bak = ViewFile.SaveS5v(e, s5v, new DateTime(2026, 11, 26, 14, 30, 0));
            Check(bak == Path.Combine(machine, "View", "backups", "Sample-Station.s5v.20261126-143000.bak") && File.Exists(bak), "Save backs up the old .s5v to View/backups/Sample-Station.s5v.20261126-143000.bak");
            Check(S5Bin.Read(bak).Get("tags.json")!.SequenceEqual(File.ReadAllBytes(Path.Combine(legacyDir, "tags.json"))), "the backup is the previous S5BIN file");
            var pay2 = S5Bin.Read(s5v);
            Check(pay2.CreatedUtc == created && pay2.ModifiedUtc > created, "Save keeps CreatedUtc, updates ModifiedUtc");
            var e2 = EditableProject.Load(s5v);
            Check(e2.Manifest.Title == "SAMPLE STATION (edited)" && e2.Station.Title == "SAMPLE STATION (edited)" && e2.Screens.Count == 11 && e2.Tags.Count == 60, "reopen after Save: the edit is there, 11 screens, 60 tags");
            Check((string?)JsonNode.Parse(pay2.Get("manifest.json")!)!["folder"] == "." && pay2.Files.All(f => f.Name == "manifest.json" || f.Name.EndsWith(".json")), "saved manifest.json has \"folder\": \".\"; entries are the project JSON");
            Check(Directory.GetFileSystemEntries(Path.Combine(machine, "View")).Select(Path.GetFileName).OrderBy(x => x).SequenceEqual(["Sample-Station.s5v", "backups"]), "View/ holds only Sample-Station.s5v and backups/ after Save");
            Check(StationProject.Open(s5v).Validate().Count == 0, "saved .s5v validates with 0 errors");
            // Save of a legacy project writes a .s5v (Save As)
            var le2 = EditableProject.Load(legacyMan);
            var asPath = Path.Combine(root, "Projects", "saveas", "Sample-Station.s5v");
            ViewFile.SaveS5v(le2, asPath);
            Check(File.Exists(asPath) && le2.S5vPath == asPath && !le2.Legacy && TreeSha(legacyDir) + Sha(legacyMan) == before, "Save As of a legacy project writes Sample-Station.s5v and leaves the legacy files untouched");
            ex = Try(() => ViewFile.SaveS5v(e2, Path.Combine(machine, "original", "x.s5v")));
            Check(ex is InvalidOperationException, "Save into original/ is refused");
            Environment.SetEnvironmentVariable("STUDIO500_VIEW_APP_TREE", Path.Combine(root, ViewLegacyNames.InstallFolder));
            ex = Try(() => ViewFile.SaveS5v(e2, Path.Combine(root, ViewLegacyNames.InstallFolder, "projects", "x.s5v")));
            Environment.SetEnvironmentVariable("STUDIO500_VIEW_APP_TREE", null);
            Check(ex is InvalidOperationException && ex.Message.Contains("installed"), "Save under the legacy install folder (the installed app) is refused");

            // ---- New Project path rules
            Check(ViewFile.NewProjectPath(machine, "STA-0XX") == Path.Combine(machine, "View", "STA-0XX.s5v"), "New Project in a machine folder -> <Machine>/View/NAME.s5v");
            Check(ViewFile.NewProjectPath(Path.Combine(machine, "View"), "STA-0XX") == Path.Combine(machine, "View", "STA-0XX.s5v"), "New Project in a View/ folder -> View/NAME.s5v");
            Check(ViewFile.NewProjectPath(Path.Combine(root, "Projects", "Plant"), "NEWMACH") == Path.Combine(root, "Projects", "Plant", "NEWMACH", "View", "NEWMACH.s5v"), "New Project in a customer folder -> <Customer>/NAME/View/NAME.s5v");
            Check(Try(() => ViewFile.NewProjectPath(machine, "Sample-Station")) is IOException, "New Project refuses an existing NAME.s5v");
            var np = NewProject.Create(new NewProjectOptions { Name = "NEWMACH", Location = Path.Combine(root, "Projects", "Plant") });
            var npPath = ViewFile.NewProjectPath(Path.Combine(root, "Projects", "Plant"), "NEWMACH");
            ViewFile.SaveS5v(np, npPath);
            var npPay = S5Bin.Read(npPath);
            Check(new[] { "manifest.json", "station.json", "tags.json", "alarms.json", "users.json" }.All(x => npPay.Get(x) is not null) && StationProject.Open(npPath).Station.Station == "NEWMACH", "New Project writes NEWMACH/View/NEWMACH.s5v with the required entries; it opens");

            // ---- Compile
            var built = new DateTimeOffset(2026, 11, 26, 19, 0, 0, TimeSpan.Zero);
            // link the .s5v to a Logic project first (relative to View/), to see it stripped
            var linked = S5Bin.Read(s5v).Files.Select(f =>
            {
                if (f.Name != "station.json") return f;
                var o = JsonNode.Parse(f.Item2)!.AsObject();
                o["plcProjectFile"] = "../Logic/MACHINE-1_261110.s5l"; o["plcProjectSha256"] = new string('a', 64); o["plcProjectSynced"] = "2026-11-26 14:00";
                return (f.Name, Encoding.UTF8.GetBytes(o.ToJsonString()));
            }).ToList();
            S5Bin.Write(s5v, S5Kind.View, linked);
            var el = EditableProject.Load(s5v);
            Check(PlcLink.ResolvePath(el) == Path.Combine(machine, "Logic", "MACHINE-1_261110.s5l"), "a relative plcProjectFile resolves from the .s5v's folder (View/../Logic/...)");
            Check(ViewFile.LogicBrowseFolder(el) == Path.Combine(machine, "Logic"), "Station > PLC project file Browse... starts in the sibling <Machine>/Logic/");
            Check(ViewFile.LogicBrowseFolder(EditableProject.Load(legacyMan)) is string lb && Directory.Exists(lb), "Browse... start for a legacy project is an existing folder");
            var srcBytes = File.ReadAllBytes(s5v);
            var r = ViewFile.Compile(s5v, null, "0.3.12+test", built);
            var s5r = Path.Combine(machine, "Runtime", "Sample-Station.s5r");
            Check(r.Path == s5r && File.Exists(s5r), "--compile View/Sample-Station.s5v -> <Machine>/Runtime/Sample-Station.s5r (default)");
            var rp = S5Bin.Read(s5r);
            var rt = JsonNode.Parse(rp.Get("runtime.json")!)!.AsObject();
            Check(rp.Kind == S5Kind.Runtime, "the .s5r is S5BIN kind 4");
            Check((string?)rt["format"] == "studio500.viewruntime" && (int?)rt["formatVersion"] == 1 && (string?)rt["station"] == "Sample-Station" && (string?)rt["title"] == "SAMPLE STATION (edited)" && (string?)rt["builderApp"] == "Studio 500 View" && (string?)rt["builderVersion"] == "0.3.12+test" && (string?)rt["sourceName"] == "Sample-Station.s5v", "runtime.json: format, formatVersion 1, station, title, builderApp, builderVersion, sourceName");
            Check((string?)rt["builtUtc"] == "2026-11-26T19:00:00Z", "runtime.json builtUtc = 2026-11-26T19:00:00Z");
            Check((string?)rt["sourceSha256"] == Hex(SHA256.HashData(srcBytes)) && (string?)rt["sourcePaySha256"] == Hex(SHA256.HashData(S5Bin.PayBytes(S5Bin.ReadBytes(srcBytes)))) && r.SourceSha256.Length == 64, "runtime.json sourceSha256 = sha256 of the .s5v bytes, sourcePaySha256 = sha256 of its S5PAY plaintext (lowercase hex)");
            var rst = JsonNode.Parse(rp.Get("station.json")!)!.AsObject();
            Check((string?)rst["plcProjectFile"] == "../Logic/MACHINE-1_261110.s5l" && (string?)rst["plcProjectSha256"] == new string('a', 64) && (string?)rst["plcProjectSynced"] == "2026-11-26 14:00", "the .s5r keeps the Logic link (nothing stripped, so Restore is lossless)");
            var srcPay = S5Bin.ReadBytes(srcBytes);
            Check(rp.Files.Count == srcPay.Files.Count + 1 && srcPay.Files.All(f => rp.Get(f.Name) is byte[] b && b.SequenceEqual(f.Item2)), $"the .s5r carries all {srcPay.Files.Count} .s5v entries byte for byte, plus runtime.json");
            var rsp = StationProject.Open(s5r);
            Check(rsp.Tags.Count == 60 && rsp.Screens.Count == 11 && rsp.Validate().Count == 0 && rsp.ContainerPath == s5r, "StationProject.Open(.s5r): 60 tags, 11 screens/popups, 0 errors (the panel runtime loads it)");
            ex = Try(() => EditableProject.Load(s5r));
            Check(ex is InvalidOperationException && ex.Message.Contains("compiled runtime") && ex.Message.Contains("open the .s5v source") && ex.Message.Contains("File > Restore from Runtime..."), "the Designer refuses to edit a .s5r and points to Restore from Runtime: " + ex?.Message);
            var r2 = ViewFile.Compile(s5v, null, "0.3.12+test");
            Check(r2.Backup is string rb && rb.StartsWith(Path.Combine(machine, "Runtime", "backups", "Sample-Station.s5r.")) && File.Exists(rb), "re-Compile backs up the old .s5r to Runtime/backups/Sample-Station.s5r.*.bak");
            var outP = Path.Combine(root, "elsewhere", "panel.s5r");
            Check(ViewFile.Compile(s5v, outP, "t").Path == outP && File.Exists(outP), "--compile --out DEST.s5r writes DEST");
            ex = Try(() => ViewFile.Compile(s5r, null, "t"));
            Check(ex is ArgumentException, "--compile refuses a .s5r input");
            ex = Try(() => ViewFile.Compile(legacyMan, null, "t"));
            Check(ex is ArgumentException && ex.Message.Contains("--migrate"), "--compile refuses a legacy .hmi.json (migrate first)");
            // a project with validation errors is not compiled
            var bad = S5Bin.Read(s5v).Files.Select(f => f.Name == "tags.json" ? (f.Name, Encoding.UTF8.GetBytes("[{\"address\":\"N7:200\",\"name\":\"no citation\"}]")) : f).ToList();
            var badPath = Path.Combine(root, "Projects", "badm", "View", "BAD.s5v");
            Directory.CreateDirectory(Path.GetDirectoryName(badPath)!);
            S5Bin.Write(badPath, S5Kind.View, bad);
            ex = Try(() => ViewFile.Compile(badPath, null, "t"));
            Check(ex is InvalidDataException && ex.Message.StartsWith("Compile refused") && !File.Exists(Path.Combine(root, "Projects", "badm", "Runtime", "BAD.s5r")), "Compile refuses a project with validation errors and writes no .s5r");
            // kind / extension checks
            File.Copy(s5r, Path.Combine(root, "renamed.s5v"));
            ex = Try(() => StationProject.Open(Path.Combine(root, "renamed.s5v")));
            Check(ex is InvalidDataException, "a .s5r renamed to .s5v is refused (kind 4 in a .s5v)");
            var tampered = File.ReadAllBytes(s5r); tampered[100] ^= 0x10; File.WriteAllBytes(Path.Combine(root, "tampered.s5r"), tampered);
            ex = Try(() => StationProject.Open(Path.Combine(root, "tampered.s5r")));
            Check(ex is InvalidDataException && ex.Message == S5Bin.DamagedMessage, "a tampered .s5r is refused with the damaged message");

            // ---- Runtime Restore (.s5v -> --compile .s5r -> --restore .s5v), lossless
            {
                var rich = S5Bin.Read(s5v).Files.Select(f =>
                {
                    if (f.Name != "manifest.json") return f;
                    var o = JsonNode.Parse(f.Item2)!.AsObject(); o["note"] = "Field note: keep this"; o["revisionNote"] = "rev 7: comments kept";
                    return (f.Name, Encoding.UTF8.GetBytes(o.ToJsonString()));
                }).ToList();
                var png = RandomNumberGenerator.GetBytes(4096);
                rich.Add(("assets/images/Custom/field-logo.png", png));
                var usedPng = RandomNumberGenerator.GetBytes(2048);
                rich.Add(("assets/images/Custom/used-logo.png", usedPng));
                bool added = false;
                rich = rich.Select(f =>
                {
                    if (added || !f.Name.StartsWith("screens/") || !f.Name.EndsWith(".json")) return (Name: f.Name, Content: f.Item2);
                    added = true;
                    var o = JsonNode.Parse(f.Item2)!.AsObject();
                    if (o["objects"] is not JsonArray arr) o["objects"] = arr = new JsonArray();
                    arr.Add(new JsonObject
                    {
                        ["id"] = "imgUsedLogo",
                        ["type"] = "image",
                        ["x"] = 8, ["y"] = 8, ["w"] = 32, ["h"] = 32,
                        ["imageName"] = "images/Custom/used-logo.png"
                    });
                    return (Name: f.Name, Content: Encoding.UTF8.GetBytes(o.ToJsonString(StationProject.Json)));
                }).ToList();
                var m4 = Path.Combine(root, "Projects", "Plant", "MACHINE 4A");
                Directory.CreateDirectory(Path.Combine(m4, "View"));
                var richV = Path.Combine(m4, "View", "RICH.s5v");
                S5Bin.Write(richV, S5Kind.View, rich);
                var richPay = S5Bin.Read(richV);
                var cr = ViewFile.Compile(richV, null, "0.3.12+test");
                var s5rSha = Sha(cr.Path);
                var restoredPath = Path.Combine(root, "Projects", "restored", "RICH.s5v");
                var rr = ViewFile.Restore(cr.Path, restoredPath);
                var rpay = S5Bin.Read(restoredPath);
                Check(rr.Path == restoredPath && rpay.Kind == S5Kind.View, "--restore Runtime/RICH.s5r --out restored/RICH.s5v writes an S5BIN kind 3 .s5v");
                var crPay = S5Bin.Read(cr.Path);
                var rtRich = JsonNode.Parse(crPay.Get("runtime.json")!)!.AsObject();
                Check(rtRich["omittedImages"] is JsonArray om && om.Any(n => (string?)n == "assets/images/Custom/field-logo.png"),
                    "runtime.json omittedImages lists the unused field-logo.png");
                Check(crPay.Get("assets/images/Custom/used-logo.png") is byte[] kept && kept.SequenceEqual(usedPng)
                    && crPay.Get("assets/images/Custom/field-logo.png") is null,
                    "compiled .s5r keeps the referenced used-logo.png and omits unused field-logo.png");
                Check(rpay.Get("runtime.json") is null, "restored .s5v has no runtime.json");
                Check(richPay.Files.Where(f => f.Name != "assets/images/Custom/field-logo.png").All(f => rpay.Get(f.Name) is byte[] b && b.SequenceEqual(f.Item2)),
                    "Restore keeps every non-image entry plus referenced images; unused field-logo is absent");
                Check(!rr.PayMatchesSource, "PayMatchesSource is false when unused images were omitted from the .s5r");
                var rsp2 = StationProject.Open(restoredPath);
                var osp = StationProject.Open(richV);
                Check(rsp2.Validate().Count == 0 && rsp2.Tags.Count == 60 && rsp2.Screens.Count == 11 && rsp2.Alarms.Count == 5, "restored project: 60 tags, 11 screens/popups, 5 alarms, 0 validation errors");
                Check(rsp2.Tags.Values.Zip(osp.Tags.Values).All(z => z.First.Address == z.Second.Address && z.First.Description == z.Second.Description && z.First.Source == z.Second.Source), "tag descriptions and source citations match");
                var re = EditableProject.Load(restoredPath);
                Check(re.Manifest.Note == "Field note: keep this" && re.Manifest.RevisionNote == "rev 7: comments kept" && re.Help.Count > 0 && re.Help.Count == EditableProject.Load(richV).Help.Count, "notes, revision note and help text restored (" + re.Help.Count + " help topics)");
                Check(File.Exists(Path.Combine(re.SourceFolder!, "images", "Custom", "used-logo.png")) && File.ReadAllBytes(Path.Combine(re.SourceFolder!, "images", "Custom", "used-logo.png")).SequenceEqual(usedPng), "referenced image asset restored (images/Custom/used-logo.png)");
                Check(!File.Exists(Path.Combine(re.SourceFolder!, "images", "Custom", "field-logo.png")), "unused field-logo.png was not in the .s5r and is not restored");
                Check(re.Station.PlcProjectFile == "../Logic/MACHINE-1_261110.s5l" && re.Station.Title == osp.Station.Title && re.Station.HomeScreen == osp.Station.HomeScreen && re.Station.Endpoints.Count == osp.Station.Endpoints.Count, "station config restored (title, home screen, endpoints, Logic link)");
                Check(Sha(cr.Path) == s5rSha, "the .s5r is only read by Restore");
                ViewFile.SaveS5v(re, restoredPath);
                Check(S5Bin.Read(restoredPath).Get("assets/images/Custom/used-logo.png") is byte[] pb && pb.SequenceEqual(usedPng) && S5Bin.Read(restoredPath).Get("assets/images/Custom/field-logo.png") is null && StationProject.Open(restoredPath).Validate().Count == 0, "the restored .s5v edits and saves normally (used image kept, unused omitted, 0 errors)");
                ex = Try(() => ViewFile.Restore(cr.Path, restoredPath));
                Check(ex is IOException && ex.Message.Contains("never overwrites"), "Restore refuses an existing destination");
                ex = Try(() => ViewFile.Restore(cr.Path, Path.Combine(root, "OneDrive", "R.s5v")));
                Check(ex is InvalidOperationException && ex.Message.Contains("OneDrive"), "Restore refuses OneDrive");
                ex = Try(() => ViewFile.Restore(richV, Path.Combine(root, "R2.s5v")));
                Check(ex is ArgumentException, "Restore refuses a .s5v input");
                ex = Try(() => ViewFile.Restore(Path.Combine(root, "tampered.s5r"), Path.Combine(root, "R3.s5v")));
                Check(ex is InvalidDataException && !File.Exists(Path.Combine(root, "R3.s5v")), "Restore refuses a damaged .s5r and writes nothing");
                Check(ViewFile.DefaultRestorePath(cr.Path) == Path.Combine(ProjectWriter.DefaultRoot(), "RICH.s5v"), "Restore default destination: ~/Bartlow/Projects/NAME.s5v");
            }

            // ---- S5BIN .s5l (kind 1) reading
            if (File.Exists(s5l1a))
            {
                var zipSha = Sha(s5l1a);
                var files = new List<(string, byte[])>();
                using (var z = ZipFile.OpenRead(s5l1a))
                    foreach (var en in z.Entries.Where(x => !x.FullName.EndsWith('/')))
                    {
                        using var es = en.Open(); using var ms = new MemoryStream(); es.CopyTo(ms);
                        files.Add((en.FullName, ms.ToArray()));
                    }
                var binL = Path.Combine(machine, "Logic", "MACHINE-1_261110.s5l");
                S5Bin.Write(binL, S5Kind.Logic, files);
                var dz = PlcProjectDb.Load(s5l1a);
                var db = PlcProjectDb.Load(binL);
                Check(db.Container == "S5BIN v1" && dz.Container == "legacy zip", "PlcProjectDb reads an S5BIN v1 .s5l (kind 1) and still reads the suite's legacy zip .s5l");
                Check(db.Files.Count == dz.Files.Count && db.AllNodes.Count() == dz.AllNodes.Count() && db.AllNodes.Count(x => x.Documented) == dz.AllNodes.Count(x => x.Documented) && db.ProjectName == dz.ProjectName && db.SlcEntry == dz.SlcEntry, $"S5BIN and zip .s5l give the same data: {db.Files.Count} data files, {db.AllNodes.Count()} addresses, {db.AllNodes.Count(x => x.Documented)} documented");
                Check(Sha(s5l1a) == zipSha, "the legacy zip .s5l is unchanged (read only)");
                var binSha = Sha(binL);
                var ep = EditableProject.Load(s5v);
                var ldb = PlcLink.TryLoad(ep, out var lerr);
                Check(ldb is not null && ldb.Container == "S5BIN v1" && lerr is null, "the View project's ../Logic/ link loads the S5BIN .s5l (SlcTagImport / PlcLink path)");
                var node = db.AllNodes.First(x => x.Documented && x.Address.StartsWith("B3:"));
                Check(PlcLink.CheckPick(ep, node, forWrite: false) is null && PlcLink.ChangedSinceSync(ep, ldb!), $"PlcLink pick check passes for {node.Address} from the S5BIN .s5l; the sync check sees a changed sha");
                Check(PlcLink.SetPlcProjectFile(ep, binL) is null && ep.Station.PlcProjectSha256 is null or { Length: 64 }, "Station > PLC project file accepts the S5BIN .s5l");
                Check(Sha(binL) == binSha, "the S5BIN .s5l is never modified");
                File.Copy(s5v, Path.Combine(root, "view-as.s5l"));
                ex = Try(() => PlcProjectDb.Load(Path.Combine(root, "view-as.s5l")));
                Check(ex is InvalidDataException && ex.Message.Contains("not a Studio 500 Logic project"), "a View .s5v renamed .s5l is refused (kind 3, not 1)");
                var tl = File.ReadAllBytes(binL); tl[^3] ^= 1; File.WriteAllBytes(Path.Combine(root, "t.s5l"), tl);
                ex = Try(() => PlcProjectDb.Load(Path.Combine(root, "t.s5l")));
                Check(ex is InvalidDataException && ex.Message == S5Bin.DamagedMessage, "a damaged S5BIN .s5l is refused with the damaged message");
                File.WriteAllText(Path.Combine(root, "j.s5l"), "{\"format\":\"studio500.logicproject\"}");
                ex = Try(() => PlcProjectDb.Load(Path.Combine(root, "j.s5l")));
                Check(ex is InvalidDataException && ex.Message.Contains("neither S5BIN v1 nor a legacy zip"), "a plaintext JSON .s5l is refused");
            }
            else Console.WriteLine("SKIP legacy zip .s5l checks: set STUDIO500_VIEW_TEST_S5L to a .s5l");
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", oldCache);
            try { Directory.Delete(root, true); } catch { }
        }
        Check(TreeSha(legacyDir) + Sha(legacyMan) == before, "repo Sample-Station byte-identical");
    }
}
