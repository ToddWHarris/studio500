using System.Globalization;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>
/// 0.4.6 (scope, approved): Studio 500 View objects that resemble
/// Studio 5000 View Designer's CommonControls: Button, Numeric Display, Numeric Input, Slider Horizontal and Vertical,
/// Text Display, Text Input. One schema drives the Toolbox defaults, the Properties pane (groups and order as View Designer),
/// the renderer and the animation property lists. Source: screenshots of View Designer.
/// Storage: the object keeps "vd": "NumericDisplay" (etc.) next to its Studio 500 View type; existing keys are reused where Studio 500 View
/// already has the property (tag, text, fillColor, fontColor, opacity, angle, x, y, w, h, integerDigits, decimalPlaces,
/// leadingZeros, min, max), so Validate, subscriptions, the write policy and the Numeric Input keypad apply unchanged.
/// Objects without "vd" are untouched (existing projects render exactly as before).
/// </summary>
public static class VdObjects
{
    public const string Key = "vd";
    public const string SliderType = "slider", TextInputType = "textInput";
    /// <summary>Slider and Text Input write their own Value / Text binding (like a Numeric Input).</summary>
    public static bool WritesOwnTag(JsonObject o) => o["type"] is JsonValue v && v.TryGetValue<string>(out var t) && t is SliderType or TextInputType;

    /// <summary>Property editor kinds.</summary>
    public enum Kind { Binding, Text, Int, Bool, Color, Choice, Align, BorderStyle, Image }

    /// <summary>One row of the Properties pane. Name is View Designer's wording. Key is where the value is stored.</summary>
    public sealed record Prop(string Name, string Key, Kind Kind, JsonNode? Default, string[]? Choices = null, string? Help = null, string? SubGroup = null);
    public sealed record Group(string Name, IReadOnlyList<Prop> Props);
    public sealed record Def(string VdType, string ControlType, string ToolboxLabel, string IdPrefix, int W, int H, bool HasEvents, IReadOnlyList<Group> Groups, string? Note = null);

    // ---------------------------------------------------------------- shared rows (screenshot values)

    public const string FontArial = "Arial Unicode MS";
    public static readonly string[] Fonts = [FontArial, "Inter", "DejaVu Sans", "Liberation Sans"];
    public static readonly string[] Roundings = ["Nearest"];   // only Nearest is in the owner's screenshots
    public static readonly string[] KeypadPositions = ["Middle-center"];   // Studio 500 opens the keypad in the middle only
    public static readonly string[] WriteModes = ["Update on Release"];
    public static readonly string[] ThumbStyles = ["Square"];
    public static readonly string[] BorderStyles = ["None", "Solid"];
    public static readonly string[] HAligns = ["Left", "Center", "Right"];
    public static readonly string[] VAligns = ["Top", "Middle", "Bottom"];
    public static readonly string[] Access = ["Inherit"];

    static JsonNode? J(object? v) => v switch { null => null, JsonNode n => n, string s => JsonValue.Create(s), bool b => JsonValue.Create(b), int i => JsonValue.Create(i), double d => JsonValue.Create(d), _ => JsonValue.Create(v.ToString()) };
    static Prop P(string name, string key, Kind kind, object? dflt, string[]? choices = null, string? help = null, string? sub = null) => new(name, key, kind, J(dflt), choices, help, sub);

    static List<Prop> Appearance(int radius, string? fill, string fontColor, bool border, bool underline, bool predefinedDisabled, bool text = true)
    {
        var l = new List<Prop>
        {
            P("CornerRadius", "cornerRadius", Kind.Int, radius),
            P("FillColor", "fillColor", Kind.Color, fill, help: "Empty = no fill (View Designer's red-slash swatch)."),
            P("Opacity", "opacity", Kind.Int, 100, help: "0 (clear) to 100 (solid)."),
            P("Visible", "visible", Kind.Bool, true),
        };
        if (text) l.Add(P("TextAlignment", "textAlignment", Kind.Align, "Center,Middle", help: "Horizontal and vertical alignment of the text."));
        l.Add(P("Color", "borderColor", Kind.Color, "#738596", sub: "Border"));
        l.Add(P("Style", "borderStyle", Kind.BorderStyle, border ? "Solid" : "None", BorderStyles, sub: "Border"));
        l.Add(P("Width", "borderWidth", Kind.Int, border ? 1 : 0, sub: "Border"));
        if (text)
        {
            l.Add(P("FontName", "fontName", Kind.Choice, FontArial, Fonts, "Arial Unicode MS is not on Linux; the nearest installed sans font draws it."));
            l.Add(P("FontColor", "fontColor", Kind.Color, fontColor));
            l.Add(P("FontSize", "fontSize", Kind.Int, 15));
            l.Add(P("Bold", "bold", Kind.Bool, true));
            if (underline) l.Add(P("Underline", "underline", Kind.Bool, false));
            l.Add(P("Padding", "padding", Kind.Int, 0));
        }
        l.Add(P("Enabled", "enabled", Kind.Bool, true));
        if (predefinedDisabled) l.Add(P("UsePredefinedDisabled", "usePredefinedDisabled", Kind.Bool, true, help: "When not Enabled, draw the standard greyed look."));
        return l;
    }

    static Group PositionAndSize() => new("Position and Size",
    [
        P("X", "x", Kind.Int, 0), P("Y", "y", Kind.Int, 0), P("Width", "w", Kind.Int, 100), P("Height", "h", Kind.Int, 29), P("Angle", "angle", Kind.Int, 0),
    ]);

    static Group Security() => new("Security", [P("Access", "access", Kind.Choice, "Inherit", Access, "Inherit: the screen's security applies. Studio 500 also keeps the Studio 500 View Min role below.")]);

    static List<Prop> Numeric() =>
    [
        P("DigitsBeforeDecimal", "integerDigits", Kind.Int, 5),
        P("DigitsAfterDecimal", "decimalPlaces", Kind.Int, 0),
        P("LeadingZero", "leadingZero", Kind.Bool, false, help: "Show 0 before the decimal point (0.5 instead of .5)."),
        P("TrailingZeros", "trailingZeros", Kind.Bool, false, help: "Keep zeros after the decimal point (1.50 instead of 1.5)."),
        P("Rounding", "rounding", Kind.Choice, "Nearest", Roundings),
        P("LeadingZerosFill", "leadingZeros", Kind.Bool, false, help: "Fill the digits before the decimal point with zeros (00012)."),
    ];

    static Def Slider(string vd, string label, int w, int h) => new(vd, "slider", label, vd, w, h, false,
    [
        new("General",
        [
            P("Value", "tag", Kind.Binding, null, help: "The value the slider shows and writes (a writable PLC word or an HMI tag)."),
            P("MinValue", "min", Kind.Int, 0), P("MaxValue", "max", Kind.Int, 100),
            P("WriteMode", "writeMode", Kind.Choice, "Update on Release", WriteModes),
        ]),
        new("Thumb",
        [
            P("ThumbBorderColor", "thumbBorderColor", Kind.Color, "#ffffff"), P("ThumbFillColor", "thumbFillColor", Kind.Color, "#26a9e0"),
            P("ThumbStyle", "thumbStyle", Kind.Choice, "Square", ThumbStyles), P("ThumbThickness", "thumbThickness", Kind.Int, 24),
        ]),
        new("Track",
        [
            P("TrackVisible", "trackVisible", Kind.Bool, true), P("TrackFillColor", "trackFillColor", Kind.Color, "#d1d3d4"),
            P("TrackThickness", "trackThickness", Kind.Int, 30, help: "Percent of the slider's height (vertical: width)."),
            P("TrackCornerRadius", "trackCornerRadius", Kind.Int, 0),
            P("LimitVisible", "limitVisible", Kind.Bool, false), P("LowLimit", "lowLimit", Kind.Int, 10), P("HighLimit", "highLimit", Kind.Int, 90),
            P("LimitFillColor", "limitFillColor", Kind.Color, "#969696"), P("OutOfLimitFillColor", "outOfLimitFillColor", Kind.Color, "#ed1d24"),
        ]),
        new("Appearance", Appearance(0, null, "#000000", border: false, underline: false, predefinedDisabled: true, text: false)),
        PositionAndSize(), Security(),
    ]);

    public static readonly IReadOnlyList<Def> All =
    [
        new("Button", "button", "Button", "Button", 100, 30, true,
        [
            new("General", [P("Text", "text", Kind.Text, "Button")]),
            new("Appearance", Appearance(3, "#1e2e3e", "#ffffff", border: true, underline: false, predefinedDisabled: true)),
            PositionAndSize(), Security(),
        ], "the owner's screenshots show the placed Button and its tabs, not its Properties list or size: the groups follow Text Input and the size (100 x 30) is measured from the screenshot."),
        new("NumericDisplay", "numeric", "Numeric Display", "NumericDisplay", 58, 29, true,
        [
            new("General", [P("Value", "tag", Kind.Binding, null, help: "The number shown.")]),
            new("Appearance", Appearance(0, null, "#000000", border: false, underline: false, predefinedDisabled: false)),
            new("Numeric", Numeric()),
            PositionAndSize(), Security(),
        ]),
        new("NumericInput", "numericInput", "Numeric Input", "NumericInput", 58, 29, false,
        [
            new("General", [P("Value", "tag", Kind.Binding, null, help: "Shown, and written from the keypad (a writable PLC word, a T/C .PRE, or an HMI tag).")]),
            new("Appearance", Appearance(3, "#1e2e3e", "#ffffff", border: true, underline: false, predefinedDisabled: true)),
            new("Numeric", Numeric()),
            new("Input",
            [
                P("MaskedValue", "maskedValue", Kind.Bool, false, help: "Show * for each digit."),
                P("KeypadMaxValue", "max", Kind.Int, 10000), P("KeypadMinValue", "min", Kind.Int, 0),
                P("KeypadPosition", "keypadPosition", Kind.Choice, "Middle-center", KeypadPositions),
            ]),
            PositionAndSize(), Security(),
        ]),
        Slider("SliderHorizontal", "Slider Horizontal", 192, 29),
        Slider("SliderVertical", "Slider Vertical", 29, 192),
        new("TextDisplay", "text", "Text Display", "TextDisplay", 121, 29, true,
        [
            new("General", [P("Text", "text", Kind.Text, "Text Display")]),
            new("Appearance", Appearance(0, null, "#000000", border: false, underline: true, predefinedDisabled: false)),
            PositionAndSize(), Security(),
        ]),
        new("TextInput", "textInput", "Text Input", "TextInput", 98, 29, false,
        [
            new("General", [P("Text", "tag", Kind.Binding, null, help: "The text shown, and written from the keyboard (a STRING HMI tag).")]),
            new("Appearance", Appearance(3, "#1e2e3e", "#ffffff", border: true, underline: false, predefinedDisabled: true)),
            new("Input", [P("MaskedValue", "maskedValue", Kind.Bool, false, help: "Show * for each character.")]),
            PositionAndSize(), Security(),
        ]),
    ];

    public static Def? Find(string? vdType) => All.FirstOrDefault(d => d.VdType.Equals(vdType ?? "", StringComparison.OrdinalIgnoreCase));
    public static Def? Of(JsonObject o) => o[Key] is JsonValue v && v.TryGetValue<string>(out var s) ? Find(s) : null;
    public static bool Is(JsonObject o) => Of(o) is not null;
    public static IEnumerable<Prop> Props(Def d) => d.Groups.SelectMany(g => g.Props);
    public static Prop? FindProp(Def d, string keyOrName) => Props(d).FirstOrDefault(p => p.Key.Equals(keyOrName, StringComparison.OrdinalIgnoreCase)) ?? Props(d).FirstOrDefault(p => p.Name.Equals(keyOrName, StringComparison.OrdinalIgnoreCase));

    /// <summary>A new object as placed from the Toolbox: View Designer defaults, id like NumericDisplay_001.</summary>
    public static JsonObject Create(Def d, IEnumerable<string> usedIds, int x, int y)
    {
        var used = new HashSet<string>(usedIds, StringComparer.OrdinalIgnoreCase);
        int n = 1; string id;
        do id = d.IdPrefix + "_" + n++.ToString("000", CultureInfo.InvariantCulture); while (used.Contains(id));
        var o = new JsonObject { ["id"] = id, ["type"] = d.ControlType, [Key] = d.VdType };
        foreach (var p in Props(d))
            if (p.Default is not null && p.Kind != Kind.Binding) o[p.Key] = p.Default.DeepClone();
        o["x"] = x; o["y"] = y; o["w"] = d.W; o["h"] = d.H;
        if (d.VdType == "SliderVertical") o["orientation"] = "vertical";
        // Buttons placed from the VD Toolbox do nothing until an Event is added (View Designer: no default behavior).
        return o;
    }

    // ---------------------------------------------------------------- reading values with defaults

    public static JsonNode? Get(JsonObject o, Def d, string key)
    {
        if (o[key] is JsonNode n) return n;
        return FindProp(d, key)?.Default;
    }
    public static string Str(JsonObject o, Def d, string key) => Get(o, d, key) is JsonValue v ? (v.TryGetValue<string>(out var s) ? s : v.ToJsonString()) : "";
    public static double Num(JsonObject o, Def d, string key, double dflt = 0)
    {
        var n = Get(o, d, key);
        if (n is JsonValue v)
        {
            if (v.TryGetValue<double>(out var x)) return x;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out x)) return x;
        }
        return dflt;
    }
    public static bool Bool(JsonObject o, Def d, string key, bool dflt = false)
    {
        var n = Get(o, d, key);
        if (n is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s)) return s is "1" or "true" or "True";
            if (v.TryGetValue<double>(out var x)) return x != 0;
            if (v.TryGetValue<int>(out var i)) return i != 0;
        }
        return dflt;
    }

    public static (string H, string V) Align(string text)
    {
        var p = (text ?? "").Split(',', StringSplitOptions.TrimEntries);
        string h = p.Length > 0 && HAligns.Contains(p[0]) ? p[0] : "Center";
        string v = p.Length > 1 && VAligns.Contains(p[1]) ? p[1] : "Middle";
        return (h, v);
    }

    // ---------------------------------------------------------------- numeric format (Numeric group)

    /// <summary>Numeric Display / Numeric Input text: DigitsBeforeDecimal, DigitsAfterDecimal, LeadingZero, TrailingZeros,
    /// Rounding Nearest, LeadingZerosFill. No data or a value too wide for the digits: # per digit (View Designer's #####).</summary>
    public static string FormatNumber(object? value, JsonObject o, Def d)
    {
        int before = (int)Math.Clamp(Num(o, d, "integerDigits", 5), 0, 10);
        int after = (int)Math.Clamp(Num(o, d, "decimalPlaces", 0), 0, 10);
        string Hash() => new string('#', Math.Max(1, before)) + (after > 0 ? "." + new string('#', after) : "");
        if (value is null) return Hash();
        double x;
        try { x = Expr.Num(value); } catch { return Hash(); }
        if (double.IsNaN(x) || double.IsInfinity(x)) return Hash();
        x = Math.Round(x, after, MidpointRounding.AwayFromZero);   // Rounding: Nearest
        bool neg = x < 0; x = Math.Abs(x);
        var s = x.ToString("F" + after, CultureInfo.InvariantCulture);
        var parts = s.Split('.');
        string ip = parts[0], fp = parts.Length > 1 ? parts[1] : "";
        if (before > 0 && ip.Length > before) return Hash();
        if (before == 0 && ip != "0") return Hash();
        if (Bool(o, d, "leadingZeros") && before > 0) ip = ip.PadLeft(before, '0');
        else if (ip == "0" && fp.Length > 0 && !Bool(o, d, "leadingZero")) ip = "";
        if (fp.Length > 0 && !Bool(o, d, "trailingZeros")) fp = fp.TrimEnd('0');
        var r = fp.Length > 0 ? ip + "." + fp : (ip.Length == 0 ? "0" : ip);
        return (neg && r.Trim('0', '.').Length > 0 ? "-" : "") + r;
    }

    public static string Mask(string shown) => new string('*', Math.Max(1, shown.Length));

    // ---------------------------------------------------------------- slider

    /// <summary>Slider position 0..1 from a value (clamped to MinValue..MaxValue). No data: the minimum.</summary>
    public static double SliderFraction(double? value, double min, double max)
    {
        if (value is null || max <= min) return 0;
        return Math.Clamp((value.Value - min) / (max - min), 0, 1);
    }
    /// <summary>The whole value for a position 0..1 (rounded to the nearest integer, inside MinValue..MaxValue).</summary>
    public static double SliderValue(double fraction, double min, double max)
        => Math.Clamp(Math.Round(min + Math.Clamp(fraction, 0, 1) * (max - min), MidpointRounding.AwayFromZero), Math.Min(min, max), Math.Max(min, max));

    // ---------------------------------------------------------------- Animations tab: Color Table and State Table

    public const string AnimKey = "animations";
    public sealed record AnimState(string Value, Dictionary<string, string> Set);
    public sealed record Animation(string Kind, string Name, string Value, List<string> Props, List<AnimState> States);
    public const string ColorTable = "colorTable", StateTable = "stateTable";

    /// <summary>Properties a Color Table may drive (color rows) or a State Table may drive, as "Group > Name" for the
    /// definition tree. 0.4.13: a State Table also drives Position and Size (X, Y, Width, Height, Angle), as View Designer
    /// Help 11.01 "Animations tab" says (State Table: Appearance, Position and Size, or General properties;
    /// the View designer help topics, Animations). 0.4.6 left Position and Size out; the help wins.
    /// Security (Access) is never animated.</summary>
    public static IEnumerable<(string Group, Prop Prop)> Animatable(Def d, string kind) =>
        d.Groups.Where(g => g.Name is not "Security")
            .SelectMany(g => g.Props.Select(p => (g.Name, p)))
            .Where(t => t.p.Kind != Kind.Binding && (kind != ColorTable || t.p.Kind == Kind.Color));

    // ---------------------------------------------------------------- 0.4.13 Animations on every element

    /// <summary>Types whose renderer reads fillColor, fontColor or labelColor (ScreenRenderer, PropertyPane Appearance).</summary>
    static readonly HashSet<string> FillTypes = ["panel", "indicator", "multiState", "button"];
    static readonly HashSet<string> FontTypes = ["panel", "text", "indicator", "numeric", "numericInput", "button"];
    static readonly HashSet<string> LabelTypes = ["indicator", "numeric", "numericInput", "state"];
    static readonly HashSet<string> TextTypes = ["text", "button"];

    /// <summary>The animation property list for an element that is not a View Designer CommonControl (panel, text, lamp,
    /// numeric, button, image and the rest). View Designer Help 11.01 lists Angle, Height, Opacity, Visible, Width, X and Y
    /// as common properties of every graphic element (button.html, image.html; topics.md line 12), so every type gets
    /// those. Colors and Text only where the Studio 500 View renderer draws that key. Defaults are the renderer's own
    /// (w 200, h 48, opacity 100, angle 0, visible true), so a state that copies them changes nothing.</summary>
    public static Def CommonDef(string? type)
    {
        var t = type ?? "";
        var gen = new List<Prop>();
        if (TextTypes.Contains(t)) gen.Add(P("Text", "text", Kind.Text, null));
        // 0.4.14: an Image may have its picture replaced per State Table row (View Designer Help 11.01 image.html: ImageName
        // "can be driven by a State Table to switch pictures by state"; topics.md line 11). The value is a project image
        // (Assets > Images), never a binding.
        if (t == "image") gen.Add(P("ImageName", "imageName", Kind.Image, null, help: "A picture from the project's Assets > Images. A State Table row that names one replaces the picture while that row is the matched state. A blank row keeps the Default picture."));
        var app = new List<Prop>();
        if (FillTypes.Contains(t)) app.Add(P("FillColor", "fillColor", Kind.Color, null));
        if (FontTypes.Contains(t)) app.Add(P("FontColor", "fontColor", Kind.Color, null));
        if (LabelTypes.Contains(t)) app.Add(P("LabelColor", "labelColor", Kind.Color, null));
        app.Add(P("Opacity", "opacity", Kind.Int, 100, help: "0 (clear) to 100 (solid)."));
        app.Add(P("Visible", "visible", Kind.Bool, true));
        var groups = new List<Group>();
        if (gen.Count > 0) groups.Add(new("General", gen));
        groups.Add(new("Appearance", app));
        groups.Add(new("Position and Size", [P("X", "x", Kind.Int, 0), P("Y", "y", Kind.Int, 0), P("Width", "w", Kind.Int, 200), P("Height", "h", Kind.Int, 48), P("Angle", "angle", Kind.Int, 0)]));
        return new Def("", t, t, t, 200, 48, false, groups);
    }

    /// <summary>The definition the Animations tab and the renderer use: the CommonControl's, else CommonDef.</summary>
    public static Def DefFor(JsonObject o) => Of(o) ?? CommonDef(o["type"] is JsonValue v && v.TryGetValue<string>(out var t) ? t : null);

    public static bool HasAnimations(JsonObject o) => o[AnimKey] is JsonArray { Count: > 0 };

    /// <summary>Keys any table on the object drives (for the Position and Size refresh and the binding clash check).</summary>
    public static HashSet<string> DrivenKeys(JsonObject o) =>
        ReadAnimations(o).SelectMany(a => a.Props).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Designer preview only (never saved): the state row picked per table in the Animations tab, by object.
    /// -1 or missing = Default (the Properties tab values), which is what View Designer's canvas shows.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsonObject, Dictionary<string, int>> _preview = new();
    public static int PreviewIndex(JsonObject o, string table) => _preview.TryGetValue(o, out var d) && d.TryGetValue(table, out var i) ? i : -1;
    public static void SetPreview(JsonObject o, string table, int index)
    {
        var d = _preview.GetValue(o, _ => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        if (index < 0) d.Remove(table); else d[table] = index;
    }
    public static void ClearPreview(JsonObject o) => _preview.Remove(o);

    public static List<Animation> ReadAnimations(JsonObject o)
    {
        var list = new List<Animation>();
        if (o[AnimKey] is not JsonArray arr) return list;
        foreach (var a in arr.OfType<JsonObject>())
        {
            var props = (a["props"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList() ?? [];
            var states = new List<AnimState>();
            if (a["states"] is JsonArray sts)
                foreach (var s in sts.OfType<JsonObject>())
                {
                    var set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (s["set"] is JsonObject so) foreach (var kv in so) set[kv.Key] = kv.Value is JsonValue jv && jv.TryGetValue<string>(out var t) ? t : kv.Value?.ToJsonString() ?? "";
                    states.Add(new AnimState(s["value"]?.ToString() ?? "", set));
                }
            list.Add(new Animation(a["kind"]?.ToString() ?? StateTable, a["name"]?.ToString() ?? "", a["value"]?.ToString() ?? "", props, states));
        }
        return list;
    }

    public static void WriteAnimations(JsonObject o, IEnumerable<Animation> anims)
    {
        var arr = new JsonArray();
        foreach (var a in anims)
        {
            var sts = new JsonArray();
            foreach (var s in a.States)
            {
                var set = new JsonObject();
                foreach (var kv in s.Set) set[kv.Key] = kv.Value;
                sts.Add(new JsonObject { ["value"] = s.Value, ["set"] = set });
            }
            var props = new JsonArray(); foreach (var p in a.Props) props.Add(p);
            arr.Add(new JsonObject { ["kind"] = a.Kind, ["name"] = a.Name, ["value"] = a.Value, ["props"] = props, ["states"] = sts });
        }
        if (arr.Count == 0) o.Remove(AnimKey); else o[AnimKey] = arr;
    }

    /// <summary>A new table as the definition dialog makes it: N states with values 0..N-1, each holding the object's current
    /// property values (the user then edits them).</summary>
    public static Animation NewAnimation(JsonObject o, Def d, string kind, string name, int states, IEnumerable<string> propKeys)
    {
        var keys = propKeys.ToList();
        var list = new List<AnimState>();
        for (int i = 0; i < Math.Max(1, states); i++)
        {
            var set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in keys) set[k] = Str(o, d, k);
            list.Add(new AnimState(i.ToString(CultureInfo.InvariantCulture), set));
        }
        return new Animation(kind, name, "", keys, list);
    }

    public static string NextTableName(JsonObject o, string kind)
    {
        var used = ReadAnimations(o).Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var b = kind == ColorTable ? "ColorTable_" : "StateTable_";
        int n = 1; while (used.Contains(b + n.ToString("000", CultureInfo.InvariantCulture))) n++;
        return b + n.ToString("000", CultureInfo.InvariantCulture);
    }

    /// <summary>The state that applies for a value. View Designer Help 11.01 (reuse-content, "Animation using a Color Table
    /// or State Table"; topics.md, Animations): rows are searched top to bottom and the first match wins, otherwise the
    /// Default row (the Properties tab values) applies; floats are matched to 5 significant digits. "Configure an animation
    /// using a State Table": an Expression Value is an integer, a float, a range or a quoted string.
    /// Studio 500 View notation (the help notes do not record VD's range syntax): a range is "low..high", inclusive; a quoted string
    /// "text" matches a string value exactly (case-sensitive); an unquoted word matches without regard to case (0.4.6).
    /// Bools read as 1 and 0. No data: no state.</summary>
    public static AnimState? Match(Animation a, object? value) => MatchIndex(a, value) is int i and >= 0 ? a.States[i] : null;

    public static int MatchIndex(Animation a, object? value)
    {
        if (value is null) return -1;
        string vs = value switch { bool b => b ? "1" : "0", _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "" };
        bool num = double.TryParse(vs, NumberStyles.Float, CultureInfo.InvariantCulture, out var vn);
        for (int i = 0; i < a.States.Count; i++)
            if (RowMatches(a.States[i].Value, value, vs, num, vn)) return i;
        return -1;
    }

    static bool RowMatches(string rowText, object value, string vs, bool num, double vn)
    {
        var t = rowText.Trim();
        if (t.Length >= 2 && t[0] == '"' && t[^1] == '"') return value is string s && s == t[1..^1];
        int dots = t.IndexOf("..", StringComparison.Ordinal);
        if (dots > 0 && num
            && double.TryParse(t[..dots], NumberStyles.Float, CultureInfo.InvariantCulture, out var lo)
            && double.TryParse(t[(dots + 2)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var hi))
            return (vn >= Math.Min(lo, hi) || SameAt5(vn, Math.Min(lo, hi))) && (vn <= Math.Max(lo, hi) || SameAt5(vn, Math.Max(lo, hi)));
        if (num && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var sn))
            return sn == vn || ((!IsWhole(sn) || !IsWhole(vn)) && SameAt5(sn, vn));
        return !num && string.Equals(t, vs, StringComparison.OrdinalIgnoreCase);
    }

    static bool IsWhole(double x) => Math.Abs(x - Math.Round(x)) < 1e-12;
    /// <summary>Equal when rounded to 5 significant digits (VD fuzzy float match). Whole numbers compare exactly.</summary>
    public static bool SameAt5(double a, double b)
    {
        if (double.IsNaN(a) || double.IsNaN(b)) return false;
        static double R(double x) => x == 0 ? 0 : double.Parse(x.ToString("G5", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
        return R(a) == R(b);
    }

    /// <summary>The object with every matching animation state applied (later tables win), for the renderer.</summary>
    public static JsonObject Effective(JsonObject o, Func<string, object?> read) => Evaluate(o, read).Effective;

    /// <summary>Effective object plus a key naming the matched row of each table ("0,-1"), so a renderer can rebuild only
    /// when a state changes. Read only: the read function is the binding reader; nothing is ever written.</summary>
    public static (JsonObject Effective, string Key) Evaluate(JsonObject o, Func<string, object?> read)
    {
        var anims = ReadAnimations(o);
        if (anims.Count == 0) return (o, "");
        var idx = new int[anims.Count];
        for (int i = 0; i < anims.Count; i++)
        {
            var a = anims[i];
            idx[i] = -1;
            if (string.IsNullOrWhiteSpace(a.Value)) continue;
            object? v; try { v = read(a.Value); } catch { v = null; }
            idx[i] = MatchIndex(a, v);
        }
        return (Apply(o, anims, idx), string.Join(",", idx));
    }

    /// <summary>Designer canvas: the object with the preview rows picked in the Animations tab (none picked: the object
    /// itself, so the canvas is unchanged).</summary>
    public static JsonObject EffectivePreview(JsonObject o) => EvaluatePreview(o).Effective;
    public static (JsonObject Effective, string Key) EvaluatePreview(JsonObject o)
    {
        if (!_preview.TryGetValue(o, out var pd) || pd.Count == 0) return (o, "");
        var anims = ReadAnimations(o);
        var idx = anims.Select(a => PreviewIndex(o, a.Name) is int i && i < a.States.Count ? i : -1).ToArray();
        return (Apply(o, anims, idx), string.Join(",", idx));
    }

    static JsonObject Apply(JsonObject o, List<Animation> anims, int[] idx)
    {
        if (idx.All(i => i < 0)) return o;
        var d = DefFor(o);
        var e = (JsonObject)o.DeepClone();
        for (int i = 0; i < anims.Count; i++)
        {
            if (idx[i] < 0) continue;
            foreach (var kv in anims[i].States[idx[i]].Set)
            {
                var kind = FindProp(d, kv.Key)?.Kind;
                // 0.4.14 picture per state: a row that names an image replaces the element's picture; a blank row keeps the
                // Default (the Properties tab picture).
                if (kind == Kind.Image) { if (!string.IsNullOrWhiteSpace(kv.Value)) e[kv.Key] = kv.Value.Trim(); continue; }
                if (kind == Kind.Bool && bool.TryParse(kv.Value, out var b)) e[kv.Key] = b;
                else if (kind == Kind.Bool && kv.Value is "1" or "0") e[kv.Key] = kv.Value == "1";
                else if (kind == Kind.Int && double.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) e[kv.Key] = n;
                else if (kind is null && bool.TryParse(kv.Value, out var b2)) e[kv.Key] = b2;
                else e[kv.Key] = kv.Value;
            }
        }
        return e;
    }

    /// <summary>Validate checks for the Animations tab on any element (View Designer Help 11.01, "Configure an animation
    /// using a State Table": max 2500 states; property values cannot be bindings; do not also bind a property a table
    /// drives).</summary>
    public static IEnumerable<string> AnimationProblems(JsonObject o)
    {
        var anims = ReadAnimations(o);
        if (anims.Count == 0) yield break;
        var id = o["id"]?.ToString() ?? "";
        var d = DefFor(o);
        var bound = o["bindings"] is JsonObject bo ? bo.Where(kv => kv.Value is not null && !string.IsNullOrWhiteSpace(kv.Value.ToString())).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (o["visibleTag"] is JsonValue vt && !string.IsNullOrWhiteSpace(vt.ToString())) bound.Add("Visible");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 0.4.14: the 0.3.8 Image State Table also picks the picture; two pickers on one Image would fight.
        bool drivesPicture = anims.Any(a => a.Props.Any(k => k.Equals("imageName", StringComparison.OrdinalIgnoreCase) || k.Equals("ImageName", StringComparison.OrdinalIgnoreCase)));
        if (drivesPicture && StateTables.Has(o)) yield return $"object {id}: ImageName is driven by an Animations State Table and the Image also has an Image State Table (States group); use one";
        foreach (var a in anims)
        {
            if (string.IsNullOrWhiteSpace(a.Value)) yield return $"object {id}: {a.Name} has no Value binding";
            if (!names.Add(a.Name)) yield return $"object {id}: two animations are named {a.Name}";
            if (a.States.Count > 2500) yield return $"object {id}: {a.Name} has {a.States.Count} states (View Designer allows 2500)";
            foreach (var k in a.Props)
            {
                var p = FindProp(d, k);
                if (p is null) { yield return $"object {id}: {a.Name} drives {k}, which this element does not have"; continue; }
                if (a.Kind == ColorTable && p.Kind != Kind.Color) yield return $"object {id}: {a.Name} is a Color Table but drives {p.Name} (colors only)";
                if (bound.Contains(p.Name) || bound.Contains(p.Key)) yield return $"object {id}: {p.Name} is driven by {a.Name} and also bound (View Designer: do not bind a property a table drives)";
            }
            foreach (var s in a.States)
                foreach (var kv in s.Set)
                    if (kv.Value.StartsWith("::", StringComparison.Ordinal)) yield return $"object {id}: {a.Name} state {s.Value} sets {kv.Key} to a binding (state values cannot be bindings)";
        }
    }

    // ---------------------------------------------------------------- Events tab (Button, Numeric Display, Text Display)

    public const string EventsKey = "vdEvents";
    public static readonly string[] EventTypes = ["Key Press", "Key Release", "Touch Press", "Touch Release"];
    public static readonly string[] Keys = ["F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Enter", "Escape", "Space", "Up", "Down", "Left", "Right",
        "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z", "D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9"];

    /// <summary>The Add Command tree as View Designer shows it. Built = Studio 500 runs it; the rest are listed greyed.</summary>
    public sealed record CommandDef(string Category, string Name, string Action, bool Built);
    public static readonly IReadOnlyList<CommandDef> Commands =
    [
        new("Alarm History", "", "", false), new("Automatic Diagnostics", "", "", false), new("Certificate", "", "", false), new("Data Log", "", "", false),
        new("HMI Device Configuration", "", "", false), new("Language", "", "", false),
        new("Navigation", "Navigate Backward", "navigateBack", true), new("Navigation", "Navigate Forward", "navigateForward", true),
        new("Navigation", "Popup Close", "closePopup", true), new("Navigation", "Popup Open", "openPopup", true),
        new("Navigation", "Screen Navigate", "navigate", true),
        new("Navigation", "Confirm Yes (confirm popup)", SecurityPopups.ConfirmYesAction, true),   // 0.4.15
        new("Navigation", "Show Navigation Menu", "", false),
        new("Notification", "", "", false), new("PDF", "", "", false),
        new("Security", "Logoff", "logoff", true), new("Security", "Logon", "logon", true),
        // 0.4.15 the commands of the editable ENTER PIN popup (SecurityPopups).
        new("Security", "PIN Key (pin popup)", SecurityPopups.PinKeyAction, true), new("Security", "PIN Clear (pin popup)", SecurityPopups.PinClearAction, true),
        new("Security", "PIN Enter, log on (pin popup)", SecurityPopups.PinEnterAction, true),
        new("Value", "Increment", "increment", true), new("Value", "Toggle", "toggle", true), new("Value", "Write", "write", true),
    ];
    public static CommandDef? CommandFor(string action) => Commands.FirstOrDefault(c => c.Built && c.Action == action);

    public sealed record VdEvent(string Type, string? Key, List<JsonObject> Commands);

    public static List<VdEvent> ReadEvents(JsonObject o)
    {
        var l = new List<VdEvent>();
        if (o[EventsKey] is not JsonArray arr) return l;
        foreach (var e in arr.OfType<JsonObject>())
            l.Add(new VdEvent(e["type"]?.ToString() ?? "", e["key"]?.ToString(), (e["commands"] as JsonArray)?.OfType<JsonObject>().Select(c => (JsonObject)c.DeepClone()).ToList() ?? []));
        return l;
    }

    public static void WriteEvents(JsonObject o, IEnumerable<VdEvent> evs)
    {
        var arr = new JsonArray();
        foreach (var e in evs)
        {
            var cmds = new JsonArray(); foreach (var c in e.Commands) cmds.Add(c.DeepClone());
            var eo = new JsonObject { ["type"] = e.Type, ["commands"] = cmds };
            if (!string.IsNullOrEmpty(e.Key)) eo["key"] = e.Key;
            arr.Add(eo);
        }
        if (arr.Count == 0) o.Remove(EventsKey); else o[EventsKey] = arr;
    }

    /// <summary>Tags written by event commands (Value Write / Toggle / Increment), for Validate and the write policy.</summary>
    public static IEnumerable<string> EventWriteTargets(JsonObject o)
    {
        foreach (var e in ReadEvents(o))
            foreach (var c in e.Commands)
                if (c["tag"] is JsonValue v && v.TryGetValue<string>(out var t) && !string.IsNullOrWhiteSpace(t)) yield return t;
    }

    /// <summary>Validate messages for one VD object (added to the project's Validate).</summary>
    public static IEnumerable<string> Problems(JsonObject o)
    {
        // 0.4.13: Animations on any element (not only CommonControls).
        foreach (var ap in AnimationProblems(o)) yield return ap;
        if (Of(o) is not { } d) yield break;
        var id = o["id"]?.ToString() ?? "";
        // Same rule as the Numeric Input: an input with nothing to write is an error.
        if (WritesOwnTag(o) && string.IsNullOrWhiteSpace(o["tag"]?.ToString()))
            yield return $"object {id}: {d.ToolboxLabel} has no {(d.ControlType == TextInputType ? "Text" : "Value")} tag to write";
        foreach (var e in ReadEvents(o))
        {
            if (!d.HasEvents) yield return $"object {id}: a {d.ToolboxLabel} has no Events in View Designer";
            if (!EventTypes.Contains(e.Type)) yield return $"object {id}: unknown event '{e.Type}'";
            if (e.Type.StartsWith("Key") && string.IsNullOrWhiteSpace(e.Key)) yield return $"object {id}: {e.Type} has no key selected";
            foreach (var c in e.Commands)
            {
                var act = c["action"]?.ToString() ?? "";
                if (CommandFor(act) is null) yield return $"object {id}: {e.Type} command '{act}' is not built";
                else if (act is "write" or "toggle" or "increment" && string.IsNullOrWhiteSpace(c["tag"]?.ToString())) yield return $"object {id}: {e.Type} {CommandFor(act)!.Name} has no tag";
                else if (act is "navigate" && string.IsNullOrWhiteSpace(c["screen"]?.ToString())) yield return $"object {id}: {e.Type} Screen Navigate has no screen";
                else if (act is "openPopup" && string.IsNullOrWhiteSpace(c["popup"]?.ToString())) yield return $"object {id}: {e.Type} Popup Open has no popup";
            }
        }
    }
}
