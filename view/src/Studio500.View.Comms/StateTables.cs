using System.Globalization;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>
/// 0.3.8 (#11): View Designer style State Table on an Image element. The state value is the object's
/// <c>bindings.StateValue</c> binding (so rename, Find references, use counts, Convert to tag, subscriptions and
/// binding Validate already cover it). The table itself lives on the object:
/// <code>"stateTable": { "rows": [ { "value": "0", "imageName": "images/..." }, ... ], "default": "images/...", "symbol": "motor_isa" }</code>
/// Rows are matched top to bottom; the first equal value wins; Default is used when nothing matches or when the value
/// has no data. Reads only: no write path is involved.
/// </summary>
public static class StateTables
{
    public const string Key = "stateTable";
    public const string ValueProp = "StateValue";

    public sealed record Row(string Value, string ImageName, string? Label, string? Tag = null);
    public sealed record Table(List<Row> Rows, string Default, string? Symbol, string? Mode = null, string? Source = null);
    public const string ModeInteger = "integer", ModeBits = "bits";

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static bool Has(JsonObject o) => o[Key] is JsonObject;

    public static Table? Read(JsonObject o)
    {
        if (o[Key] is not JsonObject t) return null;
        var rows = new List<Row>();
        if (t["rows"] is JsonArray arr)
            foreach (var r in arr.OfType<JsonObject>())
                rows.Add(new Row(ValueText(r["value"]), Str(r["imageName"]) ?? "", Str(r["label"]), Str(r["tag"])));
        return new Table(rows, Str(t["default"]) ?? "", Str(t["symbol"]), Str(t["mode"]), Str(t["source"]));
    }

    static string ValueText(JsonNode? n) => n switch
    {
        JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.String => v.GetValue<string>(),
        JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.True => "1",
        JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.False => "0",
        JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.Number => v.ToJsonString(),
        _ => "",
    };

    public static void Write(JsonObject o, Table t)
    {
        var rows = new JsonArray();
        foreach (var r in t.Rows)
        {
            var ro = new JsonObject { ["value"] = r.Value, ["imageName"] = r.ImageName };
            if (!string.IsNullOrWhiteSpace(r.Label)) ro["label"] = r.Label;
            if (!string.IsNullOrWhiteSpace(r.Tag)) ro["tag"] = r.Tag;
            rows.Add(ro);
        }
        var obj = new JsonObject { ["rows"] = rows, ["default"] = t.Default };
        if (!string.IsNullOrWhiteSpace(t.Symbol)) obj["symbol"] = t.Symbol;
        if (!string.IsNullOrWhiteSpace(t.Mode)) obj["mode"] = t.Mode;
        if (!string.IsNullOrWhiteSpace(t.Source)) obj["source"] = t.Source;
        o[Key] = obj;
    }

    public static void Remove(JsonObject o)
    {
        o.Remove(Key);
        if (o[ObjectBindings.Key] is JsonObject b) { b.Remove(ValueProp); if (b.Count == 0) o.Remove(ObjectBindings.Key); }
    }

    /// <summary>Build a table from a symbol's state files: row values 0, 1, 2... in state order, Default = the first state.</summary>
    public static Table FromSymbol(string symbolId, IReadOnlyList<(string State, string ImageName)> states) =>
        new(states.Select((s, i) => new Row(i.ToString(CultureInfo.InvariantCulture), s.ImageName, s.State)).ToList(),
            states.Count > 0 ? states[0].ImageName : "", symbolId);

    /// <summary>Row value comparison: numbers compare as numbers (a bit true = 1), anything else as text, ignoring case.</summary>
    public static bool Matches(string rowValue, object? v)
    {
        if (v is null) return false;
        double? num = v switch
        {
            bool b => b ? 1 : 0,
            short s => s,
            int i => i,
            long l => l,
            float f => f,
            double d => d,
            _ => null,
        };
        var rv = rowValue.Trim();
        if (num is double n && double.TryParse(rv, NumberStyles.Float, CultureInfo.InvariantCulture, out var r)) return Math.Abs(n - r) < 1e-9;
        if (v is string sv)
        {
            if (double.TryParse(sv.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                && double.TryParse(rv, NumberStyles.Float, CultureInfo.InvariantCulture, out var b2)) return Math.Abs(a - b2) < 1e-9;
            return string.Equals(sv.Trim(), rv, StringComparison.OrdinalIgnoreCase);
        }
        if (bool.TryParse(rv, out var rb) && v is bool vb) return rb == vb;
        return string.Equals(Convert.ToString(v, CultureInfo.InvariantCulture), rv, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The picture for a state value. Null value (no data) gives Default.</summary>
    public static string Pick(Table t, object? v)
    {
        if (v is not null)
            foreach (var r in t.Rows)
                if (Matches(r.Value, v)) return r.ImageName;
        return t.Default;
    }

    public static bool IsBits(Table t) => string.Equals(t.Mode, ModeBits, StringComparison.OrdinalIgnoreCase);
    public static bool IsInteger(Table t) => string.Equals(t.Mode, ModeInteger, StringComparison.OrdinalIgnoreCase);

    /// <summary>Per-state PLC bit mode: the first row whose tag is on wins; otherwise Default.</summary>
    public static string PickBits(Table t, Func<string, object?> read)
    {
        foreach (var r in t.Rows)
        {
            if (string.IsNullOrWhiteSpace(r.Tag)) continue;
            try
            {
                var v = read(r.Tag);
                if (v is bool b && b) return r.ImageName;
                if (v is not null && v is not bool && ButtonStates.ToInt(v) != 0) return r.ImageName;
            }
            catch { /* no data for this bit */ }
        }
        return t.Default;
    }

    /// <summary>Every image name the object holds: imageName, stateTable.default, stateTable.rows[i].imageName.</summary>
    public static IEnumerable<(string Where, Func<string?> Get, Action<string> Set)> ImageSlots(JsonObject o)
    {
        if ((string?)o["type"] != "image") yield break;
        yield return ("ImageName", () => Str(o["imageName"]), v => o["imageName"] = v);
        // 0.4.14 picture per state: a row of an Animations State Table (animations[].states[].set.imageName) may name an
        // image. A blank row keeps the Default picture, so only named rows are references (missing file = Validate error).
        if (o[VdObjects.AnimKey] is JsonArray anims)
            foreach (var an in anims.OfType<JsonObject>())
                if (an["states"] is JsonArray sts)
                    for (int i = 0; i < sts.Count; i++)
                        if (sts[i] is JsonObject st && st["set"] is JsonObject set && set["imageName"] is JsonValue)
                        {
                            var ss = set; var label = $"Animation {an["name"]} state {st["value"]} picture";
                            yield return (label, () => Str(ss["imageName"]), v => ss["imageName"] = v);
                        }
        if (o[Key] is not JsonObject t) yield break;
        yield return ("State Table default", () => Str(t["default"]), v => t["default"] = v);
        if (t["rows"] is JsonArray arr)
            for (int i = 0; i < arr.Count; i++)
                if (arr[i] is JsonObject r)
                {
                    var rr = r; var label = $"State Table row {i + 1}";
                    yield return (label, () => Str(rr["imageName"]), v => rr["imageName"] = v);
                }
    }

    /// <summary>Validate every State Table in the project. Image files themselves are checked by ImageLibrary (ImageSlots).</summary>
    public static void Validate(IEnumerable<ScreenDef> screens, List<string> errs, List<string> warns)
    {
        foreach (var s in screens)
            foreach (var o in s.Objects)
            {
                var t = Read(o);
                var where = $"screen {s.Id}: object {(string?)o["id"] ?? "?"}";
                if (t is null)
                {
                    if (ObjectBindings.Get(o, ValueProp) is not null && (string?)o["type"] == "image")
                        warns.Add($"{where}: State value is bound but there is no State Table (the value is not used)");
                    continue;
                }
                if ((string?)o["type"] != "image") { errs.Add($"{where}: a State Table is only supported on an Image element"); continue; }
                if (ObjectBindings.Get(o, ValueProp) is null) errs.Add($"{where}: State Table has no State value binding");
                if (ObjectBindings.Get(o, "ImageName") is not null) errs.Add($"{where}: has both a State Table and an ImageName binding; use one");
                if (t.Rows.Count == 0) errs.Add($"{where}: State Table has no rows");
                if (string.IsNullOrWhiteSpace(t.Default)) errs.Add($"{where}: State Table has no Default image");
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < t.Rows.Count; i++)
                {
                    var r = t.Rows[i];
                    if (string.IsNullOrWhiteSpace(r.Value)) errs.Add($"{where}: State Table row {i + 1} has no value");
                    else if (!seen.Add(Canon(r.Value))) errs.Add($"{where}: State Table row {i + 1} repeats value {r.Value} (the first row would always win)");
                }
            }
    }

    static string Canon(string v) => double.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
        ? d.ToString(CultureInfo.InvariantCulture) : v.Trim().ToLowerInvariant();
}
