// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12: View editable project (.s5v, S5BIN kind 3) and View compiled runtime (.s5r, kind 4).
// Spec: the Studio 500 container and layout spec sections 5.3, 5.4, 6, 9.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

public static class ViewFile
{
    public const string ManifestEntry = "manifest.json";
    public const string RuntimeEntry = "runtime.json";
    public const string LegacyOpenedNote = "Opened a legacy file. Save will write the Studio 500 binary format.";
    public const string RuntimeRefused = "is a compiled runtime (.s5r). The Designer does not edit a .s5r; open the .s5v source, or use File > Restore from Runtime... to restore it into an editable .s5v.";
    static readonly string[] Required = ["station.json", "tags.json", "alarms.json", "users.json"];
    static readonly HashSet<string> RootJson = new(StringComparer.Ordinal)
    {
        "station.json", "tags.json", "alarms.json", "users.json", "states.json", "flags.json", "sequences.json",
        "help.json", TagDatabase.FileName, ProjectEventFile.FileName
    };

    public static bool IsS5v(string path) => path.EndsWith(".s5v", StringComparison.OrdinalIgnoreCase);
    public static bool IsS5r(string path) => path.EndsWith(".s5r", StringComparison.OrdinalIgnoreCase);
    public static bool IsLegacy(string path) => !IsS5v(path) && !IsS5r(path);

    /// <summary>Project name of a .s5v/.s5r: the file name without extension.</summary>
    public static string NameOf(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>Run / view-work cache: $XDG_CACHE_HOME/studio500/run (default ~/.cache/studio500/run).</summary>
    public static string CacheRoot()
    {
        var x = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var root = !string.IsNullOrWhiteSpace(x) ? x : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        return Path.Combine(root, "studio500", "run");
    }

    // ------------------------------------------------------------------ pack / unpack

    /// <summary>The S5PAY entries of a legacy View project: NAME.hmi.json (as manifest.json, "folder": ".") plus the
    /// folder's files. Root JSON and screens/ popups/ keep their names; everything else (images ...) goes under assets/.
    /// Logic, Sim and machine files (.s5l .s5s .RSS .SLC .NAM .emtp .exob .sim.json ...), backups and .prev are never packed.</summary>
    public static List<(string Name, byte[] Content)> PackLegacy(string? manifestPath, string folder)
    {
        folder = Path.GetFullPath(folder).TrimEnd('/');
        var list = new List<(string, byte[])>();
        JsonNode man;
        if (manifestPath is not null && File.Exists(manifestPath))
            man = JsonNode.Parse(File.ReadAllText(manifestPath)) ?? new JsonObject();
        else
        {
            var st = File.Exists(Path.Combine(folder, "station.json")) ? JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "station.json"))) : null;
            man = new JsonObject { ["format"] = "jachmi-project/1", ["station"] = (string?)st?["station"] ?? Path.GetFileName(folder), ["title"] = (string?)st?["title"] ?? Path.GetFileName(folder) };
        }
        man["folder"] = ".";
        list.Add((ManifestEntry, Encoding.UTF8.GetBytes(man.ToJsonString(StationProject.Json))));
        var seen = new HashSet<string>(StringComparer.Ordinal) { ManifestEntry };
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(folder, f).Replace('\\', '/');
            if (Skip(rel, f)) continue;
            var top = rel.Contains('/') ? rel[..rel.IndexOf('/')] : "";
            string name =
                top == "" && RootJson.Contains(rel) ? rel :
                (top is "screens" or "popups") && rel.Count(c => c == '/') == 1 && rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? rel :
                "assets/" + rel;
            if (seen.Add(name)) list.Add((name, File.ReadAllBytes(f)));
        }
        foreach (var r in Required)
            if (!seen.Contains(r))
            {
                if (r == "station.json")
                {
                    // spec 5.3: station.json is required; a legacy folder without one gets the same defaults Open uses.
                    var sp = StationProject.Open(manifestPath ?? folder);
                    list.Add((r, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(sp.Station, StationProject.Json))));
                }
                else list.Add((r, "[]"u8.ToArray()));
            }
        return list;
    }

    static bool Skip(string rel, string full)
    {
        var parts = rel.Split('/');
        if (parts.Any(p => p.StartsWith('.') || p == "backups" || p.EndsWith(".prev", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))) return true;
        if (rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return true;
        if (ProjectWriter.IsForeignFile(full) || IsS5v(full) || IsS5r(full) || ProjectManager.IsMachineFile(full)) return true;
        if (rel.EndsWith(".hmi.json", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Unpack a View payload into dir as the legacy layout the object model reads:
    /// dir/NAME.hmi.json ("folder": "NAME") + dir/NAME/ (assets/X back to X). Returns the manifest path.</summary>
    public static string Unpack(S5Payload p, string dir, string name)
    {
        if (!ProjectWriter.IsSafeName(name)) name = "project";
        var folder = Path.Combine(dir, name);
        Directory.CreateDirectory(folder);
        JsonNode? man = p.Get(ManifestEntry) is byte[] mb ? JsonNode.Parse(mb) : null;
        if (man is null)
        {
            var rt = p.Get(RuntimeEntry) is byte[] rb ? JsonNode.Parse(rb) : null;
            man = new JsonObject { ["format"] = "jachmi-project/2", ["station"] = (string?)rt?["station"] ?? name, ["title"] = (string?)rt?["title"] ?? name };
        }
        man["folder"] = name;
        foreach (var (entry, content) in p.Files)
        {
            if (entry == ManifestEntry) continue;
            var rel = entry.StartsWith("assets/", StringComparison.Ordinal) ? entry["assets/".Length..] : entry;
            var to = Path.GetFullPath(Path.Combine(folder, rel));
            if (!to.StartsWith(Path.GetFullPath(folder) + "/", StringComparison.Ordinal)) throw new InvalidDataException("Illegal entry " + entry);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.WriteAllBytes(to, content);
        }
        var manPath = Path.Combine(dir, name + ".hmi.json");
        File.WriteAllText(manPath, man.ToJsonString(StationProject.Json));
        return manPath;
    }

    /// <summary>Read an authentic .s5v or .s5r and unpack it to the run cache. Read-only opens (runtime, --validate,
    /// --resolve) share a cache keyed by the file's sha256; the Designer (unique) gets its own work folder.</summary>
    public static string OpenToCache(string path, bool unique = false) => OpenToCache(path, out _, unique);

    public static string OpenToCache(string path, out S5Payload payload, bool unique = false)
    {
        var full = Path.GetFullPath(path);
        var kind = IsS5r(full) ? S5Kind.Runtime : S5Kind.View;
        var bytes = File.ReadAllBytes(full);
        payload = S5Bin.ReadBytes(bytes);
        if (payload.Kind != kind)
            throw new InvalidDataException($"{Path.GetFileName(full)} holds a {S5Bin.KindName(payload.Kind)}, not a {S5Bin.KindName(kind)}. Wrong or corrupt file; refused.");
        CheckRequired(payload, full);
        var name = NameOf(full);
        var root = CacheRoot();
        Directory.CreateDirectory(root);
        Prune(root);
        if (unique)
        {
            var dir = Path.Combine(root, "edit-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            return Unpack(payload, dir, name);
        }
        var key = (kind == S5Kind.Runtime ? "runtime-" : "view-") + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()[..20];
        var shared = Path.Combine(root, key);
        var safe = ProjectWriter.IsSafeName(name) ? name : "project";
        var man = Path.Combine(shared, safe + ".hmi.json");
        if (File.Exists(Path.Combine(shared, ".complete")) && File.Exists(man)) return man;
        var tmp = shared + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        Directory.CreateDirectory(tmp);
        Unpack(payload, tmp, name);
        File.WriteAllText(Path.Combine(tmp, ".complete"), "");
        try { if (Directory.Exists(shared)) Directory.Delete(shared, true); Directory.Move(tmp, shared); }
        catch (IOException) { if (!File.Exists(Path.Combine(shared, ".complete"))) throw; try { Directory.Delete(tmp, true); } catch { } }
        return man;
    }

    static void CheckRequired(S5Payload p, string path)
    {
        var need = p.Kind == S5Kind.Runtime ? Required.Append(RuntimeEntry) : Required.Prepend(ManifestEntry);
        var missing = need.Where(n => p.Get(n) is null).ToList();
        if (missing.Count > 0) throw new InvalidDataException($"{Path.GetFileName(path)} is missing {string.Join(", ", missing)}; refused.");
        if (p.Kind == S5Kind.Runtime)
        {
            var rt = JsonNode.Parse(p.Get(RuntimeEntry)!);
            if ((string?)rt?["format"] != "studio500.viewruntime" || (int?)rt?["formatVersion"] != 1)
                throw new InvalidDataException($"{Path.GetFileName(path)}: runtime.json is not studio500.viewruntime v1; refused.");
        }
    }

    /// <summary>Remove Designer work folders and shared caches not touched for 2 days.</summary>
    static void Prune(string root)
    {
        try
        {
            foreach (var d in Directory.GetDirectories(root))
                if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-2)) Directory.Delete(d, true);
        }
        catch { /* best effort */ }
    }

    // ------------------------------------------------------------------ write with backup

    /// <summary>Back up an existing file to dir/backups/NAME.ext.YYYYMMDD-HHMMSS.bak (local time, spec section 6), then
    /// write the S5BIN file. Returns the backup path or null.</summary>
    public static string? WriteWithBackup(string path, S5Kind kind, IEnumerable<(string Name, byte[] Content)> files, DateTime? now = null, DateTimeOffset? createdUtc = null)
    {
        path = LowerExt(Path.GetFullPath(path));
        if (ProjectWriter.Refuse(path) is string why) throw new InvalidOperationException(why);
        if (RefuseAppTree(path) is string why2) throw new InvalidOperationException(why2);
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        string? bak = null;
        if (File.Exists(path))
        {
            var bdir = Path.Combine(dir, "backups");
            Directory.CreateDirectory(bdir);
            bak = Path.Combine(bdir, Path.GetFileName(path) + "." + (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss") + ".bak");
            for (int i = 2; File.Exists(bak); i++)
                bak = Path.Combine(bdir, Path.GetFileName(path) + "." + (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss") + "-" + i + ".bak");
            File.Copy(path, bak);
        }
        S5Bin.Write(path, kind, files, createdUtc);
        return bak;
    }

    public static string LowerExt(string path)
    {
        var ext = Path.GetExtension(path);
        return ext == ext.ToLowerInvariant() ? path : path[..^ext.Length] + ext.ToLowerInvariant();
    }

    /// <summary>Spec section 6/9: never write under the legacy View install folder (~/Bartlow, the installed app), except the deliberate sample deploy.
    /// Test override: STUDIO500_VIEW_APP_TREE (the older prefix is read too).</summary>
    public static string? RefuseAppTree(string path)
    {
        var app = ViewEnv.Get("APP_TREE") is string e && e.Length > 0 ? e
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Bartlow", ViewLegacyNames.InstallFolder);
        var full = Path.GetFullPath(path);
        var r = Path.GetFullPath(app).TrimEnd('/');
        if (full == r || full.StartsWith(r + "/", StringComparison.Ordinal))
            return $"Refused: {r} is the installed Studio 500 View. Save into {ProjectWriter.DefaultRoot()}.";
        return null;
    }

    // ------------------------------------------------------------------ editable save

    /// <summary>Save the project as a .s5v (the file of record). Writes the legacy layout into a fresh cache folder with
    /// ProjectWriter.Save (same rules: write guard, endpoint floor, images), packs it, backs up the old .s5v, writes.</summary>
    public static string? SaveS5v(EditableProject project, string s5vPath, DateTime? now = null)
    {
        s5vPath = LowerExt(Path.GetFullPath(s5vPath));
        if (!IsS5v(s5vPath)) throw new ArgumentException("A View project is saved as .s5v: " + s5vPath);
        if (ProjectWriter.Refuse(s5vPath) is string why) throw new InvalidOperationException(why);
        if (RefuseAppTree(s5vPath) is string why2) throw new InvalidOperationException(why2);
        var name = NameOf(s5vPath);
        if (!ProjectWriter.IsSafeName(name))
            throw new ArgumentException("Enter a project name using letters, digits, '_', '-' and '.', up to 64 characters, starting with a letter or digit.");
        var root = CacheRoot();
        var stage = Path.Combine(root, "edit-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stage);
        var keepManifest = project.ManifestPath;
        project.ManifestPath = null;   // the cache manifest never names the .s5v
        ProjectWriter.SaveResult saved;
        try { saved = ProjectWriter.Save(project, Path.Combine(stage, name), backupPrev: false); }
        catch { project.ManifestPath = keepManifest; throw; }
        var files = PackLegacy(saved.ManifestPath, saved.Folder);
        var bak = WriteWithBackup(s5vPath, S5Kind.View, files, now);
        project.S5vPath = s5vPath;
        project.Legacy = false;
        project.Manifest.Folder = ".";
        return bak;
    }

    /// <summary>Load a .s5v into a Designer work folder (spec 5.3). A .s5r is refused.</summary>
    public static EditableProject LoadS5v(string path)
    {
        if (IsS5r(path)) throw new InvalidOperationException(Path.GetFileName(path) + " " + RuntimeRefused);
        var full = Path.GetFullPath(path);
        var man = OpenToCache(full, unique: true);
        var e = EditableProject.Load(man);
        e.S5vPath = full;
        e.Legacy = false;
        e.LoadNotes.RemoveAll(n => n.Contains("was not found"));
        return e;
    }

    // ------------------------------------------------------------------ migrate

    /// <summary>CLI --migrate: pack a legacy NAME.hmi.json + NAME/ (or folder) into dest.s5v. The legacy source is only
    /// read. Refuses an existing destination. Inner files are byte-identical to the legacy files (manifest: "folder": ".").</summary>
    public static (string Path, int Entries) Migrate(string legacy, string dest)
    {
        var src = StationProject.ResolvePath(Path.GetFullPath(legacy));
        if (IsS5v(src) || IsS5r(src)) throw new ArgumentException($"{legacy} is already a Studio 500 file; --migrate reads a legacy .hmi.json or project folder.");
        string? manifest = null; string folder;
        if (File.Exists(src) && src.EndsWith(".hmi.json", StringComparison.OrdinalIgnoreCase))
        {
            manifest = src;
            var m = JsonNode.Parse(File.ReadAllText(src))!;
            ProjectFormat.Check((string?)m["format"]);
            folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(src)!, (string?)m["folder"] ?? ""));
        }
        else if (Directory.Exists(src)) folder = src;
        else throw new FileNotFoundException("Legacy View project not found: " + legacy);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Project folder not found: " + folder);
        StationProject.Open(manifest ?? folder);   // must load as a project before it is converted
        dest = LowerExt(Path.GetFullPath(dest));
        if (!IsS5v(dest)) throw new ArgumentException("--out must name a .s5v file: " + dest);
        if (File.Exists(dest)) throw new IOException(dest + " already exists. --migrate never overwrites; choose another --out.");
        if (!ProjectWriter.IsSafeName(NameOf(dest))) throw new ArgumentException("Bad project file name: " + Path.GetFileName(dest));
        var files = PackLegacy(manifest, folder);
        WriteWithBackup(dest, S5Kind.View, files);
        OpenToCache(dest);   // verify it reads back
        return (dest, files.Count);
    }

    // ------------------------------------------------------------------ compile

    public sealed record CompileResult(string Path, string SourceSha256, string SourcePaySha256, string BuiltUtc, int Entries, string? Backup, List<string> Warnings);

    /// <summary>Default Runtime path: &lt;Machine&gt;/Runtime/NAME.s5r when the .s5v is in &lt;Machine&gt;/View/, else a Runtime/ folder beside it.</summary>
    public static string DefaultRuntimePath(string s5v)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(s5v))!;
        var machine = Path.GetFileName(dir).Equals("View", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(dir)! : dir;
        return Path.Combine(machine, "Runtime", NameOf(s5v) + ".s5r");
    }

    /// <summary>Compile a .s5v into a .s5r (spec 5.4): validate first (refuse on any error), keep every non-image
    /// project entry plus only the images actually referenced by screens, popups, widgets, state tables, sequences and
    /// station assets (unused built-in and unused project images are omitted so the runtime package stays small).
    /// runtime.json records omittedImages when any were skipped. Restore still works; PayMatchesSource is false when
    /// images were pruned. Add runtime.json with build time and source hashes, back up and write.</summary>
    public static CompileResult Compile(string s5v, string? outPath, string builderVersion, DateTimeOffset? builtUtc = null)
    {
        var src = Path.GetFullPath(s5v);
        if (IsS5r(src)) throw new ArgumentException(Path.GetFileName(src) + " is already a compiled runtime; --compile reads a .s5v.");
        if (!IsS5v(src)) throw new ArgumentException("--compile reads a .s5v View project (run --migrate first for a legacy .hmi.json): " + s5v);
        var bytes = File.ReadAllBytes(src);
        var pay = S5Bin.ReadBytes(bytes);
        if (pay.Kind != S5Kind.View) throw new InvalidDataException($"{Path.GetFileName(src)} holds a {S5Bin.KindName(pay.Kind)}, not a View project; refused.");
        var man = OpenToCache(src);
        var sp = StationProject.Open(man);
        var errs = sp.Validate(out var warnings);
        if (errs.Count > 0)
            throw new InvalidDataException($"Compile refused: {Path.GetFileName(src)} has {errs.Count} validation error(s). Fix them in the Designer first:\n  " + string.Join("\n  ", errs.Take(20)) + (errs.Count > 20 ? $"\n  ... and {errs.Count - 20} more" : ""));
        var dest = LowerExt(Path.GetFullPath(outPath ?? DefaultRuntimePath(src)));
        if (!IsS5r(dest)) throw new ArgumentException("--out must name a .s5r file: " + dest);
        var built = (builtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var builtText = built.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        var srcSha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var paySha = Convert.ToHexString(SHA256.HashData(S5Bin.PayBytes(pay))).ToLowerInvariant();
        // 0.3.12.8: keep notes, help, layout, Logic link and every non-image entry, but pack only referenced images
        // so unused built-in symbols and unused project images do not inflate the .s5r. Restore still writes those
        // packed entries back; unused images are absent and PayMatchesSource is then false.
        var usedImages = ImageLibrary.UsedPackedImageEntries(sp, pay.Files);
        var omitted = new JsonArray();
        var files = pay.Files.Where(f =>
        {
            if (f.Name == RuntimeEntry) return false;
            if (!ImageLibrary.IsPackedImageEntry(f.Name)) return true;
            if (usedImages.Contains(f.Name)) return true;
            omitted.Add(f.Name);
            return false;
        }).ToList();
        var packedImages = new JsonArray(files.Where(f => ImageLibrary.IsPackedImageEntry(f.Name)).Select(f => (JsonNode)f.Name).ToArray());
        var rt = new JsonObject
        {
            ["format"] = "studio500.viewruntime",
            ["formatVersion"] = 1,
            ["station"] = sp.Station.Station,
            ["title"] = sp.Station.Title,
            ["builtUtc"] = builtText,
            ["builderApp"] = "Studio 500 View",
            ["builderVersion"] = builderVersion,
            ["sourceName"] = Path.GetFileName(src),
            ["sourceSha256"] = srcSha,
            ["sourcePaySha256"] = paySha,
            ["packedImages"] = packedImages,
        };
        if (omitted.Count > 0) rt["omittedImages"] = omitted;
        files.Add((RuntimeEntry, Encoding.UTF8.GetBytes(rt.ToJsonString(StationProject.Json))));
        var bak = WriteWithBackup(dest, S5Kind.Runtime, files);
        // must load back as a runtime
        StationProject.Open(dest);
        return new CompileResult(dest, srcSha, paySha, builtText, files.Count, bak, warnings);
    }

    // ------------------------------------------------------------------ restore

    public sealed record RestoreResult(string Path, int Entries, string? SourceName, string? BuiltUtc, string? SourcePaySha256, bool PayMatchesSource);

    /// <summary>File > Restore from Runtime / CLI --restore: turn a compiled .s5r back into an editable .s5v. Every entry
    /// except runtime.json is written back byte for byte. PayMatchesSource is true when that payload sha256 equals
    /// runtime.json sourcePaySha256 (the source .s5v). After 0.3.12.8, a .s5r that omitted unused images restores
    /// without those images, so PayMatchesSource is false. Refuses an existing destination, OneDrive, original/ and
    /// the installed app tree. The .s5r is only read.</summary>
    public static RestoreResult Restore(string s5r, string dest)
    {
        var src = Path.GetFullPath(s5r);
        if (!IsS5r(src)) throw new ArgumentException("Restore reads a compiled runtime (.s5r): " + s5r);
        dest = LowerExt(Path.GetFullPath(dest));
        if (!IsS5v(dest)) throw new ArgumentException("--out must name a .s5v file: " + dest);
        if (File.Exists(dest) || Directory.Exists(dest)) throw new IOException(dest + " already exists. Restore never overwrites; choose another name.");
        if (!ProjectWriter.IsSafeName(NameOf(dest)))
            throw new ArgumentException("Enter a project name using letters, digits, '_', '-' and '.', up to 64 characters, starting with a letter or digit.");
        if (ProjectWriter.Refuse(dest) is string why) throw new InvalidOperationException(why);
        if (RefuseAppTree(dest) is string why2) throw new InvalidOperationException(why2);
        var pay = S5Bin.Read(src);
        if (pay.Kind != S5Kind.Runtime) throw new InvalidDataException($"{Path.GetFileName(src)} is not a compiled runtime; refused.");
        CheckRequired(pay, src);
        var rt = JsonNode.Parse(pay.Get(RuntimeEntry)!);
        var files = pay.Files.Where(f => f.Name != RuntimeEntry).ToList();
        if (!files.Any(f => f.Name == ManifestEntry))
        {
            // a runtime from another builder without manifest.json: rebuild one from runtime.json
            var man = new JsonObject { ["format"] = "jachmi-project/2", ["station"] = (string?)rt?["station"] ?? NameOf(dest), ["title"] = (string?)rt?["title"] ?? NameOf(dest), ["folder"] = "." };
            files.Add((ManifestEntry, Encoding.UTF8.GetBytes(man.ToJsonString(StationProject.Json))));
        }
        var paySha = Convert.ToHexString(SHA256.HashData(S5Bin.BuildPay(files))).ToLowerInvariant();
        var srcPay = (string?)rt?["sourcePaySha256"];
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        S5Bin.Write(dest, S5Kind.View, files);
        OpenToCache(dest);   // must read back as a View project
        return new RestoreResult(dest, files.Count, (string?)rt?["sourceName"], (string?)rt?["builtUtc"], srcPay,
            srcPay is not null && string.Equals(srcPay, paySha, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Restore default: ~/Bartlow/Projects/NAME.s5v (NAME = the runtime's file name).</summary>
    public static string DefaultRestorePath(string s5r) => Path.Combine(ProjectWriter.DefaultRoot(), NameOf(s5r) + ".s5v");

    // ------------------------------------------------------------------ layout (spec section 6)

    static readonly string[] MachineSubdirs = ["original", "Logic", "Sim", "View", "Runtime", "Exports", "work"];

    /// <summary>The &lt;Machine&gt; folder a View project belongs to: the parent of View/ (a .s5v) or of work/ (legacy),
    /// or a folder holding original/ Logic/ Sim/ View/ Runtime/ work/. Null when none applies.</summary>
    public static string? MachineFolder(EditableProject p)
    {
        var start = p.S5vPath is string v ? Path.GetDirectoryName(Path.GetFullPath(v))
            : p.ManifestPath is string m ? Path.GetDirectoryName(Path.GetFullPath(m))
            : p.SourceFolder is string sf ? Path.GetDirectoryName(Path.GetFullPath(sf)) : null;
        return MachineFolderOf(start);
    }

    public static string? MachineFolderOf(string? dir)
    {
        for (int i = 0; dir is not null && i < 3; i++, dir = Path.GetDirectoryName(dir))
        {
            var leaf = Path.GetFileName(dir);
            if (leaf is "View" or "work" or "Runtime" or "Logic" or "Sim") return Path.GetDirectoryName(dir);
            if (IsMachineFolder(dir)) return dir;
        }
        return null;
    }

    public static bool IsMachineFolder(string dir) =>
        Directory.Exists(dir) && MachineSubdirs.Count(d => Directory.Exists(Path.Combine(dir, d))) > 0
        && (Directory.Exists(Path.Combine(dir, "original")) || Directory.Exists(Path.Combine(dir, "Logic")) || Directory.Exists(Path.Combine(dir, "View")) || Directory.Exists(Path.Combine(dir, "work")));

    /// <summary>Save As start folder: the .s5v's folder; for a legacy project &lt;Machine&gt;/View/ (else the machine folder).</summary>
    public static string? SaveFolder(EditableProject p)
    {
        if (p.S5vPath is string v && Path.GetDirectoryName(v) is string d && Directory.Exists(d)) return d;
        if (MachineFolder(p) is string m)
            return Directory.Exists(Path.Combine(m, "View")) ? Path.Combine(m, "View") : m;
        return p.ManifestPath is string mp && Path.GetDirectoryName(mp) is string md && Directory.Exists(md) ? md : null;
    }

    /// <summary>Station &gt; PLC project file Browse... start: the sibling &lt;Machine&gt;/Logic/ when it exists, else the
    /// machine work/ folder (legacy), else the project's folder.</summary>
    public static string? LogicBrowseFolder(EditableProject p)
    {
        if (MachineFolder(p) is string m)
        {
            if (Directory.Exists(Path.Combine(m, "Logic"))) return Path.Combine(m, "Logic");
            if (Directory.Exists(Path.Combine(m, "work"))) return Path.Combine(m, "work");
            return m;
        }
        var d = p.LinkBase is string lb && Path.GetDirectoryName(Path.GetFullPath(lb).TrimEnd('/')) is string up ? (p.S5vPath is null ? up : lb) : null;
        return d is not null && Directory.Exists(d) ? d : null;
    }

    /// <summary>New Project destination: LOCATION/NAME.s5v when LOCATION is a View/ folder, LOCATION/View/NAME.s5v when it
    /// is a machine folder, else LOCATION/NAME/View/NAME.s5v (a new machine folder). An existing file is refused.</summary>
    public static string NewProjectPath(string location, string name)
    {
        var loc = Path.GetFullPath(location).TrimEnd('/');
        string path = Path.GetFileName(loc) == "View" ? Path.Combine(loc, name + ".s5v")
            : IsMachineFolder(loc) ? Path.Combine(loc, "View", name + ".s5v")
            : Path.Combine(loc, name, "View", name + ".s5v");   // also when LOCATION/NAME is an existing machine folder
        if (Directory.Exists(Path.Combine(loc, name)) && !IsMachineFolder(Path.Combine(loc, name)) && Path.GetFileName(loc) != "View" && !IsMachineFolder(loc)
            && Directory.EnumerateFileSystemEntries(Path.Combine(loc, name)).Any())
            throw new IOException(Path.Combine(loc, name) + " already exists and is not a machine folder. Choose another name or location.");
        if (File.Exists(path)) throw new IOException(path + " already exists. Choose another name.");
        return path;
    }

    public static JsonNode? RuntimeInfo(string s5r) =>
        S5Bin.Read(s5r).Get(RuntimeEntry) is byte[] b ? JsonNode.Parse(b) : null;
}
