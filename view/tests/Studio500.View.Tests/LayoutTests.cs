using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>layout: 0.3.11.2. A missing station.json (the owner's step 50 crash) opens with defaults and a note, in the
/// Runtime / Validate path (StationProject.Open) and the Designer path (EditableProject.Load); Save writes it. The agreed
/// machine folder layout: MACHINE/work/NAME.hmi.json + MACHINE/work/NAME/ beside MACHINE/work/*.s5l and
/// *.s5s; opening work/ finds the one manifest; Save and its backups never copy, move or change a .s5l or .s5s; a manifest
/// inside its own folder stays put. The minimal station.json for Launcher's New View Project loads and validates.
/// Temp folders only. Usage: Studio500.View.Tests layout [projectFolder]</summary>
static class LayoutTests
{
    public const string MinimalStationJson = """
{
  "station": "NAME",
  "title": "NAME",
  "processorType": "Bul.1766 MicroLogix 1400",
  "endpoints": {
    "emulator": { "name": "Studio 500 emulator (loopback)", "host": "127.0.0.1", "port": 44838, "timeoutMs": 1500 }
  },
  "activeEndpoint": "emulator",
  "homeScreen": "overview",
  "navBar": [ "overview" ]
}
""";

    const string Screen = """{ "id": "overview", "title": "OVERVIEW", "minRole": 0, "objects": [] }""";

    static string Sha(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));

    static string Manifest(string name, string folder) =>
        $$"""{ "format": "jachmi-project/1", "station": "{{name}}", "title": "{{name}}", "folder": "{{folder}}", "defaultEndpoint": "127.0.0.1:44838" }""";

    /// <summary>MACHINE/work with a .s5l and .s5s (random bytes) and NAME.hmi.json + NAME/screens/overview.json only.</summary>
    static (string Work, string S5l, string S5s) Machine(string root, string name, bool withStation)
    {
        var work = Path.Combine(root, "MACHINE-1", "work");
        Directory.CreateDirectory(Path.Combine(work, name, "screens"));
        var s5l = Path.Combine(work, "MACHINE-1.s5l"); var s5s = Path.Combine(work, "MACHINE-1.s5s");
        File.WriteAllBytes(s5l, RandomNumberGenerator.GetBytes(4096));
        File.WriteAllBytes(s5s, RandomNumberGenerator.GetBytes(2048));
        File.WriteAllText(Path.Combine(work, name + ".hmi.json"), Manifest(name, name));
        File.WriteAllText(Path.Combine(work, name, "screens", "10-overview.json"), Screen);
        if (withStation) File.WriteAllText(Path.Combine(work, name, "station.json"), MinimalStationJson.Replace("NAME", name));
        return (work, s5l, s5s);
    }

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-layout-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            MissingStation(Check, root);
            WorkFolder(Check, root);
            Minimal(Check, root);
            SelfContained(Check, root);
            Errors(Check, root);
            BrowseRoot(Check, root);
            var n = StationProject.Open(projectFolder);
            Check(n.LoadNotes.Count == 0, $"Sample-Station opens with no load notes ({n.LoadNotes.Count})");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    static void MissingStation(Action<bool, string> Check, string root)
    {
        var (work, s5l, s5s) = Machine(Path.Combine(root, "a"), "test_r2", withStation: false);
        var hl = Sha(s5l); var hs = Sha(s5s);
        var man = Path.Combine(work, "test_r2.hmi.json");
        // Runtime / --validate path
        StationProject? p = null; Exception? err = null;
        try { p = StationProject.Open(man); } catch (Exception ex) { err = ex; }
        Check(err is null && p is not null, "missing station.json: StationProject.Open does not throw" + (err is null ? "" : " (" + err.GetType().Name + ": " + err.Message + ")"));
        if (p is null) return;
        Check(p.Station.Station == "test_r2" && p.Station.Title == "test_r2", $"defaults take the station id and title from the .hmi.json ({p.Station.Station}, {p.Station.Title})");
        Check(p.LoadNotes.Any(n => n.StartsWith("station.json was not found") && n.Contains("File > Save writes station.json")), "a clear non-blocking note: " + p.LoadNotes.FirstOrDefault());
        Check(p.LoadNotes.Any(n => n.StartsWith("tags.json")) && p.LoadNotes.Any(n => n.StartsWith("alarms.json")), "missing tags.json and alarms.json start empty with a note");
        var (key, ep) = p.Station.ResolveEndpoint(null);
        Check(key == "emulator" && ep.Host == "127.0.0.1" && ep.Port == 44838, $"default active endpoint is the loopback emulator ({ep.Host}:{ep.Port})");
        Check(p.Station.Endpoints.TryGetValue("plc", out var plc) && plc.ReadOnly && !plc.AllowRealPlc, "default blocked plc endpoint is read-only and not allowed (the guard refuses it anyway)");
        Check(p.Station.HomeScreen == "overview" && p.Station.NavBar.SequenceEqual(["overview"]), $"home screen and nav bar come from the screens on disk ({p.Station.HomeScreen}; {string.Join(",", p.Station.NavBar)})");
        Check(p.Station.NeverWrite.Count == 0 && p.Station.WritableFiles.SequenceEqual(["B", "N"]), "default never-write list empty (0.4.15: no built-in addresses) and writable files B, N");
        Check(p.Validate().Count == 0, "the defaulted project validates with 0 errors: " + string.Join("; ", p.Validate()));
        Check(!File.Exists(Path.Combine(work, "test_r2", "station.json")), "opening writes nothing (station.json still absent)");
        // Designer path
        EditableProject? e = null; err = null;
        try { e = EditableProject.Load(man); } catch (Exception x) { err = x; }
        Check(err is null && e is not null && e.LoadNotes.Any(n => n.StartsWith("station.json")), "missing station.json: Designer EditableProject.Load does not throw and carries the note");
        if (e is null) return;
        var r = ProjectWriter.Save(e, Path.Combine(work, "test_r2"));
        Check(File.Exists(Path.Combine(work, "test_r2", "station.json")) && e.LoadNotes.Count == 0, "File > Save writes station.json and clears the note");
        var again = StationProject.Open(man);
        Check(again.LoadNotes.Count == 0 && again.Station.Station == "test_r2", "reopened after Save: no notes, station test_r2");
        Check(Sha(s5l) == hl && Sha(s5s) == hs, ".s5l and .s5s beside the View project are byte-identical after open + save");
        var top = Directory.GetFileSystemEntries(work).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Check(top.SequenceEqual(["MACHINE-1.s5l", "MACHINE-1.s5s", "test_r2", "test_r2.hmi.json", "test_r2.hmi.json.prev", "test_r2.prev"]), "work/ holds only the .s5l, .s5s, NAME.hmi.json, NAME/ and their .prev backups: " + string.Join(", ", top));
        Check(!Directory.EnumerateFiles(work, "*.s5?", SearchOption.AllDirectories).Any(f => Path.GetDirectoryName(f) != work), "no .s5l/.s5s copied into NAME/ or NAME.prev/");
        Check(JsonNode.Parse(File.ReadAllText(man))!["folder"]!.GetValue<string>() == "test_r2", "manifest folder stays \"test_r2\"");
    }

    static void WorkFolder(Action<bool, string> Check, string root)
    {
        var (work, s5l, s5s) = Machine(Path.Combine(root, "b"), "cell_a", withStation: true);
        var hl = Sha(s5l); var hs = Sha(s5s);
        Check(StationProject.ResolvePath(work) == Path.Combine(work, "cell_a.hmi.json"), "opening the work/ folder resolves to its one NAME.hmi.json");
        var p = StationProject.Open(work);
        Check(p.Station.Station == "cell_a" && !p.LoadNotes.Any(n => n.StartsWith("station.json")) && p.Screens.ContainsKey("overview"), "--project MACHINE/work opens the View project");
        var e = EditableProject.Load(work);
        Check(e.ManifestPath == Path.Combine(work, "cell_a.hmi.json"), "Designer Open of work/ keeps the manifest path " + e.ManifestPath);
        ProjectWriter.Save(e, e.SourceFolder!);
        ProjectWriter.Save(EditableProject.Load(work), Path.Combine(work, "cell_a"), publish: true);
        Check(Sha(s5l) == hl && Sha(s5s) == hs, "work/ .s5l and .s5s byte-identical after two saves and a publish");
        Check(Directory.GetFiles(work, "*.hmi.json").Length == 1 && !File.Exists(Path.Combine(root, "b", "MACHINE-1", "cell_a.hmi.json")), "still one .hmi.json, none written in the machine folder");
        Check(Directory.GetDirectories(work, "cell_a.*.bak").All(d => !Directory.EnumerateFiles(d, "*.s5?", SearchOption.AllDirectories).Any()), "publish .bak holds no .s5l/.s5s");
        // the Station page link to the .s5l beside it
        Check(StationProject.ResolvePath(Path.Combine(work, "cell_a")) == Path.Combine(work, "cell_a"), "the NAME/ folder itself (has station.json) opens as before");
    }

    static void Minimal(Action<bool, string> Check, string root)
    {
        var d = Path.Combine(root, "c", "work", "NEWVIEW");
        Directory.CreateDirectory(Path.Combine(d, "screens"));
        File.WriteAllText(Path.Combine(d, "station.json"), MinimalStationJson.Replace("NAME", "NEWVIEW"));
        File.WriteAllText(Path.Combine(d, "screens", "10-overview.json"), Screen);
        File.WriteAllText(Path.Combine(root, "c", "work", "NEWVIEW.hmi.json"), Manifest("NEWVIEW", "NEWVIEW"));
        var p = StationProject.Open(Path.Combine(root, "c", "work", "NEWVIEW.hmi.json"));
        Check(p.Station.Station == "NEWVIEW" && p.Validate().Count == 0, "minimal station.json (Launcher New View Project) loads and validates: " + string.Join("; ", p.Validate()));
        Check(p.LoadNotes.Count == 2 && p.LoadNotes.All(n => n.StartsWith("tags.json") || n.StartsWith("alarms.json")), "minimal skeleton without tags.json/alarms.json opens (notes only): " + string.Join(" | ", p.LoadNotes));
        Check(p.Station.ResolveEndpoint("127.0.0.1:44878").Ep.Port == 44878, "Launcher --endpoint 127.0.0.1:PORT still overrides the station endpoint");
        var e = EditableProject.Load(Path.Combine(root, "c", "work", "NEWVIEW.hmi.json"));
        ProjectWriter.Save(e, d);
        var st = JsonNode.Parse(File.ReadAllText(Path.Combine(d, "station.json")))!;
        Check(st["neverWrite"] is JsonArray { Count: 0 } && st["endpoints"]!["emulator"]!["host"]!.GetValue<string>() == "127.0.0.1", "Save writes the (empty) never-write list and keeps the loopback endpoint");
    }

    static void SelfContained(Action<bool, string> Check, string root)
    {
        // MACHINE/hmi/ holding hmi.hmi.json ("folder": ".") + station.json beside a .s5l: Save keeps the manifest in hmi/.
        var hmi = Path.Combine(root, "d", "MACHINE-2", "hmi");
        Directory.CreateDirectory(Path.Combine(hmi, "screens"));
        File.WriteAllText(Path.Combine(hmi, "station.json"), MinimalStationJson.Replace("NAME", "M2"));
        File.WriteAllText(Path.Combine(hmi, "screens", "10-overview.json"), Screen);
        File.WriteAllText(Path.Combine(hmi, "M2.hmi.json"), Manifest("M2", "."));
        var s5l = Path.Combine(hmi, "M2.s5l"); File.WriteAllBytes(s5l, RandomNumberGenerator.GetBytes(1024)); var h = Sha(s5l);
        var e = EditableProject.Load(Path.Combine(hmi, "M2.hmi.json"));
        ProjectWriter.Save(e, hmi);
        Check(!File.Exists(Path.Combine(root, "d", "MACHINE-2", "M2.hmi.json")) && File.Exists(Path.Combine(hmi, "M2.hmi.json")), "manifest inside its own folder (\"folder\": \".\") stays there; none written one level up");
        Check(Sha(s5l) == h && !File.Exists(Path.Combine(hmi + ".prev", "M2.s5l")), ".s5l inside the View folder untouched and not copied into the .prev backup");
        Check(StationProject.Open(Path.Combine(hmi, "M2.hmi.json")).Station.Station == "M2", "reopens after Save");
    }

    static void Errors(Action<bool, string> Check, string root)
    {
        var two = Path.Combine(root, "e", "work"); Directory.CreateDirectory(two);
        File.WriteAllText(Path.Combine(two, "a.hmi.json"), Manifest("a", "a")); File.WriteAllText(Path.Combine(two, "b.hmi.json"), Manifest("b", "b"));
        Exception? x = null; try { StationProject.Open(two); } catch (Exception e) { x = e; }
        Check(x is InvalidDataException && x.Message.Contains("a.hmi.json") && x.Message.Contains("b.hmi.json"), "work/ with two .hmi.json names both: " + x?.Message);
        x = null; try { StationProject.Open(Path.Combine(two, "a.hmi.json")); } catch (Exception e) { x = e; }
        Check(x is DirectoryNotFoundException && x.Message.Contains("project folder"), "manifest whose folder is missing: clear error, not station.json FileNotFound: " + x?.Message);
        x = null; try { StationProject.Open(Path.Combine(root, "e", "nope")); } catch (Exception e) { x = e; }
        Check(x is DirectoryNotFoundException && x.Message.StartsWith("Project not found"), "missing project path: " + x?.Message);
        var bare = Path.Combine(root, "e", "bare_view"); Directory.CreateDirectory(bare);
        var p = StationProject.Open(bare);
        Check(p.Station.Station == "bare_view" && p.Station.HomeScreen == "main", "an empty folder opens with defaults named after the folder");
    }

    static void BrowseRoot(Action<bool, string> Check, string root)
    {
        var oldHome = Environment.GetEnvironmentVariable("HOME");
        try
        {
            var home = Path.Combine(root, "home"); Directory.CreateDirectory(home);
            var app = Path.Combine(root, "app"); Directory.CreateDirectory(Path.Combine(app, "projects"));
            Environment.SetEnvironmentVariable("HOME", home);
            Check(ProjectWriter.BrowseRoot(app) == Path.Combine(app, "projects"), "no ~/Bartlow/Projects: dialogs start in the app's projects/ folder");
            Directory.CreateDirectory(Path.Combine(home, "Bartlow", "Projects"));
            Check(ProjectWriter.BrowseRoot(app) == Path.Combine(home, "Bartlow", "Projects"), "~/Bartlow/Projects exists: dialogs start there");
        }
        finally { Environment.SetEnvironmentVariable("HOME", oldHome); }
    }
}
