// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.4 ([] + [], Maple EBPro V6.10.02 section 13.27): numbered base screens 1..32767 (unique) and the
// screen / popup operations of the Designer's Project Explorer (new, rename / renumber, duplicate, delete). Pure model
// code: the Designer wraps each call in one Undo step (ScreenSetSnapshot) and marks the project dirty.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

public static class ScreenNumbering
{
    public const int Min = 1, Max = 32767;

    static IEnumerable<int> MapKeys(PlcScreenSelectDef? sel) =>
        sel is null ? [] : sel.Map.Keys.Select(k => int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0).Where(v => v is >= Min and <= Max);

    /// <summary>Backward compatibility on load: a base screen with no Number gets its lowest PLC screen select value (when
    /// valid and free), else the lowest free positive number that is neither another screen's number nor a PLC screen
    /// select value (so every legacy table row still selects the screen it did, e.g. an N7:10 select table). Screens that
    /// already have a Number keep it. Popups are not numbered. Returns how many screens were numbered.</summary>
    public static int AssignMissing(IEnumerable<ScreenDef> screensInOrder, PlcScreenSelectDef? sel)
    {
        var list = screensInOrder.Where(s => s.Kind != "popup").ToList();
        var used = new HashSet<int>(list.Where(s => s.Number is >= Min and <= Max).Select(s => s.Number!.Value));
        var missing = list.Where(s => s.Number is null).ToList();
        int n = 0;
        if (sel is not null)
            foreach (var s in missing.ToList())
            {
                var k = sel.Map.Where(kv => kv.Value.Equals(s.Id, StringComparison.OrdinalIgnoreCase))
                    .Select(kv => int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0)
                    .Where(v => v is >= Min and <= Max && !used.Contains(v)).OrderBy(v => v).FirstOrDefault();
                if (k == 0) continue;
                s.Number = k; used.Add(k); missing.Remove(s); n++;
            }
        var reserved = new HashSet<int>(MapKeys(sel));
        foreach (var s in missing)
        {
            int k = Min;
            while (used.Contains(k) || reserved.Contains(k)) k++;
            if (k > Max) break;
            s.Number = k; used.Add(k); n++;
        }
        return n;
    }

    /// <summary>The lowest free screen number (not another screen's number, not a PLC screen select value).</summary>
    public static int NextFree(IEnumerable<ScreenDef> screens, PlcScreenSelectDef? sel)
    {
        var used = new HashSet<int>(screens.Where(s => s.Kind != "popup" && s.Number is int).Select(s => s.Number!.Value));
        used.UnionWith(MapKeys(sel));
        int k = Min;
        while (used.Contains(k) && k <= Max) k++;
        return k;
    }

    /// <summary>Error text, or null when number is 1..32767 and not used by another base screen (or a PLC select row
    /// for another screen).</summary>
    public static string? Check(IEnumerable<ScreenDef> screens, PlcScreenSelectDef? sel, int number, string? exceptId = null)
    {
        if (number is < Min or > Max) return $"Screen number {number} must be {Min} to {Max}.";
        var other = screens.FirstOrDefault(s => s.Kind != "popup" && s.Number == number && !s.Id.Equals(exceptId ?? "", StringComparison.OrdinalIgnoreCase));
        if (other is not null) return $"Screen number {number} is already used by {Label(other)}.";
        if (sel is not null && sel.Map.TryGetValue(number.ToString(CultureInfo.InvariantCulture), out var mapped)
            && !mapped.Equals(exceptId ?? "", StringComparison.OrdinalIgnoreCase))
            return $"Screen number {number} is the PLC screen select value ({sel.Word}) for {mapped}. Pick another number or change that row on the Screen select page.";
        return null;
    }

    public static bool TryParse(string? text, out int number) =>
        int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);

    /// <summary>Project Explorer label: "1 - OVERVIEW".</summary>
    public static string Label(ScreenDef s) => (s.Number is int n ? n.ToString(CultureInfo.InvariantCulture) : "?") + " - " + (string.IsNullOrWhiteSpace(s.Title) ? s.Id : s.Title);

    /// <summary>Base screens sorted by number (unnumbered last, then by id).</summary>
    public static IEnumerable<T> Sorted<T>(IEnumerable<T> items, Func<T, ScreenDef> def) =>
        items.OrderBy(x => def(x).Number ?? int.MaxValue).ThenBy(x => def(x).Id, StringComparer.OrdinalIgnoreCase);
}

/// <summary>A reference to a screen or popup (shown before Delete).</summary>
public sealed record ScreenRef(string Where, string What);

public static class ScreenOps
{
    /// <summary>Clean unique id from a title: lower case letters, digits and '-' ("JOB SELECT" -> "job-select").</summary>
    public static string MakeId(string title, IEnumerable<string> taken, string fallback = "screen")
    {
        var set = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        var b = Regex.Replace((title ?? "").Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (b.Length == 0) b = fallback;
        if (b.Length > 40) b = b[..40].TrimEnd('-');
        if (!char.IsLetter(b[0])) b = fallback + "-" + b;
        var id = b;
        for (int i = 2; set.Contains(id); i++) id = b + "-" + i;
        return id;
    }

    static IEnumerable<ScreenDef> Defs(EditableProject p) => p.Screens.Select(s => s.Def);
    static EditableScreen? Find(EditableProject p, string id) => p.Screens.FirstOrDefault(s => s.Def.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    static string UniqueFile(EditableProject p, bool popup, string id, int? number)
    {
        var taken = new HashSet<string>(p.Screens.Where(s => s.IsPopup == popup).Select(s => s.FileName), StringComparer.OrdinalIgnoreCase);
        var b = popup ? id : (number is int n ? n.ToString(CultureInfo.InvariantCulture) + "-" : "") + id;
        var f = b + ".json";
        for (int i = 2; taken.Contains(f); i++) f = b + "-" + i + ".json";
        return f;
    }

    static void CheckTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Enter a title.");
        if (title.Trim().Length > 64) throw new ArgumentException("A title can have up to 64 characters.");
    }

    /// <summary>New blank base screen with a unique number and a clean unique id.</summary>
    public static EditableScreen NewScreen(EditableProject p, int number, string title, int width = 1280, int height = 616)
    {
        CheckTitle(title);
        if (ScreenNumbering.Check(Defs(p), p.Station.PlcScreenSelect, number) is string bad) throw new ArgumentException(bad);
        var id = MakeId(title, p.Screens.Select(s => s.Def.Id));
        var s = new EditableScreen { IsPopup = false, Def = new ScreenDef { Id = id, Title = title.Trim(), Kind = "screen", Number = number, Width = width, Height = height, MinRole = WidgetSecurity.NewItemMinRole, Objects = [] } };
        s.FileName = UniqueFile(p, false, id, number);
        p.Screens.Add(s);
        p.Dirty = true;
        return s;
    }

    public static EditableScreen NewPopup(EditableProject p, string title, string? id = null)
    {
        CheckTitle(title);
        var pid = string.IsNullOrWhiteSpace(id) ? MakeId(title, p.Screens.Select(s => s.Def.Id), "popup") : id.Trim();
        if (!Regex.IsMatch(pid, "^[A-Za-z][A-Za-z0-9_-]{0,39}$")) throw new ArgumentException("A popup id starts with a letter and uses letters, digits, '-' and '_' (up to 40).");
        if (Find(p, pid) is not null) throw new ArgumentException($"The id {pid} is already used.");
        var s = new EditableScreen { IsPopup = true, Def = new ScreenDef { Id = pid, Title = title.Trim(), Kind = "popup", Width = PopupLayout.DefaultWidth, Height = PopupLayout.DefaultHeight, MinRole = WidgetSecurity.NewItemMinRole, Objects = [] } };
        s.FileName = UniqueFile(p, true, pid, null);
        p.Screens.Add(s);
        p.Dirty = true;
        return s;
    }

    /// <summary>Rename and / or renumber a base screen. The PLC screen select row keyed by the old number moves to the new
    /// number (with its EBPro name), so the PLC still selects this screen with the new number. The id never changes, so
    /// the nav bar, HomeScreen, buttons and events keep pointing at it.</summary>
    public static void RenameRenumber(EditableProject p, string id, string title, int number)
    {
        CheckTitle(title);
        var s = Find(p, id) ?? throw new ArgumentException("No screen " + id);
        if (s.IsPopup) throw new ArgumentException(id + " is a popup; popups have no number.");
        var old = s.Def.Number;
        if (old != number && ScreenNumbering.Check(Defs(p), p.Station.PlcScreenSelect, number, s.Def.Id) is string bad) throw new ArgumentException(bad);
        if (s.Def.Title == title.Trim() && old == number) return;
        s.Def.Title = title.Trim();
        if (old != number)
        {
            s.Def.Number = number;
            var sel = p.Station.PlcScreenSelect;
            if (sel is not null && old is int o)
            {
                var ok = o.ToString(CultureInfo.InvariantCulture); var nk = number.ToString(CultureInfo.InvariantCulture);
                if (sel.Map.TryGetValue(ok, out var mapped) && mapped.Equals(s.Def.Id, StringComparison.OrdinalIgnoreCase) && !sel.Map.ContainsKey(nk))
                {
                    sel.Map.Remove(ok); sel.Map[nk] = mapped;
                    if (sel.Names.Remove(ok, out var nm)) sel.Names[nk] = nm;
                }
            }
        }
        p.Dirty = true;
    }

    public static void RenamePopup(EditableProject p, string id, string title)
    {
        CheckTitle(title);
        var s = Find(p, id) ?? throw new ArgumentException("No popup " + id);
        if (s.Def.Title == title.Trim()) return;
        s.Def.Title = title.Trim();
        p.Dirty = true;
    }

    /// <summary>Deep copy of a screen (objects, bindings, layout, size, role) under a new id; base screens get the new
    /// number. Help text is copied too.</summary>
    public static EditableScreen Duplicate(EditableProject p, string id, string title, int? number = null)
    {
        CheckTitle(title);
        var src = Find(p, id) ?? throw new ArgumentException("No screen " + id);
        if (!src.IsPopup)
        {
            if (number is not int n) throw new ArgumentException("Enter a screen number.");
            if (ScreenNumbering.Check(Defs(p), p.Station.PlcScreenSelect, n) is string bad) throw new ArgumentException(bad);
        }
        var nid = MakeId(title, p.Screens.Select(s => s.Def.Id), src.IsPopup ? "popup" : "screen");
        var def = new ScreenDef
        {
            Id = nid, Title = title.Trim(), Kind = src.IsPopup ? "popup" : "screen", Width = src.Def.Width, Height = src.Def.Height,
            MinRole = src.Def.MinRole, Note = src.Def.Note, Number = src.IsPopup ? null : number,
            Objects = src.Def.Objects.Select(o => (JsonObject)o.DeepClone()).ToList(),
        };
        var copy = new EditableScreen { IsPopup = src.IsPopup, Def = def };
        copy.FileName = UniqueFile(p, src.IsPopup, nid, def.Number);
        p.Screens.Add(copy);
        if (p.Help.TryGetValue(src.Def.Id, out var h)) p.Help[nid] = [.. h];
        p.Dirty = true;
        return copy;
    }

    /// <summary>Where a screen or popup is used: nav bar, HomeScreen, PLC screen select rows, button / object actions on
    /// any screen, and project events.</summary>
    public static List<ScreenRef> References(EditableProject p, string id)
    {
        var res = new List<ScreenRef>();
        bool Eq(string? a) => a is not null && a.Equals(id, StringComparison.OrdinalIgnoreCase);
        if (p.Station.NavBar.Any(Eq)) res.Add(new("station", "nav bar button"));
        if (Eq(p.Station.HomeScreen)) res.Add(new("station", "home screen"));
        if (p.Station.PlcScreenSelect is { } sel)
            foreach (var kv in sel.Map.Where(kv => Eq(kv.Value)).OrderBy(kv => int.TryParse(kv.Key, out var v) ? v : 0))
                res.Add(new("PLC screen select", $"{sel.Word} = {kv.Key}"));
        foreach (var s in p.Screens)
            foreach (var o in s.Def.Objects)
            {
                int n = 0;
                Walk(o, (key, val) => { if ((key is "screen" or "popup" or "target" or "goto") && Eq(val)) n++; });
                if (n > 0) res.Add(new((s.IsPopup ? "popup " : "screen ") + s.Def.Id, "object " + ((string?)o["id"] ?? "?")));
            }
        if (p.Events is { } ev)
            foreach (var e in ev.Events)
                foreach (var c in e.Commands)
                    if (Eq(c.Screen)) res.Add(new("project event", e.Name));
        return res;
    }

    static void Walk(JsonNode? n, Action<string, string?> visit)
    {
        switch (n)
        {
            case JsonObject o:
                foreach (var kv in o)
                {
                    if (kv.Value is JsonValue v && v.TryGetValue<string>(out var str)) visit(kv.Key, str);
                    else Walk(kv.Value, visit);
                }
                break;
            case JsonArray a:
                foreach (var x in a) Walk(x, visit);
                break;
        }
    }

    /// <summary>Delete a screen or popup. The last base screen cannot be deleted. Its PLC screen select rows and nav bar
    /// button go too; HomeScreen moves to the lowest-numbered remaining screen. Returns the references that were found
    /// (object and event references are left for the author to fix; Validate lists them).</summary>
    public static List<ScreenRef> Delete(EditableProject p, string id)
    {
        var s = Find(p, id) ?? throw new ArgumentException("No screen " + id);
        if (!s.IsPopup && p.Screens.Count(x => !x.IsPopup) <= 1) throw new InvalidOperationException("A project needs at least one screen. Add another screen before deleting " + ScreenNumbering.Label(s.Def) + ".");
        var refs = References(p, id);
        p.Screens.Remove(s);
        p.Help.Remove(s.Def.Id);
        if (!s.IsPopup)
        {
            bool Eq(string? a) => a is not null && a.Equals(s.Def.Id, StringComparison.OrdinalIgnoreCase);
            p.Station.NavBar = p.Station.NavBar.Where(x => !Eq(x)).ToList();
            if (Eq(p.Station.HomeScreen))
                p.Station.HomeScreen = ScreenNumbering.Sorted(p.Screens.Where(x => !x.IsPopup), x => x.Def).First().Def.Id;
            if (p.Station.PlcScreenSelect is { } sel)
                foreach (var k in sel.Map.Where(kv => Eq(kv.Value)).Select(kv => kv.Key).ToList()) { sel.Map.Remove(k); sel.Names.Remove(k); }
        }
        p.Dirty = true;
        return refs;
    }
}

/// <summary>Undo / redo state for the screen operations: the screen list (order and objects by reference), each screen's
/// id, title, number and file name, the nav bar, HomeScreen, PLC screen select and help.</summary>
public sealed class ScreenSetSnapshot
{
    readonly EditableProject _p;
    readonly List<(EditableScreen S, string Id, string Title, int? Number, string File)> _screens;
    readonly List<string> _nav;
    readonly string _home;
    readonly string? _sel;
    readonly Dictionary<string, List<string>> _help;

    public ScreenSetSnapshot(EditableProject p)
    {
        _p = p;
        _screens = p.Screens.Select(s => (s, s.Def.Id, s.Def.Title, s.Def.Number, s.FileName)).ToList();
        _nav = [.. p.Station.NavBar];
        _home = p.Station.HomeScreen;
        _sel = p.Station.PlcScreenSelect is null ? null : JsonSerializer.Serialize(p.Station.PlcScreenSelect, StationProject.Json);
        _help = p.Help.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase);
    }

    public void Restore()
    {
        _p.Screens.Clear();
        foreach (var (s, id, title, number, file) in _screens)
        {
            s.Def.Id = id; s.Def.Title = title; s.Def.Number = number; s.FileName = file;
            _p.Screens.Add(s);
        }
        _p.Station.NavBar = [.. _nav];
        _p.Station.HomeScreen = _home;
        _p.Station.PlcScreenSelect = _sel is null ? null : JsonSerializer.Deserialize<PlcScreenSelectDef>(_sel, StationProject.Json);
        _p.Help = _help.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase);
        _p.Dirty = true;
    }
}
