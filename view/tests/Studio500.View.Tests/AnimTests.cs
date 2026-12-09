using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>anim: 0.4.13 Animations (plan section 11, entry 0.3.13; ET "Continue your development of our
/// View"). Color Table and State Table on every element, matching per View Designer Help 11.01 (first match wins, Default
/// otherwise, floats to 5 significant digits, ranges, quoted strings), Position and Size in a State Table, Designer preview
/// (not saved), Validate rules, read only (never a write target), VD blink timing (in systags), and the shipped projects
/// untouched. --render-test-anim drives the renderer.</summary>
static class AnimTests
{
    public static void Run(Action<bool, string> Check, string? projectsDir)
    {
        static VdObjects.AnimState St(string v, params (string K, string V)[] set)
            => new(v, set.ToDictionary(x => x.K, x => x.V, StringComparer.OrdinalIgnoreCase));
        static VdObjects.Animation Tab(string kind, string name, string value, string[] props, params VdObjects.AnimState[] states)
            => new(kind, name, value, props.ToList(), states.ToList());

        // ---- property lists
        var panelDef = VdObjects.CommonDef("panel");
        string Keys(VdObjects.Def d, string kind) => string.Join(",", VdObjects.Animatable(d, kind).Select(t => t.Prop.Key));
        Check(Keys(panelDef, VdObjects.StateTable) == "fillColor,fontColor,opacity,visible,x,y,w,h,angle", "panel State Table: FillColor, FontColor, Opacity, Visible, X, Y, Width, Height, Angle (" + Keys(panelDef, VdObjects.StateTable) + ")");
        Check(Keys(panelDef, VdObjects.ColorTable) == "fillColor,fontColor", "panel Color Table: colors only");
        Check(Keys(VdObjects.CommonDef("text"), VdObjects.StateTable) == "text,fontColor,opacity,visible,x,y,w,h,angle", "text: Text, FontColor and the common properties");
        Check(Keys(VdObjects.CommonDef("indicator"), VdObjects.ColorTable) == "fillColor,fontColor,labelColor", "indicator Color Table: FillColor, FontColor, LabelColor");
        Check(Keys(VdObjects.CommonDef("image"), VdObjects.ColorTable) == "" && Keys(VdObjects.CommonDef("image"), VdObjects.StateTable) == "imageName,opacity,visible,x,y,w,h,angle", "image: no colors; ImageName (0.4.14 picture per state), Opacity, Visible, Position and Size");
        Check(VdObjects.Animatable(VdObjects.Find("NumericDisplay")!, VdObjects.StateTable).Any(t => t.Prop.Key == "angle") && !VdObjects.Animatable(VdObjects.Find("NumericDisplay")!, VdObjects.StateTable).Any(t => t.Prop.Key == "access"),
            "CommonControl State Table includes Angle, never Access");
        var td = new JsonObject { ["id"] = "TextDisplay_001", ["type"] = "text", ["vd"] = "TextDisplay" };
        Check(VdObjects.DefFor(td).VdType == "TextDisplay" && VdObjects.DefFor(new JsonObject { ["type"] = "panel" }).ControlType == "panel", "DefFor: CommonControl definition, else the common one");

        // ---- matching (View Designer Help 11.01: first match wins; Default otherwise; floats to 5 significant digits)
        var m = Tab(VdObjects.StateTable, "StateTable_001", "N7:1", ["x"],
            St("1", ("x", "10")), St("1", ("x", "20")), St("10..20", ("x", "30")), St("1.23456", ("x", "40")), St("\"RUN\"", ("x", "50")), St("Stop", ("x", "60")), St("123456", ("x", "70")), St("-5..-1", ("x", "80")));
        Check(VdObjects.MatchIndex(m, (short)1) == 0, "two rows with value 1: the first wins (top to bottom)");
        Check(VdObjects.MatchIndex(m, true) == 0 && VdObjects.MatchIndex(m, false) == -1, "a bool reads as 1 / 0");
        Check(VdObjects.MatchIndex(m, 15) == 2 && VdObjects.MatchIndex(m, 10) == 2 && VdObjects.MatchIndex(m, 20.0) == 2 && VdObjects.MatchIndex(m, 21) == -1, "range 10..20 is inclusive (15, 10, 20 match; 21 does not)");
        Check(VdObjects.MatchIndex(m, 9.999999) == 2, "a float at the range edge matches at 5 significant digits (9.999999 = 10.000)");
        Check(VdObjects.MatchIndex(m, 1.234561) == 3 && VdObjects.MatchIndex(m, 1.23456f) == 3 && VdObjects.MatchIndex(m, 1.2344) == -1, "floats match to 5 significant digits (1.234561 matches 1.23456; 1.2344 does not)");
        Check(VdObjects.MatchIndex(m, 123457) == -1 && VdObjects.MatchIndex(m, 123456) == 6, "whole numbers compare exactly (123457 is not 123456)");
        Check(VdObjects.MatchIndex(m, "RUN") == 4 && VdObjects.MatchIndex(m, "run") == -1, "a quoted string matches exactly (RUN, not run)");
        Check(VdObjects.MatchIndex(m, "stop") == 5, "an unquoted word matches without regard to case (0.4.6 rule kept)");
        Check(VdObjects.MatchIndex(m, -3) == 7, "a negative range -5..-1 matches -3");
        Check(VdObjects.MatchIndex(m, null) == -1 && VdObjects.MatchIndex(m, 999) == -1, "no data or no row: Default (-1)");
        Check(VdObjects.SameAt5(0.000123456, 0.0001234561) && !VdObjects.SameAt5(1, 2) && !VdObjects.SameAt5(double.NaN, double.NaN), "SameAt5 basics");

        // ---- effective object on a classic panel (Color Table + State Table with Position and Size)
        var panel = new JsonObject { ["id"] = "p1", ["type"] = "panel", ["x"] = 40, ["y"] = 40, ["w"] = 200, ["h"] = 100, ["fillColor"] = "#334455" };
        VdObjects.WriteAnimations(panel,
        [
            Tab(VdObjects.ColorTable, "ColorTable_001", "N7:98", ["fillColor"], St("1", ("fillColor", "#c62828")), St("2", ("fillColor", "#2e7d32"))),
            Tab(VdObjects.StateTable, "StateTable_001", "N7:98", ["x", "w", "angle", "visible", "opacity"],
                St("3..5", ("x", "300"), ("w", "120"), ("angle", "0"), ("visible", "true"), ("opacity", "100")),
                St("6", ("x", "40"), ("w", "200"), ("angle", "45"), ("visible", "true"), ("opacity", "100")),
                St("7", ("x", "40"), ("w", "200"), ("angle", "0"), ("visible", "false"), ("opacity", "100")),
                St("8", ("x", "40"), ("w", "200"), ("angle", "0"), ("visible", "true"), ("opacity", "40"))),
        ]);
        var before = panel.ToJsonString();
        (JsonObject E, string K) Ev(object? v) => VdObjects.Evaluate(panel, _ => v);
        Check(ReferenceEquals(Ev(0).E, panel) && Ev(0).K == "-1,-1", "value 0: no row, Default, the object itself (key -1,-1)");
        Check((string?)Ev(1).E["fillColor"] == "#c62828" && Ev(1).K == "0,-1", "value 1: Color Table row 1 fill red");
        Check((double?)Ev(4).E["x"] == 300 && (double?)Ev(4).E["w"] == 120 && Ev(4).K == "-1,0", "value 4 (range 3..5): X 300, Width 120");
        Check((double?)Ev(6).E["angle"] == 45, "value 6: Angle 45");
        Check(Ev(7).E["visible"]?.GetValue<bool>() == false, "value 7: Visible false (a bool, not text)");
        Check((double?)Ev(8).E["opacity"] == 40, "value 8: Opacity 40");
        Check(VdObjects.Evaluate(panel, _ => throw new Exception("bad")).Key == "-1,-1", "a read error is no data (Default)");
        Check(panel.ToJsonString() == before, "evaluating never changes the saved object");
        var ro = (JsonObject)JsonNode.Parse(before)!;
        Check(JsonNode.DeepEquals(ro, panel) && VdObjects.ReadAnimations(ro).Count == 2 && VdObjects.ReadAnimations(ro)[1].States[0].Value == "3..5", "save and reload keeps both tables");
        var plain = new JsonObject { ["id"] = "q", ["type"] = "text" };
        VdObjects.WriteAnimations(plain, []);
        Check(!plain.ContainsKey(VdObjects.AnimKey), "no tables: no \"animations\" key is written (old files stay as they were)");

        // ---- Designer preview (memory only)
        Check(ReferenceEquals(VdObjects.EffectivePreview(panel), panel), "Designer: no preview picked shows Default (the object itself)");
        VdObjects.SetPreview(panel, "ColorTable_001", 1);
        Check((string?)VdObjects.EffectivePreview(panel)["fillColor"] == "#2e7d32" && panel.ToJsonString() == before, "Designer preview row 2: green fill; the file is unchanged");
        VdObjects.SetPreview(panel, "ColorTable_001", -1);
        Check(ReferenceEquals(VdObjects.EffectivePreview(panel), panel), "preview back to Default");
        VdObjects.ClearPreview(panel);

        // ---- read only: a table Value is a read, never a write target
        var lamp = new JsonObject { ["id"] = "lamp", ["type"] = "indicator", ["tag"] = "B3:0/2" };
        VdObjects.WriteAnimations(lamp, [Tab(VdObjects.ColorTable, "ColorTable_001", "B3:0/15", ["labelColor"], St("1", ("labelColor", "#ffeb3b")))]);
        Check(ScreenTags.Referenced(lamp).Contains("B3:0/15"), "B3:0/15 as a table Value is read (subscribed)");
        Check(!ScreenTags.WriteTargets(lamp).Contains("B3:0/15") && !ScreenTags.WriteTargets(panel).Contains("N7:98"), "a table Value is never a write target (B3:0/15, N7:98)");
        Check(ObjectBindings.Slots(lamp).Where(s => s.Where.StartsWith(VdObjects.AnimKey)).All(s => !s.Write), "animation binding slots are read slots");

        // ---- Validate
        var bad = new JsonObject { ["id"] = "bad", ["type"] = "panel", ["bindings"] = new JsonObject { ["Opacity"] = "N7:5" } };
        VdObjects.WriteAnimations(bad,
        [
            Tab(VdObjects.StateTable, "StateTable_001", "", ["opacity"], St("1", ("opacity", "::PLC.N7:9"))),
            Tab(VdObjects.ColorTable, "StateTable_001", "N7:1", ["x"], St("1", ("x", "5"))),
            Tab(VdObjects.StateTable, "StateTable_003", "N7:1", ["imageName"], St("1", ("imageName", "a.png"))),
        ]);
        var probs = VdObjects.Problems(bad).ToList();
        Check(probs.Any(p => p.Contains("StateTable_001 has no Value binding")), "Validate: a table with no Value binding");
        Check(probs.Any(p => p.Contains("Opacity is driven by StateTable_001 and also bound")), "Validate: a driven property that is also bound (VD: do not bind a property a table drives)");
        Check(probs.Any(p => p.Contains("state values cannot be bindings")), "Validate: a state value that is a binding");
        Check(probs.Any(p => p.Contains("two animations are named StateTable_001")), "Validate: duplicate table names");
        Check(probs.Any(p => p.Contains("is a Color Table but drives X")), "Validate: a Color Table that drives a non-color property");
        Check(probs.Any(p => p.Contains("drives imageName, which this element does not have")), "Validate: a property the element does not have");
        Check(!VdObjects.Problems(panel).Any(), "Validate: the good panel has no problems");

        // ---- shipped projects. Sample-Station has no tables. Sample-Station has 0.4.6 State Tables on CommonControls only (Text
        // Display, Button), with whole-number state values and color / text properties, so the 0.4.13 additions (floats,
        // ranges, quoted strings, Position and Size, classic-element layer) cannot change how they draw. Classic objects
        // carry no tables, so they all take the unchanged render path.
        if (projectsDir is not null)
            foreach (var name in new[] { "Sample-Station" })
            {
                var dir = Path.Combine(projectsDir, name);
                if (!Directory.Exists(dir)) { Check(false, $"{name}: folder not found at {dir}"); continue; }
                var files = Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories);
                int objs = 0, animated = 0; bool ok = true; var why = new List<string>();
                foreach (var f in files)
                {
                    if (JsonNode.Parse(File.ReadAllText(f)) is not JsonObject root || root["objects"] is not JsonArray arr) continue;
                    foreach (var o in arr.OfType<JsonObject>())
                    {
                        objs++;
                        if (!VdObjects.HasAnimations(o)) { if (!ReferenceEquals(VdObjects.Evaluate(o, _ => 1).Effective, o) || !ReferenceEquals(VdObjects.EffectivePreview(o), o)) ok = false; continue; }
                        animated++;
                        if (VdObjects.Of(o) is null) { ok = false; why.Add($"{o["id"]} is not a CommonControl"); }
                        foreach (var an in VdObjects.ReadAnimations(o))
                        {
                            if (an.Props.Any(k => k is "x" or "y" or "w" or "h" or "angle" or "opacity" or "visible")) { ok = false; why.Add($"{o["id"]} {an.Name} drives position/size/visibility"); }
                            if (an.States.Any(st => !int.TryParse(st.Value, out _))) { ok = false; why.Add($"{o["id"]} {an.Name} has a non-integer state value"); }
                        }
                        if (!ReferenceEquals(VdObjects.EffectivePreview(o), o)) ok = false;
                    }
                }
                Check(ok && objs > 0, $"{name}: {files.Length} JSON files, {objs} screen objects, {animated} with 0.4.6 State Tables (CommonControls, whole-number values, colors and text only); Designer shows Default {string.Join("; ", why)}");
            }
    }
}
