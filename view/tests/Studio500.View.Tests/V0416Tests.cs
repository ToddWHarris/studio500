using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>v0416: View 0.4.16 the expanded offline Help (about, topics confirmed).
/// The Help library parses and has no problems, the five confirmed topic areas and one topic per View Designer element exist,
/// the element topics list every property the Properties pane has, contextual help maps each page and element to its topic,
/// search and See also work, and the numbers and rules the text states are checked against the code and the two shipped projects
/// (never-write lists, popup sizes, PIN digits, preset and float ranges, animation matching and limits). No UI, no PLC, no socket.
/// Usage: Studio500.View.Tests v0416 [projectsFolder]</summary>
static class V0416Tests
{
    public static void Run(Action<bool, string> Check, string projects)
    {
        var all = HelpLibrary.All;
        var problems = HelpLibrary.Problems();
        Check(problems.Count == 0, "Help library self check has no problems" + (problems.Count == 0 ? "" : ": " + string.Join("; ", problems.Take(5))));
        Check(all.Count >= 40, $"{all.Count} topics");
        foreach (var cat in new[] { "Getting started", "Tag browser", "Pop-ups", "Security and roles", "Animations" })
            Check(HelpLibrary.InCategory(cat).Count() >= 4, $"area {cat} has {HelpLibrary.InCategory(cat).Count()} topics (the owner's confirmed list)");
        Check(HelpLibrary.Find("about") is { } ab && ab.PlainText().Contains("No Rockwell text or artwork is used"), "the existing About is kept as a topic");

        // ---- parser
        var t = HelpLibrary.Parse("=== x-1 | Getting started | Title one\nsee: a b\nkeys: foo bar\nFirst para\nwraps here.\n\n# Head\n- bullet\n1. step one\n2. step two\n> a note\n| key | value text |\n| k2 | v2 |\n=== x-2 | About | Two\nBody\n");
        Check(t.Count == 2 && t[0].Id == "x-1" && t[0].See.SequenceEqual(["a", "b"]) && t[0].Keywords == "foo bar", "parser: ids, see-also and keywords");
        Check(t[0].Blocks[0] is { Kind: HelpBlockKind.Paragraph, Text: "First para wraps here." }, "parser: a paragraph joins its lines");
        Check(t[0].Blocks.Select(b => b.Kind).SequenceEqual([HelpBlockKind.Paragraph, HelpBlockKind.Heading, HelpBlockKind.Bullet, HelpBlockKind.Step, HelpBlockKind.Step, HelpBlockKind.Note, HelpBlockKind.TableRow, HelpBlockKind.TableRow]), "parser: headings, bullets, numbered steps, notes and table rows");
        Check(t[0].Blocks[4].Number == 2 && t[0].Blocks[6].Cells!.SequenceEqual(["key", "value text"]), "parser: step numbers and table cells");
        Check(Throws(() => HelpLibrary.Parse("=== only-two | parts\n")), "parser: a bad topic line is refused");
        Check(Throws(() => HelpLibrary.Parse("=== x | About | T\n@props NoSuchElement\n")), "parser: @props of an unknown element is refused");

        // ---- one topic per element, with every property of the Properties pane
        foreach (var d in VdObjects.All)
        {
            var topic = HelpLibrary.Find("el-" + d.VdType);
            Check(topic is not null && topic.Category == "Graphic elements", $"{d.VdType}: has its own topic");
            if (topic is null) continue;
            var text = topic.PlainText();
            var missing = d.Groups.SelectMany(g => g.Props).Where(p => !text.Contains(p.SubGroup is null ? p.Name : p.SubGroup + " " + p.Name)).Select(p => p.Name).ToList();
            Check(missing.Count == 0, $"{d.VdType}: the topic lists all {d.Groups.Sum(g => g.Props.Count)} properties" + (missing.Count == 0 ? "" : " (missing " + string.Join(", ", missing) + ")"));
            Check(d.Groups.SelectMany(g => g.Props).All(p => HelpProperties.Describe(d, p).Length > 15), $"{d.VdType}: every property has a sentence of its own");
            Check(text.Contains("Required security"), $"{d.VdType}: the Security group explains Required security");
        }

        // ---- contextual help
        string Ctx(string? page, string? vd = null, string? type = null, string? id = null, bool popup = false) => HelpLibrary.TopicFor(page, vd, type, id, popup);
        Check(VdObjects.All.All(d => Ctx("canvas", d.VdType, d.ControlType) == "el-" + d.VdType), "F1 on each View Designer element opens its topic");
        Check(Ctx("canvas", null, "indicator") == "el-classic" && Ctx("canvas", null, "image") == "el-classic", "F1 on an older element opens the older elements topic");
        Check(Ctx("canvas") == "gs-screens" && Ctx("canvas", null, null, "Main", popup: true) == "pu-overview", "F1 on a screen or a popup canvas");
        Check(Ctx("canvas", null, null, "pin", true) == "pu-pin" && Ctx("canvas", null, null, "confirm", true) == "pu-confirm", "F1 on the pin and confirm popups opens their topics");
        Check(new[] { ("tags", "tb-overview"), ("tagdb", "tb-tagdb"), ("whitelist", "sec-never"), ("users", "sec-users"), ("events", "gs-events"), ("station", "gs-station"), ("screenselect", "gs-screens"), ("help", "gs-screens"), ("welcome", "gs-overview") }.All(x => Ctx(x.Item1) == x.Item2), "F1 on each Designer page");
        Check(new[] { "canvas", "tags", "tagdb", "whitelist", "users", "events", "station", "screenselect", "help", "alarms", "states", "images", "welcome", null }.All(p => HelpLibrary.Find(Ctx(p)) is not null), "every page maps to a topic that exists");

        // ---- search
        Check(HelpLibrary.Search("").Count == all.Count, "search with nothing typed lists every topic");
        Check(HelpLibrary.Search("float").Any(x => x.Id == "sec-float") && HelpLibrary.Search("FLOAT")[0].Id == HelpLibrary.Search("float")[0].Id, "search finds the Float topic and ignores case");
        Check(HelpLibrary.Search("keypad pin").Any(x => x.Id == "pu-pin") && HelpLibrary.Search("zzzzqq").Count == 0, "search needs every word");
        Check(HelpLibrary.Search("never-write").Any(x => x.Id == "sec-never"), "search finds the never-write topic");

        // ---- content rules
        Check(all.All(x => !x.PlainText().Contains('\u2014') && !x.PlainText().Contains('\u2013')), "no em dash or en dash in any topic");
        Check(all.All(x => !System.Text.RegularExpressions.Regex.IsMatch(x.PlainText(), @"(?<!\d)(\d)\1{3}(?!\d)|(?<!\d)1234(?!\d)")), "no topic prints an example PIN");
        Check(all.All(x => !x.PlainText().Contains("EBPro", StringComparison.OrdinalIgnoreCase)), "no topic names EBPro (not a reference)");
        Check(all.All(x => !x.PlainText().Contains("http", StringComparison.OrdinalIgnoreCase) && !x.PlainText().Contains("www.", StringComparison.OrdinalIgnoreCase)), "no web address anywhere (Help is offline)");
        var asm = typeof(HelpLibrary).Assembly;
        Check(new[] { "getting-started", "tag-browser", "popups", "security", "animations", "elements" }.All(f => asm.GetManifestResourceNames().Contains($"Studio500.View.Help.{f}.txt")), "the Help text ships inside the assembly (no file or network needed)");

        // ---- the never-write list, against both shipped projects
        var neverText = HelpLibrary.Find("sec-never")!.PlainText();
        Check(neverText.Contains("empty list") && !neverText.Contains("B3:0/5"), "the never-write topic says a new project starts with an empty list and names no plant address");
        foreach (var name in new[] { "Sample-Station" })
        {
            var sp = StationProject.Open(Path.Combine(projects, name));
            var pol = new WritePolicy(sp);
            Check(sp.Station.NeverWrite.Count > 0 && sp.Station.NeverWrite.All(a => pol.Check(a, 3) is string w && w.Contains("never-write")), $"{name}: an Engineer is refused on each address of its never-write list: {string.Join(", ", sp.Station.NeverWrite)}");
            // popups: sizes the Help states
            Check(sp.Screens["pin"].Width == 560 && sp.Screens["pin"].Height == 520 && sp.Screens["confirm"].Width == 560 && sp.Screens["confirm"].Height == 320, $"{name}: pin is 560 by 520 and confirm 560 by 320, as the Help says");
            Check(sp.Screens["pin"].Objects.Count == 15 && sp.Screens["confirm"].Objects.Count == 3, $"{name}: pin has 15 objects and confirm 3");
        }
        var pinText = HelpLibrary.Find("pu-pin")!.PlainText();
        Check(pinText.Contains("560 by 520") && pinText.Contains($"Up to {SecurityPopups.MaxPinDigits} digits") && SecurityPopups.MaxPinDigits == 8, "pin topic: size and the 8 digit limit match the code");
        Check(HelpLibrary.Find("pu-confirm")!.PlainText().Contains("560 by 320"), "confirm topic: size");

        // ---- write rules the Security topics state
        var s1 = StationProject.Open(Path.Combine(projects, "Sample-Station"));
        var pol1 = new WritePolicy(s1);
        Check(HardWriteGuard.Check("I:0.0/0") is not null && HardWriteGuard.Check("O:0.0/0") is not null && HardWriteGuard.Check("S:1/5") is not null, "files I, O and S are never written");
        Check(HardWriteGuard.Check("T4:3.ACC") is not null && HardWriteGuard.Check("T4:3/DN") is not null && HardWriteGuard.Check("C5:3.ACC") is not null, "timer and counter .ACC and status bits are never written");
        Check(HardWriteGuard.CheckValue("T4:3.PRE", -1) is not null && HardWriteGuard.CheckValue("T4:3.PRE", 1.5) is not null && HardWriteGuard.CheckValue("T4:3.PRE", 32768) is not null && HardWriteGuard.CheckValue("T4:3.PRE", 32767) is null && PlcLinkOptions.PresetMax == 32767, ".PRE takes a whole number from 0 to 32767");
        Check(HardWriteGuard.CheckValue("F8:0", 4e38) is not null && HardWriteGuard.CheckValue("F8:0", double.NaN) is not null && HardWriteGuard.CheckValue("F8:0", 1.5) is null && Math.Abs(HardWriteGuard.FloatMax - 3.4028e38) < 1e34, "a float must be finite and inside +/-3.4028E+38");
        Check(PlcLinkOptions.PresetMinRole == 2, "a preset made writable starts at Min role 2 (Maintenance)");
        Check(pol1.Check("N7:99", 3) is not null, "an address not in tags.json is refused");
        Check(StationDefaults.For("X", "X").AutoLogoutMinutes == 10 && HelpLibrary.Find("sec-logon")!.PlainText().Contains("10 minutes"), "auto log off is 10 minutes by default, as the Help says");
        Check(WidgetSecurity.MinRoleChoices(s1.Station.Roles).Select(c => c.Label).SequenceEqual(["None / View (0)", "Operator (1)", "Maintenance (2)", "Engineer (3)"]), "Min role labels match the Help");
        Check(WidgetSecurity.RequiredSecurityChoices(s1.Station.Roles).Select(c => c.Label).SequenceEqual(["None (0)", "Operator (1)", "Maintenance (2)", "Engineer (3)"]), "screen and popup Required security labels match the Help");
        Check(WidgetSecurity.RoleChoices(s1.Station.Roles)[0].Label == "None (no login required)", "element Required security first choice matches the Help");

        // ---- popup property defaults the Pop-ups topic states
        var blank = new ScreenDef { Id = "p" };
        Check(PopupLayout.Modal(blank) && !PopupLayout.CloseOnOutsideTap(blank) && PopupLayout.ShowCloseButton(blank) && PopupLayout.ShowTitleBar(blank) && PopupLayout.Centered(blank) && PopupLayout.BorderThickness(blank) == 1, "popup defaults: Modal on, Close on outside tap off, close button and title bar on, Centered on, border 1");
        Check(PopupLayout.BorderThickness(new ScreenDef { Id = "p", BorderThickness = 99 }) == 12 && PopupLayout.BorderThickness(new ScreenDef { Id = "p", BorderThickness = -3 }) == 0, "popup border thickness is held to 0 to 12");

        // ---- animation rules the Animations topics state
        VdObjects.Animation Anim(params string[] values) => new(VdObjects.StateTable, "T", "::PLC.N7:0", ["text"], values.Select(v => new VdObjects.AnimState(v, new Dictionary<string, string> { ["text"] = v })).ToList());
        var a1 = Anim("3", "10..20", "\"RUN\"", "stop", "1.5");
        Check(VdObjects.MatchIndex(a1, 3) == 0 && VdObjects.MatchIndex(a1, 4) == -1, "a whole number matches exactly");
        Check(VdObjects.MatchIndex(a1, 10) == 1 && VdObjects.MatchIndex(a1, 15) == 1 && VdObjects.MatchIndex(a1, 20) == 1 && VdObjects.MatchIndex(a1, 21) == -1, "a range low..high includes both ends");
        Check(VdObjects.MatchIndex(a1, "RUN") == 2 && VdObjects.MatchIndex(a1, "run") == -1, "a quoted word matches exactly, capitals respected");
        Check(VdObjects.MatchIndex(a1, "STOP") == 3 && VdObjects.MatchIndex(a1, "Stop") == 3, "a word without quotes ignores capitals");
        Check(VdObjects.MatchIndex(a1, 1.50001) == 4 && VdObjects.MatchIndex(a1, 1.6) == -1, "a decimal matches to 5 significant digits");
        Check(VdObjects.MatchIndex(Anim("0", "1"), true) == 1 && VdObjects.MatchIndex(Anim("0", "1"), false) == 0, "a bit reads as 1 and 0");
        Check(VdObjects.MatchIndex(a1, null) == -1, "no data matches no row (the Default shows)");
        Check(VdObjects.MatchIndex(Anim("0..100", "5"), 5) == 0, "the first row that matches wins");
        var obj = new JsonObject { ["id"] = "B1", ["type"] = "button", ["text"] = "x" };
        var tooMany = Anim(Enumerable.Range(0, 2501).Select(i => i.ToString()).ToArray());
        VdObjects.WriteAnimations(obj, [tooMany]);
        Check(VdObjects.AnimationProblems(obj).Any(p => p.Contains("2500")), "more than 2500 states is a Validate error");
        var colorOnText = Anim("0"); colorOnText = colorOnText with { Kind = VdObjects.ColorTable };
        VdObjects.WriteAnimations(obj, [colorOnText]);
        Check(VdObjects.AnimationProblems(obj).Any(p => p.Contains("Color Table")), "a Color Table that drives a non-color property is a Validate error");
        VdObjects.WriteAnimations(obj, [Anim("0") with { Value = "" }]);
        Check(VdObjects.AnimationProblems(obj).Any(p => p.Contains("no Value binding")), "a table with no Value binding is a Validate error");
        VdObjects.WriteAnimations(obj, [Anim("0"), Anim("1")]);
        Check(VdObjects.AnimationProblems(obj).Any(p => p.Contains("two animations are named")), "two tables with one name is a Validate error");
        Check(VdObjects.NextTableName(new JsonObject(), VdObjects.ColorTable) == "ColorTable_001" && VdObjects.NextTableName(new JsonObject(), VdObjects.StateTable) == "StateTable_001", "table names start at ColorTable_001 and StateTable_001");

        // ---- the PIN popup text: validation rules
        var pin = new ScreenDef { Id = SecurityPopups.PinId, Objects = [new JsonObject { ["id"] = "x", ["type"] = "button" }] };
        Check(SecurityPopups.Problems(pin).Any(), "a pin popup with objects but no PIN Enter or PIN Key is a Validate error");
    }

    static bool Throws(Action a) { try { a(); return false; } catch { return true; } }
}
