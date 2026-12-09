using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>0.3.11.3: one View project on disk, found from a .hmi.json, its folder, or a machine work/ folder.</summary>
public sealed record ProjectLocation(
    string Name,            // NAME: the manifest file name without .hmi.json, else the folder name
    string? ManifestPath,   // PARENT/NAME.hmi.json (or FOLDER/NAME.hmi.json when self-contained); null for a bare folder
    string Folder,          // the folder that holds station.json, screens/, popups/ ...
    string Parent,          // where NAME.hmi.json and NAME/ sit side by side (the folder's parent)
    bool SelfContained,     // the manifest sits inside its own folder ("folder": ".")
    bool IsS5v = false);    // 0.3.12: ManifestPath is the NAME.s5v file of record; Folder = Parent = its folder

/// <summary>What Delete would remove, listed for the confirm dialog. Refusal is set when Delete must not run.</summary>
public sealed record DeletePlan(ProjectLocation Project, IReadOnlyList<string> Paths, string? Refusal);

/// <summary>
/// 0.3.11.3: Copy, Rename and Delete View projects (Designer File menu and Start page). Non-UI and tested offline.
/// Rules: only View project files are copied, moved or deleted. A machine folder's Logic files (.s5l, .s5s, .RSS, .SLC,
/// .NAM, .emtp, .exob, .E*, *.sim.json ...) are never touched. The app's own shipped projects/ folder can be copied from
/// but never renamed, deleted or copied into. OneDrive and original/ folders are refused (ProjectWriter.Refuse).
/// </summary>
public static class ProjectManager
{
    /// <summary>Files and folders a View project owns inside its folder.</summary>
    public static readonly string[] HmiFiles =
        ["station.json", "tags.json", "alarms.json", "users.json", "help.json", "states.json", "flags.json", "sequences.json",
         TagDatabase.FileName, ProjectEventFile.FileName];
    public static readonly string[] HmiDirs = ["screens", "popups", ImageLibrary.ProjectDir];

    static readonly string[] MachineExt =
        [".s5l", ".s5s", ".rss", ".slc", ".nam", ".emtp", ".exob", ".eas", ".eic", ".erp", ".esg", ".acd", ".l5x", ".apa"];

    /// <summary>A Logic / Sim / machine file a View project operation never copies, moves or deletes.</summary>
    public static bool IsMachineFile(string path)
    {
        var n = Path.GetFileName(path);
        if (n.EndsWith(".sim.json", StringComparison.OrdinalIgnoreCase)) return true;
        return MachineExt.Any(e => n.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The shipped projects folder (projects/ beside the app).</summary>
    public static string ShippedRoot(string? appDir = null) =>
        Path.GetFullPath(Path.Combine(appDir ?? AppContext.BaseDirectory, "projects"));

    public static bool IsShipped(string path, string? appDir = null) => IsUnder(path, ShippedRoot(appDir));

    static bool IsUnder(string path, string root)
    {
        var p = Path.GetFullPath(path).TrimEnd('/');
        var r = root.TrimEnd('/');
        return p == r || p.StartsWith(r + "/", StringComparison.Ordinal);
    }

    static string Full(string p) => Path.GetFullPath(p).TrimEnd('/');

    /// <summary>Find the project at a .hmi.json, its folder, or a work/ folder with one .hmi.json.</summary>
    public static ProjectLocation Locate(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose a View project (.hmi.json or its folder).");
        if (ViewFile.IsS5r(path)) throw new InvalidOperationException(Path.GetFileName(path) + " " + ViewFile.RuntimeRefused);
        if (ViewFile.IsS5v(path))
        {
            var fp = Full(path);
            if (!File.Exists(fp)) throw new FileNotFoundException("Project not found: " + fp);
            var dirS = Path.GetDirectoryName(fp)!;
            return new ProjectLocation(ViewFile.NameOf(fp), fp, dirS, dirS, false, IsS5v: true);
        }
        path = StationProject.ResolvePath(Full(path));
        if (File.Exists(path) && path.EndsWith(".hmi.json", StringComparison.OrdinalIgnoreCase))
        {
            var m = JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException("empty " + path);
            ProjectFormat.Check((string?)m["format"]);
            var dir = Path.GetDirectoryName(path)!;
            var f = (string?)m["folder"] ?? "";
            var folder = Full(Path.Combine(dir, f));
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"{Path.GetFileName(path)}: the project folder {folder} does not exist.");
            var name = Path.GetFileName(path)[..^".hmi.json".Length];
            bool self = folder == Full(dir);
            return new ProjectLocation(name, path, folder, self ? Path.GetDirectoryName(folder)! : dir, self);
        }
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Project not found: " + path);
        var full = Full(path);
        if (!File.Exists(Path.Combine(full, "station.json")) && !Directory.Exists(Path.Combine(full, "screens")))
            throw new InvalidDataException(full + " is not a View project (no .hmi.json, station.json or screens/).");
        var parent = Path.GetDirectoryName(full)!;
        var nm = Path.GetFileName(full);
        var guess = Path.Combine(parent, nm + ".hmi.json");
        if (File.Exists(guess))
        {
            var loc = Locate(guess);
            if (loc.Folder == full) return loc;
        }
        return new ProjectLocation(nm, null, full, parent, false);
    }

    /// <summary>Non-HMI entries in a self-contained project folder (anything outside HmiFiles / HmiDirs / its manifest).</summary>
    public static List<string> ForeignEntries(ProjectLocation p)
    {
        var own = new HashSet<string>(HmiFiles.Concat(HmiDirs), StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var e in Directory.EnumerateFileSystemEntries(p.Folder).OrderBy(x => x, StringComparer.Ordinal))
        {
            var n = Path.GetFileName(e);
            if (own.Contains(n)) continue;
            if (p.ManifestPath is not null && Full(e) == Full(p.ManifestPath)) continue;
            if (n.EndsWith(".hmi.json.prev", StringComparison.Ordinal)) continue;
            list.Add(e);
        }
        return list;
    }

    static List<string> MachineFilesIn(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(IsMachineFile).OrderBy(x => x, StringComparer.Ordinal).ToList();

    static void CheckName(string name)
    {
        if (!ProjectWriter.IsSafeName(name))
            throw new ArgumentException("Enter a project name using letters, digits, '_', '-' and '.', up to 64 characters, starting with a letter or digit.");
        if (name.EndsWith(".prev", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A project name may not end in .prev or .bak (those are backups).");
    }

    static void RefuseShipped(string path, string what, string? appDir)
    {
        if (IsShipped(path, appDir))
            throw new InvalidOperationException($"{what} refused: {path} is a shipped project in {ShippedRoot(appDir)}. Copy it to {ProjectWriter.DefaultRoot()} first.");
    }

    static void RefuseCollision(string parent, string name)
    {
        var man = Path.Combine(parent, name + ".hmi.json");
        var dir = Path.Combine(parent, name);
        if (File.Exists(man)) throw new IOException($"{man} already exists. Choose another name.");
        if (File.Exists(dir)) throw new IOException($"{dir} already exists as a file. Choose another name.");
        if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) throw new IOException($"{dir} already exists and is not empty. Choose another name.");
    }

    static JsonSerializerOptions Opt => StationProject.Json;

    static void WriteNode(string path, JsonNode node)
    {
        var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..6];
        File.WriteAllText(tmp, node.ToJsonString(Opt) + "\n");
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Copy a View project to DESTPARENT/NEWNAME.hmi.json + DESTPARENT/NEWNAME/. Station id and title default to
    /// the new name. The copy's station.json loses plcProjectFile, plcProjectSha256 and plcProjectSynced (link the new
    /// machine's .s5l on its Station page). Returns the new manifest path.</summary>
    public static string Copy(string source, string destParent, string newName, string? stationId = null, string? title = null, string? appDir = null)
    {
        CheckName(newName);
        var src = Locate(source);
        stationId = string.IsNullOrWhiteSpace(stationId) ? newName : stationId.Trim();
        title = string.IsNullOrWhiteSpace(title) ? newName : title.Trim();
        if (!ProjectWriter.IsSafeName(stationId)) throw new ArgumentException("Station id may use letters, digits, '_', '-' and '.', up to 64 characters.");
        if (string.IsNullOrWhiteSpace(destParent)) throw new ArgumentException("Choose the folder to copy into.");
        var parent = Full(destParent);
        if (ProjectWriter.Refuse(parent) is string why) throw new InvalidOperationException(why);
        if (IsShipped(parent, appDir)) throw new InvalidOperationException($"Copy refused: {ShippedRoot(appDir)} holds the shipped projects. Copy to {ProjectWriter.DefaultRoot()}.");
        return CopyS5v(src, parent, newName, stationId, title);
    }

    /// <summary>0.3.12: Copy writes DESTPARENT/NEWNAME.s5v (S5BIN kind 3) from a .s5v or a legacy project (spec 5.3).
    /// The legacy source is only read. Station id/title set, the Logic link (plcProjectFile, plcProjectSha256,
    /// plcProjectSynced) cleared. An existing NEWNAME.s5v is refused.</summary>
    static string CopyS5v(ProjectLocation src, string parent, string newName, string stationId, string title)
    {
        var dest = Path.Combine(parent, newName + ".s5v");
        if (File.Exists(dest) || Directory.Exists(dest)) throw new IOException($"{dest} already exists. Choose another name.");
        if (ViewFile.RefuseAppTree(dest) is string whyApp) throw new InvalidOperationException(whyApp);
        var files = src.IsS5v ? S5Bin.Read(src.ManifestPath!).Files.ToList() : ViewFile.PackLegacy(src.ManifestPath, src.Folder);
        var outFiles = new List<(string, byte[])>();
        foreach (var (n, c) in files)
        {
            if (n == ViewFile.ManifestEntry)
            {
                var man = JsonNode.Parse(c)!.AsObject();
                SetCi(man, "station", stationId); SetCi(man, "title", title); SetCi(man, "folder", ".");
                outFiles.Add((n, System.Text.Encoding.UTF8.GetBytes(man.ToJsonString(Opt))));
            }
            else if (n == "station.json")
            {
                var st = JsonNode.Parse(c)!.AsObject();
                SetCi(st, "station", stationId); SetCi(st, "title", title);
                foreach (var k in new[] { "plcProjectFile", "plcProjectSha256", "plcProjectSynced" }) RemoveCi(st, k);
                outFiles.Add((n, System.Text.Encoding.UTF8.GetBytes(st.ToJsonString(Opt))));
            }
            else outFiles.Add((n, c));
        }
        Directory.CreateDirectory(parent);
        S5Bin.Write(dest, S5Kind.View, outFiles);
        return dest;
    }

    /// <summary>0.3.11.3 legacy pair copy (NEWNAME.hmi.json + NEWNAME/). Kept for reference and tests of the legacy
    /// rules; 0.3.12 Copy writes a .s5v instead.</summary>
    static string CopyLegacy(ProjectLocation src, string parent, string newName, string stationId, string title)
    {
        RefuseCollision(parent, newName);
        var dest = Path.Combine(parent, newName);
        if (IsUnder(dest, src.Folder)) throw new InvalidOperationException("Copy refused: the copy cannot go inside the project it copies.");
        Directory.CreateDirectory(parent);
        var tmp = Path.Combine(parent, "." + newName + ".copying-" + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            Directory.CreateDirectory(tmp);
            if (src.SelfContained)
            {
                foreach (var f in HmiFiles) if (File.Exists(Path.Combine(src.Folder, f))) File.Copy(Path.Combine(src.Folder, f), Path.Combine(tmp, f));
                foreach (var d in HmiDirs) if (Directory.Exists(Path.Combine(src.Folder, d))) CopyTree(Path.Combine(src.Folder, d), Path.Combine(tmp, d));
            }
            else CopyTree(src.Folder, tmp);
            var stPath = Path.Combine(tmp, "station.json");
            if (File.Exists(stPath))
            {
                var st = JsonNode.Parse(File.ReadAllText(stPath))!.AsObject();
                SetCi(st, "station", stationId); SetCi(st, "title", title);
                foreach (var k in new[] { "plcProjectFile", "plcProjectSha256", "plcProjectSynced" }) RemoveCi(st, k);
                WriteNode(stPath, st);
            }
            JsonObject man;
            if (src.ManifestPath is not null) man = JsonNode.Parse(File.ReadAllText(src.ManifestPath))!.AsObject();
            else man = new JsonObject { ["format"] = "jachmi-project/1" };
            SetCi(man, "station", stationId); SetCi(man, "title", title); SetCi(man, "folder", newName);
            if (Directory.Exists(dest)) Directory.Delete(dest);   // empty (checked above)
            Directory.Move(tmp, dest);
            var manPath = Path.Combine(parent, newName + ".hmi.json");
            WriteNode(manPath, man);
            return manPath;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
    }

    static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            if (IsMachineFile(f)) continue;
            File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
        }
    }

    static string? KeyCi(JsonObject o, string key) => o.Select(kv => kv.Key).FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
    static void SetCi(JsonObject o, string key, string value) { var k = KeyCi(o, key) ?? key; o[k] = value; }
    static void RemoveCi(JsonObject o, string key) { if (KeyCi(o, key) is string k) o.Remove(k); }
    static string? GetCi(JsonObject o, string key) => KeyCi(o, key) is string k && o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>Rename NAME.hmi.json + NAME/ (and their .prev backups) to NEWNAME. The manifest folder becomes NEWNAME;
    /// station id and title change too when alsoStation is set and they equal the old name. A self-contained folder
    /// ("folder": ".") is renamed only when it holds nothing but View files. Returns the new manifest path (or folder).</summary>
    public static string Rename(string target, string newName, bool alsoStation = true, string? appDir = null)
    {
        CheckName(newName);
        var p = Locate(target);
        if (p.IsS5v) return RenameS5v(p, newName, alsoStation, appDir);
        RefuseShipped(p.Folder, "Rename", appDir);
        throw new InvalidOperationException(LegacyRefusal("Rename", p));
    }

    /// <summary>0.3.12: Rename / Delete work on .s5v files (spec 5.3). A legacy NAME.hmi.json + NAME/ is import-only.</summary>
    static string LegacyRefusal(string what, ProjectLocation p) =>
        $"{what} refused: {p.ManifestPath ?? p.Folder} is a legacy View project (.hmi.json + folder). Studio 500 View now keeps a project as one .s5v file. Use Copy (writes NEWNAME.s5v) or File > Save As, or migrate it with --migrate; {what} works on the .s5v.";

    static string RenameS5v(ProjectLocation p, string newName, bool alsoStation, string? appDir)
    {
        RefuseShipped(p.ManifestPath!, "Rename", appDir);
        if (ProjectWriter.Refuse(p.ManifestPath!) is string why) throw new InvalidOperationException(why);
        if (newName == p.Name) throw new ArgumentException("The new name is the same as the old name.");
        var dest = Path.Combine(p.Parent, newName + ".s5v");
        bool caseOnly = dest.Equals(p.ManifestPath, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(dest) || Directory.Exists(dest))) throw new IOException($"{dest} already exists. Choose another name.");
        var pay = S5Bin.Read(p.ManifestPath!);
        if (pay.Kind != S5Kind.View) throw new InvalidDataException(p.ManifestPath + " is not a View project; refused.");
        var outFiles = new List<(string, byte[])>();
        foreach (var (n, c) in pay.Files)
        {
            if (alsoStation && (n == ViewFile.ManifestEntry || n == "station.json"))
            {
                var o = JsonNode.Parse(c)!.AsObject();
                if (GetCi(o, "station") is string s && s == p.Name) SetCi(o, "station", newName);
                if (GetCi(o, "title") is string t && t == p.Name) SetCi(o, "title", newName);
                if (n == ViewFile.ManifestEntry) SetCi(o, "folder", ".");
                outFiles.Add((n, System.Text.Encoding.UTF8.GetBytes(o.ToJsonString(Opt))));
            }
            else outFiles.Add((n, c));
        }
        var tmpDest = caseOnly ? Path.Combine(p.Parent, "." + newName + ".renaming-" + Guid.NewGuid().ToString("N")[..6] + ".s5v") : dest;
        S5Bin.Write(tmpDest, S5Kind.View, outFiles, createdUtc: pay.CreatedUtc);
        File.Delete(p.ManifestPath!);
        if (caseOnly) File.Move(tmpDest, dest);
        // backups move along: backups/OLD.s5v.*.bak -> backups/NEW.s5v.*.bak
        var bdir = Path.Combine(p.Parent, "backups");
        if (Directory.Exists(bdir))
            foreach (var b in BackupsOf(p))
            {
                var nb = Path.Combine(bdir, newName + ".s5v" + Path.GetFileName(b)[(p.Name + ".s5v").Length..]);
                if (!File.Exists(nb)) File.Move(b, nb);
            }
        return dest;
    }

    /// <summary>backups/NAME.s5v.*.bak beside a .s5v.</summary>
    static List<string> BackupsOf(ProjectLocation p)
    {
        var bdir = Path.Combine(p.Parent, "backups");
        if (!Directory.Exists(bdir)) return [];
        return Directory.GetFiles(bdir).Where(f => Path.GetFileName(f).StartsWith(p.Name + ".s5v.", StringComparison.Ordinal) && f.EndsWith(".bak", StringComparison.Ordinal))
            .OrderBy(x => x, StringComparer.Ordinal).ToList();
    }

    static string RenameLegacy(string target, string newName, bool alsoStation = true, string? appDir = null)
    {
        var p = Locate(target);
        RefuseShipped(p.Folder, "Rename", appDir);
        if (ProjectWriter.Refuse(p.Parent) is string why) throw new InvalidOperationException(why);
        if (newName == p.Name && Path.GetFileName(p.Folder) == newName) throw new ArgumentException("The new name is the same as the old name.");
        if (p.SelfContained)
        {
            var foreign = ForeignEntries(p);
            if (foreign.Count > 0)
                throw new InvalidOperationException($"Rename refused: {p.Folder} also holds files that are not part of the View project ({string.Join(", ", foreign.Take(6).Select(Path.GetFileName))}{(foreign.Count > 6 ? ", ..." : "")}). Rename only the View project inside a machine folder, never the machine folder.");
        }
        else if (MachineFilesIn(p.Folder) is { Count: > 0 } mf)
            throw new InvalidOperationException($"Rename refused: {p.Folder} holds machine files ({string.Join(", ", mf.Take(6).Select(Path.GetFileName))}).");
        var newFolder = Path.Combine(p.Parent, newName);
        if (newFolder != p.Folder && (Directory.Exists(newFolder) || File.Exists(newFolder))) throw new IOException($"{newFolder} already exists. Choose another name.");
        string? newMan = p.ManifestPath is null ? null : p.SelfContained ? Path.Combine(newFolder, newName + ".hmi.json") : Path.Combine(p.Parent, newName + ".hmi.json");
        if (!p.SelfContained && newMan is not null && File.Exists(newMan) && Full(newMan) != Full(p.ManifestPath!)) throw new IOException($"{newMan} already exists. Choose another name.");

        var oldName = p.Name;
        var oldFolderName = Path.GetFileName(p.Folder);
        // backups move along when the new names are free
        var prevDir = p.Folder + ".prev";
        var prevMan = p.ManifestPath is null || p.SelfContained ? null : p.ManifestPath + ".prev";

        if (newFolder != p.Folder) Directory.Move(p.Folder, newFolder);
        string? manNow = null;
        if (p.ManifestPath is not null)
        {
            var cur = p.SelfContained ? Path.Combine(newFolder, Path.GetFileName(p.ManifestPath)) : p.ManifestPath;
            if (Full(cur) != Full(newMan!)) File.Move(cur, newMan!);
            manNow = newMan;
            var m = JsonNode.Parse(File.ReadAllText(manNow!))!.AsObject();
            if (!p.SelfContained) SetCi(m, "folder", newName);
            if (alsoStation)
            {
                if (GetCi(m, "station") is string s && (s == oldName || s == oldFolderName)) SetCi(m, "station", newName);
                if (GetCi(m, "title") is string t && (t == oldName || t == oldFolderName)) SetCi(m, "title", newName);
            }
            WriteNode(manNow!, m);
            if (p.SelfContained && File.Exists(Path.Combine(newFolder, Path.GetFileName(p.ManifestPath) + ".prev")))
                File.Move(Path.Combine(newFolder, Path.GetFileName(p.ManifestPath) + ".prev"), newMan + ".prev", overwrite: false);
        }
        var stPath = Path.Combine(newFolder, "station.json");
        if (alsoStation && File.Exists(stPath))
        {
            var st = JsonNode.Parse(File.ReadAllText(stPath))!.AsObject();
            bool ch = false;
            if (GetCi(st, "station") is string s && (s == oldName || s == oldFolderName)) { SetCi(st, "station", newName); ch = true; }
            if (GetCi(st, "title") is string t && (t == oldName || t == oldFolderName)) { SetCi(st, "title", newName); ch = true; }
            if (ch) WriteNode(stPath, st);
        }
        if (Directory.Exists(prevDir) && !Directory.Exists(newFolder + ".prev") && Full(prevDir) != Full(newFolder + ".prev")) Directory.Move(prevDir, newFolder + ".prev");
        if (prevMan is not null && File.Exists(prevMan) && newMan is not null && !File.Exists(newMan + ".prev")) File.Move(prevMan, newMan + ".prev");
        return manNow ?? newFolder;
    }

    /// <summary>What Delete removes: NAME.hmi.json, NAME/, NAME.hmi.json.prev and NAME.prev/ (when present). Refusal is
    /// set for a shipped project, a self-contained folder with any non-View file, a project folder holding machine
    /// files, or a folder that is a projects root or home.</summary>
    public static DeletePlan PlanDelete(string target, string? appDir = null)
    {
        var p = Locate(target);
        if (p.IsS5v)
        {
            // 0.3.12: NAME.s5v and backups/NAME.s5v.*.bak only. Logic/, Sim/ and anything else are never listed.
            string? r = null;
            if (IsShipped(p.ManifestPath!, appDir)) r = $"Delete refused: {p.ManifestPath} is a shipped project in {ShippedRoot(appDir)}.";
            else if (ProjectWriter.Refuse(p.ManifestPath!) is string why) r = why;
            else
            {
                try { if (S5Bin.Read(p.ManifestPath!).Kind != S5Kind.View) r = "Delete refused: not a View project."; }
                catch (Exception ex) { r = $"Delete refused: {Path.GetFileName(p.ManifestPath)} is not an authentic View project file ({ex.Message})."; }
            }
            var list = new List<string> { p.ManifestPath! };
            list.AddRange(BackupsOf(p));
            return new DeletePlan(p, list, r);
        }
        return new DeletePlan(p, [p.ManifestPath ?? p.Folder], LegacyRefusal("Delete", p));
    }

    static DeletePlan PlanDeleteLegacy(string target, string? appDir = null)
    {
        var p = Locate(target);
        var paths = new List<string>();
        string? refuse = null;
        if (IsShipped(p.Folder, appDir) || (p.ManifestPath is not null && IsShipped(p.ManifestPath, appDir)))
            refuse = $"Delete refused: {p.Name} is a shipped project in {ShippedRoot(appDir)}.";
        else if (ProjectWriter.Refuse(p.Folder) is string why) refuse = why;
        else if (new[] { ProjectWriter.DefaultRoot(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "/" }
                 .Where(x => !string.IsNullOrWhiteSpace(x)).Any(x => Full(x) == p.Folder))
            refuse = $"Delete refused: {p.Folder} is not a project folder.";
        else if (p.SelfContained && ForeignEntries(p) is { Count: > 0 } foreign)
            refuse = $"Delete refused: {p.Folder} also holds files that are not part of the View project ({string.Join(", ", foreign.Take(6).Select(Path.GetFileName))}{(foreign.Count > 6 ? ", ..." : "")}). Nothing was deleted.";
        else if (MachineFilesIn(p.Folder) is { Count: > 0 } mf)
            refuse = $"Delete refused: {p.Folder} holds machine files ({string.Join(", ", mf.Take(6).Select(Path.GetFileName))}). Nothing was deleted.";
        else if (Directory.GetFiles(p.Folder, "*.hmi.json", SearchOption.AllDirectories).Any(f => p.ManifestPath is null || Full(f) != Full(p.ManifestPath)))
            refuse = $"Delete refused: {p.Folder} holds another View project.";
        if (p.ManifestPath is not null && !p.SelfContained) paths.Add(p.ManifestPath);
        paths.Add(p.Folder + "/");
        if (p.ManifestPath is not null && !p.SelfContained && File.Exists(p.ManifestPath + ".prev")) paths.Add(p.ManifestPath + ".prev");
        if (Directory.Exists(p.Folder + ".prev"))
        {
            var prev = new ProjectLocation(p.Name, null, p.Folder + ".prev", p.Parent, true);
            if (MachineFilesIn(prev.Folder).Count == 0) paths.Add(p.Folder + ".prev/");
            else refuse ??= $"Delete refused: {prev.Folder} holds machine files.";
        }
        return new DeletePlan(p, paths, refuse);
    }

    /// <summary>The Delete button enables only when the exact project name is typed (case-sensitive, no trimming).</summary>
    /// <summary>0.3.12.3: no typed name. Delete is allowed for a .s5v the plan does not refuse
    /// (the legacy install folder's projects/, legacy pairs, Logic/, Sim/ and the rest stay refused by PlanDelete).</summary>
    public static bool CanDelete(DeletePlan? plan) => plan is not null && plan.Refusal is null && plan.Project.IsS5v;

    /// <summary>Delete exactly the plan's paths. Throws (deleting nothing) when the plan is refused. The plan is checked
    /// again just before deleting (same paths, still allowed).</summary>
    public static void Delete(DeletePlan plan, string? appDir = null)
    {
        if (plan.Refusal is not null) throw new InvalidOperationException(plan.Refusal);
        if (!CanDelete(plan)) throw new InvalidOperationException("Only a Studio 500 View project (.s5v) can be deleted here.");
        var again = PlanDelete(plan.Project.ManifestPath ?? plan.Project.Folder, appDir);
        if (again.Refusal is not null) throw new InvalidOperationException(again.Refusal);
        if (!again.Paths.SequenceEqual(plan.Paths)) throw new InvalidOperationException("The project changed on disk since the list was shown. Open Delete Project again.");
        foreach (var path in plan.Paths)
        {
            if (path.EndsWith('/')) { var d = path.TrimEnd('/'); if (Directory.Exists(d)) Directory.Delete(d, true); }
            else if (File.Exists(path)) File.Delete(path);
        }
    }
}
