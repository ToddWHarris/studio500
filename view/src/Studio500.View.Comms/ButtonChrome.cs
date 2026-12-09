// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.5: Studio 5000 View Designer button chrome (border, corner, 3D bevel), momentary hold time,
// and multi-state Indicator / State tag buttons.
using System.Globalization;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>Defaults and readers for button appearance and momentary hold time. Missing appearance fields use the
/// Studio 5000 View Designer industrial defaults so existing projects look sharper without a rewrite. A missing
/// holdMs on an existing button is 0 (release writes 0 immediately).</summary>
public static class ButtonChrome
{
    public const int DefaultBorder = 2, MinBorder = 0, MaxBorder = 12;
    public const int DefaultRadius = 6, MinRadius = 0, MaxRadius = 32;
    public const bool DefaultBevel = true;
    public static readonly int[] HoldChoices = [0, 50, 100, 250, 500];
    /// <summary>Hold time applied when the Toolbox places a new momentary button.</summary>
    public const int NewMomentaryHoldMs = 250;

    public static int BorderThickness(JsonObject o) => Clamp(ReadInt(o, "borderThickness", DefaultBorder), MinBorder, MaxBorder);
    public static int CornerRadius(JsonObject o) => Clamp(ReadInt(o, "cornerRadius", DefaultRadius), MinRadius, MaxRadius);

    public static bool Bevel3d(JsonObject o)
    {
        if (Bool(o, "bevel3d", out var b)) return b;
        if (o["style3d"] is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b2)) return b2;
            if (v.TryGetValue<string>(out var t))
                return !t.Equals("flat", StringComparison.OrdinalIgnoreCase) && !t.Equals("false", StringComparison.OrdinalIgnoreCase);
        }
        return DefaultBevel;
    }

    /// <summary>0, 50, 100, 250 or 500 ms. A missing field is 0 so existing projects keep immediate release.</summary>
    public static int HoldMs(JsonObject o)
    {
        if (o["holdMs"] is not JsonValue v) return 0;
        int n = 0;
        if (v.TryGetValue<int>(out var i)) n = i;
        else if (v.TryGetValue<double>(out var d)) n = (int)Math.Round(d);
        else return 0;
        return SnapHold(n);
    }

    public static int SnapHold(int ms)
    {
        ms = Math.Clamp(ms, 0, 500);
        return HoldChoices.OrderBy(c => Math.Abs(c - ms)).First();
    }

    static int ReadInt(JsonObject o, string key, int fallback)
    {
        if (o[key] is not JsonValue v) return fallback;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var d)) return (int)Math.Round(d);
        return fallback;
    }

    static bool Bool(JsonObject o, string key, out bool value)
    {
        value = false;
        return o[key] is JsonValue v && v.TryGetValue<bool>(out value);
    }

    static int Clamp(int n, int lo, int hi) => Math.Min(hi, Math.Max(lo, n));
}

/// <summary>One visual state of a multi-state pushbutton or indicator button (Studio 5000 View Designer).</summary>
public readonly record struct ButtonStateRow(int Value, string? Text, string? Bg, string? Fg, bool Blink);

/// <summary>Indicator / State tag multi-state buttons. A button with no buttonStates array stays a plain button
/// (stateCount 1). The tag may be a PLC bit (0/1) or an integer word (N7:...).</summary>
public static class ButtonStates
{
    public const int MinCount = 1, MaxCount = 8;
    public const string Key = "buttonStates";

    public static string? IndicatorTag(JsonObject o)
    {
        var t = (string?)o["indicatorTag"] ?? (string?)o["stateBinding"];
        return string.IsNullOrWhiteSpace(t) ? null : t.Trim();
    }

    public static int StateCount(JsonObject o)
    {
        var rows = Read(o);
        if (rows.Count > 0) return Math.Clamp(rows.Count, MinCount, MaxCount);
        if (o["stateCount"] is JsonValue v && v.TryGetValue<int>(out var n)) return Math.Clamp(n, MinCount, MaxCount);
        return 1;
    }

    public static IReadOnlyList<ButtonStateRow> Read(JsonObject o)
    {
        if (o[Key] is not JsonArray arr) return [];
        var list = new List<ButtonStateRow>();
        int i = 0;
        foreach (var n in arr.OfType<JsonObject>())
        {
            int val = i;
            if (n["value"] is JsonValue v)
            {
                if (v.TryGetValue<int>(out var vi)) val = vi;
                else if (v.TryGetValue<double>(out var vd)) val = (int)Math.Round(vd);
                else if (v.TryGetValue<string>(out var vs) && int.TryParse(vs, NumberStyles.Integer, CultureInfo.InvariantCulture, out var vp)) val = vp;
            }
            bool blink = n["blink"] is JsonValue b && b.TryGetValue<bool>(out var bv) && bv;
            list.Add(new ButtonStateRow(val, (string?)n["text"], (string?)n["bg"] ?? (string?)n["fillColor"], (string?)n["fg"] ?? (string?)n["fontColor"], blink));
            i++;
            if (list.Count >= MaxCount) break;
        }
        return list;
    }

    public static void Write(JsonObject o, IReadOnlyList<ButtonStateRow> rows)
    {
        if (rows.Count == 0) { o.Remove(Key); o.Remove("stateCount"); return; }
        var arr = new JsonArray();
        foreach (var r in rows)
        {
            var jo = new JsonObject { ["value"] = r.Value };
            if (!string.IsNullOrWhiteSpace(r.Text)) jo["text"] = r.Text;
            if (!string.IsNullOrWhiteSpace(r.Bg)) jo["bg"] = r.Bg;
            if (!string.IsNullOrWhiteSpace(r.Fg)) jo["fg"] = r.Fg;
            if (r.Blink) jo["blink"] = true;
            arr.Add(jo);
        }
        o[Key] = arr;
        o["stateCount"] = rows.Count;
    }

    public static List<ButtonStateRow> EnsureCount(IReadOnlyList<ButtonStateRow> current, int count)
    {
        count = Math.Clamp(count, MinCount, MaxCount);
        var list = current.ToList();
        while (list.Count < count) { int i = list.Count; list.Add(new ButtonStateRow(i, null, null, null, false)); }
        if (list.Count > count) list.RemoveRange(count, list.Count - count);
        return list;
    }

    /// <summary>Index of the row whose value matches the tag (bit or integer). Falls back to 0.</summary>
    public static int ResolveIndex(IReadOnlyList<ButtonStateRow> rows, object? value)
    {
        if (rows.Count == 0) return 0;
        int n = ToInt(value);
        for (int i = 0; i < rows.Count; i++) if (rows[i].Value == n) return i;
        return 0;
    }

    public static int ToInt(object? value) => value switch
    {
        null => 0,
        bool b => b ? 1 : 0,
        byte b => b,
        sbyte b => b,
        short s => s,
        ushort s => s,
        int i => i,
        uint i => unchecked((int)i),
        long l => (int)l,
        ulong l => unchecked((int)l),
        float f => (int)Math.Round(f),
        double d => (int)Math.Round(d),
        string s when int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        string s when bool.TryParse(s, out var b) => b ? 1 : 0,
        _ => 0
    };

    /// <summary>True when this state's blink toggle is on and the shared blink phase is lit.</summary>
    public static bool BlinkPhase(ButtonStateRow row, bool phase) => row.Blink && phase;
}
