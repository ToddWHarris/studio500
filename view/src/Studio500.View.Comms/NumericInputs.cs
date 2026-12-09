using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>Numeric Input (View Designer name; 0.3.9, #7 / #18): shows a number and writes a new one from a touch keypad.
/// Properties: tag (read and write target), min / max (default 0 to 32767), confirm (default true: an old / new step before
/// the write), minRole (default 2, Maintenance), label, units. The write goes through Runtime.WriteAsync, so the tags.json
/// row (writable, Min role), the write guard (I, O, S, T/C .ACC and status bits; F only when checked; the project never-write list) and the .PRE value rule
/// all apply. Nothing here can loosen them.</summary>
public static class NumericInputs
{
    public const string Type = "numericInput";
    public const int DefaultMin = 0;
    public const int DefaultMax = PlcLinkOptions.PresetMax;
    /// <summary>Missing-field fallback for existing Numeric Inputs (Maintenance). New placements store minRole 0 explicitly (0.3.12.6).</summary>
    public const int DefaultMinRole = PlcLinkOptions.PresetMinRole;

    public static bool Is(JsonObject o) => o["type"] is JsonValue v && v.TryGetValue<string>(out var t) && t == Type;

    /// <summary>A number property whether it was parsed from a file (JsonElement) or set in code (int, long, double).</summary>
    public static double? Num(JsonObject o, string k)
    {
        if (o[k] is not JsonValue v || v.GetValueKind() != System.Text.Json.JsonValueKind.Number) return null;
        return double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
    }
    public static double Min(JsonObject o) => Num(o, "minValue") ?? Num(o, "min") ?? DefaultMin;
    public static double Max(JsonObject o) => Num(o, "maxValue") ?? Num(o, "max") ?? DefaultMax;
    public static int MinRole(JsonObject o) => (int)(Num(o, "minRole") ?? DefaultMinRole);
    /// <summary>Confirm before write. confirmWrite wins when present; otherwise confirm; a missing field means true (legacy 0.3.9).</summary>
    public static bool Confirm(JsonObject o)
    {
        if (o["confirmWrite"] is JsonValue w && w.TryGetValue<bool>(out var cw)) return cw;
        if (o["confirm"] is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
        return true;
    }

    /// <summary>Range check for a typed value. Null = in range.</summary>
    public static string? CheckRange(JsonObject o, double v)
    {
        if (double.IsNaN(v)) return "not a number";
        if (v < Min(o) || v > Max(o)) return $"out of range: {Fmt(Min(o))} to {Fmt(Max(o))}";
        return null;
    }

    public static string Fmt(double d) => d == Math.Truncate(d) ? ((long)d).ToString(System.Globalization.CultureInfo.InvariantCulture) : d.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Validate every Numeric Input: a target is needed, min <= max, and a T/C .PRE target keeps 0..32767.
    /// Write permission itself is checked with the other write targets (ScreenTags.WriteTargets and the write slots).</summary>
    public static void Validate(StationProject p, IEnumerable<ScreenDef> screens, List<string> errs, List<string> warnings)
    {
        var ctx = new BindingContext(p);
        foreach (var s in screens)
            foreach (var o in s.Objects.Where(Is))
            {
                var where = $"screen {s.Id} object {o["id"]}";
                var tag = o["tag"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts.Trim() : "";
                if (tag.Length == 0) { errs.Add($"{where}: Numeric Input has no Value tag to write"); continue; }
                if (Min(o) > Max(o)) errs.Add($"{where}: Numeric Input Min {Fmt(Min(o))} is above Max {Fmt(Max(o))}");
                string? plc = null;
                if (Binding.LooksLikeAddress(tag)) plc = tag;
                else { try { plc = ctx.ResolveWrite(tag).PlcAddress; } catch { } }
                if (plc is not null)
                {
                    try
                    {
                        var a = SlcAddress.Parse(plc, p.Io);
                        if (a.IsBit) errs.Add($"{where}: Numeric Input writes a word; {a.Canonical} is a bit");
                        if (PlcLinkOptions.IsPreset(a) && (Min(o) < 0 || Max(o) > PlcLinkOptions.PresetMax))
                            errs.Add($"{where}: a preset ({a.Canonical}) takes 0 to {PlcLinkOptions.PresetMax}; set Min and Max inside that range");
                        if (p.Tags.TryGetValue(a.Canonical, out var row) && row.Writable && row.MinRole > MinRole(o))
                            warnings.Add($"{where}: tags.json Min role for {a.Canonical} is {row.MinRole}, above the object's Min role {MinRole(o)}; the write is refused below {row.MinRole}");
                    }
                    catch (Exception e) { errs.Add($"{where}: {plc}: {e.Message}"); }
                }
            }
    }
}
