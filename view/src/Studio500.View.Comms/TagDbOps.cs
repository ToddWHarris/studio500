using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>One CSV import row, after checking (preview before apply).</summary>
public sealed record CsvImportRow(int Line, string Name, string Action, string? Message, TagDbTag? Tag);

/// <summary>Tag Database operations for the editor page (parity doc 4.4, 4.5): rename with every reference, address change,
/// delete (blocked while used), find references, create from tags.json, CSV import and export. Pure data; the Designer wraps
/// each call in a ProjectSnapshot for one Undo step.</summary>
public static class TagDbOps
{
    static string PlcRef(EditableProject p) => string.IsNullOrWhiteSpace(p.Station.PlcReferenceName) ? Binding.DefaultPlcRef : p.Station.PlcReferenceName!;
    static string Canon(string a) => SlcAddress.Parse(a).Canonical;
    static bool IsRef(RefToken r, string name) => r.Kind == RefKind.Tag && r.Path.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Every place a tag is used: screens and popups (all binding slots), alarm triggers, and extra places (project events).</summary>
    public static List<string> FindReferences(EditableProject p, string name)
    {
        var res = new List<string>();
        foreach (var s in p.Screens)
            foreach (var o in s.Def.Objects)
                foreach (var slot in ObjectBindings.Slots(o))
                    if (slot.Read() is string t && !Binding.LooksLikeAddress(t) && Binding.FindRefs(t).Any(r => IsRef(r.Ref, name)))
                        res.Add($"{(s.IsPopup ? "popup" : "screen")} {s.Def.Id} / {o["id"]} {slot.Where}: {t}");
        foreach (var a in p.Alarms)
            if (!string.IsNullOrWhiteSpace(a.Trigger) && !Binding.LooksLikeAddress(a.Trigger) && Binding.FindRefs(a.Trigger).Any(r => IsRef(r.Ref, name)))
                res.Add($"alarm {a.Id} trigger: {a.Trigger}");
        if (p.Station.ReportScreenNumber is { Target.Length: > 0 } rep && !Binding.LooksLikeAddress(rep.Target) && Binding.FindRefs(rep.Target).Any(r => IsRef(r.Ref, name)))
            res.Add($"station report screen number target: {rep.Target}");
        if (ExtraReferences is not null) res.AddRange(ExtraReferences(p, name));
        return res;
    }

    public static Func<EditableProject, string, IEnumerable<string>>? ExtraReferences;
    public static Func<EditableProject, Func<string, string>, int>? ExtraRewrite;

    /// <summary>Rename a tag and rewrite every ::Tags.OLD reference (screens, popups, alarm triggers, project events). Returns
    /// the number of references changed. Throws with the reason when the new name is not allowed.</summary>
    public static int Rename(EditableProject p, string oldName, string newName)
    {
        var db = p.TagDb ?? throw new InvalidOperationException("there is no Tag Database");
        var tag = db.Find(oldName) ?? throw new InvalidOperationException($"{oldName} is not in the Tag Database");
        newName = (newName ?? "").Trim();
        if (db.CheckName(newName, tag, PlcRef(p)) is string bad) throw new InvalidOperationException(bad);
        var old = tag.Name;
        if (old == newName) return 0;
        int n = 0;
        string Map(string text)
        {
            if (Binding.LooksLikeAddress(text)) return text;
            var next = Binding.ReplaceRefs(text, r => IsRef(r, old) ? "::" + Expr.TagsRef + "." + newName + (r.Extended is null ? "" : ".@" + r.Extended) : null);
            if (next != text) n += Binding.FindRefs(text).Count(r => IsRef(r.Ref, old));
            return next;
        }
        foreach (var s in p.Screens) foreach (var o in s.Def.Objects) ObjectBindings.Rewrite(o, Map);
        foreach (var a in p.Alarms) if (!string.IsNullOrWhiteSpace(a.Trigger)) a.Trigger = Map(a.Trigger);
        if (p.Station.ReportScreenNumber is { Target.Length: > 0 } rep) rep.Target = Map(rep.Target);
        ExtraRewrite?.Invoke(p, Map);
        tag.Name = newName;
        p.Dirty = true;
        return n;
    }

    /// <summary>Change (or clear) a tag's PLC address. Every screen follows at once because bindings hold the name. A tag moved
    /// onto a never-write address (project list) becomes Read only; a tag that becomes a PLC tag stops being retentive. Returns notes.</summary>
    public static List<string> SetAddress(EditableProject p, TagDbTag tag, string? address)
    {
        var notes = new List<string>();
        var io = new IoLayout { InputWords = p.Station.InputWords, OutputWords = p.Station.OutputWords };
        if (string.IsNullOrWhiteSpace(address))
        {
            if (tag.IsPlc) notes.Add($"{tag.Name} is now an HMI tag (no PLC address). It is written in memory only.");
            tag.PlcAddress = null;
            p.Dirty = true;
            return notes;
        }
        var canon = SlcAddress.Parse(address.Trim(), io).Canonical;
        if (HardWriteGuard.IsNeverWrite(p.Station, canon) && tag.IsReadWrite)
        {
            tag.Access = "ReadOnly";
            notes.Add($"{canon} is on the project never-write list, so {tag.Name} is now Read only.");
        }
        if (!tag.IsPlc && tag.Retentive) { tag.Retentive = false; notes.Add($"{tag.Name} is now a PLC tag, so it is no longer retentive (the PLC holds the value)."); }
        if (!tag.IsPlc && tag.InitialValue is not null) { tag.InitialValue = null; notes.Add($"{tag.Name} reads the PLC now, so its initial value is cleared."); }
        var type = TagDatabase.TypeForAddress(canon);
        if (!string.Equals(tag.DataType, type, StringComparison.OrdinalIgnoreCase)) { notes.Add($"Data type {tag.DataType} -> {type} (set by the address)."); tag.DataType = type; }
        if (!p.Tags.Any(t => SafeCanon(t.Address) == canon)) notes.Add($"{canon} is not in tags.json yet; Validate will warn until it is added (the Address Browser adds it).");
        var uses = TagRefactor.CountTagUses(p, tag.Name);
        if (tag.IsPlc && SafeCanon(tag.PlcAddress!) != canon && uses > 0) notes.Add($"{uses} reference(s) to ::Tags.{tag.Name} now read {canon}.");
        tag.PlcAddress = canon;
        p.Dirty = true;
        return notes;
    }

    static string SafeCanon(string a) { try { return Canon(a); } catch { return a; } }

    /// <summary>Delete a tag. Refused while anything references it (Find references lists the places).</summary>
    public static string? Delete(EditableProject p, string name)
    {
        var db = p.TagDb;
        var t = db?.Find(name);
        if (t is null) return $"{name} is not in the Tag Database";
        var refs = FindReferences(p, t.Name);
        if (refs.Count > 0) return $"{t.Name} is used in {refs.Count} place(s). Change those bindings first (Find references), or use Use direct address.";
        db!.Tags.Remove(t);
        p.Dirty = true;
        return null;
    }

    /// <summary>Create Tag Database tags for the PLC addresses in tags.json (parity 4.5). Screens are not rewritten (default 1:
    /// keep direct-address screens direct; Convert is offered). Addresses that already have a tag are skipped. tags.json stays, and
    /// still decides what may be written (WritePolicy).</summary>
    public static (int Added, int Skipped) CreateFromTagsJson(EditableProject p)
    {
        p.TagDb ??= new TagDatabase();
        int added = 0, skipped = 0;
        foreach (var row in p.Tags)
        {
            string canon;
            try { canon = Canon(row.Address); } catch { skipped++; continue; }
            if (p.TagDb.ForAddress(canon).Any()) { skipped++; continue; }
            var name = TagRefactor.SuggestName(p, canon);
            var t = TagRefactor.NewPlcTag(p, canon, name);
            if (t.Folder is not null && !p.TagDb.Folders.Contains(t.Folder, StringComparer.OrdinalIgnoreCase)) p.TagDb.Folders.Add(t.Folder);
            p.TagDb.Tags.Add(t);
            added++;
        }
        if (added > 0) p.Dirty = true;
        return (added, skipped);
    }

    // ---------------------------------------------------------------- CSV

    public static readonly string[] CsvColumns = ["Name", "Folder", "DataType", "PlcAddress", "Access", "MinRole", "InitialValue", "Retentive", "Description", "Units", "Min", "Max", "State0", "State1", "Note"];

    public static string ExportCsv(TagDatabase db)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", CsvColumns));
        foreach (var t in db.Tags)
        {
            string?[] v =
            [
                t.Name, t.Folder, t.DataType, t.PlcAddress, t.Access, t.MinRole.ToString(CultureInfo.InvariantCulture),
                t.InitialValue is JsonValue jv ? (jv.GetValueKind() == System.Text.Json.JsonValueKind.String ? jv.GetValue<string>() : jv.ToJsonString()) : null,
                t.Retentive ? "true" : "false", t.Description, t.Units,
                t.Min?.ToString(CultureInfo.InvariantCulture), t.Max?.ToString(CultureInfo.InvariantCulture), t.State0, t.State1, t.Note,
            ];
            sb.AppendLine(string.Join(",", v.Select(Q)));
        }
        return sb.ToString();
    }

    static string Q(string? s)
    {
        s ??= "";
        // A leading = + - @ would be run as a formula by a spreadsheet; prefix with an apostrophe (stripped on import). A value that already starts with ' gets one more, so it reads back unchanged.
        if (s.Length > 0 && (("=+-@".Contains(s[0]) && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) || s[0] == '\'')) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    public static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var f = new StringBuilder();
        bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { f.Append('"'); i++; } else q = false; }
                else f.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': q = true; break;
                case ',': row.Add(f.ToString()); f.Clear(); break;
                case '\r': break;
                case '\n': row.Add(f.ToString()); f.Clear(); rows.Add(row); row = []; break;
                default: f.Append(c); break;
            }
        }
        if (f.Length > 0 || row.Count > 0) { row.Add(f.ToString()); rows.Add(row); }
        return rows.Where(r => !(r.Count == 1 && r[0].Trim().Length == 0)).ToList();
    }

    /// <summary>Check a CSV against the project (nothing changes). Name is required; other columns are optional. A row whose
    /// name exists updates that tag; otherwise it adds one. Rows with errors are listed and skipped on apply.</summary>
    public static List<CsvImportRow> PreviewCsv(EditableProject p, string csv)
    {
        var res = new List<CsvImportRow>();
        var rows = ParseCsv(csv.TrimStart('\uFEFF'));
        if (rows.Count == 0) { res.Add(new(1, "", "Error", "the file is empty", null)); return res; }
        var head = rows[0].Select(h => h.Trim()).ToList();
        int Col(string n) => head.FindIndex(h => h.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (Col("Name") < 0) { res.Add(new(1, "", "Error", "the first line must be a header with a Name column (export a CSV to see the format)", null)); return res; }
        foreach (var unknown in head.Where(h => h.Length > 0 && !CsvColumns.Contains(h, StringComparer.OrdinalIgnoreCase)))
            res.Add(new(1, "", "Warning", $"column {unknown} is not used", null));
        var db = (p.TagDb ?? new TagDatabase()).Clone();
        var io = new IoLayout { InputWords = p.Station.InputWords, OutputWords = p.Station.OutputWords };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < rows.Count; i++)
        {
            var r = rows[i];
            string? V(string n) { var c = Col(n); if (c < 0 || c >= r.Count) return null; var s = r[c].Trim(); if (s.StartsWith('\'')) s = s[1..]; return s.Length == 0 ? null : s; }
            bool Has(string n) => Col(n) >= 0;
            int line = i + 1;
            var name = V("Name") ?? "";
            try
            {
                if (!seen.Add(name)) throw new FormatException($"{name} appears twice in the file");
                var existing = db.Find(name);
                var t = existing?.Clone() ?? new TagDbTag { Name = name, DataType = "INT" };
                if (existing is null && db.CheckName(name, null, PlcRef(p)) is string bad) throw new FormatException(bad);
                if (Has("Folder")) t.Folder = V("Folder");
                if (Has("Description")) t.Description = V("Description");
                if (Has("Units")) t.Units = V("Units");
                if (Has("State0")) t.State0 = V("State0");
                if (Has("State1")) t.State1 = V("State1");
                if (Has("Note")) t.Note = V("Note");
                if (Has("PlcAddress")) t.PlcAddress = V("PlcAddress") is string a ? SlcAddress.Parse(a, io).Canonical : null;
                if (Has("DataType") && V("DataType") is string dt)
                {
                    dt = dt.ToUpperInvariant();
                    if (!TagDatabase.DataTypes.Contains(dt)) throw new FormatException($"data type {dt} is not one of {string.Join(", ", TagDatabase.DataTypes)}");
                    t.DataType = dt;
                }
                if (t.IsPlc)
                {
                    var want = TagDatabase.TypeForAddress(t.PlcAddress!);
                    if (Has("DataType") && V("DataType") is not null && !t.DataType.Equals(want, StringComparison.OrdinalIgnoreCase))
                        throw new FormatException($"data type {t.DataType} does not match {t.PlcAddress} ({want})");
                    t.DataType = want;
                }
                if (Has("Access") && V("Access") is string ac)
                {
                    t.Access = ac.Replace(" ", "").Replace("/", "").ToUpperInvariant() switch
                    {
                        "READWRITE" or "RW" => "ReadWrite",
                        "READONLY" or "READ" or "R" or "RO" => "ReadOnly",
                        _ => throw new FormatException($"Access {ac} must be ReadWrite or ReadOnly"),
                    };
                }
                if (Has("MinRole") && V("MinRole") is string mr && !string.IsNullOrWhiteSpace(mr))
                {
                    if (!int.TryParse(mr, out var m) || m < 0 || m > 3) throw new FormatException($"MinRole {mr} must be 0 to 3");
                    t.MinRole = m;
                }
                else if (existing is null)
                    t.MinRole = WidgetSecurity.NewItemMinRole;
                double? Num(string n) => V(n) is string s ? double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture) : null;
                if (Has("Min")) t.Min = Num("Min");
                if (Has("Max")) t.Max = Num("Max");
                if (t.Min is double mn && t.Max is double mx && mn > mx) throw new FormatException($"Min {mn} is above Max {mx}");
                if (Has("Retentive"))
                    t.Retentive = (V("Retentive") ?? "false").ToLowerInvariant() switch { "true" or "yes" or "1" => true, "false" or "no" or "0" => false, var x => throw new FormatException($"Retentive {x} must be true or false") };
                if (Has("InitialValue"))
                {
                    var iv = V("InitialValue");
                    if (iv is null) t.InitialValue = null;
                    else
                    {
                        var cv = TagDatabase.Coerce(t.DataType, iv) ?? throw new FormatException($"initial value {iv} does not fit {t.DataType}");
                        t.InitialValue = cv switch { bool b => JsonValue.Create(b), string s => JsonValue.Create(s), _ => JsonValue.Create(Expr.Num(cv)) };
                    }
                }
                string? msg = null;
                if (t.IsPlc)
                {
                    if (t.Retentive) { t.Retentive = false; msg = "PLC tag: Retentive ignored"; }
                    if (t.InitialValue is not null) { t.InitialValue = null; msg = (msg is null ? "" : msg + "; ") + "PLC tag: InitialValue ignored"; }
                    if (t.IsReadWrite && HardWriteGuard.IsNeverWrite(p.Station, t.PlcAddress!)) throw new FormatException($"{t.PlcAddress} is on the project never-write list; Access must be ReadOnly");
                }
                var action = existing is null ? "Add" : Same(existing, t) ? "Unchanged" : "Update";
                if (existing is null) db.Tags.Add(t); else db.Tags[db.Tags.IndexOf(existing)] = t;
                res.Add(new(line, name, action, msg, t));
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException or OverflowException)
            {
                res.Add(new(line, name, "Error", e.Message, null));
            }
        }
        return res;
    }

    static bool Same(TagDbTag a, TagDbTag b) =>
        System.Text.Json.JsonSerializer.Serialize(a, StationProject.Json) == System.Text.Json.JsonSerializer.Serialize(b, StationProject.Json);

    /// <summary>Apply the Add and Update rows of a preview. Rows with errors are skipped. Returns (added, updated).</summary>
    public static (int Added, int Updated) ApplyCsv(EditableProject p, IEnumerable<CsvImportRow> preview)
    {
        p.TagDb ??= new TagDatabase();
        int a = 0, u = 0;
        foreach (var r in preview)
        {
            if (r.Tag is null || r.Action is not ("Add" or "Update")) continue;
            var t = r.Tag.Clone();
            var ex = p.TagDb.Find(t.Name);
            if (ex is null) { p.TagDb.Tags.Add(t); a++; }
            else { p.TagDb.Tags[p.TagDb.Tags.IndexOf(ex)] = t; u++; }
            if (t.Folder is not null && !p.TagDb.Folders.Contains(t.Folder, StringComparer.OrdinalIgnoreCase)) p.TagDb.Folders.Add(t.Folder);
        }
        if (a + u > 0) p.Dirty = true;
        return (a, u);
    }
}

/// <summary>HMI tag values that survive a restart (parity 4.3): retentive tags are saved per station in a file outside the
/// project (default 5: values are not carried on Publish). Written atomically (temp file, then rename), at most once a second.</summary>
public sealed class RetentiveHmiTagStore : HmiTagStore, IDisposable
{
    public string Path { get; }
    readonly object _io = new();
    DateTime _lastWrite = DateTime.MinValue;
    Timer? _timer;
    bool _dirty;
    public int Writes { get; private set; }
    public List<string> LoadNotes { get; } = [];

    public static string DefaultDir() =>
        ViewEnv.Get("RETENTIVE_DIR") is { Length: > 0 } d ? d : ViewDataDir.Current();

    public static string PathFor(string station, string? dir = null)
    {
        var safe = new string((station ?? "station").Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return System.IO.Path.Combine(dir ?? DefaultDir(), $"retentive-{safe}.json");
    }

    public RetentiveHmiTagStore(TagDatabase? db, string path) : base(null)
    {
        Path = path;
        Reset(db);
    }

    public override void Reset(TagDatabase? db)
    {
        base.Reset(db);
        if (Path is null || db is null || !File.Exists(Path)) return;
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(Path)) as JsonObject;
            if (root?["values"] is not JsonObject vals) return;
            foreach (var kv in vals)
            {
                var t = db.Find(kv.Key);
                if (t is null || t.IsPlc || !t.Retentive) { LoadNotes.Add($"{kv.Key}: not a retentive HMI tag now, ignored"); continue; }
                object? raw = kv.Value is JsonValue jv ? jv.GetValueKind() switch
                {
                    System.Text.Json.JsonValueKind.True => true, System.Text.Json.JsonValueKind.False => false,
                    System.Text.Json.JsonValueKind.Number => double.Parse(jv.ToJsonString(), CultureInfo.InvariantCulture),
                    System.Text.Json.JsonValueKind.String => jv.GetValue<string>(), _ => null,
                } : null;
                var v = TagDatabase.Coerce(t.DataType, raw);
                if (v is null) { LoadNotes.Add($"{kv.Key}: saved value does not fit {t.DataType}, initial value used"); continue; }
                if (v is not bool && v is not string && ((t.Min is double mn && Expr.Num(v) < mn) || (t.Max is double mx && Expr.Num(v) > mx)))
                { LoadNotes.Add($"{kv.Key}: saved value {Expr.Text(v)} is outside Min/Max, initial value used"); continue; }
                lock (Values) Values[t.Name] = v;
            }
        }
        catch (Exception e) { LoadNotes.Add("retentive file unreadable, initial values used: " + e.Message); }
    }

    public override string? Set(string name, object? value)
    {
        var err = base.Set(name, value);
        if (err is null && Db?.Find(name) is { Retentive: true, IsPlc: false }) Schedule();
        return err;
    }

    void Schedule()
    {
        lock (_io)
        {
            _dirty = true;
            var wait = _lastWrite.AddSeconds(1) - DateTime.UtcNow;
            if (wait <= TimeSpan.Zero) { WriteNow(); return; }
            _timer ??= new Timer(_ => { lock (_io) if (_dirty) WriteNow(); }, null, wait, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Write pending values now (on shutdown).</summary>
    public void Flush() { lock (_io) if (_dirty) WriteNow(); }

    void WriteNow()
    {
        _timer?.Dispose(); _timer = null;
        var vals = new JsonObject();
        lock (Values)
            foreach (var t in Db?.Tags ?? [])
                if (!t.IsPlc && t.Retentive && Values.TryGetValue(t.Name, out var v))
                    vals[t.Name] = v switch { bool b => JsonValue.Create(b), string s => JsonValue.Create(s), _ => JsonValue.Create(Expr.Num(v)) };
        var root = new JsonObject { ["station"] = System.IO.Path.GetFileNameWithoutExtension(Path)["retentive-".Length..], ["saved"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), ["values"] = vals };
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var tmp = Path + ".tmp";
        File.WriteAllText(tmp, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
        File.Move(tmp, Path, overwrite: true);
        _lastWrite = DateTime.UtcNow;
        _dirty = false;
        Writes++;
    }

    /// <summary>Reset retentive values: delete the file and go back to the initial values.</summary>
    public void ResetValues()
    {
        lock (_io) { _timer?.Dispose(); _timer = null; _dirty = false; if (File.Exists(Path)) File.Delete(Path); }
        base.Reset(Db);
    }

    public void Dispose() { Flush(); _timer?.Dispose(); }
}
