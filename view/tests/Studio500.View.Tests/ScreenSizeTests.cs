using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>screensize: the project screen size setting. Preset table (7 to 15 in), aspect ratio and touch target maths, the
/// station.json display key (absent = 1280x800 letterbox, backward compatible both ways), the runtime fit maths, and
/// Change screen size on a temp copy of the sample project: backup first, nothing but geometry and fonts changes, every
/// tag / address / screen / popup / alarm survives, Save and reopen keep the size, Validate stays at 0 errors.
/// No PLC. Usage: Studio500.View.Tests screensize [projectFolder]</summary>
static class ScreenSizeTests
{
    static string Sha(string f) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        Presets(Check);
        Maths(Check);
        NavTouch(Check);
        Json(Check, projectFolder);
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-screensize-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try { Resize(Check, projectFolder, root); }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    static void Presets(Action<bool, string> Check)
    {
        var all = ScreenPresets.All;
        Check(all.Select(p => p.Id).Distinct().Count() == all.Count, $"{all.Count} presets, ids unique");
        Check(all.All(p => p.DiagonalIn is >= 7 and <= 15), "every preset is 7 to 15 inches");
        Check(all.All(p => DisplaySettings.Check(p.Width, p.Height) is null), "every preset can hold the locked chrome (Check passes)");
        Check(all.All(p => !string.IsNullOrWhiteSpace(p.Models) && !string.IsNullOrWhiteSpace(p.Source)), "every preset names example models and a source");
        foreach (var g in new[] { "7 in", "8 in", "9 in", "10.1 in", "10.4 in", "12.1 in", "15 in" })
            Check(ScreenPresets.Groups.Contains(g), "size group " + g + " is listed");
        Check(ScreenPresets.Find("10.1-1280x800") is { Width: 1280, Height: 800 }, "10.1 in 1280 x 800 preset exists");
        Check(ScreenPresets.Match(1280, 800, 10.1)?.Id == "10.1-1280x800", "Match 1280 x 800 at 10.1 in picks the 10.1 in preset");
        Check(ScreenPresets.Match(1280, 800, 12.1)?.Id == "12.1-1280x800", "Match 1280 x 800 at 12.1 in picks the 12.1 in preset");
        Check(ScreenPresets.Match(777, 555) is null, "Match of an unlisted size is null (Custom)");
        Check(ScreenPresets.Find("10.4-800x600") is not null && ScreenPresets.Find("10.4-1024x768") is not null, "10.4 in has both 800 x 600 and 1024 x 768");
    }

    static void Maths(Action<bool, string> Check)
    {
        Check(DisplaySettings.AspectLabel(1280, 800) == "16:10 (1.60)", "1280 x 800 is 16:10: " + DisplaySettings.AspectLabel(1280, 800));
        Check(DisplaySettings.AspectLabel(800, 480) == "5:3 (1.67)", "800 x 480 is 5:3: " + DisplaySettings.AspectLabel(800, 480));
        Check(DisplaySettings.AspectLabel(1024, 768) == "4:3 (1.33)", "1024 x 768 is 4:3");
        Check(DisplaySettings.AspectLabel(1920, 1080) == "16:9 (1.78)", "1920 x 1080 is 16:9");
        Check(DisplaySettings.AspectLabel(1024, 600).Contains("near 17:10"), "1024 x 600 is near 17:10: " + DisplaySettings.AspectLabel(1024, 600));
        Check(DisplaySettings.ContentHeight(800) == 616, "800 high leaves a 616 px content area (the sample design)");
        Check(DisplaySettings.ContentHeight(768) == 584 && DisplaySettings.ContentHeight(480) == 296, "768 high = 584, 480 high = 296");
        Check(DisplaySettings.Check(1280, 800) is null && DisplaySettings.Check(1024, 600) is null && DisplaySettings.Check(800, 480) is null, "1280 x 800, 1024 x 600 and 800 x 480 are allowed");
        Check(DisplaySettings.Check(640, 480) is not null && DisplaySettings.Check(1280, 300) is not null && DisplaySettings.Check(99999, 800) is not null, "too small or too large is refused");
        var ppi = DisplaySettings.Ppi(1280, 800, 10.1)!.Value;
        Check(Math.Abs(ppi - 149.5) < 0.3, $"10.1 in 1280 x 800 is {ppi:0.0} pixels per inch");
        Check(DisplaySettings.TouchTargetPx(1280, 800, 10.1) is 71 or 70, "a 12 mm touch target is about 71 px on the 10.1 in panel: " + DisplaySettings.TouchTargetPx(1280, 800, 10.1));
        Check(DisplaySettings.TouchTargetPx(1280, 800, null) is null, "no diagonal gives no touch target figure");
        Check(DisplaySettings.Describe(1280, 800, 10.1).Contains("16:10") && DisplaySettings.Describe(1280, 800, 10.1).Contains("12 mm"), "Describe names the aspect and the 12 mm target");
        // runtime fit
        var (sx, sy, dx, dy) = DisplaySettings.Fit(DisplayFit.Letterbox, 1280, 800, 1920, 1080);
        Check(Math.Abs(sx - 1.35) < 1e-9 && sx == sy && Math.Abs(dx - 96) < 1e-6 && dy == 0, $"letterbox 1280 x 800 on 1920 x 1080: scale {sx}, bars {dx},{dy}");
        (sx, sy, dx, dy) = DisplaySettings.Fit(DisplayFit.Letterbox, 1280, 800, 1024, 768);
        Check(Math.Abs(sx - 0.8) < 1e-9 && Math.Abs(dy - 64) < 1e-6 && dx == 0, $"letterbox on 1024 x 768: scale {sx}, top and bottom bars {dy}");
        (sx, sy, dx, dy) = DisplaySettings.Fit(DisplayFit.Stretch, 1280, 800, 1920, 1080);
        Check(Math.Abs(sx - 1.5) < 1e-9 && Math.Abs(sy - 1.35) < 1e-9 && dx == 0 && dy == 0, "stretch fills the monitor with different x and y scale");
        (sx, sy, dx, dy) = DisplaySettings.Fit(DisplayFit.Actual, 1280, 800, 1920, 1080);
        Check(sx == 1 && sy == 1 && dx == 320 && dy == 140, "actual (1:1) is centered with no scale");
        Check(DisplaySettings.ParseFit(null) == DisplayFit.Letterbox && DisplaySettings.ParseFit("stretch") == DisplayFit.Stretch
            && DisplaySettings.ParseFit("actual") == DisplayFit.Actual && DisplaySettings.ParseFit("1:1") == DisplayFit.Actual && DisplaySettings.ParseFit("junk") == DisplayFit.Letterbox,
            "fit keys parse; unknown or missing = letterbox");
    }

    static void NavTouch(Action<bool, string> Check)
    {
        for (int n = 1; n <= NavBarLayout.MaxSlots; n++)
        {
            var slots = Enumerable.Range(0, n).Select(i => NavBarLayout.SlotTouch(i, n, 1280)).ToList();
            var all = n < NavBarLayout.MaxSlots ? [.. slots, NavBarLayout.SlotTouch(n, n, 1280)] : slots;
            bool ok = all.All(s => s.Y >= 0 && s.Y + s.H <= NavBarLayout.Height && s.X >= 0 && s.X + s.W <= 1280 && s.H == NavBarLayout.TouchH && s.W >= 120)
                && all.Zip(all.Skip(1)).All(t => t.First.X + t.First.W < t.Second.X);
            Check(ok, $"touch nav bar with {n} buttons: all fit the bar, 72 px high, at least 120 wide, no overlap");
        }
        var six = Enumerable.Range(0, 6).Select(i => NavBarLayout.SlotTouch(i, 6, 1280)).ToList();
        Check(six[0].H >= 71, "touch nav buttons are at least 12 mm on the 10.1 in 1280 x 800 panel (about 71 px): " + six[0].H);
        Check(Enumerable.Range(0, 8).All(i => NavBarLayout.Slot(i) == NavBarLayout.Slot(i, 1280)) && NavBarLayout.Slot(0).W == 152 && NavBarLayout.Slot(0).H == 64,
            "without the touch option the nav buttons are the original 152 x 64");
    }

    static void Json(Action<bool, string> Check, string projectFolder)
    {
        var st = JsonSerializer.Deserialize<StationFile>(File.ReadAllText(Path.Combine(projectFolder, "station.json")), StationProject.Json)!;
        Check(st.Display is { Preset: "10.1-1280x800", Width: 1280, Height: 800, NavTouch: true } && DisplaySettings.Resolve(st) is (1280, 800, DisplayFit.Letterbox),
            "Sample-Station is a 10.1 in 1280 x 800 project (display preset, letterbox, touch nav bar)");
        Check(DisplaySettings.NavTouch(st) && !DisplaySettings.NavTouch(null) && !DisplaySettings.NavTouch(new StationFile()), "only a project that opts in gets the touch nav bar");
        st.Display = null;   // from here on: a project made before the setting existed
        Check(DisplaySettings.Resolve(st) is (1280, 800, DisplayFit.Letterbox), "no display = 1280 x 800, letterbox (every project made before this setting)");
        var text = JsonSerializer.Serialize(st, StationProject.Json);
        Check(!text.Contains("\"display\""), "saving a project with no display writes no display key");
        DisplayResize.SetDisplay(st, 1280, 800, null, null, DisplayFit.Letterbox);
        Check(st.Display is null, "choosing 1280 x 800, letterbox and no preset stores nothing (file stays byte-identical)");
        st.Display = new DisplayDef { NavTouch = true };
        DisplayResize.SetDisplay(st, 1280, 800, null, null, DisplayFit.Letterbox);
        Check(st.Display is { NavTouch: true, Width: 1280 }, "changing the size keeps the project's touch nav bar choice");
        st.Display = null;
        DisplayResize.SetDisplay(st, 1280, 800, "10.1-1280x800", 10.1, DisplayFit.Letterbox);
        var t2 = JsonSerializer.Serialize(st, StationProject.Json);
        Check(t2.Contains("\"display\"") && t2.Contains("10.1-1280x800") && !t2.Contains("\"fit\""), "a preset is stored as display { preset, width, height, diagonalIn }; letterbox is not written");
        var back = JsonSerializer.Deserialize<StationFile>(t2, StationProject.Json)!;
        Check(back.Display is { Width: 1280, Height: 800, Preset: "10.1-1280x800", DiagonalIn: 10.1 }, "display round-trips");
        DisplayResize.SetDisplay(st, 1024, 768, ScreenPresets.Custom, null, DisplayFit.Stretch);
        back = JsonSerializer.Deserialize<StationFile>(JsonSerializer.Serialize(st, StationProject.Json), StationProject.Json)!;
        Check(DisplaySettings.Resolve(back) is (1024, 768, DisplayFit.Stretch), "1024 x 768 stretch round-trips");
        var bad = JsonSerializer.Deserialize<StationFile>("""{ "station": "X", "display": { "width": 5, "height": 5 } }""", StationProject.Json)!;
        Check(DisplaySettings.Resolve(bad) is (1280, 800, _), "a display that cannot hold the chrome falls back to 1280 x 800");
        var old = JsonSerializer.Deserialize<StationFile>("""{ "station": "X", "unknownFutureKey": 1 }""", StationProject.Json)!;
        Check(old.Display is null, "a station.json written by an older View still loads (unknown keys ignored)");
    }

    static string CopyProject(string projectFolder, string root)
    {
        var src = Path.GetFullPath(projectFolder).TrimEnd('/');
        var name = Path.GetFileName(src);
        var dest = Path.Combine(root, name);
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(dest, Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to);
        }
        var manifest = Path.Combine(Path.GetDirectoryName(src)!, name + ".hmi.json");
        if (File.Exists(manifest)) File.Copy(manifest, Path.Combine(root, name + ".hmi.json"));
        return Path.Combine(root, name + ".hmi.json");
    }

    // Everything that is not geometry or a font: the identity of an object.
    static string Identity(JsonObject o)
    {
        var c = (JsonObject)o.DeepClone();
        foreach (var k in new[] { "x", "y", "w", "h", "fontSize", "cornerRadius", "padding" }) c.Remove(k);
        return c.ToJsonString();
    }

    static void Resize(Action<bool, string> Check, string projectFolder, string root)
    {
        var manifest = CopyProject(projectFolder, root);
        var p = EditableProject.Load(manifest);
        int nScreens = p.Screens.Count(s => !s.IsPopup), nPopups = p.Screens.Count(s => s.IsPopup);
        var before = p.Screens.ToDictionary(s => s.Def.Id, s => s.Def.Objects.Select(Identity).ToList());
        var objectsBefore = p.Screens.Sum(s => s.Def.Objects.Count);
        var tagsBefore = p.Tags.Select(t => t.Address).ToList();
        var alarmsBefore = p.Alarms.Select(a => a.Id + "|" + a.Trigger).ToList();
        var fontsBefore = p.Screens.SelectMany(s => s.Def.Objects).Select(o => (int?)o["fontSize"]?.GetValue<int>() ?? 0).Sum();
        Check(nScreens >= 9 && nPopups >= 2, $"temp copy of the project: {nScreens} screens, {nPopups} popups, {objectsBefore} objects");

        // 1. backup first, from the saved project
        var bak = DisplayResize.BackupSaved(p, new DateTime(2026, 12, 4, 21, 0, 0));
        Check(Directory.Exists(bak) && bak.EndsWith(".size.bak"), "backup copy made: " + Path.GetFileName(bak));
        var srcStation = Path.Combine(p.SourceFolder!, "station.json");
        Check(Sha(Path.Combine(bak, "station.json")) == Sha(srcStation), "backup station.json is identical to the saved one");
        Check(Directory.GetFiles(Path.Combine(bak, "screens")).Length == Directory.GetFiles(Path.Combine(p.SourceFolder!, "screens")).Length, "backup holds every screen file");
        var bak2 = DisplayResize.BackupSaved(p, new DateTime(2026, 12, 4, 21, 0, 0));
        Check(bak2 != bak && Directory.Exists(bak2) && Directory.Exists(bak), "a second backup in the same second gets its own folder, the first is kept");
        var noSave = new EditableProject();
        bool threw = false; try { DisplayResize.BackupSaved(noSave); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "a project that was never saved cannot be resized (nothing to back up)");

        // 2. proportional to 1024 x 768 (4:3)
        var rep = DisplayResize.Apply(p, 1024, 768, ResizeMode.Proportional, scaleFonts: true);
        DisplayResize.SetDisplay(p.Station, 1024, 768, "10.4-1024x768", 10.4, DisplayFit.Letterbox);
        Check(rep.Screens == nScreens && rep.Popups == nPopups && rep.Objects == objectsBefore, $"resized {rep.Screens} screens, {rep.Popups} popups, {rep.Objects} objects (none added or dropped)");
        Check(p.Screens.Sum(s => s.Def.Objects.Count) == objectsBefore, "object count unchanged");
        bool ids = p.Screens.All(s => before[s.Def.Id].SequenceEqual(s.Def.Objects.Select(Identity)));
        Check(ids, "every object keeps its id, type, text, bindings, events and colors (only geometry and fonts moved)");
        Check(p.Tags.Select(t => t.Address).SequenceEqual(tagsBefore) && p.Alarms.Select(a => a.Id + "|" + a.Trigger).SequenceEqual(alarmsBefore), "tags and alarms unchanged");
        int ch = DisplaySettings.ContentHeight(768);
        var outside = p.Screens.Where(s => !s.IsPopup).SelectMany(s => s.Def.Objects.Select(o => (s.Def.Id, o)))
            .Where(t => (int)t.o["x"]! + (int)t.o["w"]! > 1024 || (int)t.o["y"]! + (int)t.o["h"]! > ch || (int)t.o["x"]! < 0 || (int)t.o["y"]! < 0).ToList();
        Check(outside.Count == 0, "proportional 1280 x 616 to 1024 x 584: every object is inside the new content area" + (outside.Count > 0 ? " (outside: " + string.Join(", ", outside.Take(3).Select(t => t.Id + "/" + t.o["id"])) + ")" : ""));
        Check(p.Screens.Where(s => !s.IsPopup).All(s => s.Def.Width == 1024 && s.Def.Height == ch), $"base screens are now 1024 x {ch}");
        var fontsAfter = p.Screens.SelectMany(s => s.Def.Objects).Select(o => (int?)o["fontSize"]?.GetValue<int>() ?? 0).Sum();
        Check(fontsAfter < fontsBefore && fontsAfter > fontsBefore * 0.7, $"fonts scaled with the objects ({fontsBefore} to {fontsAfter} summed)");
        var o0 = p.Screens.First(s => s.Def.Id == "production").Def.Objects.First();
        Check(DisplaySettings.Resolve(p.Station) is (1024, 768, DisplayFit.Letterbox), "Resolve now reads 1024 x 768");

        // 3. save, reopen, validate
        ProjectWriter.Save(p, p.SourceFolder!, backupPrev: true);
        var again = EditableProject.Load(manifest);
        Check(DisplaySettings.Resolve(again.Station) is (1024, 768, DisplayFit.Letterbox) && again.Station.Display?.Preset == "10.4-1024x768", "Save and reopen keep the screen size and preset");
        Check(again.Screens.Sum(s => s.Def.Objects.Count) == objectsBefore, "reopened project has every object");
        var v = again.Validate();
        Check(!v.HasErrors, $"Validate: {v.Errors.Count} errors" + (v.HasErrors ? " (" + v.Errors[0] + ")" : ""));

        // 4. fonts kept, and Do not scale, and Stretch
        var p2 = EditableProject.Load(CopyProject(projectFolder, Path.Combine(root, "b")));
        DisplayResize.Apply(p2, 1280, 800, ResizeMode.None, true);
        Check(p2.Screens.All(s => s.Def.Objects.Select(Identity).SequenceEqual(before[s.Def.Id])) && p2.Screens.SelectMany(s => s.Def.Objects).Sum(o => (int?)o["fontSize"]?.GetValue<int>() ?? 0) == fontsBefore,
            "same size, Do not scale: nothing moves");
        DisplayResize.Apply(p2, 1280, 800, ResizeMode.Proportional, true);
        Check(p2.Screens.SelectMany(s => s.Def.Objects).Sum(o => (int?)o["fontSize"]?.GetValue<int>() ?? 0) == fontsBefore, "same size, proportional: scale 1.0, fonts unchanged");
        var p3 = EditableProject.Load(CopyProject(projectFolder, Path.Combine(root, "c")));
        DisplayResize.Apply(p3, 1280, 800, ResizeMode.Proportional, false);
        DisplayResize.SetDisplay(p3.Station, 1280, 800, null, null, DisplayFit.Letterbox);
        Check(p3.Station.Display is { Preset: null, Width: 1280, Height: 800, NavTouch: true }, "back at 1280 x 800 with no preset: size is the default, the touch nav choice is kept");
        var p4 = EditableProject.Load(CopyProject(projectFolder, Path.Combine(root, "d")));
        DisplayResize.Apply(p4, 1024, 768, ResizeMode.Proportional, false);
        Check(p4.Screens.SelectMany(s => s.Def.Objects).Sum(o => (int?)o["fontSize"]?.GetValue<int>() ?? 0) == fontsBefore, "scale fonts off: font sizes unchanged");
        var p5 = EditableProject.Load(CopyProject(projectFolder, Path.Combine(root, "e")));
        DisplayResize.Apply(p5, 1920, 1200, ResizeMode.Stretch, true);
        var sw = p5.Screens.First(s => s.Def.Id == "production").Def.Objects.First(); var sw0 = EditableProject.Load(manifest);
        Check(p5.Screens.Where(s => !s.IsPopup).SelectMany(s => s.Def.Objects).All(o => (int)o["x"]! + (int)o["w"]! <= 1920 && (int)o["y"]! + (int)o["h"]! <= DisplaySettings.ContentHeight(1200) + 1),
            "stretch to 1920 x 1200: objects fill the new content area and stay inside it");
        bool refused = false; try { DisplayResize.Apply(p5, 100, 100, ResizeMode.Proportional, true); } catch (ArgumentException) { refused = true; }
        Check(refused, "a size that cannot hold the chrome is refused");
        // popups
        var pin0 = p.Screens.FirstOrDefault(s => s.IsPopup);
        Check(pin0 is not null && pin0.Def.Width >= 80 && pin0.Def.Height >= 80, "popups keep a usable size after the resize");
    }
}
