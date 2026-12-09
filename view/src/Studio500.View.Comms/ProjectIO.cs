using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

public sealed class ValidateReport
{
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
    public bool HasErrors => Errors.Count > 0;
}

public sealed class EditableScreen
{
    public string FileName { get; set; } = "";
    public bool IsPopup { get; set; }
    public ScreenDef Def { get; set; } = new();
}

public sealed class HmiManifest
{
    public string Format { get; set; } = "jachmi-project/1";
    public string Station { get; set; } = "";
    public string Title { get; set; } = "";
    public string Folder { get; set; } = "";
    public string? DefaultEndpoint { get; set; }
    public string? Note { get; set; }
    public int? ProjectVersion { get; set; }
    public string? RevisionNote { get; set; }
}

public sealed class EditableProject
{
    public string? SourceFolder { get; set; }
    public string? ManifestPath { get; set; }
    public HmiManifest Manifest { get; set; } = new();
    public StationFile Station { get; set; } = new();
    public List<TagDef> Tags { get; set; } = [];
    public List<AlarmDef> Alarms { get; set; } = [];
    public JsonNode? States { get; set; }
    public List<UserDef> Users { get; set; } = [];
    public Dictionary<string, List<string>> Help { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public JsonNode? Flags { get; set; }
    public JsonNode? Sequences { get; set; }
    public List<EditableScreen> Screens { get; set; } = [];
    /// <summary>Tag Database (tagdb.json). Null until created (Create Tag Database from PLC addresses, or the first Convert to tag).</summary>
    public TagDatabase? TagDb { get; set; }
    /// <summary>Project events (projectevents.json), or null when the project has none.</summary>
    public ProjectEventFile? Events { get; set; }
    bool _dirty;
    /// <summary>Unsaved edits. 0.3.12.3: DirtyChanged fires on every change so the Designer title (*) and status bar
    /// can never miss an edit that sets Dirty directly.</summary>
    public bool Dirty
    {
        get => _dirty;
        set { if (_dirty == value) return; _dirty = value; DirtyChanged?.Invoke(); }
    }
    public event Action? DirtyChanged;
    /// <summary>0.3.11.2: non-blocking notes from Load (for example station.json missing, defaults used until Save).</summary>
    public List<string> LoadNotes { get; } = [];
    /// <summary>Endpoint keys whose readOnly flag was already true (or whose host is blocked in plc-access.json). The Designer cannot clear these.</summary>
    public Dictionary<string, bool> ReadOnlyFloor { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>0.3.12: the .s5v file of record, or null for a legacy NAME.hmi.json + NAME/ opened for import.</summary>
    public string? S5vPath { get; set; }
    /// <summary>0.3.12: opened from a legacy .hmi.json / folder. Save writes a .s5v (Save As).</summary>
    public bool Legacy { get; set; }
    /// <summary>Folder that relative links (station.json plcProjectFile) resolve against: the .s5v's folder, else SourceFolder.</summary>
    public string? LinkBase => S5vPath is string v ? Path.GetDirectoryName(v) : SourceFolder;

    public static EditableProject Load(string path)
    {
        // 0.3.12: .s5v is the file of record; a .s5r is a compiled runtime the Designer never edits.
        if (ViewFile.IsS5r(path)) throw new InvalidOperationException(Path.GetFileName(path) + " " + ViewFile.RuntimeRefused);
        if (ViewFile.IsS5v(path)) return ViewFile.LoadS5v(path);
        if (S5Bin.KindForExtension(path) is S5Kind k)
            throw new InvalidDataException($"{Path.GetFileName(path)} is a {S5Bin.KindName(k)}, not a View project. Open a .s5v (or a legacy .hmi.json to import).");
        path = StationProject.ResolvePath(path);   // 0.3.11.2: a work/ folder with one NAME.hmi.json opens it
        var p = StationProject.Open(path);
        var folder = p.Folder;
        string? manifest = null;
        if (File.Exists(path) && path.EndsWith(".hmi.json", StringComparison.OrdinalIgnoreCase))
            manifest = Path.GetFullPath(path);
        else
        {
            var parent = Path.GetDirectoryName(folder);
            var guess = parent is null ? null : Path.Combine(parent, Path.GetFileName(folder) + ".hmi.json");
            if (guess is not null && File.Exists(guess)) manifest = guess;
        }

        var e = new EditableProject
        {
            Legacy = true,
            SourceFolder = folder,
            ManifestPath = manifest,
            Station = p.Station,
            Tags = p.Tags.Values.OrderBy(t => t.Address, StringComparer.OrdinalIgnoreCase).ToList(),
            Alarms = p.Alarms,
            Users = p.Users,
            TagDb = p.TagDb,
            Events = p.Events,
            Screens = []
        };
        e.LoadNotes.AddRange(p.LoadNotes);
        if (manifest is not null)
        {
            e.Manifest = JsonSerializer.Deserialize<HmiManifest>(File.ReadAllText(manifest), StationProject.Json) ?? e.Manifest;
        }
        else
        {
            e.Manifest.Station = p.Station.Station;
            e.Manifest.Title = p.Station.Title;
            e.Manifest.Folder = Path.GetFileName(folder);
            e.Manifest.DefaultEndpoint = $"{p.Station.Endpoints.GetValueOrDefault(p.Station.ActiveEndpoint)?.Host}:{p.Station.Endpoints.GetValueOrDefault(p.Station.ActiveEndpoint)?.Port}";
        }

        EndpointFloor.Apply(e);
        e.States = ReadNode(Path.Combine(folder, "states.json"));
        e.Flags = ReadNode(Path.Combine(folder, "flags.json"));
        e.Sequences = ReadNode(Path.Combine(folder, "sequences.json"));
        var helpPath = Path.Combine(folder, "help.json");
        if (File.Exists(helpPath))
        {
            e.Help = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(helpPath), StationProject.Json)
                     ?? e.Help;
        }

        foreach (var dir in new[] { "screens", "popups" })
        {
            var d = Path.Combine(folder, dir);
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.GetFiles(d, "*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                var def = JsonSerializer.Deserialize<ScreenDef>(File.ReadAllText(f), StationProject.Json)
                          ?? new ScreenDef();
                if (dir == "popups") def.Kind = "popup";
                e.Screens.Add(new EditableScreen
                {
                    FileName = Path.GetFileName(f),
                    IsPopup = dir == "popups",
                    Def = def
                });
            }
        }
        // 0.4.15 / an empty ENTER PIN / CONFIRM popup gets the standard objects, so the Designer shows and edits
        // them (the runtime still draws the code-built popup for a file that was never saved with objects).
        foreach (var sc in e.Screens.Where(x => x.IsPopup))
            if (SecurityPopups.FillDefaults(sc.Def))
            {
                e.Dirty = true;
                e.LoadNotes.Add($"popups/{sc.FileName} had no objects: the standard {(sc.Def.Id == SecurityPopups.PinId ? "ENTER PIN keypad, PIN field and buttons" : "CONFIRM message and CANCEL / YES buttons")} were added so you can edit them. File > Save writes them.");
            }
        // 0.3.12.4: numbered base screens (same rule as StationProject.Open, so Designer and Runtime agree).
        ScreenNumbering.AssignMissing(e.Screens.Select(s => s.Def), e.Station.PlcScreenSelect);
        ScreenHelp.PullFromHelpJson(e.Screens.Select(s => s.Def), e.Help);
        if (!string.IsNullOrWhiteSpace(folder)
            && ImageLibrary.AdoptAll(folder, e.Screens.SelectMany(s => s.Def.Objects), e.Sequences) > 0)
            e.Dirty = true;
        return e;
    }

    static JsonNode? ReadNode(string path) =>
        File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null;

    public List<(string Where, string Name)> ImageRefs() =>
        ImageLibrary.CollectRefs(Screens.Select(s => (s.Def.Id, (IEnumerable<System.Text.Json.Nodes.JsonObject>)s.Def.Objects)), Sequences);

    public StationProject ToStationProject()
    {
        // File-type floor before validate / run, so a hand-edited JSON cannot loosen it. 0.4.15 the never-write list is
        // the project's own (no built-in addresses are forced in); it is only cleaned up here.
        Station.NeverWrite = HardWriteGuard.NormalizeNeverWrite(Station.NeverWrite);
        Station.WritableFiles = HardWriteGuard.AllowedWritableFiles(Station.WritableFiles);
        Station.Endpoints = EndpointFloor.LockAll(Station.Endpoints, ReadOnlyFloor);

        var tags = Tags.ToDictionary(t =>
        {
            try { return SlcAddress.Parse(t.Address).Canonical; }
            catch { return t.Address; }
        }, StringComparer.OrdinalIgnoreCase);
        var screens = new Dictionary<string, ScreenDef>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Screens)
        {
            if (s.IsPopup) s.Def.Kind = "popup";
            if (!string.IsNullOrWhiteSpace(s.Def.Id))
                screens[s.Def.Id] = s.Def;
        }
        return new StationProject
        {
            Folder = SourceFolder ?? "",
            Station = Station,
            Tags = tags,
            Alarms = Alarms,
            Screens = screens,
            Users = Users,
            TagDb = TagDb,
            Events = Events,
        };
    }

    public ValidateReport Validate()
    {
        var report = new ValidateReport();
        var p = ToStationProject();
        var errsV = p.Validate(out var bindingWarnings);
        foreach (var err in errsV) report.Errors.Add(err);
        report.Warnings.AddRange(bindingWarnings);
        foreach (var e in ImageLibrary.ValidateReferences(SourceFolder, ImageRefs())) report.Errors.Add(e);

        foreach (var s in Screens)
        {
            if (string.IsNullOrWhiteSpace(s.Def.Id))
                report.Errors.Add($"a {(s.IsPopup ? "popup" : "screen")} file {s.FileName} has no id");
            if (ScreenHelp.IsEnabled(s.Def, Help) && !ScreenHelp.HasText(s.Def, Help))
                report.Warnings.Add($"screen {s.Def.Id}: no help text");
            // stateTag has no runtime meaning (View Designer uses State Tables, a later phase). Warn, do not fail.
            foreach (var o in s.Def.Objects)
                if (o["stateTag"] is System.Text.Json.Nodes.JsonValue sv && sv.TryGetValue<string>(out var st) && !string.IsNullOrWhiteSpace(st))
                    report.Warnings.Add($"screen {s.Def.Id}: object {(string?)o["id"] ?? "?"} has a State tag ({st}) that the runtime does not use");
        }
        if (Users.Any(u => u.Example))
            report.Warnings.Add("example users are still in the project");
        if (Alarms.Any(a => a.ExampleText))
            report.Warnings.Add("one or more alarms still use example text");
        foreach (var t in Tags.Where(t => t.Writable && HardWriteGuard.IsNeverWrite(Station, t.Address)))
            report.Errors.Add($"tag {t.Address}: on the project never-write list (Write whitelist page), so it cannot be writable");
        return report;
    }
}

public static class ProjectWriter
{
    public static string DefaultRoot()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
            home = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(home, "Bartlow", "Projects");
    }

    /// <summary>0.3.11.2: where Open, Save As, New Project and Publish dialogs start: ~/Bartlow/Projects when it exists,
    /// else the app's own projects/ folder, else the user's home.</summary>
    public static string BrowseRoot(string? appDir = null)
    {
        var root = DefaultRoot();
        if (Directory.Exists(root)) return root;
        var app = Path.Combine(appDir ?? AppContext.BaseDirectory, "projects");
        if (Directory.Exists(app)) return Path.GetFullPath(app);
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    /// <summary>Files a View project never owns. Save and its backups skip them, so a project folder that also holds a
    /// Logic project (.s5l) or a Sim (.s5s) never has those copied, moved or overwritten (0.3.11.2).</summary>
    public static bool IsForeignFile(string path) =>
        path.EndsWith(".s5l", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase);

    public static bool IsSafeName(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Length <= 64
        && Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9_.-]*$");

    public static string? Refuse(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.Contains("OneDrive", StringComparison.OrdinalIgnoreCase))
            return "Projects are not saved to OneDrive. Use " + DefaultRoot() + ".";
        var parts = full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Any(seg => seg.Equals("original", StringComparison.OrdinalIgnoreCase) || seg.Equals("originals", StringComparison.OrdinalIgnoreCase)))
            return "Refused: " + Path.GetDirectoryName(full) + " is an original/ folder. Save As into the work copy (" + DefaultRoot() + ").";
        var dir = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && !FolderWritable(dir))
            return "Refused: " + dir + " is read-only. Save As into the work copy (" + DefaultRoot() + ").";
        return null;
    }

    public static bool FolderWritable(string dir)
    {
        if (!Directory.Exists(dir)) return true;
        try
        {
            var probe = Path.Combine(dir, ".studio500-view-write-probe-" + Guid.NewGuid().ToString("N")[..8]);
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return false; }
    }

    public sealed class SaveResult
    {
        public required string Folder { get; init; }
        public required string ManifestPath { get; init; }
        public string? PrevFolder { get; init; }
        public string? BakFolder { get; init; }
    }

    /// <summary>
    /// Write the project as STATION.hmi.json beside a STATION/ folder.
    /// When backupPrev is set and the destination already exists, the previous folder is copied to folder.prev.
    /// Publish also writes a timestamped .bak.
    /// </summary>
    public static SaveResult Save(EditableProject project, string folder, bool backupPrev = true, bool publish = false, DateTime? now = null)
    {
        var dest = Path.GetFullPath(folder);
        if (Refuse(dest) is string why) throw new InvalidOperationException(why);
        var name = Path.GetFileName(dest.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!IsSafeName(name) && !string.IsNullOrWhiteSpace(project.Manifest.Station))
            name = project.Manifest.Station;
        var parent = Path.GetDirectoryName(dest) ?? ".";
        if (Refuse(parent) is string whyParent) throw new InvalidOperationException(whyParent);
        Directory.CreateDirectory(parent);

        project.Station.NeverWrite = HardWriteGuard.NormalizeNeverWrite(project.Station.NeverWrite);
        project.Station.WritableFiles = HardWriteGuard.AllowedWritableFiles(project.Station.WritableFiles);
        foreach (var t in project.Tags.Where(t => HardWriteGuard.IsNeverWrite(project.Station, t.Address)))
            t.Writable = false;
        project.Station.Endpoints = EndpointFloor.LockAll(project.Station.Endpoints, project.ReadOnlyFloor);

        project.Manifest.Station = string.IsNullOrWhiteSpace(project.Manifest.Station) ? name : project.Manifest.Station;
        project.Manifest.Title = string.IsNullOrWhiteSpace(project.Manifest.Title) ? project.Station.Title : project.Manifest.Title;
        project.Manifest.Folder = Path.GetFileName(dest);
        project.Manifest.Format = ProjectFormat.For(project);
        if (project.Station.Endpoints.TryGetValue(project.Station.ActiveEndpoint, out var active))
            project.Manifest.DefaultEndpoint = $"{active.Host}:{active.Port}";

        var manifestPath = Path.Combine(parent, project.Manifest.Station + ".hmi.json");
        // 0.3.11.2: a manifest that lives inside its own project folder ("folder": "." or "") stays where it is, so Save
        // never drops a second .hmi.json one level up (for example in ~/Bartlow/Projects).
        if (project.ManifestPath is string mp && File.Exists(mp)
            && string.Equals(Path.GetFullPath(Path.GetDirectoryName(mp)!).TrimEnd('/'), dest.TrimEnd('/'), StringComparison.Ordinal))
        {
            manifestPath = mp;
            project.Manifest.Folder = ".";
        }
        // 0.3.11.3: saving in place keeps the project's own NAME.hmi.json even when the station id differs from NAME
        // (a Copy with its own station id), so Save never leaves a second manifest beside the folder.
        else if (project.ManifestPath is string mp2 && File.Exists(mp2)
            && string.Equals(Path.GetFullPath(Path.GetDirectoryName(mp2)!).TrimEnd('/'), Path.GetFullPath(parent).TrimEnd('/'), StringComparison.Ordinal)
            && project.SourceFolder is string sf0 && string.Equals(Path.GetFullPath(sf0).TrimEnd('/'), dest.TrimEnd('/'), StringComparison.Ordinal))
            manifestPath = mp2;
        if (Refuse(manifestPath) is string whyMan) throw new InvalidOperationException(whyMan);

        string? prev = null;
        string? bak = null;
        var when = now ?? DateTime.Now;
        if (backupPrev && Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any())
        {
            prev = dest + ".prev";
            if (Directory.Exists(prev)) Directory.Delete(prev, recursive: true);
            CopyDir(dest, prev);
            if (File.Exists(manifestPath))
                File.Copy(manifestPath, manifestPath + ".prev", overwrite: true);
        }
        if (publish && Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any())
        {
            bak = dest + "." + when.ToString("yyyyMMdd-HHmmss") + ".bak";
            bak = UniqueDir(bak);
            CopyDir(dest, bak);
        }

        Directory.CreateDirectory(dest);
        Directory.CreateDirectory(Path.Combine(dest, "screens"));
        Directory.CreateDirectory(Path.Combine(dest, "popups"));
        var objects = project.Screens.SelectMany(s => s.Def.Objects);
        var adoptFrom = !string.IsNullOrWhiteSpace(project.SourceFolder) && Directory.Exists(project.SourceFolder)
            ? project.SourceFolder : dest;
        ImageLibrary.AdoptAll(adoptFrom, objects, project.Sequences);
        var imgRefs = project.ImageRefs();
        ImageLibrary.RequirePresent(adoptFrom, imgRefs);
        ImageLibrary.CopyTree(project.SourceFolder, dest);
        ImageLibrary.RequirePresent(dest, imgRefs, packaged: true);

        WriteJson(manifestPath, project.Manifest);
        WriteJson(Path.Combine(dest, "station.json"), project.Station);
        WriteJson(Path.Combine(dest, "tags.json"), project.Tags);
        WriteJson(Path.Combine(dest, "alarms.json"), project.Alarms);
        WriteJson(Path.Combine(dest, "users.json"), project.Users);
        ScreenHelp.PushToHelpJson(project.Screens.Select(s => s.Def), project.Help);
        WriteJson(Path.Combine(dest, "help.json"), project.Help);
        if (project.Events is { Events.Count: > 0 }) project.Events.Save(dest);
        else if (File.Exists(Path.Combine(dest, ProjectEventFile.FileName))) File.Delete(Path.Combine(dest, ProjectEventFile.FileName));
        if (project.TagDb is not null) project.TagDb.Save(dest);
        else if (File.Exists(Path.Combine(dest, TagDatabase.FileName))) File.Delete(Path.Combine(dest, TagDatabase.FileName));
        if (project.States is not null) File.WriteAllText(Path.Combine(dest, "states.json"), project.States.ToJsonString(StationProject.Json));
        else if (!File.Exists(Path.Combine(dest, "states.json"))) WriteJson(Path.Combine(dest, "states.json"), new Dictionary<string, object>());
        if (project.Flags is not null) File.WriteAllText(Path.Combine(dest, "flags.json"), project.Flags.ToJsonString(StationProject.Json));
        if (project.Sequences is not null) File.WriteAllText(Path.Combine(dest, "sequences.json"), project.Sequences.ToJsonString(StationProject.Json));

        // Remove stale screen files we no longer own, but only in the two editor folders.
        var keepScreens = new HashSet<string>(project.Screens.Where(s => !s.IsPopup).Select(FileNameFor), StringComparer.OrdinalIgnoreCase);
        var keepPopups = new HashSet<string>(project.Screens.Where(s => s.IsPopup).Select(FileNameFor), StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(Path.Combine(dest, "screens"), "*.json"))
            if (!keepScreens.Contains(Path.GetFileName(f))) File.Delete(f);
        foreach (var f in Directory.GetFiles(Path.Combine(dest, "popups"), "*.json"))
            if (!keepPopups.Contains(Path.GetFileName(f))) File.Delete(f);
        foreach (var s in project.Screens)
        {
            var file = Path.Combine(dest, s.IsPopup ? "popups" : "screens", FileNameFor(s));
            if (s.IsPopup) s.Def.Kind = "popup";
            WriteJson(file, s.Def);
            s.FileName = Path.GetFileName(file);
        }

        project.SourceFolder = dest;
        project.ManifestPath = manifestPath;
        project.Dirty = false;
        project.LoadNotes.Clear();
        return new SaveResult { Folder = dest, ManifestPath = manifestPath, PrevFolder = prev, BakFolder = bak };
    }

    /// <summary>Write a Test Run copy under the user temp folder. Does not touch the source project and does not write .prev.</summary>
    public static SaveResult WriteTestRunCopy(EditableProject project)
    {
        var dir = Path.Combine(Path.GetTempPath(), "studio500-view-testrun-" + Guid.NewGuid().ToString("N")[..12],
            string.IsNullOrWhiteSpace(project.Manifest.Station) ? "project" : project.Manifest.Station);
        Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
        // Save() updates pointers and clears Dirty. Test Run must not retarget or clean the author's project.
        var source = project.SourceFolder;
        var manifestPath = project.ManifestPath;
        var dirty = project.Dirty;
        var folder = project.Manifest.Folder;
        var defaultEp = project.Manifest.DefaultEndpoint;
        try
        {
            return Save(project, dir, backupPrev: false, publish: false);
        }
        finally
        {
            project.SourceFolder = source;
            project.ManifestPath = manifestPath;
            project.Dirty = dirty;
            project.Manifest.Folder = folder;
            project.Manifest.DefaultEndpoint = defaultEp;
        }
    }

    static string FileNameFor(EditableScreen s)
    {
        if (!string.IsNullOrWhiteSpace(s.FileName)) return s.FileName;
        var id = string.IsNullOrWhiteSpace(s.Def.Id) ? "screen" : s.Def.Id;
        return (s.IsPopup ? "p-" : "") + SafeFile(id) + ".json";
    }

    static string SafeFile(string id) =>
        Regex.Replace(id, @"[^A-Za-z0-9._-]+", "-");

    static void WriteJson<T>(string path, T value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, StationProject.Json));

    static void CopyDir(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(src, dest, StringComparison.Ordinal));
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            if (ProjectWriter.IsForeignFile(file)) continue;   // never copy a .s5l/.s5s into a backup (0.3.11.2)
            var to = file.Replace(src, dest, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to, overwrite: true);
        }
    }

    static string UniqueDir(string wanted)
    {
        if (!Directory.Exists(wanted) && !File.Exists(wanted)) return wanted;
        for (int i = 2; i < 100; i++)
        {
            var alt = wanted + "-" + i;
            if (!Directory.Exists(alt) && !File.Exists(alt)) return alt;
        }
        throw new InvalidOperationException("too many backups already exist for " + wanted);
    }
}

public sealed class NewProjectOptions
{
    public string Name { get; set; } = "";
    public string Location { get; set; } = ProjectWriter.DefaultRoot();
    public string? StationId { get; set; }
    public string? Title { get; set; }
    public string ProcessorType { get; set; } = "Bul.1766 MicroLogix 1400";
    public string EndpointHost { get; set; } = "127.0.0.1";
    public int EndpointPort { get; set; } = 44838;
    public string? SlcPath { get; set; }
    public string? Description { get; set; }
    public NewProjectUserSeed UserSeed { get; set; } = NewProjectUserSeed.None;
}

public static class NewProject
{
    public static EditableProject Create(NewProjectOptions opt)
    {
        if (!ProjectWriter.IsSafeName(opt.Name))
            throw new ArgumentException("Enter a project name using letters, digits, '_', '-' and '.', up to 64 characters, starting with a letter or digit.");
        if (string.IsNullOrWhiteSpace(opt.Location))
            throw new ArgumentException("Choose a location for the project folder.");
        if (ProjectWriter.Refuse(opt.Location) is string why) throw new InvalidOperationException(why);
        var id = string.IsNullOrWhiteSpace(opt.StationId) ? opt.Name : opt.StationId.Trim();
        if (!ProjectWriter.IsSafeName(id))
            throw new ArgumentException("Station id may use letters, digits, '_', '-' and '.', up to 64 characters.");
        var title = string.IsNullOrWhiteSpace(opt.Title) ? opt.Name : opt.Title!.Trim();
        var folder = Path.GetFullPath(Path.Combine(opt.Location, opt.Name));
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() && !ViewFile.IsMachineFolder(folder))
            throw new InvalidOperationException("The folder already exists and is not empty: " + folder);

        var station = StationDefaults.For(id, title, null, opt.EndpointHost, opt.EndpointPort, opt.ProcessorType);
        station.ProgramFile = Path.GetFileName(opt.SlcPath ?? "");

        var project = new EditableProject
        {
            Station = station,
            Manifest = new HmiManifest
            {
                Format = "jachmi-project/1",
                Station = id,
                Title = title,
                Folder = opt.Name,
                DefaultEndpoint = $"{opt.EndpointHost}:{opt.EndpointPort}",
                Note = string.IsNullOrWhiteSpace(opt.Description) ? "Created in Studio 500 HMI Designer." : opt.Description,
                ProjectVersion = 1
            },
            Dirty = true
        };
        project.Users = DemoUsers.ForSeed(opt.UserSeed);

        if (!string.IsNullOrWhiteSpace(opt.SlcPath) && File.Exists(opt.SlcPath))
        {
            station.ProgramFile = Path.GetFileName(opt.SlcPath);
            try
            {
                using var sha = SHA256.Create();
                using var fs = File.OpenRead(opt.SlcPath);
                station.ProgramSha256 = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
            }
            catch { /* hash is optional */ }
            project.Tags = SlcTagImport.FromSlc(opt.SlcPath);
        }

        // 0.4.1: one blank Main screen (number 1, MinRole 0). No station-specific starter set, no CONFIRM popup,
        // no sample widgets. Existing projects keep their own screens.
        project.Screens.Add(new EditableScreen
        {
            FileName = "1-main.json",
            Def = new ScreenDef
            {
                Id = "main", Title = "Main", Kind = "screen", Number = 1,
                MinRole = WidgetSecurity.NewItemMinRole, Objects = []
            }
        });

        station.NavBar = [.. StarterScreenIds];
        station.HomeScreen = "main";
        foreach (var s in project.Screens.Where(s => !s.IsPopup))
            project.Help[s.Def.Id] = [$"{s.Def.Title} screen. Add help text for the operator here."];
        EndpointFloor.Apply(project);
        return project;
    }

    /// <summary>0.4.1: File > New Project starter (one blank Main screen).</summary>
    public static readonly string[] StarterScreenIds = ["main"];

}

public static class SlcTagImport
{
    static readonly Regex Addr = new(@"\b([IOSBTCNF]\d*:(?:\d+\.)?\d+(?:/\d+)?(?:\.(?:PRE|ACC|LEN|POS|DN|EN|TT|CU|CD))?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Scan an .SLC export for data-table addresses. Descriptions are not invented; source cites the file.</summary>
    public static List<TagDef> FromSlc(string slcPath)
    {
        var text = File.ReadAllText(slcPath);
        var seen = new Dictionary<string, TagDef>(StringComparer.OrdinalIgnoreCase);
        var source = "HMI Designer import from " + Path.GetFileName(slcPath);
        foreach (Match m in Addr.Matches(text))
        {
            string raw = m.Groups[1].Value;
            SlcAddress a;
            try { a = SlcAddress.Parse(raw); }
            catch { continue; }
            if (seen.ContainsKey(a.Canonical)) continue;
            var letter = a.Letter;
            var type = letter == 'F' ? "FLOAT32" : a.IsBit || letter == 'B' ? "BOOL" : "INT16";
            seen[a.Canonical] = new TagDef
            {
                Address = a.Canonical,
                Name = a.Canonical,
                Type = type,
                Writable = PlcLinkOptions.DefaultTagWritable(a),
                MinRole = WidgetSecurity.NewItemMinRole,
                Source = source
            };
        }
        return seen.Values.OrderBy(t => t.Address, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string HashPin(string pin) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(pin)));
}

/// <summary>
/// Endpoint floor: addresses blocked in plc-access.json (blockIps, hmiBlockedRealPlcHosts) are always ReadOnly with AllowRealPlc false.
/// AllowRealPlc is kept for a non-protected, non-loopback host after an explicit Real PLC
/// confirmation (needed to switch the device from 127.0.0.1:44838 to a real PLC address).
/// Loopback always has AllowRealPlc false. A ReadOnly flag that is already true (or floored)
/// cannot be cleared by Lock; use DeviceEndpoints.TryAllowWrites for the explicit write opt-in.
/// A false readOnly may be set to true.
/// </summary>
public static class EndpointFloor
{
    public static bool IsProtectedHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        if (PcccClient.ProtectedHosts.Contains(host)) return true;
        return IPAddress.TryParse(host, out var ip) && PcccClient.ProtectedHosts.Contains(ip.ToString());
    }

    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }

    public static PlcEndpoint Lock(string key, PlcEndpoint ep, IDictionary<string, bool>? floor = null)
    {
        if (IsProtectedHost(ep.Host))
        {
            if (floor is not null) floor[key] = true;
            return ep with { AllowRealPlc = false, ReadOnly = true };
        }
        bool allowReal = ep.AllowRealPlc && !IsLoopbackHost(ep.Host);
        bool floored = floor is not null && floor.TryGetValue(key, out var f) && f;
        bool readOnly = ep.ReadOnly || floored;
        if (readOnly && floor is not null) floor[key] = true;
        return ep with { AllowRealPlc = allowReal, ReadOnly = readOnly };
    }

    public static Dictionary<string, PlcEndpoint> LockAll(IDictionary<string, PlcEndpoint> endpoints, IDictionary<string, bool>? floor = null)
    {
        var locked = new Dictionary<string, PlcEndpoint>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in endpoints) locked[kv.Key] = Lock(kv.Key, kv.Value, floor);
        return locked;
    }

    public static void Apply(EditableProject project) =>
        project.Station.Endpoints = LockAll(project.Station.Endpoints, project.ReadOnlyFloor);
}

/// <summary>Manifest format. "jachmi-project/1" for every 0.3.x project; "/2" once a project uses the Tag Database, :: bindings,
/// expressions or project events. A runtime refuses a format newer than it knows (0.3.x runtimes do not read the field).</summary>
public static class ProjectFormat
{
    public const int Supported = 2;
    public static string For(EditableProject p) => "jachmi-project/" + (UsesV2(p) ? 2 : 1);

    public static bool UsesV2(EditableProject p)
    {
        if (p.TagDb is not null) return true;
        if (p.Events is { Events.Count: > 0 }) return true;
        if (p.Station.ScreenTagsWritable is not null || !string.IsNullOrWhiteSpace(p.Station.ReportScreenNumberTo) || p.Station.ReportScreenNumber is not null) return true;
        if (p.Station.ClockSource is not null || p.Station.ClockPlcSeconds is not null || p.Station.ClockSetMinRole is not null) return true;
        if (p.Screens.Any(s => s.Def.Number is not null)) return true;
        if (p.Alarms.Any(a => !string.IsNullOrWhiteSpace(a.Trigger) && !Binding.LooksLikeAddress(a.Trigger))) return true;
        foreach (var s in p.Screens)
        {
            foreach (var o in s.Def.Objects)
            {
                if (o[ObjectBindings.Key] is not null || StateTables.Has(o) || NumericInputs.Is(o)) return true;
                foreach (var slot in ObjectBindings.Slots(o))
                    if (slot.Read() is string t && !Binding.LooksLikeAddress(t)) return true;
            }
        }
        return false;
    }

    /// <summary>Throws when a manifest's format is newer than this build understands.</summary>
    public static void Check(string? format)
    {
        if (string.IsNullOrWhiteSpace(format)) return;
        var i = format.LastIndexOf('/');
        if (i > 0 && int.TryParse(format[(i + 1)..], out var v) && v > Supported)
            throw new InvalidDataException($"This project is format {format}, made by a newer Studio 500 View. This build reads up to jachmi-project/{Supported}.");
    }
}
