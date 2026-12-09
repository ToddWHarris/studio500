using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>v03125: 0.3.12.5 unit checks (U5b Analyze, chrome, multi-state, history, help, hold, folders, numbering).</summary>
static class V03125Tests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        Analyze(Check);
        Chrome(Check);
        States(Check);
        History(Check);
        Help(Check);
        Folders(Check, projectFolder);
        Numbers(Check);
        Layout(Check);
    }

    static void Analyze(Action<bool, string> Check)
    {
        var a = Binding.Analyze("::PLC.C5:3.AC");
        Check(a.Kind == BindingKind.Invalid, "U5b ::PLC.C5:3.AC is Invalid");
        Check(a.Error is not null && a.Error.Contains(".AC", StringComparison.OrdinalIgnoreCase), "U5b error mentions .AC (got " + a.Error + ")");
        Check(a.Error is not null && a.Error.Contains("counter", StringComparison.OrdinalIgnoreCase), "U5b error is the SLC counter subfield message (got " + a.Error + ")");
        Check(a.Error is null || !a.Error.Contains("unexpected character", StringComparison.OrdinalIgnoreCase), "U5b is not Expr unexpected character ':'");
        var acc = Binding.Analyze("::PLC.C5:3.ACC");
        Check(acc.Kind == BindingKind.Plc, "valid ::PLC.C5:3.ACC is Plc");
    }

    static void Chrome(Action<bool, string> Check)
    {
        var blank = new JsonObject { ["type"] = "button" };
        Check(ButtonChrome.BorderThickness(blank) == 2, "missing borderThickness defaults to 2");
        Check(ButtonChrome.CornerRadius(blank) == 6, "missing cornerRadius defaults to 6");
        Check(ButtonChrome.Bevel3d(blank), "missing bevel3d defaults to true");
        Check(ButtonChrome.HoldMs(blank) == 0, "missing holdMs on existing button is 0");
        Check(ButtonChrome.NewMomentaryHoldMs == 250, "new momentary hold default is 250");
        Check(ButtonChrome.SnapHold(40) == 50 && ButtonChrome.SnapHold(200) == 250 && ButtonChrome.SnapHold(0) == 0, "hold snaps to 0/50/100/250/500");
        blank["borderThickness"] = 99;
        Check(ButtonChrome.BorderThickness(blank) == 12, "border thickness clamps to 12");
        blank["style3d"] = "flat";
        Check(!ButtonChrome.Bevel3d(blank), "style3d=flat turns bevel off");
    }

    static void States(Action<bool, string> Check)
    {
        var o = new JsonObject { ["type"] = "button" };
        Check(ButtonStates.StateCount(o) == 1 && ButtonStates.Read(o).Count == 0, "no buttonStates array is a plain button");
        ButtonStates.Write(o, ButtonStates.EnsureCount([], 3));
        Check(ButtonStates.StateCount(o) == 3 && ButtonStates.Read(o)[2].Value == 2, "EnsureCount 3 writes values 0,1,2");
        Check(ButtonStates.ResolveIndex(ButtonStates.Read(o), 2) == 2, "integer word 2 selects state 2");
        Check(ButtonStates.ResolveIndex(ButtonStates.Read(o), 99) == 0, "unmatched value falls back to state 0");
        Check(ButtonStates.ToInt(true) == 1 && ButtonStates.ToInt(false) == 0, "bit 0/1 maps to integer");
        var blink = new ButtonStateRow(1, "On", null, null, true);
        Check(ButtonStates.BlinkPhase(blink, true) && !ButtonStates.BlinkPhase(blink, false), "blink follows shared phase");
        Check(!ButtonStates.BlinkPhase(new ButtonStateRow(0, null, null, null, false), true), "no blink when flag off");
    }

    static void History(Action<bool, string> Check)
    {
        var h = new ScreenHistory();
        h.Visit("overview");
        h.Visit("io");
        h.Visit("io");
        Check(h.Current == "io" && h.CanBack && !h.CanForward, "visit records base screens, ignores a repeat");
        Check(h.Back() == "overview" && h.CanForward, "Back returns the previous screen");
        Check(h.Forward() == "io", "Forward returns the screen left by Back");
        Check(h.PreviousOrHome("home") == "overview", "Previous is the last history entry");
        var empty = new ScreenHistory();
        Check(empty.PreviousOrHome("home") == "home", "Previous falls back to HomeScreen");
    }

    static void Help(Action<bool, string> Check)
    {
        var baseScreen = new ScreenDef { Id = "overview", Title = "Overview", Kind = "screen", HelpText = "Line 1\nLine 2" };
        var popup = new ScreenDef { Id = "pin", Title = "PIN", Kind = "popup" };
        var help = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        Check(ScreenHelp.HasText(baseScreen), "help text on the screen is HasText");
        Check(ScreenHelp.IsEnabled(baseScreen), "base screen with help defaults Enable Help on");
        Check(!ScreenHelp.IsEnabled(popup), "popup without help defaults Enable Help off");
        popup.EnableHelp = true;
        Check(ScreenHelp.IsEnabled(popup) && !ScreenHelp.HasText(popup), "Enable Help can be forced on a popup");
        var lines = ScreenHelp.Lines(baseScreen);
        Check(lines.Count == 2 && lines[0] == "Line 1", "Lines splits HelpText");
        ScreenHelp.PushToHelpJson([baseScreen], help);
        Check(help.TryGetValue("overview", out var stored) && stored.Count == 2, "Push writes help.json-compatible entries");
        var pulled = new ScreenDef { Id = "overview", Title = "Overview", Kind = "screen" };
        ScreenHelp.PullFromHelpJson([pulled], help);
        Check(ScreenHelp.HasText(pulled) && ScreenHelp.Lines(pulled)[1] == "Line 2", "Pull reads help.json onto the screen");
    }

    static void Folders(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-v03125-" + Guid.NewGuid().ToString("N")[..8]);
        var images = Path.Combine(root, "images");
        Directory.CreateDirectory(Path.Combine(images, ImageLibrary.BuiltinProjectDir, "ISASymbols"));
        Directory.CreateDirectory(Path.Combine(images, "PumpsAndValves"));
        try
        {
            var folders = ImageLibrary.CustomFolders(root).ToList();
            Check(folders.Contains("PumpsAndValves", StringComparer.OrdinalIgnoreCase), "CustomFolders lists project folders");
            Check(!folders.Contains(ImageLibrary.BuiltinProjectDir, StringComparer.OrdinalIgnoreCase), "CustomFolders skips the Builtin folder next to Built-in");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
        Check(ImageCodec.IsAllowedExtension("pic.webp") && ImageCodec.IsAllowedExtension("pic.bmp"), "import allows webp and bmp");
    }

    static void Numbers(Action<bool, string> Check)
    {
        var screens = new List<ScreenDef>
        {
            new() { Id = "overview", Title = "Overview", Kind = "screen", Number = 1 },
            new() { Id = "io", Title = "I/O", Kind = "screen", Number = 2 }
        };
        Check(ScreenNumbering.Check(screens, null, 0) is string lo && lo.Contains("1 to 32767"), "number 0 is out of range: " + ScreenNumbering.Check(screens, null, 0));
        Check(ScreenNumbering.Check(screens, null, 2) is string dupe && dupe.Contains("already used"), "duplicate number stays an error: " + ScreenNumbering.Check(screens, null, 2));
        Check(ScreenNumbering.Check(screens, null, 2, "io") is null, "renumbering a screen to its own number is allowed");
        Check(ScreenNumbering.Check(screens, null, 3) is null, "a free number is accepted");
    }

    static void Layout(Action<bool, string> Check)
    {
        foreach (var testRun in new[] { false, true })
        {
            var lay = TitleStripLayout.Compute(testRun);
            var whyO = TitleStripLayout.Overlap(lay);
            Check(whyO is null, "0.3.12.5 title strip has no overlap testRun=" + testRun + (whyO is null ? "" : ": " + whyO));
            Check(lay.Why.Right + TitleStripLayout.Gap <= lay.Back.X, "gap between WHY NOT RUNNING? and Back testRun=" + testRun);
            Check(lay.Back.Right + TitleStripLayout.Gap <= lay.Forward.X, "gap between Back and Forward testRun=" + testRun);
            Check(lay.Forward.Right + TitleStripLayout.Gap <= lay.Help.X, "gap between Forward and Help testRun=" + testRun);
            Check(lay.Help.Right + TitleStripLayout.Gap <= lay.Run.X, "gap between Help and run indicator testRun=" + testRun);
            Check(lay.Run.Right + TitleStripLayout.Gap <= lay.Pill.X, "gap between run indicator and comms pill testRun=" + testRun);
            Check(lay.Help.W == TitleStripLayout.HelpW, "Help slot is wide enough for the Help label testRun=" + testRun);
            Check(lay.Title.W >= TitleStripLayout.TitleMinW, "screen title still has room testRun=" + testRun);
        }
    }
}
