using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>
/// EBPro Set Bit / Toggle Switch "Set style" on a button's press event.
/// Momentary holds the bit ON only while pressed (set 1, release 0).
/// Toggle alternates the bit state each time pressed (EBPro Programming Manual 13.3 / 13.6).
/// Editing the Press tag must not change the style, and must not flatten a confirm-popup wrapper.
/// </summary>
public static class PressEvents
{
    public enum Style { Momentary, Toggle, Pulse, Other }

    public const string MomentaryLabel = "Momentary (holds the bit ON only while pressed)";
    public const string ToggleLabel = "Toggle (alternates the bit state each time pressed)";

    public static Style Detect(JsonObject obj)
    {
        if (StyleName(obj) is string named)
        {
            if (named.Equals("toggle", StringComparison.OrdinalIgnoreCase)) return Style.Toggle;
            if (named.Equals("momentary", StringComparison.OrdinalIgnoreCase)) return Style.Momentary;
            if (named.Equals("pulse", StringComparison.OrdinalIgnoreCase)) return Style.Pulse;
        }
        var write = FindWriteAction(obj);
        if (write is null) return Style.Momentary;
        return ActionStyle(write);
    }

    public static string Tag(JsonObject obj) => (string?)FindWriteAction(obj)?["tag"] ?? "";

    /// <summary>Change only the write tag. Preserves toggle vs momentary and any openPopup / then wrapper.</summary>
    public static void SetTag(JsonObject obj, string tag)
    {
        tag = (tag ?? "").Trim();
        var style = Detect(obj);
        if (FindWriteAction(obj) is JsonObject write)
        {
            if (tag.Length == 0) write.Remove("tag");
            else write["tag"] = tag;
            SyncIndicator(obj, tag, style);
            return;
        }
        ApplyStyle(obj, style, tag);
    }

    /// <summary>Change Set style. If a confirm wrapper already exists, only the inner write action is updated.</summary>
    public static void SetStyle(JsonObject obj, Style style, string? tag = null)
    {
        if (style is Style.Other or Style.Pulse)
            return;
        var current = tag ?? Tag(obj);
        obj["pressStyle"] = style == Style.Toggle ? "toggle" : "momentary";
        if (FindWriteAction(obj) is JsonObject write)
        {
            write["action"] = style == Style.Toggle ? "toggle" : "set";
            if (style == Style.Momentary)
            {
                if (write["value"] is null) write["value"] = 1;
                EnsureRelease(obj, current);
            }
            else
            {
                write.Remove("value");
                RemoveRelease(obj);
            }
            if (!string.IsNullOrWhiteSpace(current)) write["tag"] = current;
            SyncIndicator(obj, current, style);
            return;
        }
        ApplyStyle(obj, style, current);
    }

    public static Style ActionStyle(JsonObject write)
    {
        var a = (string?)write["action"];
        if (a == "toggle") return Style.Toggle;
        if (a == "pulse") return Style.Pulse;
        if (a == "set") return Style.Momentary;
        return Style.Other;
    }

    public static JsonObject? FindWriteAction(JsonObject obj)
    {
        if (obj["events"] is not JsonObject ev) return null;
        if (ev["press"] is JsonArray press)
        {
            var found = FindWriteIn(press);
            if (found is not null) return found;
        }
        if (ev["click"] is JsonArray click) return FindWriteIn(click);
        return null;
    }

    static JsonObject? FindWriteIn(JsonArray arr)
    {
        foreach (var a in arr.OfType<JsonObject>())
        {
            if ((string?)a["action"] is "set" or "toggle" or "pulse") return a;
            if (a["then"] is JsonArray then)
            {
                var inner = FindWriteIn(then);
                if (inner is not null) return inner;
            }
        }
        return null;
    }

    static void ApplyStyle(JsonObject obj, Style style, string tag)
    {
        var ev = obj["events"] as JsonObject ?? new JsonObject();
        obj["pressStyle"] = style == Style.Toggle ? "toggle" : "momentary";
        if (string.IsNullOrWhiteSpace(tag) && FindWriteAction(obj) is null)
        {
            // New Toggle Switch / Button with no tag yet: remember the style only.
            if (ev.Count == 0) obj.Remove("events"); else obj["events"] = ev;
            return;
        }
        ev["press"] = new JsonArray
        {
            style == Style.Toggle
                ? new JsonObject { ["action"] = "toggle", ["tag"] = tag }
                : new JsonObject { ["action"] = "set", ["tag"] = tag, ["value"] = 1 }
        };
        if (style == Style.Momentary)
            ev["release"] = new JsonArray { new JsonObject { ["action"] = "set", ["tag"] = tag, ["value"] = 0 } };
        else
            ev.Remove("release");
        obj["events"] = ev;
        SyncIndicator(obj, tag, style);
    }

    static void EnsureRelease(JsonObject obj, string tag)
    {
        var ev = obj["events"] as JsonObject ?? new JsonObject();
        if (string.IsNullOrWhiteSpace(tag)) { obj["events"] = ev; return; }
        ev["release"] = new JsonArray { new JsonObject { ["action"] = "set", ["tag"] = tag, ["value"] = 0 } };
        obj["events"] = ev;
    }

    static void RemoveRelease(JsonObject obj)
    {
        if (obj["events"] is not JsonObject ev) return;
        ev.Remove("release");
    }

    static void SyncIndicator(JsonObject obj, string tag, Style style)
    {
        if (style != Style.Toggle || string.IsNullOrWhiteSpace(tag)) return;
        var current = (string?)obj["indicatorTag"] ?? "";
        if (current.Length == 0) obj["indicatorTag"] = tag;
    }

    static string? StyleName(JsonObject obj) => (string?)obj["pressStyle"];
}
