using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

public enum RefScope { Property, Object, Screen, Project }

/// <summary>Which part of the project a Convert or Use direct address touches. Property needs Slot ("tag", "bindings.Text",
/// "events.press[0].tag"); Object needs ObjectId; Screen and below need ScreenId.</summary>
public sealed record ScopeTarget(RefScope Scope, string? ScreenId = null, string? ObjectId = null, string? Slot = null);

public sealed class RefactorReport
{
    public List<string> Changed { get; } = [];
    public int Count { get; set; }
    public TagDbTag? Tag { get; set; }
    public bool CreatedTag { get; set; }
    public bool RemovedTag { get; set; }
    public string Summary => Count == 0 ? "Nothing to change." : $"{Count} reference(s) changed in {Changed.Distinct().Count()} place(s).";
}

/// <summary>Convert to tag, Use direct address, Rename, Find references (docs/view-designer-parity.md 3.4 and 4.4).
/// Bindings store ::Tags.NAME, so an address change on the tag updates every screen with no rewrite.</summary>
public static class TagRefactor
{
    static string PlcRef(EditableProject p) => string.IsNullOrWhiteSpace(p.Station.PlcReferenceName) ? Binding.DefaultPlcRef : p.Station.PlcReferenceName!;

    /// <summary>Name suggestion for an address: .s5l symbol (synced into tags.json), then description, then the tags.json name.</summary>
    public static string SuggestName(EditableProject p, string address)
    {
        var canon = SlcAddress.Parse(address).Canonical;
        var row = p.Tags.FirstOrDefault(t => Canon(t.Address) == canon);
        var raw = Pick(row?.Symbol) ?? Pick(row?.Description) ?? Pick(row?.Name) ?? canon;
        return (p.TagDb ?? new TagDatabase()).SuggestName(raw, "T_" + canon, PlcRef(p));
    }

    static string? Pick(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
    static string Canon(string a) { try { return SlcAddress.Parse(a).Canonical; } catch { return a.Trim().ToUpperInvariant(); } }

    /// <summary>A new PLC tag for an address, settings from its tags.json row. Access ReadWrite only where the row is writable
    /// and not on the project never-write list. Min role is 0 (None) for a newly created Tag Database tag (0.3.12.7).
    /// Folder by data file.</summary>
    public static TagDbTag NewPlcTag(EditableProject p, string address, string name)
    {
        var canon = SlcAddress.Parse(address).Canonical;
        var row = p.Tags.FirstOrDefault(t => Canon(t.Address) == canon);
        var addr = SlcAddress.Parse(canon);
        bool rw = !HardWriteGuard.IsNeverWrite(p.Station, canon) && (row is { Writable: true } || PlcLinkOptions.DefaultTagWritable(addr));
        return new TagDbTag
        {
            Name = name, PlcAddress = canon, DataType = TagDatabase.TypeForAddress(canon),
            Description = Pick(row?.Description) ?? Pick(row?.Name), Access = rw ? "ReadWrite" : "ReadOnly",
            MinRole = WidgetSecurity.NewItemMinRole, Folder = TagDatabase.FolderForAddress(canon),
            Note = row is null ? null : string.Join("; ", new[] { row.Source, row.Rungs.Count > 0 ? "rungs " + string.Join(", ", row.Rungs) : null }.Where(x => !string.IsNullOrWhiteSpace(x))),
        };
    }

    /// <summary>Every (screen, object, slot) the scope covers.</summary>
    static IEnumerable<(EditableScreen Screen, JsonObject Obj, ObjectBindings.Slot Slot)> SlotsIn(EditableProject p, ScopeTarget scope)
    {
        foreach (var s in p.Screens)
        {
            if (scope.Scope != RefScope.Project && !string.Equals(s.Def.Id, scope.ScreenId, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var o in s.Def.Objects)
            {
                if (scope.Scope is RefScope.Object or RefScope.Property && !string.Equals((string?)o["id"], scope.ObjectId, StringComparison.Ordinal)) continue;
                foreach (var slot in ObjectBindings.Slots(o))
                {
                    if (scope.Scope == RefScope.Property && slot.Where != scope.Slot) continue;
                    yield return (s, o, slot);
                }
            }
        }
    }

    /// <summary>Count of uses of a direct address in the scope (for "Replace all 7 uses of B3:0/2").</summary>
    public static int CountAddressUses(EditableProject p, string address, ScopeTarget scope)
    {
        var canon = Canon(address);
        int n = 0;
        foreach (var (_, _, slot) in SlotsIn(p, scope))
        {
            var text = slot.Read() ?? "";
            if (Binding.LooksLikeAddress(text)) { if (Canon(text) == canon) n++; continue; }
            n += Binding.FindRefs(text).Count(r => r.Ref.Kind == RefKind.Plc && r.Ref.Path == canon && r.Ref.RefName.Equals(PlcRef(p), StringComparison.OrdinalIgnoreCase));
        }
        return n;
    }

    /// <summary>Convert to tag: replace direct uses of address with ::Tags.NAME in the scope. Uses an existing tag of that
    /// name (it must point at the same address), or creates it.</summary>
    public static RefactorReport ConvertToTag(EditableProject p, string address, string tagName, ScopeTarget scope)
    {
        var canon = SlcAddress.Parse(address, new IoLayout { InputWords = p.Station.InputWords, OutputWords = p.Station.OutputWords }).Canonical;
        p.TagDb ??= new TagDatabase();
        var rep = new RefactorReport();
        var tag = p.TagDb.Find(tagName);
        if (tag is null)
        {
            if (p.TagDb.CheckName(tagName, null, PlcRef(p)) is string bad) throw new InvalidOperationException(bad);
            tag = NewPlcTag(p, canon, tagName.Trim());
            if (tag.Folder is not null && !p.TagDb.Folders.Contains(tag.Folder, StringComparer.OrdinalIgnoreCase)) p.TagDb.Folders.Add(tag.Folder);
            p.TagDb.Tags.Add(tag);
            rep.CreatedTag = true;
        }
        else if (!tag.IsPlc || Canon(tag.PlcAddress!) != canon)
            throw new InvalidOperationException($"tag {tag.Name} points at {(tag.IsPlc ? tag.PlcAddress : "no address (HMI tag)")}, not {canon}");
        rep.Tag = tag;
        var plcRef = PlcRef(p);
        var tagRef = "::" + Expr.TagsRef + "." + tag.Name;
        foreach (var (s, o, slot) in SlotsIn(p, scope).ToList())
        {
            var text = slot.Read();
            if (text is null) continue;
            string next;
            if (Binding.LooksLikeAddress(text)) next = Canon(text) == canon ? tagRef : text;
            else next = Binding.ReplaceRefs(text, r => r.Kind == RefKind.Plc && r.Path == canon && r.RefName.Equals(plcRef, StringComparison.OrdinalIgnoreCase)
                ? tagRef + (r.Extended is null ? "" : ".@" + r.Extended) : null);
            if (next == text) continue;
            rep.Count += Binding.LooksLikeAddress(text) ? 1
                : Binding.FindRefs(text).Count(r => r.Ref.Kind == RefKind.Plc && r.Ref.Path == canon && r.Ref.RefName.Equals(plcRef, StringComparison.OrdinalIgnoreCase));
            slot.Write_(next);
            rep.Changed.Add($"{s.Def.Id}/{o["id"]} {slot.Where}");
        }
        if (rep.Count > 0 || rep.CreatedTag) p.Dirty = true;
        return rep;
    }

    /// <summary>Use direct address: replace ::Tags.NAME with the tag's PLC address in the scope. A whole-value reference in a
    /// 0.3.x key (tag, visibleTag, events...tag) goes back to the bare address, so Convert then Use direct address restores the
    /// identical file. HMI tags have no address and cannot be inlined.</summary>
    public static RefactorReport UseDirectAddress(EditableProject p, string tagName, ScopeTarget scope, bool removeTagIfUnused = false)
    {
        var tag = p.TagDb?.Find(tagName) ?? throw new InvalidOperationException($"{tagName} is not in the Tag Database");
        if (!tag.IsPlc) throw new InvalidOperationException($"{tag.Name} is an HMI tag with no PLC address; it cannot be replaced by an address");
        var canon = Canon(tag.PlcAddress!);
        var plcRef = PlcRef(p);
        var rep = new RefactorReport { Tag = tag };
        foreach (var (s, o, slot) in SlotsIn(p, scope).ToList())
        {
            var text = slot.Read();
            if (text is null) continue;
            var b = Binding.Analyze(text, plcRef);
            string next;
            bool legacySlot = !slot.Where.StartsWith(ObjectBindings.Key + ".", StringComparison.Ordinal);
            if (legacySlot && b.Kind == BindingKind.Tag && b.Single!.Extended is null && b.Single.Path.Equals(tag.Name, StringComparison.OrdinalIgnoreCase))
                next = canon;
            else next = Binding.ReplaceRefs(text, r => r.Kind == RefKind.Tag && r.Path.Equals(tag.Name, StringComparison.OrdinalIgnoreCase)
                ? "::" + plcRef + "." + canon + (r.Extended is null ? "" : ".@" + r.Extended) : null);
            if (next == text) continue;
            rep.Count += Binding.FindRefs(text).Count(r => r.Ref.Kind == RefKind.Tag && r.Ref.Path.Equals(tag.Name, StringComparison.OrdinalIgnoreCase));
            slot.Write_(next);
            rep.Changed.Add($"{s.Def.Id}/{o["id"]} {slot.Where}");
        }
        if (removeTagIfUnused && CountTagUses(p, tag.Name) == 0)
        {
            p.TagDb!.Tags.Remove(tag);
            rep.RemovedTag = true;
            // No tags left: drop the Tag Database so the project goes back to its 0.3.x files (format 1, no tagdb.json).
            if (p.TagDb.Tags.Count == 0) p.TagDb = null;
            p.Dirty = true;
        }
        if (rep.Count > 0) p.Dirty = true;
        return rep;
    }

    /// <summary>References to a Tag Database tag anywhere in the project (screens, popups, alarm triggers).</summary>
    public static int CountTagUses(EditableProject p, string tagName)
    {
        int n = 0;
        bool Is(RefToken r) => r.Kind == RefKind.Tag && r.Path.Equals(tagName, StringComparison.OrdinalIgnoreCase);
        foreach (var (_, _, slot) in SlotsIn(p, new ScopeTarget(RefScope.Project)))
            if (slot.Read() is string t && !Binding.LooksLikeAddress(t)) n += Binding.FindRefs(t).Count(r => Is(r.Ref));
        foreach (var a in p.Alarms)
            if (!string.IsNullOrWhiteSpace(a.Trigger) && !Binding.LooksLikeAddress(a.Trigger)) n += Binding.FindRefs(a.Trigger).Count(r => Is(r.Ref));
        if (p.Station.ReportScreenNumber is { Target.Length: > 0 } rep && !Binding.LooksLikeAddress(rep.Target)) n += Binding.FindRefs(rep.Target).Count(r => Is(r.Ref));
        n += ExtraTagUses?.Invoke(p, tagName) ?? 0;
        return n;
    }

    /// <summary>Uses outside screens and alarms (project events, added in a later phase).</summary>
    public static Func<EditableProject, string, int>? ExtraTagUses;
}

/// <summary>Whole-project snapshot for one Undo step (Convert, Use direct address, Rename, CSV import). Restores in place so
/// the canvas keeps its object references.</summary>
public sealed class ProjectSnapshot
{
    readonly List<(JsonObject Obj, JsonObject Copy)> _objs = [];
    readonly List<(AlarmDef A, string Trigger)> _alarms = [];
    readonly TagDatabase? _db;
    readonly EditableProject _p;
    readonly JsonNode? _events;
    readonly string? _screenSelectWord;
    readonly string? _screenSelect;   // whole PLC screen select (Follow, Map, Names) as JSON
    readonly List<(ScreenDef S, int? Number)> _numbers = [];
    readonly bool? _screenTagsWritable;
    readonly string? _reportTo;
    readonly ReportScreenNumberDef? _report;
    readonly (string? Source, int? Seconds, int? Role) _clock;

    public ProjectSnapshot(EditableProject p)
    {
        _p = p;
        foreach (var s in p.Screens) foreach (var o in s.Def.Objects) _objs.Add((o, (JsonObject)o.DeepClone()));
        foreach (var a in p.Alarms) _alarms.Add((a, a.Trigger));
        _db = p.TagDb?.Clone();
        _events = ProjectSnapshotHooks.Capture?.Invoke(p);
        _screenSelectWord = p.Station.PlcScreenSelect?.Word;
        _screenSelect = p.Station.PlcScreenSelect is null ? null : System.Text.Json.JsonSerializer.Serialize(p.Station.PlcScreenSelect, StationProject.Json);
        foreach (var s in p.Screens) _numbers.Add((s.Def, s.Def.Number));
        _screenTagsWritable = p.Station.ScreenTagsWritable;
        _reportTo = p.Station.ReportScreenNumberTo;
        _report = p.Station.ReportScreenNumber is { } r ? new ReportScreenNumberDef { Enabled = r.Enabled, Target = r.Target } : null;
        _clock = (p.Station.ClockSource, p.Station.ClockPlcSeconds, p.Station.ClockSetMinRole);
    }

    public void Restore()
    {
        foreach (var (o, copy) in _objs)
        {
            foreach (var k in o.Select(kv => kv.Key).ToList()) o.Remove(k);
            foreach (var kv in copy) o[kv.Key] = kv.Value?.DeepClone();
        }
        foreach (var (a, t) in _alarms) a.Trigger = t;
        _p.TagDb = _db?.Clone();
        ProjectSnapshotHooks.Restore?.Invoke(_p, _events);
        if (_p.Station.PlcScreenSelect is not null && _screenSelectWord is not null) _p.Station.PlcScreenSelect.Word = _screenSelectWord;
        if (_screenSelect is null) _p.Station.PlcScreenSelect = null;
        else if (_p.Station.PlcScreenSelect is null) _p.Station.PlcScreenSelect = new PlcScreenSelectDef();
        if (_p.Station.PlcScreenSelect is { } ps && _screenSelect is not null
            && System.Text.Json.JsonSerializer.Deserialize<PlcScreenSelectDef>(_screenSelect, StationProject.Json) is { } back)
        { ps.Word = back.Word; ps.Follow = back.Follow; ps.Map = back.Map; ps.Names = back.Names; ps.Source = back.Source; }
        foreach (var (sd, n) in _numbers) sd.Number = n;
        _p.Station.ScreenTagsWritable = _screenTagsWritable;
        _p.Station.ReportScreenNumberTo = _reportTo;
        _p.Station.ReportScreenNumber = _report is null ? null : new ReportScreenNumberDef { Enabled = _report.Enabled, Target = _report.Target };
        (_p.Station.ClockSource, _p.Station.ClockPlcSeconds, _p.Station.ClockSetMinRole) = _clock;
    }
}

/// <summary>Extra project parts a snapshot carries (project events, added in a later phase).</summary>
public static class ProjectSnapshotHooks
{
    public static Func<EditableProject, JsonNode?>? Capture;
    public static Action<EditableProject, JsonNode?>? Restore;
}
