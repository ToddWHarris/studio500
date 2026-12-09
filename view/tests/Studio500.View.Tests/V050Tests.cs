using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>v050: 0.4.6 View Designer style objects. Defaults from the owner's View Designer
/// screenshots, group order, tabs, number format, slider math, Color / State Table matching, Events commands, bindings walk,
/// Validate. tests/render-v050 (--render-test-v050) drives the look and run-time behavior.</summary>
static class V050Tests
{
    public static void Run(Action<bool, string> Check)
    {
        VdObjects.Def D(string t) => VdObjects.Find(t)!;
        string Groups(string t) => string.Join(",", D(t).Groups.Select(g => g.Name));
        string Names(string t, string g) => string.Join(",", D(t).Groups.First(x => x.Name == g).Props.Select(p => p.Name));
        JsonObject New(string t) => VdObjects.Create(D(t), [], 10, 20);

        Check(VdObjects.All.Select(d => d.ToolboxLabel).SequenceEqual(["Button", "Numeric Display", "Numeric Input", "Slider Horizontal", "Slider Vertical", "Text Display", "Text Input"]),
            "seven CommonControls: Button, Numeric Display, Numeric Input, Slider Horizontal, Slider Vertical, Text Display, Text Input");
        // Tabs: Events only where View Designer has them.
        Check(D("Button").HasEvents && D("NumericDisplay").HasEvents && D("TextDisplay").HasEvents, "Events tab: Button, Numeric Display, Text Display");
        Check(!D("NumericInput").HasEvents && !D("SliderHorizontal").HasEvents && !D("SliderVertical").HasEvents && !D("TextInput").HasEvents, "no Events tab: Numeric Input, sliders, Text Input");
        // Groups in View Designer order.
        Check(Groups("NumericDisplay") == "General,Appearance,Numeric,Position and Size,Security", "Numeric Display groups: " + Groups("NumericDisplay"));
        Check(Groups("NumericInput") == "General,Appearance,Numeric,Input,Position and Size,Security", "Numeric Input groups: " + Groups("NumericInput"));
        Check(Groups("SliderHorizontal") == "General,Thumb,Track,Appearance,Position and Size,Security", "Slider groups: " + Groups("SliderHorizontal"));
        Check(Groups("TextDisplay") == "General,Appearance,Position and Size,Security" && Groups("TextInput") == "General,Appearance,Input,Position and Size,Security", "Text Display and Text Input groups");
        Check(Names("NumericDisplay", "Appearance") == "CornerRadius,FillColor,Opacity,Visible,TextAlignment,Color,Style,Width,FontName,FontColor,FontSize,Bold,Padding,Enabled",
            "Numeric Display Appearance order: " + Names("NumericDisplay", "Appearance"));
        Check(Names("NumericInput", "Appearance").EndsWith("Padding,Enabled,UsePredefinedDisabled"), "Numeric Input Appearance ends with UsePredefinedDisabled");
        Check(Names("TextDisplay", "Appearance").Contains("Bold,Underline,Padding"), "Text Display has Underline after Bold");
        Check(Names("NumericDisplay", "Numeric") == "DigitsBeforeDecimal,DigitsAfterDecimal,LeadingZero,TrailingZeros,Rounding,LeadingZerosFill", "Numeric group order");
        Check(Names("NumericInput", "Input") == "MaskedValue,KeypadMaxValue,KeypadMinValue,KeypadPosition", "Numeric Input Input group order");
        Check(Names("SliderHorizontal", "General") == "Value,MinValue,MaxValue,WriteMode" && Names("SliderHorizontal", "Thumb") == "ThumbBorderColor,ThumbFillColor,ThumbStyle,ThumbThickness",
            "Slider General and Thumb order");
        Check(Names("SliderHorizontal", "Track") == "TrackVisible,TrackFillColor,TrackThickness,TrackCornerRadius,LimitVisible,LowLimit,HighLimit,LimitFillColor,OutOfLimitFillColor", "Slider Track order");
        Check(Names("NumericDisplay", "Position and Size") == "X,Y,Width,Height,Angle" && Names("NumericDisplay", "Security") == "Access", "Position and Size, Security");

        // Defaults (screenshot values).
        var nd = New("NumericDisplay");
        Check((string?)nd["id"] == "NumericDisplay_001" && (int)nd["w"]! == 58 && (int)nd["h"]! == 29 && nd["fillColor"] is null && (string?)nd["fontColor"] == "#000000"
            && (int)nd["fontSize"]! == 15 && (bool)nd["bold"]! && (int)nd["integerDigits"]! == 5 && (int)nd["decimalPlaces"]! == 0 && (string?)nd["fontName"] == "Arial Unicode MS"
            && (string?)nd["borderStyle"] == "None" && (int)nd["cornerRadius"]! == 0 && (string?)nd["access"] == "Inherit", "Numeric Display defaults");
        var ni = New("NumericInput");
        Check((int)ni["w"]! == 58 && (string?)ni["fillColor"] == "#1e2e3e" && (string?)ni["fontColor"] == "#ffffff" && (int)ni["cornerRadius"]! == 3 && (string?)ni["borderColor"] == "#738596"
            && (string?)ni["borderStyle"] == "Solid" && (int)ni["borderWidth"]! == 1 && (int)ni["max"]! == 10000 && (int)ni["min"]! == 0 && (string?)ni["keypadPosition"] == "Middle-center"
            && !(bool)ni["maskedValue"]! && (bool)ni["usePredefinedDisabled"]!, "Numeric Input defaults");
        var sh = New("SliderHorizontal");
        Check((string?)sh["id"] == "SliderHorizontal_001" && (int)sh["w"]! == 192 && (int)sh["h"]! == 29 && (string?)sh["thumbFillColor"] == "#26a9e0" && (string?)sh["thumbBorderColor"] == "#ffffff"
            && (int)sh["thumbThickness"]! == 24 && (string?)sh["trackFillColor"] == "#d1d3d4" && (int)sh["trackThickness"]! == 30 && (int)sh["lowLimit"]! == 10 && (int)sh["highLimit"]! == 90
            && (string?)sh["limitFillColor"] == "#969696" && (string?)sh["outOfLimitFillColor"] == "#ed1d24" && !(bool)sh["limitVisible"]! && (string?)sh["writeMode"] == "Update on Release"
            && (int)sh["max"]! == 100 && (string?)sh["borderStyle"] == "None", "Slider Horizontal defaults");
        var sv = New("SliderVertical");
        Check((int)sv["w"]! == 29 && (int)sv["h"]! == 192 && (string?)sv["orientation"] == "vertical", "Slider Vertical is 29 x 192");
        var td = New("TextDisplay"); var ti = New("TextInput"); var bt = New("Button");
        Check((string?)td["text"] == "Text Display" && (int)td["w"]! == 121 && !(bool)td["underline"]! && td["fillColor"] is null, "Text Display defaults");
        Check((int)ti["w"]! == 98 && (string?)ti["fillColor"] == "#1e2e3e" && (int)ti["cornerRadius"]! == 3 && ti["text"] is null && (string?)ti["type"] == "textInput", "Text Input defaults (Text is a binding)");
        Check((string?)bt["text"] == "Button" && (string?)bt["fillColor"] == "#1e2e3e" && (string?)bt["fontColor"] == "#ffffff" && (string?)bt["type"] == "button", "Button placed look");
        var ids = new List<string> { "NumericDisplay_001", "NumericDisplay_002" };
        Check((string?)VdObjects.Create(D("NumericDisplay"), ids, 0, 0)["id"] == "NumericDisplay_003", "names count up like View Designer (NumericDisplay_003)");
        Check(VdObjects.Of(new JsonObject { ["type"] = "numeric", ["tag"] = "N7:0" }) is null, "objects without \"vd\" are the older View objects (unchanged)");

        // Number format.
        string F(object? v, params (string k, JsonNode n)[] set) { var o = New("NumericDisplay"); foreach (var (k, n) in set) o[k] = n; return VdObjects.FormatNumber(v, o, D("NumericDisplay")); }
        Check(F(null) == "#####", "no data: #####");
        Check(F((short)42) == "42" && F(123456) == "#####", "42; too wide for 5 digits: #####");
        Check(F(12.345, ("decimalPlaces", 2)) == "12.35" && F(12.5, ("decimalPlaces", 0)) == "13", "Rounding Nearest");
        Check(F(1.5, ("decimalPlaces", 2)) == "1.5" && F(1.5, ("decimalPlaces", 2), ("trailingZeros", true)) == "1.50", "TrailingZeros");
        Check(F(0.5, ("decimalPlaces", 1)) == ".5" && F(0.5, ("decimalPlaces", 1), ("leadingZero", true)) == "0.5", "LeadingZero");
        Check(F(12, ("leadingZeros", true)) == "00012" && F(-7) == "-7", "LeadingZerosFill 00012; negative");
        Check(F(null, ("decimalPlaces", 2), ("integerDigits", 3)) == "###.##", "no data with decimals: ###.##");
        Check(VdObjects.Mask("1234") == "****", "MaskedValue shows *");

        // Slider math.
        Check(VdObjects.SliderFraction(50, 0, 100) == 0.5 && VdObjects.SliderFraction(-5, 0, 100) == 0 && VdObjects.SliderFraction(null, 0, 100) == 0, "slider position from value (clamped)");
        Check(VdObjects.SliderValue(0.604, 0, 100) == 60 && VdObjects.SliderValue(2, 0, 100) == 100, "slider value on release: whole number inside Min..Max");

        // Animations.
        var a = VdObjects.NewAnimation(td, D("TextDisplay"), VdObjects.ColorTable, VdObjects.NextTableName(td, VdObjects.ColorTable), 2, ["fontColor"]);
        Check(a.Name == "ColorTable_001" && a.States.Count == 2 && a.States[0].Value == "0" && a.States[1].Value == "1" && a.States[0].Set["fontColor"] == "#000000",
            "Color Table Definition: ColorTable_001, states 0 and 1 start from the object's own values");
        Check(VdObjects.Animatable(D("TextDisplay"), VdObjects.ColorTable).All(x => x.Prop.Kind == VdObjects.Kind.Color), "a Color Table drives color properties only");
        // 0.4.13: View Designer Help 11.01 Animations tab: a State Table drives Appearance, Position and Size, or General
        // properties (0.4.6 left Position and Size out; the help wins). Security is never animated.
        Check(VdObjects.Animatable(D("TextDisplay"), VdObjects.StateTable).Any(x => x.Prop.Key == "text") && VdObjects.Animatable(D("TextDisplay"), VdObjects.StateTable).Any(x => x.Group == "Position and Size")
            && !VdObjects.Animatable(D("TextDisplay"), VdObjects.StateTable).Any(x => x.Group == "Security"),
            "a State Table drives other properties, Position and Size included (not Security)");
        a.States[1].Set["fontColor"] = "#ff0000";
        a = a with { Value = "::Tags.MODE" };
        VdObjects.WriteAnimations(td, [a]);
        Check(VdObjects.NextTableName(td, VdObjects.ColorTable) == "ColorTable_002", "next table name ColorTable_002");
        Check((string?)VdObjects.Effective(td, _ => (short)1)["fontColor"] == "#ff0000" && (string?)VdObjects.Effective(td, _ => true)["fontColor"] == "#ff0000", "value 1 (or true) picks state 1");
        Check((string?)VdObjects.Effective(td, _ => 7)["fontColor"] == "#000000" && (string?)VdObjects.Effective(td, _ => null)["fontColor"] == "#000000", "no matching state or no data: own color");
        Check(ObjectBindings.Slots(td).Any(s => s.Where == "animations[0].value" && s.Read() == "::Tags.MODE"), "animation Value is a binding slot (rename, Validate, subscriptions)");

        // Events.
        VdObjects.WriteEvents(bt, [new("Touch Press", null, [new JsonObject { ["action"] = "write", ["tag"] = "N7:5", ["value"] = "1" }]), new("Key Press", null, [])]);
        Check(ScreenTags.WriteTargets(bt).Contains("N7:5") && ObjectBindings.Slots(bt).Any(s => s.Write && s.Where.StartsWith("vdEvents[0].commands[0]")), "event command tags are write targets");
        Check(VdObjects.Problems(bt).Any(p => p.Contains("Key Press has no key selected")), "Validate: Key Press without a key");
        Check(VdObjects.Commands.Where(c => c.Built).Select(c => c.Name).SequenceEqual(["Navigate Backward", "Navigate Forward", "Popup Close", "Popup Open", "Screen Navigate", "Confirm Yes (confirm popup)", "Logoff", "Logon", "PIN Key (pin popup)", "PIN Clear (pin popup)", "PIN Enter, log on (pin popup)", "Increment", "Toggle", "Write"]),
            "Add Command: Navigation, Security and Value commands are built (0.4.15 adds Confirm Yes and the three PIN commands)");
        Check(VdObjects.Commands.Where(c => !c.Built).Select(c => c.Category).Distinct().SequenceEqual(["Alarm History", "Automatic Diagnostics", "Certificate", "Data Log", "HMI Device Configuration", "Language", "Navigation", "Notification", "PDF"]),
            "Add Command: the other View Designer categories are listed as not built");
        VdObjects.WriteEvents(ni, [new("Touch Press", null, [])]);
        Check(VdObjects.Problems(ni).Any(p => p.Contains("no Events in View Designer")), "Validate: events on a Numeric Input are an error");
        Check(BindableProperties.Find("slider", "Value")?.LegacyKey == "tag" && BindableProperties.Find("textInput", "Text")?.LegacyKey == "tag", "Slider Value and Text Input Text bind like other Values (tag)");
        Check(VdObjects.WritesOwnTag(sh) && VdObjects.WritesOwnTag(ti) && !VdObjects.WritesOwnTag(nd), "Slider and Text Input write their own binding");

        // Designer wiring (source).
        var repo = FindRepoRoot();
        string Src(params string[] p) => File.ReadAllText(Path.Combine([repo, "src", "Studio500.View", .. p]));
        var pane = Src("Editor", "VdPropertyPane.cs");
        Check(pane.Contains("\"Properties\", \"Animations\"") && pane.Contains("if (d.HasEvents) tabs.Add(\"Events\")"), "pane tabs: Properties, Animations, Events only when the type has them");
        Check(pane.Contains("\"Color Table\", \"State Table\"") && pane.Contains("Color Table Definition - ") && pane.Contains("State Table Definition - ") && pane.Contains("IsEnabled = false"),
            "Add Animation: Color Table / State Table definition dialog, OK off until a property is checked");
        Check(pane.Contains("PlaceholderText = \"Enter binding\"") && pane.Contains("BindingUi.Edit"), "Value / Text: Enter binding box with ... (Binding dialog)");
        Check(Src("Editor", "DesignerWindow.cs").Contains("CommonControls (View Designer)") && Src("Editor", "ScreenCanvas.cs").Contains("VdObjects.Create(vd"), "Toolbox CommonControls section places View Designer objects");
        Check(Src("ScreenRenderer.cs").Contains("if (VdObjects.Of(o) is { } vd) { RenderVd(c, o, vd, up); return; }"), "renderer draws the View Designer look only for vd objects");
    }

    static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "src", "Directory.Build.props"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }
}
