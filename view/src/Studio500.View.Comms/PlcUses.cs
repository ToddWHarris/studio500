using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>#19 (0.3.10): which PLC addresses an object reads, and where an address is used in the project (for the
/// "TAGS NOT IN PLC" list). Same sources as the run-time poll list: the object's address fields, every binding slot
/// (direct, through a tag, or inside an expression), the I/O monitor words; plus alarms, project events and the screen
/// select word.</summary>
public static class PlcUses
{
    static string Canon(StationProject p, string a)
    {
        try { return SlcAddress.Parse(a, p.Io).Canonical; } catch { return a; }
    }

    /// <summary>Canonical PLC addresses one screen object reads.</summary>
    public static HashSet<string> ObjectAddresses(StationProject p, BindingContext ctx, JsonObject o)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in ScreenTags.Referenced(o).Where(Binding.LooksLikeAddress)) set.Add(Canon(p, a));
        foreach (var slot in ObjectBindings.Slots(o))
            if (slot.Where != "textFromTag" && slot.Read() is string t)
            {
                IEnumerable<string> addrs;
                try { addrs = ctx.PlcAddresses(t).ToList(); } catch { continue; }
                foreach (var a in addrs) set.Add(Canon(p, a));
            }
        if ((string?)o["type"] == "ioMonitor" && o["modules"] is JsonArray mods)
            foreach (var m in mods) if ((string?)m?["word"] is string w) set.Add(Canon(p, w));
        return set;
    }

    /// <summary>Where a canonical address is used: "screen TITLE (id), object ID", "alarm ID", "project event NAME",
    /// "screen select word".</summary>
    public static List<string> Where(StationProject p, BindingContext ctx, string address)
    {
        var c = Canon(p, address);
        var res = new List<string>();
        foreach (var s in p.Screens.Values.OrderBy(s => s.Id, StringComparer.OrdinalIgnoreCase))
            foreach (var o in s.Objects)
                if (ObjectAddresses(p, ctx, o).Contains(c)) res.Add($"{(s.Kind == "popup" ? "popup" : "screen")} {s.Title} ({s.Id}), object {(string?)o["id"]}");
        foreach (var al in p.Alarms)
        {
            IEnumerable<string> addrs;
            try { addrs = (Binding.LooksLikeAddress(al.Trigger) ? [al.Trigger] : ctx.PlcAddresses(al.Trigger)).ToList(); } catch { continue; }
            if (addrs.Any(a => Canon(p, a).Equals(c, StringComparison.OrdinalIgnoreCase))) res.Add($"alarm {al.Id}");
        }
        if (p.Events is { } ev)
            foreach (var e in ev.Events)
            {
                IEnumerable<string> addrs;
                try { addrs = ctx.PlcAddresses(e.ExecuteWhen).ToList(); } catch { continue; }
                if (addrs.Any(a => Canon(p, a).Equals(c, StringComparison.OrdinalIgnoreCase))) res.Add($"project event {e.Name}");
            }
        if (p.Station.PlcScreenSelect is { } ps && Canon(p, ps.Word).Equals(c, StringComparison.OrdinalIgnoreCase)) res.Add("screen select word");
        return res;
    }

    /// <summary>Name and description for the list: the tags.json row (from the .s5l link), else the Tag Database tag on it.</summary>
    public static (string Name, string Description) Describe(StationProject p, string address)
    {
        var c = Canon(p, address);
        if (p.Tags.TryGetValue(c, out var t)) return (t.Symbol ?? t.Name, t.Description ?? (t.Symbol is null ? "" : t.Name));
        if (p.TagDb?.Tags.FirstOrDefault(x => x.PlcAddress is string pa && Canon(p, pa).Equals(c, StringComparison.OrdinalIgnoreCase)) is { } d)
            return (d.Name, d.Description ?? "");
        return ("", "");
    }
}
