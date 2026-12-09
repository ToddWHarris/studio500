using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

/// <summary>One Re-sync finding (docs/address-browser.md).</summary>
public sealed record PlcSyncItem(string Address, string What, string? Old = null, string? New = null, List<string>? BoundBy = null);

public sealed class PlcSyncReport
{
    public required string PlcFile { get; init; }
    public required string Sha256 { get; init; }
    public bool PlcFileChanged { get; init; }
    public List<PlcSyncItem> Missing { get; } = [];     // flagged, kept (unless (b) is flipped and nothing binds it)
    public List<PlcSyncItem> Updated { get; } = [];     // symbol or description now taken from the .s5l
    public List<PlcSyncItem> Deleted { get; } = [];     // only when ResyncDeletesMissing
    public int InSync { get; set; }
    public string Summary =>
        $"{InSync} in sync, {Updated.Count} updated from the .s5l, {Missing.Count} missing (flagged" +
        (Deleted.Count > 0 ? $", {Deleted.Count} unbound rows deleted" : ", nothing deleted") + ")" +
        (PlcFileChanged ? ". The PLC project file changed since the last sync." : ".");
}

/// <summary>
/// The View project's link to its PLC project file (.s5l): load it, check a pick, add the picked address to
/// tags.json, and Re-sync. Reads the .s5l only; never writes it.
/// </summary>
public static class PlcLink
{
    static readonly Dictionary<string, (DateTime Mtime, long Len, PlcProjectDb Db)> Cache = new();

    /// <summary>Absolute path of station.json plcProjectFile (relative paths are from the project folder), or null.
    /// When the stored path is missing on disk, searches by filename next to the .s5v / project folder (and sibling
    /// Logic/ folders) and under ~/Bartlow/Projects, preferring a non-original working copy and a matching station folder.</summary>
    public static string? ResolvePath(EditableProject p) => ResolvePath(p, DefaultSearchRoots());

    public static string? ResolvePath(EditableProject p, IEnumerable<string>? extraRoots)
    {
        var f = p.Station.PlcProjectFile;
        if (string.IsNullOrWhiteSpace(f)) return null;
        var exact = Path.IsPathRooted(f) ? f : Path.GetFullPath(Path.Combine(p.LinkBase ?? ".", f));
        if (File.Exists(exact) && PlcProjectDb.RefusePath(exact) is null) return exact;
        var name = Path.GetFileName(exact);
        if (string.IsNullOrWhiteSpace(name)) return exact;
        if (FindByFileName(p, name, extraRoots) is string found) return found;
        return exact; // keep the configured path so the missing-file message still names it
    }

    /// <summary>~/Bartlow/Projects, when that folder exists. Used when a stored .s5l path is stale.</summary>
    public static IEnumerable<string> DefaultSearchRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home)) home = Environment.GetEnvironmentVariable("HOME") ?? "";
        if (home.Length == 0) yield break;
        var root = Path.Combine(home, "Bartlow", "Projects");
        if (Directory.Exists(root)) yield return root;
    }

    public static string? FindByFileName(EditableProject p, string fileName, IEnumerable<string>? extraRoots = null)
    {
        var hits = new List<string>();
        foreach (var dir in NearbyRoots(p))
        {
            TryAdd(hits, Path.Combine(dir, fileName));
            TryAdd(hits, Path.Combine(dir, "Logic", fileName));
        }
        foreach (var root in extraRoots ?? [])
            CollectRecursive(hits, root, fileName);
        if (hits.Count == 0) return null;
        var station = p.Station.Station;
        var folderName = p.SourceFolder ?? p.LinkBase ?? "";
        var folder = Path.GetFileName(folderName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return hits.OrderByDescending(h => Score(h, station, folder)).ThenBy(h => h.Length).First();
    }

    static IEnumerable<string> NearbyRoots(EditableProject p)
    {
        var starts = new List<string?>();
        void add(string? d)
        {
            if (string.IsNullOrWhiteSpace(d)) return;
            try { starts.Add(Path.GetFullPath(d)); } catch { }
        }
        add(p.LinkBase);
        if (p.S5vPath is string v) add(Path.GetDirectoryName(Path.GetFullPath(v)));
        add(p.SourceFolder);
        if (ViewFile.MachineFolder(p) is string m) add(m);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in starts)
        {
            var cur = start;
            for (int i = 0; i < 3 && cur is not null; i++, cur = Path.GetDirectoryName(cur))
                if (seen.Add(cur)) yield return cur;
        }
    }

    static void CollectRecursive(List<string> hits, string root, string fileName)
    {
        if (!Directory.Exists(root)) return;
        try
        {
            foreach (var f in Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories))
                TryAdd(hits, f);
        }
        catch { /* unreadable folder under Projects: skip */ }
    }

    static void TryAdd(List<string> hits, string path)
    {
        try
        {
            if (!File.Exists(path) || PlcProjectDb.RefusePath(path) is not null) return;
            var full = Path.GetFullPath(path);
            if (!hits.Any(h => string.Equals(h, full, StringComparison.OrdinalIgnoreCase))) hits.Add(full);
        }
        catch { }
    }

    static int Score(string path, string? station, string? folder)
    {
        int n = 0;
        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!parts.Any(p => p.Equals("original", StringComparison.OrdinalIgnoreCase))) n += 100;
        if (!string.IsNullOrWhiteSpace(station) && path.Contains(station, StringComparison.OrdinalIgnoreCase)) n += 50;
        if (!string.IsNullOrWhiteSpace(folder) && path.Contains(folder, StringComparison.OrdinalIgnoreCase)) n += 30;
        if (parts.Any(p => p.Equals("Logic", StringComparison.OrdinalIgnoreCase))) n += 5;
        return n;
    }

    /// <summary>Load the linked .s5l (cached while its size and time are unchanged). Error text when it cannot be read.</summary>
    public static PlcProjectDb? TryLoad(EditableProject p, out string? error)
    {
        error = null;
        var path = ResolvePath(p);
        if (path is null) { error = "No PLC project file is selected (Station > PLC project file)."; return null; }
        try { return Load(path); }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    public static PlcProjectDb Load(string path)
    {
        if (PlcProjectDb.RefusePath(path) is string why) throw new InvalidOperationException(why);
        var fi = new FileInfo(path);
        lock (Cache)
        {
            if (Cache.TryGetValue(fi.FullName, out var c) && c.Mtime == fi.LastWriteTimeUtc && c.Len == fi.Length) return c.Db;
            var db = PlcProjectDb.Load(fi.FullName);
            Cache[fi.FullName] = (fi.LastWriteTimeUtc, fi.Length, db);
            return db;
        }
    }

    /// <summary>Set (or change) the PLC project file. Returns an error, or null. Does not Re-sync by itself.</summary>
    public static string? SetPlcProjectFile(EditableProject p, string path)
    {
        if (PlcProjectDb.RefusePath(path) is string why) return why;
        try { Load(path); } catch (Exception ex) { return "Cannot read the PLC project file: " + ex.Message; }
        p.Station.PlcProjectFile = Path.GetFullPath(path);
        p.Dirty = true;
        return null;
    }

    /// <summary>True when the .s5l on disk differs from the one last Re-synced.</summary>
    public static bool ChangedSinceSync(EditableProject p, PlcProjectDb db) =>
        !string.IsNullOrEmpty(p.Station.PlcProjectSha256) && !string.Equals(p.Station.PlcProjectSha256, db.Sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>Why this node cannot be bound (null = OK). forWrite applies the same WritePolicy the runtime uses.</summary>
    public static string? CheckPick(EditableProject p, PlcAddressNode n, bool forWrite)
    {
        if (n.NotPickableReason is string r) return r;
        if (!forWrite) return null;
        if (n.Kind == PlcNodeKind.SubElement && n.Address.EndsWith(".PRE", StringComparison.OrdinalIgnoreCase) && !PlcLinkOptions.PresetWritable)
            return $"{n.Address} is read-only: Timer and Counter presets are not written from the HMI (default (a)).";
        var why = new WritePolicy(p.ToStationProject()).Check(n.Address, int.MaxValue);
        if (why is "not in tags.json" or "tag is not writable")
            return $"{n.Address}: {why}. A Press tag needs a writable row: add it on the Tags page and set Writable and Min role, then pick it again.";
        return why;
    }

    public static string Citation(PlcProjectDb db, PlcAddressNode n) =>
        $"PLC project {Path.GetFileName(db.Path)} (sha256 {db.Sha256[..12]}), {(n.EasAddress is null ? "SLC data table" : ".EAS row " + n.EasAddress)}";

    /// <summary>Add the picked address to tags.json (writable false, MinRole 0 / None) if it is not there. Existing rows keep writable and minRole.</summary>
    public static TagDef EnsureTag(EditableProject p, PlcProjectDb db, PlcAddressNode n)
    {
        var canon = SlcAddress.Parse(n.Address).Canonical;
        var t = p.Tags.FirstOrDefault(x => Canon(x.Address) == canon);
        if (t is not null) return t;
        var desc = OwnOrParentDescription(n);
        t = new TagDef
        {
            Address = canon,
            Name = n.Symbol ?? (desc.Length > 0 ? desc : canon),
            Symbol = n.Symbol,
            Description = desc.Length > 0 ? desc : null,
            Type = PlcProjectDb.TagType(n),
            Writable = PlcLinkOptions.DefaultTagWritable(SlcAddress.Parse(canon)),
            MinRole = WidgetSecurity.NewItemMinRole,
            Source = Citation(db, n),
        };
        p.Tags.Add(t);
        p.Tags.Sort((a, b) => string.Compare(a.Address, b.Address, StringComparison.OrdinalIgnoreCase));
        p.Dirty = true;
        return t;
    }

    static string OwnOrParentDescription(PlcAddressNode n) =>
        !string.IsNullOrWhiteSpace(n.Description) ? n.Description!
        : n.Kind is PlcNodeKind.SubElement or PlcNodeKind.StatusBit && n.Parent?.Description is { Length: > 0 } pd ? pd : "";

    static string Canon(string a) { try { return SlcAddress.Parse(a).Canonical; } catch { return a.Trim().ToUpperInvariant(); } }

    static readonly Regex RxAddrLike = new(@"^(?:ST|[ONBFTCRSLI])\d*:\d", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Every address the project binds: screen and popup objects, alarms, states, flags, sequences, screen select. Address to where.</summary>
    public static Dictionary<string, List<string>> BoundAddresses(EditableProject p)
    {
        var res = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void Bind(string addr, string where)
        {
            if (string.IsNullOrWhiteSpace(addr) || !RxAddrLike.IsMatch(addr.Trim())) return;
            var c = Canon(addr);
            if (!res.TryGetValue(c, out var l)) res[c] = l = [];
            if (!l.Contains(where)) l.Add(where);
        }
        foreach (var s in p.Screens)
            foreach (var o in s.Def.Objects)
                foreach (var a in ScreenTags.Referenced(o)) Bind(a, $"{(s.IsPopup ? "popup" : "screen")} {s.Def.Id} object {o["id"]}");
        foreach (var a in p.Alarms) Bind(a.Trigger, "alarm " + a.Id);
        if (p.Station.PlcScreenSelect?.Word is string w) Bind(w, "station plcScreenSelect");
        void Walk(JsonNode? n, string where)
        {
            switch (n)
            {
                case JsonObject o: foreach (var kv in o) { Bind(kv.Key, where); Walk(kv.Value, where); } break;
                case JsonArray a: foreach (var x in a) Walk(x, where); break;
                case JsonValue v when v.TryGetValue<string>(out var s): Bind(s, where); break;
            }
        }
        Walk(p.States, "states.json");
        Walk(p.Flags, "flags.json");
        Walk(p.Sequences, "sequences.json");
        return res;
    }

    static string Norm(string? s) => Regex.Replace((s ?? "").Replace(" / ", " "), @"\s+", " ").Trim();

    /// <summary>
    /// Re-sync tags.json with the .s5l. Rows found in the .s5l take its symbol and description (blank .s5l text never
    /// clears a row). Rows not in the .s5l are flagged PlcSync = "missing" and kept (default (b)); with deleteMissing
    /// they are removed only when nothing in the project binds them. Name, writable and minRole are never changed.
    /// </summary>
    public static PlcSyncReport Resync(EditableProject p, PlcProjectDb db, bool deleteMissing = false, DateTime? now = null)
    {
        var bound = BoundAddresses(p);
        var rep = new PlcSyncReport { PlcFile = db.Path, Sha256 = db.Sha256, PlcFileChanged = ChangedSinceSync(p, db) };
        var cite = $"; symbol/description re-synced from {Path.GetFileName(db.Path)} (sha256 {db.Sha256[..12]})";
        foreach (var t in p.Tags.ToList())
        {
            var c = Canon(t.Address);
            var n = db.Find(c);
            if (n is null || !n.InDataTable)
            {
                var by = bound.GetValueOrDefault(c);
                if (deleteMissing && (by is null || by.Count == 0))
                {
                    p.Tags.Remove(t);
                    rep.Deleted.Add(new PlcSyncItem(t.Address, n is null ? "not in the .s5l" : "documented only, not in the data tables"));
                    continue;
                }
                t.PlcSync = "missing";
                rep.Missing.Add(new PlcSyncItem(t.Address, n is null ? "not in the .s5l" : "documented only, not in the data tables", BoundBy: by));
                continue;
            }
            bool changed = false;
            var desc = OwnOrParentDescription(n);
            if (!string.IsNullOrWhiteSpace(n.Symbol) && !string.Equals(n.Symbol, t.Symbol, StringComparison.Ordinal))
            {
                rep.Updated.Add(new PlcSyncItem(t.Address, "symbol", t.Symbol, n.Symbol));
                t.Symbol = n.Symbol; changed = true;
            }
            if (desc.Length > 0 && Norm(desc) != Norm(t.Description))
            {
                rep.Updated.Add(new PlcSyncItem(t.Address, "description", t.Description, desc));
                t.Description = desc; changed = true;
            }
            if (changed && !t.Source.Contains(cite)) t.Source = (t.Source.Length > 0 ? t.Source : Citation(db, n)) + cite;
            if (!changed) rep.InSync++;
            t.PlcSync = null;
        }
        p.Station.PlcProjectSha256 = db.Sha256;
        p.Station.PlcProjectSynced = (now ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss") + " (America/New_York)";
        p.Dirty = true;
        return rep;
    }
}
