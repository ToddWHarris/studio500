using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

/// <summary>
/// Project Images library (Assets > Images) and Designer catalog adoption.
/// Stored ImageName is always a project path: images/name.png, images/Folder/name.png,
/// or images/Builtin/Category/name.png after a built-in symbol is placed or saved.
/// The module library is a Designer-only catalog; runtime never resolves builtin/ from the app.
/// </summary>
public sealed class MissingImagesException : InvalidOperationException
{
    public IReadOnlyList<string> Problems { get; }
    public MissingImagesException(IEnumerable<string> problems)
        : base(Format(problems))
    {
        Problems = problems.ToList();
    }

    public static string Format(IEnumerable<string> problems)
    {
        var list = problems.ToList();
        var title = list.Count == 1
            ? "Cannot save, Test Run, or Publish: 1 image is missing from the project library."
            : $"Cannot save, Test Run, or Publish: {list.Count} images are missing from the project library.";
        return title + Environment.NewLine + string.Join(Environment.NewLine, list.Select(e => "  " + e));
    }
}

public static class ImageLibrary
{
    public const string ProjectDir = "images";
    public const string ProjectPrefix = "images/";
    public const string BuiltinPrefix = "builtin/";
    public const string BuiltinProjectDir = "Builtin";
    /// <summary>0.3.12.8: tree tag for Assets &gt; Images &gt; Project Images (same list as the parent Images node).</summary>
    public const string ProjectImagesKey = "project-images";
    public const int DefaultPlaceMax = 100;

    public static string ProjectRoot(string projectFolder) => Path.Combine(projectFolder, ProjectDir);

    public static bool IsBuiltin(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Replace('\\', '/').StartsWith(BuiltinPrefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsProjectImage(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.Replace('\\', '/');
        return n.StartsWith(ProjectDir + "/", StringComparison.OrdinalIgnoreCase);
    }

    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "ImageName is empty.";
        var n = name.Replace('\\', '/').Trim();
        if (n.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(n))
            return "ImageName cannot be an absolute path or contain '..'.";
        if (!IsProjectImage(n))
            return IsBuiltin(n)
                ? "ImageName must be a project file under images/. Built-in symbols are copied into the project when placed or saved."
                : "ImageName must start with images/.";
        return null;
    }

    /// <summary>Full file path, or null if the name is empty or not found.</summary>
    public static string? Resolve(string? projectFolder, string? imageName)
    {
        if (string.IsNullOrWhiteSpace(imageName)) return null;
        var n = imageName.Replace('\\', '/').Trim();
        if (string.IsNullOrWhiteSpace(projectFolder) || !IsProjectImage(n)) return null;
        if (n.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(n)) return null;
        var full = Path.GetFullPath(Path.Combine(projectFolder, n));
        var root = Path.GetFullPath(ProjectRoot(projectFolder));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            return null;
        return File.Exists(full) ? full : null;
    }

    public static string SafeFile(string name)
    {
        var ext = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        stem = Regex.Replace(stem.Replace(' ', '_'), @"[^A-Za-z0-9._-]+", "-");
        if (stem.Length == 0) stem = "image";
        if (stem.Length > 80) stem = stem[..80];
        ext = ImageCodec.IsAllowedExtension("x" + ext) ? ext.ToLowerInvariant() : ".png";
        return stem + ext;
    }

    public static string SafeFolder(string name)
    {
        var s = Regex.Replace(name.Trim().Replace(' ', '_'), @"[^A-Za-z0-9._-]+", "-");
        if (s.Length == 0) s = "Folder";
        if (s.Equals("screens", StringComparison.OrdinalIgnoreCase) || s.Equals("popups", StringComparison.OrdinalIgnoreCase)
            || s is "." or "..") s = "Folder";
        if (s.Length > 40) s = s[..40];
        return s;
    }

    public static string NewFolder(string projectFolder, string? requested = null)
    {
        var root = ProjectRoot(projectFolder);
        Directory.CreateDirectory(root);
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var name = UniqueFolder(root, SafeFolder(requested));
            Directory.CreateDirectory(Path.Combine(root, name));
            return name;
        }
        for (int i = 1; i < 1000; i++)
        {
            var name = "Folder_" + i.ToString("000");
            var path = Path.Combine(root, name);
            if (!Directory.Exists(path)) { Directory.CreateDirectory(path); return name; }
        }
        throw new InvalidOperationException("Could not allocate a folder name.");
    }

    public static void RenameFolder(string projectFolder, string from, string to, Action<string, string> rewrite)
    {
        var srcName = SafeFolder(from);
        var destName = UniqueFolder(ProjectRoot(projectFolder), SafeFolder(to), allowExisting: srcName);
        var src = Path.Combine(ProjectRoot(projectFolder), srcName);
        var dest = Path.Combine(ProjectRoot(projectFolder), destName);
        if (!Directory.Exists(src)) throw new InvalidOperationException("Folder not found: " + from);
        if (!string.Equals(src, dest, StringComparison.OrdinalIgnoreCase))
            Directory.Move(src, dest);
        rewrite(ProjectDir + "/" + srcName, ProjectDir + "/" + destName);
    }

    public static void DeleteEmptyFolder(string projectFolder, string folder)
    {
        var name = SafeFolder(folder);
        var path = Path.Combine(ProjectRoot(projectFolder), name);
        if (!Directory.Exists(path)) throw new InvalidOperationException("Folder not found: " + folder);
        if (Directory.EnumerateFileSystemEntries(path).Any())
            throw new InvalidOperationException("The folder is not empty. Move or delete the files first.");
        Directory.Delete(path);
    }

    public static string Import(string projectFolder, string? destFolder, string sourcePath)
    {
        var err = ImageCodec.CheckForImport(sourcePath, out _, out _);
        if (err is not null) throw new InvalidOperationException(err);
        var root = ProjectRoot(projectFolder);
        Directory.CreateDirectory(root);
        string destDir = root;
        string relFolder = "";
        if (!string.IsNullOrWhiteSpace(destFolder))
        {
            var folder = SafeFolder(destFolder);
            destDir = Path.Combine(root, folder);
            Directory.CreateDirectory(destDir);
            relFolder = folder + "/";
        }
        var file = UniqueFile(destDir, SafeFile(Path.GetFileName(sourcePath)));
        File.Copy(sourcePath, Path.Combine(destDir, file), overwrite: false);
        return ProjectDir + "/" + relFolder + file;
    }

    public static string Move(string projectFolder, string imageName, string? destFolder, Action<string, string> rewrite)
    {
        if (!IsProjectImage(imageName)) throw new InvalidOperationException("Only project images can be moved.");
        var src = Resolve(projectFolder, imageName) ?? throw new InvalidOperationException("Image not found: " + imageName);
        var root = ProjectRoot(projectFolder);
        var destDir = string.IsNullOrWhiteSpace(destFolder) ? root : Path.Combine(root, SafeFolder(destFolder));
        Directory.CreateDirectory(destDir);
        var file = UniqueFile(destDir, Path.GetFileName(src));
        var dest = Path.Combine(destDir, file);
        if (!string.Equals(src, dest, StringComparison.OrdinalIgnoreCase))
        {
            File.Move(src, dest);
            var c2 = Companion2xPath(src);
            if (File.Exists(c2) && !File.Exists(Companion2xPath(dest))) File.Move(c2, Companion2xPath(dest));
        }
        var rel = string.IsNullOrWhiteSpace(destFolder) ? ProjectDir + "/" + file : ProjectDir + "/" + SafeFolder(destFolder) + "/" + file;
        rewrite(imageName.Replace('\\', '/'), rel);
        return rel;
    }

    public static IEnumerable<string> CustomFolders(string projectFolder)
    {
        var root = ProjectRoot(projectFolder);
        if (!Directory.Exists(root)) yield break;
        foreach (var d in Directory.GetDirectories(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(d)!;
            // 0.3.12.5: adopted catalog files live under images/Builtin/, but the tree already has "Built-in".
            if (name.Equals(BuiltinProjectDir, StringComparison.OrdinalIgnoreCase)) continue;
            yield return name;
        }
    }

    public static IEnumerable<string> ProjectImages(string projectFolder, string? folder = null)
    {
        var root = Path.GetFullPath(ProjectRoot(projectFolder));
        var dir = string.IsNullOrWhiteSpace(folder) ? root : NestedUnder(root, folder);
        if (dir is null || !Directory.Exists(dir)) yield break;
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            if (!ImageCodec.IsAllowedExtension(f)) continue;
            if (IsCompanion2x(f)) continue;   // the @2x drawing travels with its 1x file (0.3.9)
            var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
            if (rel.StartsWith("..", StringComparison.Ordinal)) continue;
            yield return ProjectDir + "/" + rel;
        }
    }

    /// <summary>Empty-state copy for Assets > Images when this project has no imported images yet (0.3.12.7).</summary>
    public const string EmptyProjectImagesMessage =
        "No project images yet. Click Import Image... to add PNG, JPG, WebP, or BMP files to this project.";

    public static bool IsBuiltinView(string? openFolder) =>
        openFolder is not null && openFolder.StartsWith(BuiltinPrefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Parent Images or the explicit Project Images child (project imports, not Built-in).</summary>
    public static bool IsProjectImagesRoot(string? openFolder) =>
        string.IsNullOrWhiteSpace(openFolder)
        || openFolder.Equals(ProjectImagesKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when a project ImageName lives under images/Builtin/ (adopted catalog copies, not user imports).</summary>
    public static bool IsAdoptedBuiltin(string? imageName)
    {
        if (string.IsNullOrWhiteSpace(imageName)) return false;
        var n = imageName.Replace('\\', '/');
        if (n.StartsWith(ProjectPrefix, StringComparison.OrdinalIgnoreCase)) n = n[ProjectPrefix.Length..];
        return n.StartsWith(BuiltinProjectDir + "/", StringComparison.OrdinalIgnoreCase)
            || n.Equals(BuiltinProjectDir, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>This project's imported images only (skips images/Builtin/). Used by Assets > Images.</summary>
    public static IEnumerable<string> UserProjectImages(string projectFolder, string? folder = null) =>
        ProjectImages(projectFolder, folder).Where(n => !IsAdoptedBuiltin(n));

    /// <summary>Rows for the Assets > Images page: project imports at the Images root / a custom folder, or the
    /// read-only built-in catalog when openFolder is builtin.</summary>
    public readonly record struct AssetsImageList(
        bool Builtin, string Heading, IReadOnlyList<string> Items, bool ShowEmptyMessage, bool CanMutate);

    public static AssetsImageList AssetsList(string? projectFolder, string? openFolder)
    {
        if (IsBuiltinView(openFolder))
        {
            var items = BuiltinSymbols.List()
                .Select(s => "Built-in / " + s.Category + " / " + Path.GetFileName(s.ImageName))
                .ToList();
            return new(true, "Assets > Images (Built-in)", items, false, false);
        }
        string? folderFilter = IsProjectImagesRoot(openFolder) ? null
            : openFolder is not null && openFolder.StartsWith(ProjectPrefix, StringComparison.OrdinalIgnoreCase)
                ? openFolder[ProjectPrefix.Length..]
                : openFolder;
        var names = string.IsNullOrWhiteSpace(projectFolder)
            ? (IReadOnlyList<string>)[]
            : (string.IsNullOrWhiteSpace(folderFilter)
                ? UserProjectImages(projectFolder)
                : UserProjectImages(projectFolder, folderFilter)).ToList();
        bool root = string.IsNullOrWhiteSpace(folderFilter);
        string heading = root
            ? (openFolder is not null && openFolder.Equals(ProjectImagesKey, StringComparison.OrdinalIgnoreCase)
                ? "Assets > Images > Project Images"
                : "Assets > Images")
            : "Assets > Images / " + folderFilter;
        return new(false, heading, names, root && names.Count == 0, true);
    }

    /// <summary>True when a packed .s5v / .s5r entry is an image asset (under assets/images/ or an image extension under assets/).</summary>
    public static bool IsPackedImageEntry(string name)
    {
        var n = (name ?? "").Replace('\\', '/');
        if (n.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
        {
            var rest = n[7..];
            return rest.StartsWith(ProjectPrefix, StringComparison.OrdinalIgnoreCase)
                || rest.Equals(ProjectDir, StringComparison.OrdinalIgnoreCase)
                || ImageCodec.IsAllowedExtension(rest);
        }
        return n.StartsWith(ProjectPrefix, StringComparison.OrdinalIgnoreCase) && ImageCodec.IsAllowedExtension(n);
    }

    static string PackName(string imageName)
    {
        var n = imageName.Replace('\\', '/').TrimStart('/');
        if (n.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)) return n;
        if (n.StartsWith(BuiltinPrefix, StringComparison.OrdinalIgnoreCase))
            return "assets/" + ProjectPrefix + BuiltinProjectDir + "/" + n[BuiltinPrefix.Length..];
        return "assets/" + n;
    }

    static string CompanionPackedName(string packed)
    {
        var n = packed.Replace('\\', '/');
        var slash = n.LastIndexOf('/');
        var file = slash >= 0 ? n[(slash + 1)..] : n;
        var dir = slash >= 0 ? n[..(slash + 1)] : "";
        var ext = Path.GetExtension(file);
        var stem = Path.GetFileNameWithoutExtension(file);
        if (stem.EndsWith("@2x", StringComparison.OrdinalIgnoreCase)) return n;
        return dir + stem + "@2x" + ext;
    }

    /// <summary>Packed entry names (assets/images/...) referenced by screens, popups, widgets, state tables, sequences and station image fields.</summary>
    public static HashSet<string> UsedPackedImageEntries(StationProject sp, IEnumerable<(string Name, byte[] Content)>? payload = null)
    {
        var screens = sp.Screens.Select(kv => (kv.Value.Id ?? kv.Key, (IEnumerable<JsonObject>)kv.Value.Objects));
        JsonNode? sequences = null;
        try
        {
            var seqPath = Path.Combine(sp.Folder, "sequences.json");
            if (File.Exists(seqPath))
                sequences = JsonNode.Parse(File.ReadAllText(seqPath));
        }
        catch { /* ignore unreadable sequences.json */ }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var packed = PackName(name);
            used.Add(packed);
            used.Add(CompanionPackedName(packed));
        }
        foreach (var (_, name) in CollectRefs(screens, sequences))
            Add(name);
        // Station assets: any image-like string on the station file (logo, icon, and similar).
        try
        {
            var json = JsonSerializer.Serialize(sp.Station, StationProject.Json);
            var node = JsonNode.Parse(json);
            WalkImages(node, Add);
        }
        catch { }

        if (payload is not null)
        {
            // Keep an @2x companion that actually exists in the payload when its 1x is used.
            var names = payload.Select(f => f.Name.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names.ToList())
            {
                if (!IsPackedImageEntry(n)) continue;
                var stem = Path.GetFileNameWithoutExtension(n);
                if (!stem.EndsWith("@2x", StringComparison.OrdinalIgnoreCase)) continue;
                var one = n.Replace(stem, stem[..^3], StringComparison.OrdinalIgnoreCase);
                if (used.Contains(one)) used.Add(n);
            }
        }
        return used;
    }

    static void WalkImages(JsonNode? node, Action<string> add)
    {
        if (node is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
        {
            var n = s.Replace('\\', '/');
            if (ImageCodec.IsAllowedExtension(n) &&
                (n.Contains(ProjectPrefix, StringComparison.OrdinalIgnoreCase) || n.StartsWith(BuiltinPrefix, StringComparison.OrdinalIgnoreCase) || n.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)))
                add(n);
        }
        else if (node is JsonObject o)
        {
            foreach (var kv in o) WalkImages(kv.Value, add);
        }
        else if (node is JsonArray a)
        {
            foreach (var c in a) WalkImages(c, add);
        }
    }

    /// <summary>name@2x.png beside name.png: the 256 px drawing of the same picture (the v2 art).</summary>
    public static string Companion2xPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "@2x" + Path.GetExtension(path));

    public static bool IsCompanion2x(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        if (!stem.EndsWith("@2x", StringComparison.OrdinalIgnoreCase)) return false;
        return File.Exists(Path.Combine(Path.GetDirectoryName(path) ?? "", stem[..^3] + Path.GetExtension(path)));
    }

    /// <summary>The file to draw for a picture shown at drawnPx (the larger of width and height, in screen pixels): the
    /// @2x companion when the picture is drawn larger than 128 px and one exists, else the stored file. Null = not found.</summary>
    public static string? ResolveForSize(string? projectFolder, string? imageName, double drawnPx)
    {
        var p = Resolve(projectFolder, imageName);
        if (p is null || drawnPx <= 128) return p;
        var c = Companion2xPath(p);
        return File.Exists(c) ? c : p;
    }

    public static void EnsureProjectTree(string projectFolder) => Directory.CreateDirectory(ProjectRoot(projectFolder));

    public static void CopyTree(string? sourceProjectFolder, string destProjectFolder)
    {
        if (string.IsNullOrWhiteSpace(sourceProjectFolder) || string.IsNullOrWhiteSpace(destProjectFolder)) return;
        var src = ProjectRoot(sourceProjectFolder);
        var dest = ProjectRoot(destProjectFolder);
        if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) return;
        if (!Directory.Exists(src)) return;
        Directory.CreateDirectory(dest);
        CopyDir(src, dest);
    }

    public static void ApplyDefaultSize(JsonObject obj, string? projectFolder)
    {
        var path = Resolve(projectFolder, (string?)obj["imageName"]);
        if (path is null || !ImageCodec.TryGetSize(path, out var w, out var h) || w < 1 || h < 1)
        {
            obj["w"] = DefaultPlaceMax; obj["h"] = DefaultPlaceMax;
            return;
        }
        if (w <= DefaultPlaceMax && h <= DefaultPlaceMax) { obj["w"] = w; obj["h"] = h; return; }
        if (w >= h) { obj["w"] = DefaultPlaceMax; obj["h"] = Math.Max(1, (int)Math.Round(DefaultPlaceMax * (h / (double)w))); }
        else { obj["h"] = DefaultPlaceMax; obj["w"] = Math.Max(1, (int)Math.Round(DefaultPlaceMax * (w / (double)h))); }
    }

    public static void ApplyOriginalSize(JsonObject obj, string? projectFolder, int maxW, int maxH)
    {
        var path = Resolve(projectFolder, (string?)obj["imageName"]);
        if (path is null || !ImageCodec.TryGetSize(path, out var w, out var h) || w < 1 || h < 1) return;
        if (w > maxW || h > maxH)
        {
            var s = Math.Min(maxW / (double)w, maxH / (double)h);
            w = Math.Max(1, (int)Math.Round(w * s));
            h = Math.Max(1, (int)Math.Round(h * s));
        }
        obj["w"] = w; obj["h"] = h;
        if (obj["x"] is JsonValue xv && xv.TryGetValue<int>(out var x) && x + w > maxW) obj["x"] = Math.Max(0, maxW - w);
        if (obj["y"] is JsonValue yv && yv.TryGetValue<int>(out var y) && y + h > maxH) obj["y"] = Math.Max(0, maxH - h);
    }

    public static List<(string Where, string Name)> CollectRefs(IEnumerable<(string ScreenId, IEnumerable<JsonObject> Objects)> screens, JsonNode? sequences)
    {
        var refs = new List<(string Where, string Name)>();
        foreach (var (id, objs) in screens)
            foreach (var o in objs)
                foreach (var (slot, get, _) in StateTables.ImageSlots(o))
                {
                    var n = (get() ?? "").Replace('\\', '/');
                    // imageName is required; State Table entries are reported by StateTables.Validate when empty.
                    if (slot != "ImageName" && n.Length == 0) continue;
                    refs.Add(($"screen {id} object {o["id"]}" + (slot == "ImageName" ? "" : " " + slot), n));
                }
        if (sequences?["points"] is JsonObject pts)
            foreach (var kv in pts)
                if (kv.Value is JsonObject p && (string?)p["image"] is { Length: > 0 } img)
                    refs.Add(($"sequences point {kv.Key}", img.Replace('\\', '/')));
        return refs;
    }

    public static List<(string Where, string Name)> UsesOf(string imageName, IEnumerable<(string Where, string Name)> refs)
    {
        var n = imageName.Replace('\\', '/');
        return refs.Where(r => r.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static IEnumerable<string> ReferencedNames(IEnumerable<JsonObject> objects, JsonNode? sequences)
    {
        foreach (var o in objects)
            foreach (var (_, get, _) in StateTables.ImageSlots(o))
                if (get() is { Length: > 0 } n)
                    yield return n.Replace('\\', '/');
        if (sequences?["points"] is JsonObject pts)
            foreach (var kv in pts)
                if (kv.Value is JsonObject p && (string?)p["image"] is { Length: > 0 } img)
                    yield return img.Replace('\\', '/');
    }

    public static void RewriteNames(IEnumerable<JsonObject> objects, JsonNode? sequences, string fromPrefix, string toPrefix)
    {
        fromPrefix = fromPrefix.Replace('\\', '/');
        toPrefix = toPrefix.Replace('\\', '/');
        foreach (var o in objects)
            foreach (var (_, get, set) in StateTables.ImageSlots(o))
                if (get() is { Length: > 0 } n)
                {
                    var r = RewriteOne(n, fromPrefix, toPrefix);
                    if (r is not null) set(r);
                }
        if (sequences?["points"] is not JsonObject pts) return;
        foreach (var kv in pts)
            if (kv.Value is JsonObject p && (string?)p["image"] is { Length: > 0 } img)
            {
                var r = RewriteOne(img, fromPrefix, toPrefix);
                if (r is not null) p["image"] = r;
            }
    }

    public static List<string> ValidateReferences(string? projectFolder, IEnumerable<(string Where, string Name)> refs)
    {
        var errs = new List<string>();
        foreach (var (where, name) in refs)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                errs.Add($"{where}: ImageName is empty. Every placed image must be a file in the project's images/ library.");
                continue;
            }
            if (ValidateName(name) is string bad) { errs.Add($"{where}: {bad}"); continue; }
            if (Resolve(projectFolder, name) is null)
                errs.Add($"{where}: image not found in the project library: {name}");
        }
        return errs;
    }

    /// <summary>Throw if any referenced image is missing from the project's images/ tree.</summary>
    public static void RequirePresent(string? projectFolder, IEnumerable<(string Where, string Name)> refs, bool packaged = false)
    {
        var errs = ValidateReferences(projectFolder, refs);
        if (errs.Count == 0) return;
        throw new MissingImagesException(packaged
            ? errs.Select(e => e + " (not packaged in the output folder)")
            : errs);
    }

    public static void DeleteImage(string projectFolder, string imageName, IEnumerable<(string Where, string Name)> refs)
    {
        var n = imageName.Replace('\\', '/').Trim();
        if (!IsProjectImage(n)) throw new InvalidOperationException("Only project images can be deleted.");
        var uses = UsesOf(n, refs);
        if (uses.Count > 0)
            throw new InvalidOperationException(DeleteInUseMessage(n, uses));
        var path = Resolve(projectFolder, n) ?? throw new InvalidOperationException("Image not found: " + n);
        var c2 = Companion2xPath(path);
        File.Delete(path);
        if (File.Exists(c2)) File.Delete(c2);
    }

    public static string DeleteInUseMessage(string imageName, IEnumerable<(string Where, string Name)> uses)
    {
        var list = uses.ToList();
        return "Cannot delete " + imageName + " because it is in use:" + Environment.NewLine
            + string.Join(Environment.NewLine, list.Select(u => "  " + u.Where));
    }

    public static string RenameImage(string projectFolder, string imageName, string newFileName, IEnumerable<JsonObject> objects, JsonNode? sequences)
    {
        var n = imageName.Replace('\\', '/').Trim();
        if (!IsProjectImage(n)) throw new InvalidOperationException("Only project images can be renamed.");
        var src = Resolve(projectFolder, n) ?? throw new InvalidOperationException("Image not found: " + n);
        var destName = SafeFile(newFileName);
        if (!ImageCodec.IsAllowedExtension(destName))
            throw new InvalidOperationException("Allowed types are PNG and JPG.");
        var dir = Path.GetDirectoryName(src)!;
        var dest = Path.Combine(dir, destName);
        if (File.Exists(dest) && !string.Equals(src, dest, StringComparison.OrdinalIgnoreCase))
            dest = Path.Combine(dir, UniqueFile(dir, destName));
        if (!string.Equals(src, dest, StringComparison.OrdinalIgnoreCase))
        {
            File.Move(src, dest);
            var c2 = Companion2xPath(src);
            if (File.Exists(c2) && !File.Exists(Companion2xPath(dest))) File.Move(c2, Companion2xPath(dest));
        }
        var root = Path.GetFullPath(ProjectRoot(projectFolder));
        var rel = Path.GetRelativePath(root, dest).Replace('\\', '/');
        var to = ProjectDir + "/" + rel;
        RewriteNames(objects, sequences, n, to);
        return to;
    }

    static string? RewriteOne(string name, string fromPrefix, string toPrefix)
    {
        var n = name.Replace('\\', '/');
        if (n.Equals(fromPrefix, StringComparison.OrdinalIgnoreCase)) return toPrefix;
        if (n.StartsWith(fromPrefix.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
            return toPrefix.TrimEnd('/') + n[fromPrefix.TrimEnd('/').Length..];
        return null;
    }


    /// <summary>Designer-only path into the module catalog. Runtime never calls this.</summary>
    public static string? CatalogPath(string? catalogName) => BuiltinSymbols.Resolve(catalogName ?? "");

    /// <summary>
    /// Copy a built-in catalog symbol into the project's images/Builtin/ tree (or reuse an
    /// existing project file with the same sha256). Returns the stored ImageName under images/.
    /// </summary>
    public static string Adopt(string projectFolder, string name)
    {
        var n = name.Replace('\\', '/').Trim();
        if (IsProjectImage(n))
        {
            if (Resolve(projectFolder, n) is not null) return n;
            throw new InvalidOperationException("Image not found: " + n);
        }
        if (!IsBuiltin(n)) throw new InvalidOperationException("ImageName must start with images/ or builtin/.");
        var src = BuiltinSymbols.Resolve(n) ?? throw new InvalidOperationException("Built-in symbol not found: " + n);
        var sha = Sha256File(src);
        var existing = FindBySha(projectFolder, sha);
        if (existing is not null)
        {
            RecordAdopted(projectFolder, n, existing, sha);
            Copy2x(projectFolder, src, existing);
            return existing;
        }
        var rel = n[BuiltinPrefix.Length..]; // Category/name.png
        var destRel = ProjectPrefix + BuiltinProjectDir + "/" + rel.Replace('\\', '/');
        var destFull = Path.Combine(projectFolder, destRel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(destFull)!);
        if (File.Exists(destFull))
        {
            if (Sha256File(destFull) == sha)
            {
                RecordAdopted(projectFolder, n, destRel, sha);
                Copy2x(projectFolder, src, destRel);
                return destRel;
            }
            var unique = UniqueFile(Path.GetDirectoryName(destFull)!, Path.GetFileName(destFull));
            destFull = Path.Combine(Path.GetDirectoryName(destFull)!, unique);
            destRel = ProjectPrefix + BuiltinProjectDir + "/" + rel[..(rel.LastIndexOf('/') + 1)] + unique;
        }
        File.Copy(src, destFull, overwrite: false);
        RecordAdopted(projectFolder, n, destRel, sha);
        Copy2x(projectFolder, src, destRel);
        return destRel;
    }

    /// <summary>Copy the catalog file's @2x drawing beside the stored project image (never over different bytes).</summary>
    static void Copy2x(string projectFolder, string catalogFile, string projectImageName)
    {
        var c = Companion2xPath(catalogFile);
        if (!File.Exists(c)) return;
        var dest = Resolve(projectFolder, projectImageName);
        if (dest is null) return;
        var d2 = Companion2xPath(dest);
        if (File.Exists(d2)) return;
        File.Copy(c, d2, overwrite: false);
    }

    /// <summary>Copy every state file of a catalog symbol into the project (0.3.8 State Table "From symbol...").
    /// Returns (state, stored ImageName) in the symbol's state order.</summary>
    public static List<(string State, string ImageName)> AdoptSymbol(string projectFolder, BuiltinSymbols.CatalogSymbol sym)
    {
        var res = new List<(string, string)>();
        foreach (var f in sym.Files) res.Add((f.State, Adopt(projectFolder, sym.CatalogName(f))));
        return res;
    }

    /// <summary>Materialize every leftover builtin/ ImageName or Waiting On path into the project. Returns how many names changed.</summary>
    public static int AdoptAll(string? projectFolder, IEnumerable<JsonObject> objects, JsonNode? sequences)
    {
        if (string.IsNullOrWhiteSpace(projectFolder)) return 0;
        int changed = 0;
        foreach (var o in objects)
            foreach (var (_, get, set) in StateTables.ImageSlots(o))
            {
                if (get() is not { Length: > 0 } n) continue;
                n = n.Replace('\\', '/');
                if (!IsBuiltin(n)) continue;
                try { set(Adopt(projectFolder, n)); changed++; }
                catch (Exception) { /* Validate will report the leftover name */ }
            }
        if (sequences?["points"] is JsonObject pts)
        {
            foreach (var kv in pts)
            {
                if (kv.Value is not JsonObject pt) continue;
                if ((string?)pt["image"] is not { Length: > 0 } img) continue;
                img = img.Replace('\\', '/');
                if (!IsBuiltin(img)) continue;
                try { pt["image"] = Adopt(projectFolder, img); changed++; }
                catch (Exception) { }
            }
        }
        return changed;
    }

    public static string? FindBySha(string projectFolder, string sha256)
    {
        var want = sha256.Replace(" ", "").ToLowerInvariant();
        foreach (var name in ProjectImages(projectFolder))
        {
            var path = Resolve(projectFolder, name);
            if (path is null) continue;
            if (Sha256File(path) == want) return name;
        }
        return null;
    }

    public static string Sha256File(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    static void RecordAdopted(string projectFolder, string catalogName, string projectImageName, string sha)
    {
        var dir = Path.Combine(ProjectRoot(projectFolder), BuiltinProjectDir);
        Directory.CreateDirectory(dir);
        var manPath = Path.Combine(dir, "manifest.json");
        JsonObject root;
        if (File.Exists(manPath))
        {
            try { root = JsonNode.Parse(File.ReadAllText(manPath)) as JsonObject ?? NewManifest(); }
            catch { root = NewManifest(); }
        }
        else root = NewManifest();
        if (root["symbols"] is not JsonArray arr)
        {
            arr = new JsonArray();
            root["symbols"] = arr;
        }
        var rel = catalogName.StartsWith(BuiltinPrefix, StringComparison.OrdinalIgnoreCase)
            ? catalogName[BuiltinPrefix.Length..] : catalogName;
        var hit = BuiltinSymbols.FindInCatalog(catalogName);
        var legacy = hit is null ? BuiltinSymbols.Find(catalogName) : null;
        var id = hit?.Symbol.Id ?? legacy?.Id ?? Path.GetFileNameWithoutExtension(rel);
        // A multi-state symbol records one entry per state file (same id, different "state"), so adopting "on" never
        // drops the "off" record.
        string? state = hit is { } h0 && h0.Symbol.IsMultiState ? h0.File.State : null;
        for (int i = arr.Count - 1; i >= 0; i--)
        {
            if (arr[i] is not JsonObject o) continue;
            bool sameIdState = string.Equals((string?)o["id"], id, StringComparison.OrdinalIgnoreCase)
                && string.Equals((string?)o["state"], state, StringComparison.OrdinalIgnoreCase);
            if (sameIdState
                || string.Equals((string?)o["sha256"], sha, StringComparison.OrdinalIgnoreCase)
                || string.Equals((string?)o["file"], projectImageName, StringComparison.OrdinalIgnoreCase))
                arr.RemoveAt(i);
        }
        var entry = new JsonObject
        {
            ["id"] = id,
            ["name"] = hit?.Symbol.Name ?? legacy?.Name ?? id,
            ["category"] = hit?.Symbol.Category ?? legacy?.Category ?? (rel.Contains('/') ? rel[..rel.IndexOf('/')] : ""),
            ["file"] = projectImageName.Replace('\\', '/'),
            ["states"] = new JsonArray(((IEnumerable<string>?)hit?.Symbol.States.ToArray() ?? legacy?.States ?? ["idle"]).Select(s => JsonValue.Create(s)).ToArray()),
            ["license"] = hit?.Symbol.License ?? legacy?.License ?? "own-art",
            ["author"] = hit?.Symbol.Author ?? legacy?.Author ?? "Studio 500 View",
            ["source"] = hit?.Symbol.Source ?? legacy?.Source ?? catalogName,
            ["sha256"] = sha,
            ["version"] = hit?.Symbol.Version ?? legacy?.Version ?? "1"
        };
        if (state is not null) entry["state"] = state;
        arr.Add(entry);
        File.WriteAllText(manPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        var licDir = Path.Combine(dir, "licenses");
        Directory.CreateDirectory(licDir);
        var srcLic = Path.Combine(BuiltinSymbols.Root, "licenses");
        var destLic = Path.Combine(licDir, "OWN.txt");
        if (Directory.Exists(srcLic))
        {
            foreach (var f in Directory.GetFiles(srcLic))
            {
                var to = Path.Combine(licDir, Path.GetFileName(f));
                if (!File.Exists(to)) File.Copy(f, to);
            }
        }
        else if (!File.Exists(destLic))
            File.WriteAllText(destLic, "Studio 500 View built-in symbol, copied into this project from the Designer catalog.\n");
    }

    static JsonObject NewManifest() => new()
    {
        ["format"] = "jachmi-symbol-manifest/1",
        ["symbols"] = new JsonArray()
    };

    static string? NestedUnder(string root, string folder)
    {
        var dir = root;
        foreach (var part in folder.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or "..") return null;
            dir = Path.Combine(dir, SafeFolder(part));
        }
        var full = Path.GetFullPath(dir);
        var rootFull = Path.GetFullPath(root);
        if (!full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase))
            return null;
        return full;
    }

    static string UniqueFile(string dir, string file)
    {
        if (!File.Exists(Path.Combine(dir, file))) return file;
        var stem = Path.GetFileNameWithoutExtension(file);
        var ext = Path.GetExtension(file);
        for (int i = 1; i <= 999; i++)
        {
            var name = stem + "_" + i.ToString("000") + ext;
            if (!File.Exists(Path.Combine(dir, name))) return name;
        }
        throw new InvalidOperationException("Could not allocate a unique file name.");
    }

    static string UniqueFolder(string root, string name, string? allowExisting = null)
    {
        if (allowExisting is not null && name.Equals(allowExisting, StringComparison.OrdinalIgnoreCase))
            return allowExisting;
        if (!Directory.Exists(Path.Combine(root, name))) return name;
        for (int i = 1; i <= 999; i++)
        {
            var n = name + "_" + i.ToString("000");
            if (!Directory.Exists(Path.Combine(root, n))) return n;
        }
        throw new InvalidOperationException("Could not allocate a unique folder name.");
    }

    static void CopyDir(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(src, dest, StringComparison.Ordinal));
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var to = file.Replace(src, dest, StringComparison.Ordinal);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to, overwrite: true);
        }
    }
}
