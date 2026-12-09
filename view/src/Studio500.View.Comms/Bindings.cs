using System.Text;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>Kind shown on the chip next to a property (docs/view-designer-parity.md 3.2).</summary>
public enum BindingKind { None, Plc, Tag, Sys, Prop, Expression, Invalid }

public enum PropType { Bool, Number, String, Color }

/// <summary>A property that can be bound. LegacyKey: the 0.3.x JSON key that already holds this property's reference
/// (tag, visibleTag, enableTag, indicatorTag); it stays the storage for that property so old files are not rewritten.
/// LiteralKey: the JSON key with the static value used when there is no binding. Other bindings live under "bindings".</summary>
public sealed record BindableProp(string Name, PropType Type, string? LegacyKey, string? LiteralKey, string Help);

/// <summary>Parsed binding text: one reference, an expression, or invalid.</summary>
public sealed class BindingInfo
{
    public required string Text { get; init; }
    public BindingKind Kind { get; init; }
    public ExprNode? Node { get; init; }
    public RefToken? Single { get; init; }
    public string? Error { get; init; }
    /// <summary>True when the text was a bare 0.3.x address (b3:0/2) rather than ::PLC.B3:0/2.</summary>
    public bool Bare { get; init; }
    public IEnumerable<RefToken> Refs => Node is null ? [] : Expr.Refs(Node);
    public bool IsWritableTarget => Kind is BindingKind.Plc or BindingKind.Tag or BindingKind.Sys or BindingKind.Prop && Single?.Extended is null;
}

public static class Binding
{
    public const string DefaultPlcRef = "PLC";

    /// <summary>Classify binding text. A bare address (as in every 0.3.x file) is a direct PLC reference.</summary>
    public static BindingInfo Analyze(string? text, string plcRef = DefaultPlcRef)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return new BindingInfo { Text = "", Kind = BindingKind.None };
        if (!t.StartsWith("::", StringComparison.Ordinal) && LooksLikeAddress(t))
        {
            try
            {
                var a = SlcAddress.Parse(t).Canonical;
                var tok = new RefToken(RefKind.Plc, a, plcRef, a, null);
                return new BindingInfo { Text = t, Kind = BindingKind.Plc, Node = new RefNode(tok), Single = tok, Bare = true };
            }
            catch (Exception e) { return new BindingInfo { Text = t, Kind = BindingKind.Invalid, Error = e.Message }; }
        }
        // 0.3.12.5 U5b: ::PLC.C5:3.AC must report the SLC subfield error, not Expr's "unexpected character ':'".
        if (t.StartsWith("::", StringComparison.Ordinal) && PlcAddressOf(t) is string plcAddr && LooksLikeAddress(plcAddr))
        {
            try { _ = SlcAddress.Parse(plcAddr); }
            catch (Exception e) { return new BindingInfo { Text = t, Kind = BindingKind.Invalid, Error = e.Message }; }
        }
        if (!Expr.TryParse(t, out var node, out var err))
            return new BindingInfo { Text = t, Kind = BindingKind.Invalid, Error = err };
        if (node is RefNode r)
        {
            var k = r.Ref.Kind switch { RefKind.Plc => BindingKind.Plc, RefKind.Tag => BindingKind.Tag, RefKind.Sys => BindingKind.Sys, _ => BindingKind.Prop };
            return new BindingInfo { Text = t, Kind = k, Node = node, Single = r.Ref };
        }
        return new BindingInfo { Text = t, Kind = BindingKind.Expression, Node = node };
    }

    /// <summary>True for text that is a plain address with no operators (b3:0/2, N7:11, T4:38.PRE, I:0.0/1).</summary>
    public static bool LooksLikeAddress(string t) =>
        System.Text.RegularExpressions.Regex.IsMatch(t, @"^[A-Za-z]{1,2}\d*:\d+(\.\d+)?(\.[A-Za-z]+)?(/\w+)?$");

    /// <summary>The address part of ::PLC.C5:3.AC or ::Other.N7:11 (no .@ extended field).</summary>
    static string? PlcAddressOf(string t)
    {
        if (t.Length < 5 || t[0] != ':' || t[1] != ':') return null;
        int dot = t.IndexOf('.', 2);
        if (dot < 3 || dot == t.Length - 1) return null;
        var addr = t[(dot + 1)..];
        int ext = addr.IndexOf(".@", StringComparison.Ordinal);
        if (ext >= 0) addr = addr[..ext];
        return addr;
    }

    /// <summary>What the Designer stores when the author types or picks: a bare address becomes::PLC.ADDR .</summary>
    public static string Normalize(string? typed, string plcRef = DefaultPlcRef)
    {
        var t = (typed ?? "").Trim();
        if (t.Length == 0) return "";
        if (!t.StartsWith("::", StringComparison.Ordinal) && LooksLikeAddress(t))
        {
            try { return "::" + plcRef + "." + SlcAddress.Parse(t).Canonical; } catch { return t; }
        }
        return t;
    }

    public static string Chip(BindingKind k) => k switch
    {
        BindingKind.Plc => "PLC", BindingKind.Tag => "TAG", BindingKind.Sys => "SYS", BindingKind.Prop => "PROP",
        BindingKind.Expression => "fx", BindingKind.Invalid => "ERR", _ => "",
    };

    /// <summary>Every :: reference in a binding text with its position (string literals skipped). Used by Convert and Rename.</summary>
    public static List<(int Start, int Length, RefToken Ref)> FindRefs(string text)
    {
        var list = new List<(int, int, RefToken)>();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"') { int j = text.IndexOf('"', i + 1); i = j < 0 ? text.Length : j + 1; continue; }
            if (c == ':' && i + 1 < text.Length && text[i + 1] == ':')
            {
                try { var (r, end) = Expr.ReadRef(text, i); list.Add((i, end - i, r)); i = end; continue; }
                catch (ExprSyntaxException) { i += 2; continue; }
            }
            i++;
        }
        return list;
    }

    /// <summary>Replace references in a binding text. map returns the new reference text, or null to keep it.</summary>
    public static string ReplaceRefs(string text, Func<RefToken, string?> map)
    {
        var refs = FindRefs(text);
        if (refs.Count == 0) return text;
        var sb = new StringBuilder();
        int at = 0;
        foreach (var (start, len, r) in refs)
        {
            var rep = map(r);
            if (rep is null) continue;
            sb.Append(text, at, start - at).Append(rep);
            at = start + len;
        }
        sb.Append(text, at, text.Length - at);
        return sb.ToString();
    }
}

/// <summary>Which properties each element type offers for binding (VD common properties plus the element's own).</summary>
public static class BindableProperties
{
    // Not bindable (VDH: Properties that do not support binding), where Studio 500 View has the property: Border, TextAlignment.
    public static readonly string[] NotBindable = ["Border", "TextAlignment"];

    static readonly BindableProp Visible = new("Visible", PropType.Bool, "visibleTag", null, "Shown at 1 or nonzero, hidden at 0. No data keeps it shown.");
    static readonly BindableProp Opacity = new("Opacity", PropType.Number, null, "opacity", "Percent, 0 (clear) to 100 (solid). Studio 500 View unit choice.");
    static readonly BindableProp Angle = new("Angle", PropType.Number, null, "angle", "Rotation in degrees, about the center.");
    static readonly BindableProp X = new("X", PropType.Number, null, "x", "Left, in screen pixels.");
    static readonly BindableProp Y = new("Y", PropType.Number, null, "y", "Top, in screen pixels.");
    static readonly BindableProp Width = new("Width", PropType.Number, null, "w", "Width in pixels.");
    static readonly BindableProp Height = new("Height", PropType.Number, null, "h", "Height in pixels.");
    static readonly BindableProp EnabledGeneric = new("Enabled", PropType.Bool, null, null, "0 = cannot be touched.");
    static readonly BindableProp EnabledButton = new("Enabled", PropType.Bool, "enableTag", null, "0 = cannot be pressed. ANDed with role, comms and PLC conditions.");

    public static IReadOnlyList<BindableProp> For(string? type)
    {
        var l = new List<BindableProp> { Visible, type == "button" ? EnabledButton : EnabledGeneric, Opacity, Angle, X, Y, Width, Height };
        switch (type)
        {
            case "text":
                l.Add(new("Text", PropType.String, null, "text", "Text shown. Bind to a tag or an expression for live text."));
                l.Add(new("FontColor", PropType.Color, null, "fontColor", "Text color, #RRGGBB."));
                break;
            case "panel":
                l.Add(new("Title", PropType.String, null, "title", "Panel title."));
                l.Add(new("FillColor", PropType.Color, null, "fillColor", "Panel fill, #RRGGBB."));
                break;
            case "indicator":
                l.Add(new("Value", PropType.Bool, "tag", null, "Lamp state: 1 ON, 0 OFF."));
                l.Add(new("Label", PropType.String, null, "label", "Caption. Default: the tag name."));
                break;
            case "numeric":
                l.Add(new("Value", PropType.Number, "tag", null, "Number shown."));
                l.Add(new("Label", PropType.String, null, "label", "Caption. Default: the tag name."));
                l.Add(new("FontColor", PropType.Color, null, "fontColor", "Value color, #RRGGBB."));
                break;
            case NumericInputs.Type:
                l.Add(new("Value", PropType.Number, "tag", null, "Value shown, and written from the keypad (a writable PLC word, a T/C .PRE, or an HMI tag)."));
                l.Add(new("Label", PropType.String, null, "label", "Caption. Default: the tag name."));
                l.Add(new("FontColor", PropType.Color, null, "fontColor", "Value color, #RRGGBB."));
                break;
            case "state":
                l.Add(new("Value", PropType.Number, "tag", null, "State code shown."));
                l.Add(new("Label", PropType.String, null, "label", "Caption. Default: the tag name."));
                break;
            case "button":
                l.Add(new("Text", PropType.String, null, "text", "Button text."));
                l.Add(new("Active", PropType.Bool, "indicatorTag", null, "1 = shows ACTIVE (live bar)."));
                l.Add(new("FillColor", PropType.Color, null, "fillColor", "Button fill when enabled, #RRGGBB."));
                l.Add(new("FontColor", PropType.Color, null, "fontColor", "Text color when enabled, #RRGGBB."));
                break;
            case VdObjects.SliderType:
                l.Add(new("Value", PropType.Number, "tag", null, "Value shown by the thumb, and written when the thumb is released."));
                break;
            case VdObjects.TextInputType:
                l.Add(new("Text", PropType.String, "tag", null, "Text shown, and written from the keyboard (a STRING HMI tag)."));
                break;
            case "image":
                l.Add(new("ImageName", PropType.String, null, "imageName", "Project image (images/...). Bind to an expression to switch pictures."));
                l.Add(new(StateTables.ValueProp, PropType.Number, null, null, "State Table value: a bit, word, tag or expression. The State Table row with this value picks the picture."));
                break;
        }
        return l;
    }

    public static BindableProp? Find(string? type, string name) =>
        For(type).FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Read and write an object's bindings, and walk every reference it holds.</summary>
public static class ObjectBindings
{
    public const string Key = "bindings";

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    /// <summary>Slot name (as in Slots) where a property's binding lives: its 0.3.x key or bindings.Name.</summary>
    public static string SlotName(BindableProp p) => p.LegacyKey ?? Key + "." + p.Name;

    /// <summary>Text to store for a property. A bare address typed into a 0.3.x key stays bare (old files and old
    /// runtimes). If the author typed the ::PLC. form, that prefix is kept so Validate can treat an unresolved read as a
    /// warning (parity 3.6) without changing the 0.3.x bare-address error rule. Everywhere else a bare address is written
    /// as ::PLC.ADDR.</summary>
    public static string StoredText(BindableProp p, string text, string plcRef = Binding.DefaultPlcRef)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return t;
        var b = Binding.Analyze(t, plcRef);
        if (p.LegacyKey is not null && b.Kind == BindingKind.Plc && b.Single is { Extended: null } r && r.RefName.Equals(plcRef, StringComparison.OrdinalIgnoreCase))
            return t.StartsWith("::", StringComparison.Ordinal) ? Binding.Normalize(t, plcRef) : r.Path;
        return Binding.Normalize(t, plcRef);
    }

    /// <summary>True when both texts name the same single PLC address, ignoring bare vs ::PLC. form.</summary>
    public static bool SamePlcAddress(string a, string b, string plcRef = Binding.DefaultPlcRef)
    {
        var x = Binding.Analyze(a, plcRef);
        var y = Binding.Analyze(b, plcRef);
        return x.Kind == BindingKind.Plc && y.Kind == BindingKind.Plc
            && x.Single is { Extended: null } rx && y.Single is { Extended: null } ry
            && rx.RefName.Equals(ry.RefName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(rx.Path, ry.Path, StringComparison.OrdinalIgnoreCase);
    }

    public static string? Get(JsonObject o, BindableProp p) =>
        p.LegacyKey is not null ? Str(o[p.LegacyKey]) : Str((o[Key] as JsonObject)?[p.Name]);

    public static string? Get(JsonObject o, string prop)
    {
        var p = BindableProperties.Find(Str(o["type"]), prop);
        return p is null ? Str((o[Key] as JsonObject)?[prop]) : Get(o, p);
    }

    /// <summary>Set or remove (null/empty) a binding. Keys keep their position so Convert and Use direct address round-trip
    /// to the identical file.</summary>
    public static void Set(JsonObject o, BindableProp p, string? text)
    {
        var t = (text ?? "").Trim();
        if (p.LegacyKey is not null)
        {
            if (t.Length == 0) o.Remove(p.LegacyKey);
            else o[p.LegacyKey] = t;
            return;
        }
        var b = o[Key] as JsonObject;
        if (t.Length == 0)
        {
            if (b is null) return;
            b.Remove(p.Name);
            if (b.Count == 0) o.Remove(Key);
            return;
        }
        if (b is null) { b = new JsonObject(); o[Key] = b; }
        b[p.Name] = t;
    }

    /// <summary>All bindings on the object, VD property names, in the element's property order, then any unknown extras.</summary>
    public static List<(BindableProp Prop, string Text)> List(JsonObject o)
    {
        var type = Str(o["type"]);
        var res = new List<(BindableProp, string)>();
        foreach (var p in BindableProperties.For(type))
            if (Get(o, p) is string s) res.Add((p, s));
        if (o[Key] is JsonObject b)
            foreach (var kv in b)
                if (BindableProperties.Find(type, kv.Key) is null && Str(kv.Value) is string s)
                    res.Add((new BindableProp(kv.Key, PropType.String, null, null, "not a bindable property of " + type), s));
        return res;
    }

    /// <summary>A place in an object that holds binding text. Write = an event write target.</summary>
    public sealed record Slot(string Where, bool Write, Func<string?> Read, Action<string> Write_);

    /// <summary>Every place in the object that holds a reference: legacy keys, bindings, states[].tag, enableWhen, points[].tag,
    /// stateTag (kept, unused), and event write targets (events.*[].tag, including confirm "then" lists).</summary>
    public static List<Slot> Slots(JsonObject o)
    {
        var res = new List<Slot>();
        foreach (var k in new[] { "tag", "enableTag", "visibleTag", "stateTag", "indicatorTag", "stateBinding", "textFromTag" })
        {
            var key = k;
            if (Str(o[key]) is not null) res.Add(new Slot(key, key == "tag" && (NumericInputs.Is(o) || VdObjects.WritesOwnTag(o)), () => Str(o[key]), v => o[key] = v));
        }
        if (o[Key] is JsonObject b)
            foreach (var kv in b.ToList())
            {
                var name = kv.Key;
                if (Str(kv.Value) is not null) res.Add(new Slot("bindings." + name, false, () => Str(b[name]), v => b[name] = v));
            }
        if (o["states"] is JsonArray sts)
            for (int i = 0; i < sts.Count; i++)
                if (sts[i] is JsonObject st && Str(st["tag"]) is not null) { var s = st; res.Add(new Slot($"states[{i}].tag", false, () => Str(s["tag"]), v => s["tag"] = v)); }
        if (o["enableWhen"] is JsonArray ew)
            for (int g = 0; g < ew.Count; g++)
                if (ew[g] is JsonArray grp)
                    for (int i = 0; i < grp.Count; i++)
                        if (Str(grp[i]) is not null) { var gg = grp; int ii = i; res.Add(new Slot($"enableWhen[{g}][{i}]", false, () => Str(gg[ii]), v => gg[ii] = v)); }
        if (o["points"] is JsonArray pts)
            for (int i = 0; i < pts.Count; i++)
                if (pts[i] is JsonObject pt && Str(pt["tag"]) is not null) { var pp = pt; res.Add(new Slot($"points[{i}].tag", false, () => Str(pp["tag"]), v => pp["tag"] = v)); }
        if (o["events"] is JsonObject ev)
            foreach (var kv in ev)
                if (kv.Value is JsonArray acts) AddActs(res, "events." + kv.Key, acts);
        // 0.4.6 View Designer style Animations (Color Table / State Table Value) and Events command tags.
        if (o[VdObjects.AnimKey] is JsonArray an)
            for (int i = 0; i < an.Count; i++)
                if (an[i] is JsonObject a && Str(a["value"]) is not null) { var aa = a; res.Add(new Slot($"{VdObjects.AnimKey}[{i}].value", false, () => Str(aa["value"]), v => aa["value"] = v)); }
        if (o[VdObjects.EventsKey] is JsonArray ve)
            for (int i = 0; i < ve.Count; i++)
                if (ve[i] is JsonObject e && e["commands"] is JsonArray cmds) AddActs(res, $"{VdObjects.EventsKey}[{i}].commands", cmds);
        return res;
    }

    static void AddActs(List<Slot> res, string where, JsonArray acts)
    {
        for (int i = 0; i < acts.Count; i++)
        {
            if (acts[i] is not JsonObject a) continue;
            foreach (var key in new[] { "tag", "writeTag", "setTag" })
                if (Str(a[key]) is not null) { var aa = a; var kk = key; res.Add(new Slot($"{where}[{i}].{kk}", true, () => Str(aa[kk]), v => aa[kk] = v)); }
            if (a["then"] is JsonArray then) AddActs(res, $"{where}[{i}].then", then);
        }
    }

    /// <summary>Rewrite every reference in the object. Returns the number of slots changed.</summary>
    public static int Rewrite(JsonObject o, Func<string, string> map)
    {
        int n = 0;
        foreach (var s in Slots(o))
        {
            var cur = s.Read();
            if (cur is null) continue;
            var next = map(cur);
            if (next != cur) { s.Write_(next); n++; }
        }
        return n;
    }
}
