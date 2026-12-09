using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>Dropdown rows for Navigate to screen and Open popup (0.3.12.6).</summary>
public static class ScreenPickList
{
    public const string NoneLabel = "(none)";

    public static List<(string Id, string Label)> Screens(IEnumerable<ScreenDef> all, string? current)
    {
        var list = new List<(string, string)> { ("", NoneLabel) };
        foreach (var s in ScreenNumbering.Sorted(all.Where(s => s.Kind != "popup"), s => s))
            list.Add((s.Id, ScreenNumbering.Label(s)));
        AddMissing(list, current);
        return list;
    }

    public static List<(string Id, string Label)> Popups(IEnumerable<ScreenDef> all, string? current)
    {
        var list = new List<(string, string)> { ("", NoneLabel) };
        foreach (var s in all.Where(s => s.Kind == "popup").OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Id, StringComparer.OrdinalIgnoreCase))
        {
            var title = string.IsNullOrWhiteSpace(s.Title) ? s.Id : s.Title;
            list.Add((s.Id, title + " (" + s.Id + ")"));
        }
        AddMissing(list, current);
        return list;
    }

    static void AddMissing(List<(string Id, string Label)> list, string? current)
    {
        if (string.IsNullOrWhiteSpace(current)) return;
        if (list.Any(x => string.Equals(x.Id, current, StringComparison.OrdinalIgnoreCase))) return;
        list.Add((current, current + " (missing)"));
    }
}

/// <summary>Read or replace a click/press action (navigate or openPopup) on a widget.</summary>
public static class EventActions
{
    public static string? Get(JsonObject o, string evName, string action, string key)
    {
        if (o["events"] is not JsonObject ev) return null;
        if (ev[evName] is not JsonArray arr) return null;
        foreach (var a in arr.OfType<JsonObject>())
            if ((string?)a["action"] == action) return (string?)a[key];
        return null;
    }

    public static void Set(JsonObject o, string evName, string action, string key, string? value)
    {
        var ev = o["events"] as JsonObject ?? new JsonObject();
        if (string.IsNullOrWhiteSpace(value)) ev.Remove(evName);
        else ev[evName] = new JsonArray { new JsonObject { ["action"] = action, [key] = value } };
        if (ev.Count == 0) o.Remove("events"); else o["events"] = ev;
    }
}
