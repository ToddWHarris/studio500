using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>v03126: 0.3.12.6 unit checks (color palette, security defaults, press visual, nav/popup lists,
/// stale .s5l lookup, title strip, U5b press/indicator/textFromTag validation and jump).</summary>
static class V03126Tests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        Colors(Check);
        Security(Check);
        PressVisual(Check);
        NavLists(Check);
        S5lLookup(Check, projectFolder);
        Header(Check);
        TagValidate(Check);
    }

    static void Colors(Action<bool, string> Check)
    {
        Check(ColorPalette.TryParse("#16A34A", out var r, out var g, out var b) && r == 0x16 && g == 0xA3 && b == 0x4A, "parse #16A34A");
        Check(ColorPalette.TryParse("dc2626", out r, out g, out b) && r == 0xDC && g == 0x26 && b == 0x26, "parse RRGGBB without hash");
        Check(ColorPalette.TryParse("#fff", out r, out g, out b) && r == 255 && g == 255 && b == 255, "parse #RGB");
        Check(ColorPalette.Normalize("  #22c55e  ") == "#22C55E", "normalize lower hex to #RRGGBB");
        Check(ColorPalette.Normalize("   ") == "", "blank normalizes to empty (Clear / Default)");
        Check(ColorPalette.Normalize("nope") is null, "invalid hex is null");
        Check(ColorPalette.Format(1, 2, 3) == "#010203", "format pads hex");
        Check(ColorPalette.Industrial.Any(s => s.Name == "Run Green" && s.Hex == "#16A34A"), "industrial swatch Run Green");
        Check(ColorPalette.Industrial.Any(s => s.Name == "Fault / Stop Red" && s.Hex == "#DC2626"), "industrial swatch Fault / Stop Red");
        Check(ColorPalette.Standard.Count == ColorPalette.StandardColumns * ColorPalette.StandardRows, "standard palette is 8 x 5");
    }

    static void Security(Action<bool, string> Check)
    {
        Check(WidgetSecurity.NewPlacementMinRole == 0, "new placements default to minRole 0 (None)");
        var btn = new JsonObject { ["type"] = "button" };
        Check(WidgetSecurity.EffectiveMinRole(btn) == 1, "missing minRole on an existing button is still Operator (1)");
        var num = new JsonObject { ["type"] = "numericInput" };
        Check(WidgetSecurity.EffectiveMinRole(num) == NumericInputs.DefaultMinRole, "missing minRole on a Numeric Input is still Maintenance (2)");
        btn["minRole"] = 0;
        Check(WidgetSecurity.EffectiveMinRole(btn) == 0, "explicit minRole 0 is None");
        Check(!WidgetSecurity.RequiresPin(0, 0), "minRole 0 never requires a PIN, even at View");
        Check(WidgetSecurity.RequiresPin(2, 1), "minRole 2 still requires a PIN below Maintenance");
        Check(!WidgetSecurity.RequiresPin(2, 2), "minRole 2 does not prompt at Maintenance");
        Check(!WidgetSecurity.RequiresPin(1, 0, disabled: true), "a disabled button does not prompt");
        var roles = WidgetSecurity.RoleChoices([
            new RoleDef { Level = 0, Name = "View" },
            new RoleDef { Level = 1, Name = "Operator" },
            new RoleDef { Level = 2, Name = "Maintenance" }
        ]);
        Check(roles[0] is (0, "None (no login required)"), "role dropdown starts with None (no login required)");
        Check(roles.All(r => r.Label != "View"), "View is not listed twice as a zero-level role");
        Check(roles.Any(r => r.Level == 1 && r.Label == "Operator") && roles.Any(r => r.Level == 2), "Operator and Maintenance remain available");
    }

    static void PressVisual(Action<bool, string> Check)
    {
        Check(ButtonPress.CanAnimate(disabled: false, minRole: 0, userRole: 0), "unbound / no-security button can animate");
        Check(!ButtonPress.CanWrite(disabled: false, commsGood: false, userRole: 0, minRole: 0, windowOpen: true, plcOk: true),
            "offline button cannot write (no fabricated write)");
        Check(ButtonPress.CanAnimate(disabled: false, minRole: 0, userRole: 0) && !ButtonPress.CanWrite(false, false, 0, 0, true, true),
            "offline Test Run still animates but does not write");
        Check(!ButtonPress.CanAnimate(disabled: false, minRole: 2, userRole: 0), "a secured button does not animate until the PIN succeeds");
        var st = new ButtonPressState();
        st.Down(1000);
        Check(st.Inset && st.Pressed, "Down enters the pressed inset state");
        Check(st.RemainingHold(1100, 250) == 150, "holdMs 250 leaves 150 ms after 100 ms");
        Check(st.Up(1100, 250) == 150 && st.Pressed, "early release keeps the inset until holdMs elapses");
        st.HoldElapsed();
        Check(!st.Pressed && !st.Inset, "after holdMs the bevel returns to raised");
        st.Down(2000);
        Check(st.Up(2300, 250) == 0 && !st.Pressed, "a press held longer than holdMs clears on release");
    }

    static void NavLists(Action<bool, string> Check)
    {
        var screens = new[]
        {
            new ScreenDef { Id = "alarms", Title = "ALARMS", Number = 2, Kind = "screen" },
            new ScreenDef { Id = "overview", Title = "OVERVIEW", Number = 1, Kind = "screen" },
            new ScreenDef { Id = "confirm", Title = "CONFIRM", Kind = "popup" },
            new ScreenDef { Id = "pin", Title = "ENTER PIN", Kind = "popup" }
        };
        var nav = ScreenPickList.Screens(screens, null);
        Check(nav[0] is ("", ScreenPickList.NoneLabel), "Navigate list starts with (none)");
        Check(nav[1].Label.StartsWith("1 - OVERVIEW", StringComparison.Ordinal) && nav[2].Label.StartsWith("2 - ALARMS", StringComparison.Ordinal),
            "screens are sorted by number and labeled 'N - TITLE'");
        Check(nav.All(x => x.Id != "confirm"), "popups are not in the Navigate list");
        var missing = ScreenPickList.Screens(screens, "legacy-scr");
        Check(missing[^1] is ("legacy-scr", "legacy-scr (missing)"), "unknown screen id is kept as <id> (missing)");

        var pops = ScreenPickList.Popups(screens, null);
        Check(pops[0] is ("", ScreenPickList.NoneLabel), "Open popup list starts with (none)");
        Check(pops.Any(x => x is ("confirm", "CONFIRM (confirm)")) && pops.Any(x => x is ("pin", "ENTER PIN (pin)")),
            "popups are labeled 'TITLE (id)'");
        var popMissing = ScreenPickList.Popups(screens, "old-pop");
        Check(popMissing[^1] is ("old-pop", "old-pop (missing)"), "unknown popup id is kept as <id> (missing)");

        var o = new JsonObject { ["type"] = "button", ["id"] = "btnGo" };
        EventActions.Set(o, "click", "navigate", "screen", "overview");
        Check(EventActions.Get(o, "click", "navigate", "screen") == "overview", "selecting a screen sets the navigate id");
        EventActions.Set(o, "click", "navigate", "screen", "");
        Check(EventActions.Get(o, "click", "navigate", "screen") is null && o["events"] is null, "(none) clears the navigate action");
        EventActions.Set(o, "click", "openPopup", "popup", "confirm");
        Check(EventActions.Get(o, "click", "openPopup", "popup") == "confirm", "selecting a popup sets the popup id");
        EventActions.Set(o, "click", "openPopup", "popup", "");
        Check(EventActions.Get(o, "click", "openPopup", "popup") is null, "(none) clears the popup action");
    }

    static void S5lLookup(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-s5l-lookup-" + Guid.NewGuid().ToString("N")[..8]);
        var projects = Path.Combine(root, "Bartlow", "Projects");
        var machineDir = Path.Combine(projects, "Plant", "MACHINE-1_261110");
        var original = Path.Combine(projects, "Plant", "original", "MACHINE-1_261110");
        Directory.CreateDirectory(machineDir);
        Directory.CreateDirectory(original);
        var view = Path.Combine(root, "viewproj");
        Directory.CreateDirectory(view);
        const string name = "MACHINE-1_261110.s5l";
        var active = Path.Combine(machineDir, name);
        var staleOrig = Path.Combine(original, name);
        File.WriteAllBytes(active, [1, 2, 3, 4]);
        File.WriteAllBytes(staleOrig, [9, 9, 9, 9]);
        var proj = NewProject.Create(new NewProjectOptions { Name = "Lookup26", Location = view, EndpointHost = "127.0.0.1", EndpointPort = 44878 });
        proj.Station.PlcProjectFile = "/home/user/Bartlow/Logic/" + name;
        var resolved = PlcLink.ResolvePath(proj, [projects]);
        Check(resolved is not null && File.Exists(resolved), "stale /home/user/Bartlow/Logic/<name>.s5l resolves to a real file");
        Check(string.Equals(resolved, Path.GetFullPath(active), StringComparison.OrdinalIgnoreCase),
            "prefers the non-original working copy under Projects/Plant: " + resolved);
        Check(!string.Equals(resolved, Path.GetFullPath(staleOrig), StringComparison.OrdinalIgnoreCase),
            "does not pick the original/ copy when a working copy exists");

        var nearbyLogic = Path.Combine(Path.GetDirectoryName((proj.SourceFolder ?? "").TrimEnd('/')) ?? view, "Logic");
        // Also: a sibling Logic/ next to the project folder should win over Projects when it exists? Nearby is searched first
        // and collected together with extra roots, then scored. A nearby Logic/ file should score +5 and also be preferred
        // if we put one there. Coverage for nearby is enough via FindByFileName in a second tree:
        var nearRoot = Path.Combine(root, "machine");
        var nearView = Path.Combine(nearRoot, "View");
        var nearLogic = Path.Combine(nearRoot, "Logic");
        Directory.CreateDirectory(nearView);
        Directory.CreateDirectory(nearLogic);
        var nearFile = Path.Combine(nearLogic, "MACHINE-9.s5l");
        File.WriteAllBytes(nearFile, [5, 5, 5]);
        var p2 = NewProject.Create(new NewProjectOptions { Name = "Near26", Location = nearView, EndpointHost = "127.0.0.1", EndpointPort = 44878 });
        p2.S5vPath = Path.Combine(nearView, "Near26.s5v");
        p2.Station.PlcProjectFile = "/home/user/Bartlow/Logic/MACHINE-9.s5l";
        var nearResolved = PlcLink.ResolvePath(p2, []);
        Check(nearResolved is not null && string.Equals(nearResolved, Path.GetFullPath(nearFile), StringComparison.OrdinalIgnoreCase),
            "stale path also resolves from a sibling Logic/ folder of the opened project");

        if (!string.IsNullOrWhiteSpace(projectFolder) && Directory.Exists(projectFolder))
        {
            var stationPath = Path.Combine(projectFolder, "station.json");
            if (File.Exists(stationPath))
            {
                var json = File.ReadAllText(stationPath);
                Check(!json.Contains("/home/user/Bartlow/Logic", StringComparison.Ordinal),
                    "repo Sample-Station station.json has no hardcoded /home/user/Bartlow/Logic path");
            }
        }

        try { Directory.Delete(root, true); } catch { }
    }

    static void Header(Action<bool, string> Check)
    {
        const string station = "PLANT STA 10 LEFT";
        const string screen = "OVERVIEW";
        foreach (var testRun in new[] { false, true })
        foreach (var width in new[] { TitleStripLayout.Width, TitleStripLayout.WidthNarrow })
        {
            var lay = TitleStripLayout.Compute(testRun, width);
            var why = TitleStripLayout.Overlap(lay);
            Check(why is null, $"title strip has no overlap or clip width={width} testRun={testRun}" + (why is null ? "" : ": " + why));
            Check(lay.Back.W is >= 32 and <= 36 && lay.Forward.W is >= 32 and <= 36,
                $"Back/Forward are compact arrow slots (32-36 px) width={width} testRun={testRun} (back={lay.Back.W})");
            Check(lay.Name.Y < lay.Title.Y && Math.Abs(lay.Name.X - lay.Title.X) < 0.5 && lay.Name.Bottom <= lay.Title.Y + 0.5,
                $"station name is stacked above the screen title width={width} testRun={testRun}");
            Check(TitleStripLayout.TitleFits(lay, station, screen),
                $"'{station}' and '{screen}' fit without truncation width={width} testRun={testRun} (nameW={lay.Name.W}, titleW={lay.Title.W})");
            Check(lay.Why.Right + TitleStripLayout.Gap <= lay.Back.X && lay.Forward.Right + TitleStripLayout.Gap <= lay.Help.X,
                $"gaps around the arrow buttons width={width} testRun={testRun}");
        }
    }

    static void TagValidate(Action<bool, string> Check)
    {
        var bad = "::PLC.B3:45.ac";
        var anal = Binding.Analyze(bad);
        Check(anal.Kind == BindingKind.Invalid, "::PLC.B3:45.ac is Invalid");
        Check(anal.Error is not null && anal.Error.Contains(".AC", StringComparison.OrdinalIgnoreCase),
            "::PLC.B3:45.ac error mentions .AC (got " + anal.Error + ")");
        Check(anal.Error is null || !anal.Error.Contains("unexpected character", StringComparison.OrdinalIgnoreCase),
            "::PLC.B3:45.ac is not Expr unexpected character ':'");

        var root = Path.Combine(Path.GetTempPath(), "studio500-view-v03126-val-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            var proj = NewProject.Create(new NewProjectOptions { Name = "Val26", Location = root, EndpointHost = "127.0.0.1", EndpointPort = 44878 });
            var screen = proj.Screens.First(s => !s.IsPopup).Def;
            var press = new JsonObject { ["id"] = "btnPress", ["type"] = "button", ["x"] = 10, ["y"] = 10, ["w"] = 120, ["h"] = 48, ["text"] = "GO" };
            PressEvents.SetTag(press, bad);
            Check(PressEvents.Tag(press) == bad, "Press tag (write) commits ::PLC.B3:45.ac to the model");
            screen.Objects.Add(press);

            var ind = new JsonObject { ["id"] = "btnInd", ["type"] = "button", ["x"] = 10, ["y"] = 70, ["w"] = 120, ["h"] = 48, ["indicatorTag"] = bad };
            Check((string?)ind["indicatorTag"] == bad, "Indicator tag commits ::PLC.B3:45.ac to the model");
            screen.Objects.Add(ind);

            var txt = new JsonObject { ["id"] = "btnTxt", ["type"] = "button", ["x"] = 10, ["y"] = 130, ["w"] = 120, ["h"] = 48, ["textFromTag"] = bad };
            Check((string?)txt["textFromTag"] == bad, "Text from tag commits ::PLC.B3:45.ac to the model");
            screen.Objects.Add(txt);

            var ids = proj.Screens.Select(s => s.Def.Id).ToList();
            var report = proj.Validate();
            foreach (var (id, label) in new[] { ("btnPress", "Press tag (write)"), ("btnInd", "Indicator tag"), ("btnTxt", "Text from tag") })
            {
                var row = report.Errors.FirstOrDefault(e => e.Contains(id, StringComparison.Ordinal) &&
                    (e.Contains(".AC", StringComparison.OrdinalIgnoreCase) || e.Contains(bad, StringComparison.OrdinalIgnoreCase)));
                Check(row is not null, label + " produces a Validate ERROR for ::PLC.B3:45.ac (errors: " + string.Join(" | ", report.Errors) + ")");
                if (row is null) continue;
                var jump = DiagnosticTarget.Parse(row, ids);
                Check(jump.Page == "screen" && jump.Screen == screen.Id && jump.Object == id,
                    label + " click-to-jump selects " + id + " on " + screen.Id + " (got page=" + jump.Page + " screen=" + jump.Screen + " object=" + jump.Object + " row=" + row + ")");
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
