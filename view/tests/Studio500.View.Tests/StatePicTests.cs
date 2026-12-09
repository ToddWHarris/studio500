using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Studio500.View.Comms;

/// <summary>statepics: 0.3.8 (#11) state-driven pictures (Image State Table, catalog loader for per-state files, the
/// first-cut merge, adopt every state, Validate, Save/Publish, rename and references) plus the #9, #16 and #21 checks.
/// No PLC. Usage: Studio500.View.Tests statepics [projectFolder]</summary>
static class StatePicTests
{
    static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    static string? FindUp(string rel)
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
        {
            var c = Path.Combine(dir, rel);
            if (File.Exists(c) || Directory.Exists(c)) return c;
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        }
        return null;
    }

    static string CopyProject(string projectFolder, string root)
    {
        var src = Path.GetFullPath(projectFolder);
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(root, Path.GetFileName(src), Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
        if (File.Exists(src + ".hmi.json")) File.Copy(src + ".hmi.json", Path.Combine(root, Path.GetFileName(src) + ".hmi.json"));
        return Path.Combine(root, Path.GetFileName(src));
    }

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var lib = FindUp(Path.Combine("library", "images"));
        Check(lib is not null && File.Exists(Path.Combine(lib, "manifest.json")), "repo library/images/manifest.json found: " + lib);
        if (lib is null) return;
        var prev = BuiltinSymbols.RootOverride;
        BuiltinSymbols.UseRootForTests(lib);
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-statepics-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            Library(Check, lib);
            Loader(Check, root);
            Tables(Check);
            Adopt(Check, root);
            ProjectRoundTrip(Check, projectFolder, root);
            Defaults(Check, projectFolder, root);
        }
        finally
        {
            BuiltinSymbols.UseRootForTests(prev);
            try { Directory.Delete(root, true); } catch { }
        }
    }

    // ------------------------------------------------------------------ merged library
    static void Library(Action<bool, string> Check, string lib)
    {
        var cat = BuiltinSymbols.Catalog();
        var artSet = cat.Where(s => !s.Placeholder).ToList();
        var ph = cat.Where(s => s.Placeholder).ToList();
        Check(cat.Count == 40 && artSet.Count == 34 && ph.Count == 6, $"catalog has 40 symbols: 34 from the v3 art set, 6 code-drawn placeholders (got {cat.Count}, {artSet.Count}, {ph.Count})");
        Check(artSet.Sum(s => s.Files.Count) == 160, $"the v3 art set has 160 states (got {artSet.Sum(s => s.Files.Count)})");
        Check(ph.Select(s => s.Id).OrderBy(x => x).SequenceEqual(new[] { "cylinder", "lamp_off", "lamp_on", "motor", "pushbutton", "valve" }),
            "placeholders kept under their old ids: " + string.Join(", ", ph.Select(s => s.Id)));
        Check(cat.Single(s => s.Id == "arrow_right") is { Placeholder: false, Author: var au } && au.Contains("Bartlow"), "arrow_right is library art (same id and path replaced the placeholder)");
        int pngs = 0, png2x = 0, svgs = 0, bad = 0;
        foreach (var s in cat)
            foreach (var f in s.Files)
            {
                var p = Path.Combine(lib, f.File);
                if (!File.Exists(p)) { bad++; Console.WriteLine("  missing " + f.File); continue; }
                pngs++;
                if (f.Sha256 is not null && Sha(p) != f.Sha256) { bad++; Console.WriteLine("  sha mismatch " + f.File); }
                if (!ImageCodec.TryGetSize(p, out var w, out var h) || w != 128 || h != 128) { bad++; Console.WriteLine($"  size {w}x{h} " + f.File); }
                if (f.File2x is not null)
                {
                    var p2 = Path.Combine(lib, f.File2x);
                    png2x++;
                    if (!File.Exists(p2) || f.File2x != f.File[..^4] + "@2x.png") { bad++; Console.WriteLine("  @2x missing or misnamed " + f.File2x); }
                    else
                    {
                        if (f.Sha256x2 is null || Sha(p2) != f.Sha256x2) { bad++; Console.WriteLine("  sha256_2x mismatch " + f.File2x); }
                        if (!ImageCodec.TryGetSize(p2, out var w2, out var h2) || w2 != 256 || h2 != 256) { bad++; Console.WriteLine($"  @2x size {w2}x{h2} " + f.File2x); }
                    }
                }
                if (f.Svg is not null)
                {
                    svgs++;
                    var sp = Path.Combine(lib, f.Svg);
                    if (f.SvgSha256 is not null && Sha(sp) != f.SvgSha256) { bad++; Console.WriteLine("  sha256_svg mismatch " + f.Svg); }
                    var x = XDocument.Load(sp);
                    var forbidden = x.Descendants().Any(e => e.Name.LocalName is "script" or "foreignObject" or "image")
                        || x.Descendants().SelectMany(e => e.Attributes()).Any(a => a.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                            || (a.Name.LocalName == "href" && !a.Value.StartsWith('#')));
                    if (x.Root?.Name.LocalName != "svg" || (string?)x.Root.Attribute("viewBox") != "0 0 100 100" || forbidden) { bad++; Console.WriteLine("  svg check " + f.Svg); }
                }
            }
        Check(bad == 0 && pngs == 166 && png2x == 160 && svgs == 160,
            $"every catalog PNG exists, matches its sha256 and is 128 x 128, every @2x is 256 x 256 with its sha256_2x, every SVG master matches sha256_svg and is safe with viewBox 0 0 100 100 ({pngs} PNG, {png2x} @2x, {svgs} SVG, {bad} problems)");
        var inbox = FindUp(Path.Combine("..", "symbol-inbox", "manifest.json")) ?? FindUp(Path.Combine("symbol-inbox", "manifest.json"));
        if (inbox is not null)
        {
            var dir = Path.GetDirectoryName(inbox)!;
            var same = artSet.SelectMany(s => s.Files).SelectMany(f => new[] { f.File, f.File2x, f.Svg }).OfType<string>()
                .All(f => File.Exists(Path.Combine(dir, f)) && Sha(Path.Combine(dir, f)) == Sha(Path.Combine(lib, f)));
            Check(same, "library copies (PNG, @2x, SVG) are byte-identical to the symbol inbox (read only)");
        }
        var motor = BuiltinSymbols.FindSymbol("motor_isa")!;
        Check(motor.IsMultiState && motor.States.SequenceEqual(["off", "on", "fault", "run2", "run3"]), "motor_isa has states off, on, fault, run2, run3 (v3): " + string.Join(",", motor.States));
        Check(motor.Frames.SequenceEqual(["on", "run2", "run3"]), "motor_isa frames.cycle is on, run2, run3");
        Check(BuiltinSymbols.FindSymbol("cylinder_pneumatic")!.States.SequenceEqual(["off", "on", "moving", "fault", "moving2", "moving3"]) && BuiltinSymbols.FindSymbol("cylinder_pneumatic")!.Frames.Count == 3,
            "cylinder_pneumatic has off, on, moving, fault, moving2, moving3 with a 3-frame cycle");
        Check(BuiltinSymbols.FindSymbol("selector_3pos")!.States.SequenceEqual(["left", "center", "right"]), "selector_3pos has states left, center, right (values 0, 1, 2)");
        Check(BuiltinSymbols.FindSymbol("clamp")!.States.SequenceEqual(["open", "closed", "fault"]) && BuiltinSymbols.FindSymbol("clamp")!.Category == "Miscellaneous", "clamp is Miscellaneous with open, closed, fault");
        var pct = BuiltinSymbols.FindSymbol("tank_vertical_pct")!;
        Check(pct.Files.Count == 11 && pct.States.First() == "pct000" && pct.States.ElementAt(5) == "pct050" && pct.States.Last() == "pct100", "tank_vertical_pct has pct000..pct100 (value = percent / 10)");
        var bars = cat.Where(s => s.Id.StartsWith("bar_graph_")).ToList();
        Check(bars.Count == 6 && bars.All(b => b.Interim && b.Category == "CommonControls" && b.Files.Count == 11 && b.Marker.Contains("[interim")), "6 interim stepped bar sets under CommonControls, marked [interim] in the pickers");
        Check(!motor.Interim && motor.Marker == "", "a normal symbol has no marker");
        Check(BuiltinSymbols.FindSymbol("conveyor_belt") is { IsMultiState: true } cb && cb.LegacyFiles.Any(l => l.File == "Conveyors/conveyor_belt.png"), "conveyor_belt is multi-state now; its v1 single file is kept as a legacy alias");
        var legacy = cat.SelectMany(s => s.LegacyFiles).ToList();
        Check(legacy.Count == 7 && legacy.All(l => File.Exists(Path.Combine(lib, l.File)) && l.Svg is not null && File.Exists(Path.Combine(lib, l.Svg))),
            $"the 14 v1 single files (7 PNG + 7 SVG) stay in the library as aliases (got {legacy.Count} entries)");
        Check(BuiltinSymbols.FindInCatalog("builtin/TanksAndContainers/tank_vertical.png") is { } lh && lh.Symbol.Id == "tank_vertical" && BuiltinSymbols.IsLegacyAlias("images/Builtin/TanksAndContainers/tank_vertical.png"),
            "a v1 single file still resolves to its symbol (alias) so old projects validate");
        Check(!BuiltinSymbols.List().Any(l => l.ImageName.EndsWith("/arrow_up.png") || l.ImageName.Contains("@2x")), "Select Image offers v2/v3 states only (no v1 alias, no @2x companion)");
        Check(BuiltinSymbols.FindInCatalog("builtin/ISASymbols/motor_isa_on.png") is { } hit && hit.Symbol.Id == "motor_isa" && hit.File.State == "on", "FindInCatalog maps a state file to its symbol and state");
        Check(BuiltinSymbols.FindInCatalog("images/Builtin/Sensors/sensor_prox_off.png")?.File.State == "off", "FindInCatalog accepts the project form images/Builtin/...");
        Check(BuiltinSymbols.List().Count() == 166 && BuiltinSymbols.List().Any(l => l.Category == "TanksAndContainers"), $"Select Image lists every state file (166), new categories included (got {BuiltinSymbols.List().Count()})");
        Check(BuiltinSymbols.Resolve("builtin/Conveyors/conveyor_roller.png") is not null, "builtin/ names resolve in the new category folders");
    }

    // ------------------------------------------------------------------ manifest loader forms
    static void Loader(Action<bool, string> Check, string root)
    {
        var p = Path.Combine(root, "loader-manifest.json");
        File.WriteAllText(p, """
        { "format": "jachmi-symbol-manifest/1", "symbols": [
          { "id": "a", "name": "A", "category": "C", "file": "C/a.png", "states": ["idle"], "sha256": "x1" },
          { "id": "b", "name": "B", "category": "C", "file": { "on": "C/b_on.png", "off": "C/b_off.png" }, "svg": { "off": "C/b_off.svg" }, "states": ["off", "on"], "sha256": { "off": "s0", "on": "s1" } },
          { "id": "c", "name": "C", "category": "C", "file": "C/c.png", "states": [] },
          { "id": "", "file": "C/none.png" },
          { "id": "d", "file": { } }
        ] }
        """);
        var l = BuiltinSymbols.LoadManifest(p)!;
        Check(l.Count == 3, "loader keeps entries with an id and at least one file (3 of 5)");
        Check(l[0].Files.Single() is { State: "idle", File: "C/a.png", Sha256: "x1" }, "single file with one state");
        Check(l[1].Files.Select(f => f.State).SequenceEqual(["off", "on"]) && l[1].Files[0].Svg == "C/b_off.svg" && l[1].Files[1].Svg is null && l[1].Files[1].Sha256 == "s1",
            "state map follows the states order (not the map order), per-state svg and sha256");
        Check(l[2].Files.Single().State == "" && !l[2].IsMultiState, "stateless symbol has one file with an empty state");
        File.WriteAllText(p, "{ not json");
        Check(BuiltinSymbols.LoadManifest(p) is null, "an unreadable manifest gives null (the code-drawn set is used)");
    }

    // ------------------------------------------------------------------ table matching
    static void Tables(Action<bool, string> Check)
    {
        var t = new StateTables.Table([new("0", "images/off.png", null), new("1", "images/on.png", null), new("2", "images/fault.png", null), new("AUTO", "images/auto.png", null)], "images/def.png", null);
        Check(StateTables.Pick(t, true) == "images/on.png" && StateTables.Pick(t, false) == "images/off.png", "a bit picks row 1 (true) or row 0 (false)");
        Check(StateTables.Pick(t, (short)2) == "images/fault.png" && StateTables.Pick(t, 2.0) == "images/fault.png", "a word or number picks its row");
        Check(StateTables.Pick(t, (short)7) == "images/def.png", "no matching row gives Default");
        Check(StateTables.Pick(t, null) == "images/def.png", "no data gives Default (never a stale state)");
        Check(StateTables.Pick(t, "auto") == "images/auto.png" && StateTables.Pick(t, " 1 ") == "images/on.png", "text compares ignoring case; numeric text compares as a number");
        var first = new StateTables.Table([new("1", "images/a.png", null), new("1.0", "images/b.png", null)], "images/d.png", null);
        Check(StateTables.Pick(first, 1) == "images/a.png", "rows match top to bottom, the first equal value wins");
        var fs = StateTables.FromSymbol("motor_isa", [("off", "images/Builtin/ISASymbols/motor_isa_off.png"), ("on", "images/Builtin/ISASymbols/motor_isa_on.png")]);
        Check(fs.Rows.Select(r => r.Value).SequenceEqual(["0", "1"]) && fs.Default.EndsWith("motor_isa_off.png") && fs.Symbol == "motor_isa" && fs.Rows[1].Label == "on",
            "From symbol: values 0, 1 in state order, Default = first state, state names kept as labels");
        var o = new JsonObject { ["id"] = "x", ["type"] = "image", ["imageName"] = "images/a.png" };
        StateTables.Write(o, fs);
        var back = StateTables.Read(o)!;
        Check(back.Rows.Count == 2 && back.Default == fs.Default && back.Symbol == "motor_isa", "State Table writes and reads back");
        o["stateTable"]!["rows"]![0]!["value"] = 0;
        Check(StateTables.Read(o)!.Rows[0].Value == "0", "a numeric value in the file is read as text \"0\"");
        Check(StateTables.ImageSlots(o).Count() == 4, "image slots: ImageName, Default, 2 rows");
        Check(BindableProperties.Find("image", StateTables.ValueProp) is { LegacyKey: null, LiteralKey: null }, "StateValue is a bindable Image property (bindings.StateValue)");
        StateTables.Remove(o);
        Check(!StateTables.Has(o), "Remove State Table");
    }

    // ------------------------------------------------------------------ adopt every state
    static void Adopt(Action<bool, string> Check, string root)
    {
        var opt = new NewProjectOptions { Name = "PicSta", Location = root, Title = "PICS", EndpointHost = "127.0.0.1", EndpointPort = 44878 };
        var proj = NewProject.Create(opt);
        var saved = ProjectWriter.Save(proj, Path.Combine(root, "PicSta"), backupPrev: false);
        var sym = BuiltinSymbols.FindSymbol("cylinder_pneumatic")!;
        var states = ImageLibrary.AdoptSymbol(saved.Folder, sym);
        Check(states.Select(s => s.ImageName).SequenceEqual(sym.States.Select(st => $"images/Builtin/Miscellaneous/cylinder_pneumatic_{st}.png")) && states.Count == 6,
            "AdoptSymbol copies every state into images/Builtin/<Category>/: " + string.Join(", ", states.Select(s => s.ImageName)));
        Check(states.All(s => ImageLibrary.Resolve(saved.Folder, s.ImageName) is { } p && Sha(p) == sym.Files.First(f => f.State == s.State).Sha256), "copied files keep the catalog sha256");
        var man = JsonNode.Parse(File.ReadAllText(Path.Combine(saved.Folder, "images", "Builtin", "manifest.json")))!["symbols"]!.AsArray();
        var recs = man.Where(e => (string?)e!["id"] == "cylinder_pneumatic").ToList();
        Check(recs.Count == 6 && recs.Select(e => (string?)e!["state"]).OrderBy(x => x).SequenceEqual(sym.States.OrderBy(x => x)), "the project manifest records every state (adopting one does not drop another)");
        var again = ImageLibrary.AdoptSymbol(saved.Folder, sym);
        var miscDir = Path.Combine(saved.Folder, "images", "Builtin", "Miscellaneous");
        Check(again.SequenceEqual(states) && Directory.GetFiles(miscDir).Length == 12, "adopting again reuses the files (deduped by sha256); 6 states + 6 @2x companions");
        var on = states.First(s => s.State == "on").ImageName;
        var on2x = Path.Combine(miscDir, "cylinder_pneumatic_on@2x.png");
        Check(File.Exists(on2x) && Sha(on2x) == sym.Files.First(f => f.State == "on").Sha256x2, "the @2x drawing is copied beside each state with its sha256_2x");
        Check(ImageLibrary.ResolveForSize(saved.Folder, on, 128) == ImageLibrary.Resolve(saved.Folder, on) && ImageLibrary.ResolveForSize(saved.Folder, on, 129) == on2x && ImageLibrary.ResolveForSize(saved.Folder, on, 256) == on2x,
            "ResolveForSize: 128 px or less draws the 128 px file, larger draws the @2x");
        Check(!ImageLibrary.ProjectImages(saved.Folder).Any(n => n.Contains("@2x")), "Select Image (project images) hides @2x companions");
        var leg = ImageLibrary.Adopt(saved.Folder, "builtin/TanksAndContainers/tank_vertical.png");
        Check(ImageLibrary.Resolve(saved.Folder, leg) is { } lp && Sha(lp) == BuiltinSymbols.FindSymbol("tank_vertical")!.LegacyFiles[0].Sha256, "a v1 alias name still adopts (old projects keep working): " + leg);
        Check(File.Exists(Path.Combine(saved.Folder, "images", "Builtin", "licenses", "OWN.txt"))
            && File.ReadAllText(Path.Combine(saved.Folder, "images", "Builtin", "licenses", "OWN.txt")).Contains("Bartlow"), "the project gets the library license text (the library section included)");
    }

    // ------------------------------------------------------------------ project: validate, save, publish, rename
    static void ProjectRoundTrip(Action<bool, string> Check, string projectFolder, string root)
    {
        var folder = CopyProject(projectFolder, Path.Combine(root, "rt"));
        var ep = EditableProject.Load(folder);
        Check(ProjectFormat.For(ep) == "jachmi-project/2" && ep.Screens.Where(s => !s.IsPopup).All(s => s.Def.Number is > 0), "Sample-Station copy: every screen numbered on load (0.3.12.4), so format 2");
        var scr = ep.Screens.First(s => !s.IsPopup);
        var img = new JsonObject
        {
            ["id"] = "imgMotor", ["type"] = "image", ["x"] = 900, ["y"] = 20, ["w"] = 96, ["h"] = 96, ["keepAspect"] = true,
            ["imageName"] = "builtin/ISASymbols/motor_isa_off.png",
            ["bindings"] = new JsonObject { ["StateValue"] = "::PLC.B3:0/15" },
        };
        StateTables.Write(img, new StateTables.Table(
            [new("0", "builtin/ISASymbols/motor_isa_off.png", "off"), new("1", "builtin/ISASymbols/motor_isa_on.png", "on")],
            "builtin/ISASymbols/motor_isa_off.png", "motor_isa"));
        scr.Def.Objects.Add(img);
        var saved = ProjectWriter.Save(ep, folder, backupPrev: false);
        var re = EditableProject.Load(saved.ManifestPath);
        var o = re.Screens.First(s => s.Def.Id == scr.Def.Id).Def.Objects.First(x => (string?)x["id"] == "imgMotor");
        var t = StateTables.Read(o)!;
        Check(t.Rows.All(r => r.ImageName.StartsWith("images/Builtin/ISASymbols/")) && t.Default == "images/Builtin/ISASymbols/motor_isa_off.png" && (string?)o["imageName"] == t.Default,
            "Save adopts builtin/ names in every State Table row, Default and ImageName into images/Builtin/");
        Check(t.Rows.All(r => ImageLibrary.Resolve(saved.Folder, r.ImageName) is not null), "both state files are in the project folder after Save");
        Check(ProjectFormat.For(re) == "jachmi-project/2" && File.ReadAllText(saved.ManifestPath).Contains("jachmi-project/2"), "a project with a State Table saves as format 2");
        var vr = re.Validate();
        Check(!vr.HasErrors, "project with a State Table validates (" + string.Join("; ", vr.Errors.Take(3)) + ")");
        var sp = StationProject.Open(saved.Folder);
        Check(sp.Validate(out _).Count == 0, "StationProject.Validate (runtime --validate path) has no errors");

        // Rename an image used only by a State Table row
        var renamed = ImageLibrary.RenameImage(saved.Folder, "images/Builtin/ISASymbols/motor_isa_on.png", "motor_running.png", re.Screens.SelectMany(s => s.Def.Objects), re.Sequences);
        Check(StateTables.Read(o)!.Rows[1].ImageName == renamed && renamed.EndsWith("motor_running.png"), "renaming an image rewrites the State Table row: " + renamed);
        try { ImageLibrary.DeleteImage(saved.Folder, renamed, re.ImageRefs()); Check(false, "delete of an image used by a State Table row should be refused"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("State Table row 2"), "delete is refused and names the State Table row: " + ex.Message.Split('\n')[0]); }

        // Tag Database: StateValue through a tag follows rename, shows in references
        re.TagDb = new TagDatabase();
        re.TagDb.Tags.Add(new TagDbTag { Name = "TEAMLEAD_SEL", PlcAddress = "B3:0/15", DataType = "BOOL" });
        ObjectBindings.Set(o, BindableProperties.Find("image", "StateValue")!, "::Tags.TEAMLEAD_SEL");
        Check(TagDbOps.FindReferences(re, "TEAMLEAD_SEL").Any(r => r.Contains("imgMotor") && r.Contains("bindings.StateValue")), "Find references lists the State value");
        TagDbOps.Rename(re, "TEAMLEAD_SEL", "JOB_SELECT_ON");
        Check(ObjectBindings.Get(o, "StateValue") == "::Tags.JOB_SELECT_ON", "renaming the tag rewrites the State value binding");
        Check(!re.Validate().HasErrors, "still validates after the tag rename");

        // Validate errors
        string Errs(Action<JsonObject> mutate)
        {
            var copy = (JsonObject)o.DeepClone(); copy["id"] = "imgBad";
            mutate(copy);
            scr = re.Screens.First(s => s.Def.Id == scr.Def.Id);
            scr.Def.Objects.Add(copy);
            var r = re.Validate();
            scr.Def.Objects.Remove(copy);
            return string.Join(" | ", r.Errors.Where(e => e.Contains("imgBad")));
        }
        Check(Errs(c => c["stateTable"]!["rows"]![1]!["value"] = "0").Contains("repeats value 0"), "Validate: a repeated row value is an error");
        Check(Errs(c => c["stateTable"]!["rows"]![1]!["value"] = "0.0").Contains("repeats value"), "Validate: 0 and 0.0 count as the same value");
        Check(Errs(c => ((JsonObject)c["bindings"]!).Remove("StateValue")).Contains("no State value binding"), "Validate: a State Table without a State value is an error");
        Check(Errs(c => ((JsonObject)c["bindings"]!)["ImageName"] = "iif(::PLC.B3:0/15, \"images/a.png\", \"images/b.png\")").Contains("both a State Table and an ImageName binding"), "Validate: State Table plus ImageName binding is an error");
        Check(Errs(c => c["stateTable"]!["rows"]![0]!["imageName"] = "images/Builtin/ISASymbols/nope.png").Contains("not found"), "Validate: a row image missing from the project is an error");
        Check(Errs(c => c["stateTable"]!["rows"] = new JsonArray()).Contains("no rows"), "Validate: a State Table with no rows is an error");
        Check(Errs(c => c["stateTable"]!["default"] = "").Contains("no Default image"), "Validate: a missing Default is an error");
        Check(Errs(c => ((JsonObject)c["bindings"]!)["StateValue"] = "::PLC.B3:0/15 +").Length > 0, "Validate: a bad State value expression is an error");

        // Publish carries every state file
        ProjectWriter.Save(re, folder, backupPrev: false);
        var pub = Path.Combine(root, "published", "Sample-Station");
        var pr = ProjectWriter.Save(re, pub, backupPrev: false, publish: true);
        var pt = StateTables.Read(EditableProject.Load(pr.ManifestPath).Screens.SelectMany(s => s.Def.Objects).First(x => (string?)x["id"] == "imgMotor"))!;
        Check(pt.Rows.Append(new(" ", pt.Default, null)).All(r => ImageLibrary.Resolve(pr.Folder, r.ImageName) is not null), "Publish copies every State Table picture (rows and Default)");
    }

    // ------------------------------------------------------------------ #9, #16, #21
    static void Defaults(Action<bool, string> Check, string projectFolder, string root)
    {
        // #9 N7:10 follow on by default
        Check(new PlcScreenSelectDef().Follow, "#9 a new PLC screen select is Follow on by default");
        var st = JsonSerializer.Deserialize<StationFile>("""{ "station": "X", "plcScreenSelect": { "word": "N7:10", "map": { "15": "jobs" } } }""",
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Check(st.PlcScreenSelect is { Follow: true }, "#9 a station.json screen select without \"follow\" loads as Follow on");
        var sample = StationProject.Open(projectFolder);
        Check(sample.Station.PlcScreenSelect is { Follow: true, Word: "N7:10" }, "#9 Sample-Station follows N7:10");

        // #16 no retentive values on Publish
        var folder = CopyProject(projectFolder, Path.Combine(root, "ret"));
        var retDir = Path.Combine(root, "retentive");
        Directory.CreateDirectory(retDir);
        var retFile = RetentiveHmiTagStore.PathFor("Sample-Station", retDir);
        File.WriteAllText(retFile, """{ "station": "Sample-Station", "values": { "COUNT": 42 } }""");
        var before = Sha(retFile);
        var ep = EditableProject.Load(folder);
        ep.TagDb = new TagDatabase();
        ep.TagDb.Tags.Add(new TagDbTag { Name = "COUNT", DataType = "INT", InitialValue = JsonValue.Create(5), Retentive = true });
        var old = Environment.GetEnvironmentVariable("STUDIO500_VIEW_RETENTIVE_DIR");
        Environment.SetEnvironmentVariable("STUDIO500_VIEW_RETENTIVE_DIR", retDir);
        try
        {
            var pr = ProjectWriter.Save(ep, Path.Combine(root, "ret-pub", "Sample-Station"), backupPrev: false, publish: true);
            var files = Directory.GetFiles(Path.GetDirectoryName(pr.Folder)!, "*", SearchOption.AllDirectories);
            Check(!files.Any(f => Path.GetFileName(f).StartsWith("retentive", StringComparison.OrdinalIgnoreCase)) && !files.Any(f => File.ReadAllText(f).Contains("\"COUNT\": 42")),
                "#16 Publish carries no retentive file and no retentive value");
            var pub = EditableProject.Load(pr.ManifestPath);
            Check(pub.TagDb?.Find("COUNT") is { Retentive: true } c && c.InitialValue?.ToString() == "5", "#16 the published tag keeps its initial value (5), so a new panel starts from it");
            Check(Sha(retFile) == before, "#16 the panel's own retentive file is untouched by Publish");
        }
        finally { Environment.SetEnvironmentVariable("STUDIO500_VIEW_RETENTIVE_DIR", old); }

        // #21 Re-sync replaces RSS-era text with the .s5l text; flags missing, deletes nothing (behavior tested in addrbrowser)
        Check(!PlcLinkOptions.ResyncDeletesMissing, "#21 / #19 Re-sync deletes nothing (missing rows are flagged); the .s5l text replacement is covered by the addrbrowser suite");
        Check(StationProject.Open(projectFolder).Tags.Values.Where(t => PlcLinkOptions.IsPreset(SlcAddress.Parse(t.Address))).All(t => !t.Writable), "no sample T/C preset row is writable in tags.json");
    }
}
