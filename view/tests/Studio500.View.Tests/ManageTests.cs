using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>manage: Copy, Rename and Delete View projects (ProjectManager). 0.3.12: these work on the NAME.s5v file of
/// record (S5BIN kind 3) plus its backups/; Copy reads a legacy NAME.hmi.json + NAME/ and writes a .s5v; Rename and Delete
/// refuse a legacy pair. Temp folders only; the shipped Sample-Station is copied from (never changed) into a fake app dir.
/// Random-byte Logic/, Sim/, original/ and work/ siblings must stay byte-identical. Usage: Studio500.View.Tests manage [projectFolder]</summary>
static class ManageTests
{
    static string Sha(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
    static string TreeSha(string dir) => string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
        .OrderBy(x => x, StringComparer.Ordinal).Select(f => Path.GetRelativePath(dir, f) + " " + Sha(f)));

    /// <summary>A §6 machine folder: original/, Logic/, Sim/, work/ with random-byte machine files. Returns path -> sha.</summary>
    static Dictionary<string, string> Machine(string machine, string tag)
    {
        var d = new Dictionary<string, string>();
        void Put(string sub, string n)
        {
            Directory.CreateDirectory(Path.Combine(machine, sub));
            var f = Path.Combine(machine, sub, n);
            File.WriteAllBytes(f, RandomNumberGenerator.GetBytes(1500 + n.Length));
            d[f] = Sha(f);
        }
        foreach (var n in new[] { $"{tag}_261110.RSS", $"{tag}_261110.SLC", $"{tag}_261110.NAM", $"{tag}.emtp", $"{tag}.exob" }) Put("original", n);
        Put("Logic", $"{tag}_261110.s5l"); Put(Path.Combine("Logic", "backups"), $"{tag}_261110.s5l.20261126-120000.bak");
        Put("Sim", $"{tag}.s5s"); Put("Sim", $"{tag}-faults.s5s");
        Put("work", $"{tag}-faults.sim.json"); Put("work", $"{tag}_261110.SLC");
        Directory.CreateDirectory(Path.Combine(machine, "View"));
        return d;
    }

    static bool Same(Dictionary<string, string> d) => d.All(kv => File.Exists(kv.Key) && Sha(kv.Key) == kv.Value);
    static Exception? Try(Action a) { try { a(); return null; } catch (Exception e) { return e; } }
    static JsonObject Entry(string s5v, string name) => JsonNode.Parse(S5Bin.Read(s5v).Get(name)!)!.AsObject();

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-manage-" + Guid.NewGuid().ToString("N")[..8]);
        var oldCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        Environment.SetEnvironmentVariable("XDG_CACHE_HOME", Path.Combine(root, "cache"));
        var shippedDir = Path.GetFullPath(Path.Combine(projectFolder, ".."));          // repo projects/
        var sampleMan = Path.Combine(shippedDir, "Sample-Station.hmi.json");
        var sampleBefore = TreeSha(Path.Combine(shippedDir, "Sample-Station")) + Sha(sampleMan);
        var app = Path.Combine(root, ViewLegacyNames.InstallFolder);
        try
        {
            Directory.CreateDirectory(Path.Combine(app, "projects"));
            CopyAll(shippedDir, Path.Combine(app, "projects"));
            var appSample = Path.Combine(app, "projects", "Sample-Station.hmi.json");
            var appBefore = TreeSha(Path.Combine(app, "projects"));
            var m2a = Path.Combine(root, "Projects", "Plant", "MACHINE 2A");
            var view2a = Path.Combine(m2a, "View");
            var sib = Machine(m2a, "MACHINE 2A");

            // ---- Copy (legacy shipped -> .s5v)
            var c1 = ProjectManager.Copy(appSample, view2a, "CELL-087", appDir: app);
            Check(c1 == Path.Combine(view2a, "CELL-087.s5v") && File.Exists(c1), "Copy shipped legacy Sample-Station into <Machine>/View/: writes CELL-087.s5v");
            Check(!Directory.Exists(Path.Combine(view2a, "CELL-087")) && !File.Exists(Path.Combine(view2a, "CELL-087.hmi.json")), "no NAME.hmi.json + NAME/ sidecar is written (the .s5v is the file of record)");
            var pay = S5Bin.Read(c1);
            Check(pay.Kind == S5Kind.View, "the copy is S5BIN kind 3 (View)");
            var man = Entry(c1, "manifest.json");
            Check((string?)man["station"] == "CELL-087" && (string?)man["title"] == "CELL-087" && (string?)man["folder"] == "." && (string?)man["format"] == "jachmi-project/1", "copy manifest.json: station, title = CELL-087, folder \".\", format kept");
            var st = Entry(c1, "station.json");
            Check((string?)st["station"] == "CELL-087" && (string?)st["title"] == "CELL-087", "copy station.json: station and title = CELL-087");
            Check(!st.ContainsKey("plcProjectFile") && !st.ContainsKey("plcProjectSha256") && !st.ContainsKey("plcProjectSynced"), ".s5l link cleared in the copy (plcProjectFile, plcProjectSha256, plcProjectSynced)");
            var legacyScreens = Directory.GetFiles(Path.Combine(app, "projects", "Sample-Station", "screens")).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Check(legacyScreens.All(f => pay.Get("screens/" + Path.GetFileName(f)) is byte[] b && b.SequenceEqual(File.ReadAllBytes(f))), $"all {legacyScreens.Count} screens/*.json packed byte-identical");
            Check(pay.Get("popups/pin.json") is not null && pay.Get("tags.json")!.SequenceEqual(File.ReadAllBytes(Path.Combine(app, "projects", "Sample-Station", "tags.json"))), "popups/ and tags.json packed byte-identical");
            var sp = StationProject.Open(c1);
            Check(sp.Tags.Count == 60 && sp.Screens.Count == 11 && sp.Validate().Count == 0 && sp.ContainerPath == c1, "the copied .s5v opens: 60 tags, 11 screens/popups, 0 errors");
            Check(TreeSha(Path.Combine(app, "projects")) == appBefore, "shipped app projects/ unchanged by Copy");
            Check(Same(sib), "Logic/, Sim/, original/, work/ machine files byte-identical after Copy");

            var ex = Try(() => ProjectManager.Copy(appSample, view2a, "CELL-087", appDir: app));
            Check(ex is IOException && ex.Message.Contains("already exists"), "Copy refuses an existing NAME.s5v: " + ex?.Message);
            ex = Try(() => ProjectManager.Copy(appSample, Path.Combine(app, "projects"), "X1", appDir: app));
            Check(ex is InvalidOperationException && ex.Message.Contains("shipped"), "Copy into the shipped projects/ folder is refused");
            ex = Try(() => ProjectManager.Copy(appSample, Path.Combine(root, "OneDrive", "P"), "X2", appDir: app));
            Check(ex is InvalidOperationException && ex.Message.Contains("OneDrive"), "Copy into OneDrive is refused");
            ex = Try(() => ProjectManager.Copy(appSample, Path.Combine(m2a, "original"), "X3", appDir: app));
            Check(ex is InvalidOperationException && ex.Message.Contains("original"), "Copy into original/ is refused");
            ex = Try(() => ProjectManager.Copy(appSample, view2a, "bad name", appDir: app));
            Check(ex is ArgumentException, "Copy refuses a bad name");

            // ---- Copy .s5v -> .s5v, with a link set in the source
            var linked = new List<(string, byte[])>();
            foreach (var (n, c) in pay.Files)
            {
                if (n != "station.json") { linked.Add((n, c)); continue; }
                var o = JsonNode.Parse(c)!.AsObject(); o["plcProjectFile"] = "../Logic/MACHINE 2A_261110.s5l"; o["plcProjectSha256"] = "ab"; o["plcProjectSynced"] = "2026-11-26";
                linked.Add((n, Encoding.UTF8.GetBytes(o.ToJsonString())));
            }
            S5Bin.Write(c1, S5Kind.View, linked);
            var m3a = Path.Combine(root, "Projects", "Plant", "MACHINE 3A"); var sib3 = Machine(m3a, "MACHINE 3A");
            var c2 = ProjectManager.Copy(c1, Path.Combine(m3a, "View"), "CELL-088", "STA-088", "STA 088", app);
            var st2 = Entry(c2, "station.json");
            Check(c2 == Path.Combine(m3a, "View", "CELL-088.s5v") && (string?)st2["station"] == "STA-088" && (string?)st2["title"] == "STA 088", "Copy .s5v -> .s5v with its own station id and title");
            Check(!st2.ContainsKey("plcProjectFile") && !st2.ContainsKey("plcProjectSha256") && !st2.ContainsKey("plcProjectSynced") && Entry(c1, "station.json").ContainsKey("plcProjectFile"), "Copy clears the .s5l link in the copy only (the source keeps it)");

            // ---- Rename (.s5v + backups/)
            var e88 = EditableProject.Load(c2);
            e88.Manifest.Title = "STA 088 edited";
            var bak = ViewFile.SaveS5v(e88, c2, new DateTime(2026, 11, 26, 14, 0, 0));
            Check(bak == Path.Combine(m3a, "View", "backups", "CELL-088.s5v.20261126-140000.bak") && File.Exists(bak), "Save over a .s5v backs up the old file to View/backups/CELL-088.s5v.20261126-140000.bak");
            var created = S5Bin.Read(c2).CreatedUtc;
            var r1 = ProjectManager.Rename(c2, "CELL-089", appDir: app);
            Check(r1 == Path.Combine(m3a, "View", "CELL-089.s5v") && File.Exists(r1) && !File.Exists(c2), "Rename CELL-088.s5v -> CELL-089.s5v (old file gone)");
            Check(File.Exists(Path.Combine(m3a, "View", "backups", "CELL-089.s5v.20261126-140000.bak")) && !File.Exists(bak), "its backups/ move along (CELL-089.s5v.*.bak)");
            Check(S5Bin.Read(r1).CreatedUtc == created, "Rename keeps the S5BIN CreatedUtc");
            Check((string?)Entry(r1, "station.json")["station"] == "STA-088", "Rename keeps a station id that differs from the old name");
            var c3 = ProjectManager.Copy(appSample, Path.Combine(m3a, "View"), "CELL-090", appDir: app);
            var r2 = ProjectManager.Rename(c3, "CELL-091", appDir: app);
            Check((string?)Entry(r2, "station.json")["station"] == "CELL-091" && (string?)Entry(r2, "manifest.json")["station"] == "CELL-091", "Rename also renames a station id/title equal to the old name");
            ex = Try(() => ProjectManager.Rename(r2, "CELL-089", appDir: app));
            Check(ex is IOException, "Rename onto an existing .s5v is refused");
            ex = Try(() => ProjectManager.Rename(appSample, "CELL-099", appDir: app));
            Check(ex is InvalidOperationException, "Rename of the shipped project is refused: " + ex?.Message);
            var legacyPair = Path.Combine(root, "Projects", "legacy1.hmi.json");
            CopyAll(Path.Combine(shippedDir, "Sample-Station"), Path.Combine(root, "Projects", "legacy1"));
            File.WriteAllText(legacyPair, File.ReadAllText(sampleMan).Replace("\"folder\": \"Sample-Station\"", "\"folder\": \"legacy1\""));
            var legacyBefore = TreeSha(Path.Combine(root, "Projects", "legacy1")) + Sha(legacyPair);
            ex = Try(() => ProjectManager.Rename(legacyPair, "legacy2", appDir: app));
            Check(ex is InvalidOperationException && ex.Message.Contains("legacy") && ex.Message.Contains(".s5v"), "Rename of a legacy .hmi.json + folder is refused (Copy or Save As .s5v first)");
            File.Copy(c1, Path.Combine(app, "projects", "SAMPLE.s5v"));
            ex = Try(() => ProjectManager.Rename(Path.Combine(app, "projects", "SAMPLE.s5v"), "SAMPLE2", appDir: app));
            Check(ex is InvalidOperationException && ex.Message.Contains("shipped"), "Rename of a shipped .s5v is refused");
            Check(Same(sib3) && Same(sib), "machine files byte-identical after Rename");

            // ---- Delete (.s5v + backups/ only)
            var plan = ProjectManager.PlanDelete(r1, app);
            Check(plan.Refusal is null && plan.Paths.SequenceEqual([r1, Path.Combine(m3a, "View", "backups", "CELL-089.s5v.20261126-140000.bak")]), "Delete lists CELL-089.s5v and backups/CELL-089.s5v.*.bak only");
            Check(!plan.Paths.Any(p => p.Contains("/Logic") || p.Contains("/Sim") || p.Contains("/original") || p.Contains("/work")), "Delete never lists Logic/, Sim/, original/ or work/");
            Check(ProjectManager.CanDelete(plan), "0.3.12.3: Delete allowed for a valid .s5v with no typed name");
            File.WriteAllText(Path.Combine(m3a, "View", "backups", "CELL-089.s5v.20261126-150000.bak"), "x");
            ex = Try(() => ProjectManager.Delete(plan, app));
            Check(ex is InvalidOperationException && ex.Message.Contains("changed on disk") && File.Exists(r1), "a stale list (a backup appeared) deletes nothing");
            File.Delete(Path.Combine(m3a, "View", "backups", "CELL-089.s5v.20261126-150000.bak"));
            ProjectManager.Delete(plan, app);
            Check(!File.Exists(r1) && !File.Exists(plan.Paths[1]) && File.Exists(r2), "Delete removed CELL-089.s5v and its backup; CELL-091.s5v beside it kept");
            Check(Same(sib3) && Same(sib), "Logic/, Sim/, original/, work/ byte-identical after Delete");
            var sp2 = ProjectManager.PlanDelete(Path.Combine(app, "projects", "SAMPLE.s5v"), app);
            Check(sp2.Refusal is not null && sp2.Refusal.Contains("shipped"), "Delete of a shipped .s5v is refused");
            var fake = Path.Combine(view2a, "FAKE.s5v"); File.WriteAllBytes(fake, RandomNumberGenerator.GetBytes(300));
            var fp = ProjectManager.PlanDelete(fake, app);
            Check(fp.Refusal is not null && fp.Refusal.Contains("not an authentic"), "Delete of a file that is not an authentic S5BIN View project is refused");
            var lp = ProjectManager.PlanDelete(legacyPair, app);
            Check(lp.Refusal is not null && lp.Refusal.Contains("legacy"), "Delete of a legacy .hmi.json + folder is refused (import only)");
            Check(!ProjectManager.CanDelete(sp2) && !ProjectManager.CanDelete(fp) && !ProjectManager.CanDelete(lp) && !ProjectManager.CanDelete(null), "CanDelete is false for shipped, non-authentic and legacy projects");
            ex = Try(() => ProjectManager.Delete(sp2, app));
            Check(ex is InvalidOperationException && File.Exists(Path.Combine(app, "projects", "SAMPLE.s5v")), "Delete of the shipped .s5v throws and deletes nothing");
            Check(TreeSha(Path.Combine(root, "Projects", "legacy1")) + Sha(legacyPair) == legacyBefore, "the legacy pair is unchanged by refused Rename/Delete");
            var lc = ProjectManager.Copy(legacyPair, Path.Combine(root, "Projects"), "legacy1-copy", appDir: app);
            Check(lc.EndsWith("legacy1-copy.s5v") && TreeSha(Path.Combine(root, "Projects", "legacy1")) + Sha(legacyPair) == legacyBefore, "Copy of a legacy pair writes legacy1-copy.s5v and leaves the legacy files untouched");

            // a bare folder project (no manifest, no station.json: the old test_r2 shape) copies to a .s5v
            var bare = Path.Combine(root, "Projects", "test_r2"); Directory.CreateDirectory(Path.Combine(bare, "screens")); Directory.CreateDirectory(Path.Combine(bare, "popups"));
            var bc = ProjectManager.Copy(bare, Path.Combine(root, "Projects"), "test_r2_copy", appDir: app);
            Check(File.Exists(bc) && StationProject.Open(bc).Station.Station == "test_r2_copy" && S5Bin.Read(bc).Get("tags.json") is byte[] tj && Encoding.UTF8.GetString(tj) == "[]", "Copy a bare test_r2 folder: .s5v with default station.json and empty tags/alarms/users");
            ex = Try(() => ProjectManager.Locate(Path.Combine(root, "Projects", "Plant")));
            Check(ex is InvalidDataException, "a folder that is not a View project is refused: " + ex?.Message);
            File.WriteAllBytes(Path.Combine(view2a, "X.s5r"), [1, 2, 3]);
            ex = Try(() => ProjectManager.Locate(Path.Combine(view2a, "X.s5r")));
            Check(ex is InvalidOperationException && ex.Message.Contains("compiled runtime"), "Copy/Rename/Delete refuse a .s5r (compiled runtime)");
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", oldCache);
            try { Directory.Delete(root, true); } catch { }
        }
        Check(TreeSha(Path.Combine(shippedDir, "Sample-Station")) + Sha(sampleMan) == sampleBefore, "repo Sample-Station byte-identical");
    }

    static void CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }
}
