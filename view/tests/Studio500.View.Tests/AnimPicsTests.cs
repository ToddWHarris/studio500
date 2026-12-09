using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>animpics: 0.4.14 picture per state. A State Table row of the Animations tab on an Image element may name a
/// project image that replaces the element's picture while that row is the matched state (Default row = the Properties
/// ImageName otherwise). View Designer Help 11.01, image.html: "ImageName can be bound to an expression or driven by a State
/// Table to switch pictures by state. Images live in Assets > Images" (the View designer help topics
/// line 11); Animation using a Color Table or State Table: first match wins, else Default (topics.md, Animations).
/// Covers the property list, matching, preview (not saved), image references (Validate: missing file = error), Save adopting
/// built-in names, rename, delete-in-use, the two-pickers clash, and that nothing is a write target. No PLC.
/// Usage: Studio500.View.Tests animpics [projectFolder]</summary>
static class AnimPicsTests
{
    static VdObjects.AnimState St(string v, params (string K, string V)[] set)
        => new(v, set.ToDictionary(x => x.K, x => x.V, StringComparer.OrdinalIgnoreCase));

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
        const string Off = "images/Builtin/ISASymbols/motor_isa_off.png", On = "images/Builtin/ISASymbols/motor_isa_on.png", Fault = "images/Builtin/ISASymbols/motor_isa_fault.png";
        JsonObject Img(string id = "imgAnim")
        {
            var o = new JsonObject { ["id"] = id, ["type"] = "image", ["x"] = 40, ["y"] = 40, ["w"] = 96, ["h"] = 96, ["keepAspect"] = true, ["imageName"] = Off };
            VdObjects.WriteAnimations(o,
            [
                new(VdObjects.StateTable, "StateTable_001", "::PLC.N7:98", ["imageName"],
                [
                    St("1", ("imageName", On)), St("2", ("imageName", Fault)), St("3..5", ("imageName", "")), St("\"RUN\"", ("imageName", On)),
                ]),
            ]);
            return o;
        }

        // ---- the property: ImageName is a State Table property of an Image, not of any other element, never a Color Table row
        var def = VdObjects.CommonDef("image");
        var ip = VdObjects.FindProp(def, "imageName");
        Check(ip is { Kind: VdObjects.Kind.Image, Name: "ImageName" } && def.Groups[0].Name == "General", "an Image has ImageName (General) as an animatable property");
        Check(VdObjects.Animatable(def, VdObjects.StateTable).Any(t => t.Prop.Key == "imageName") && !VdObjects.Animatable(def, VdObjects.ColorTable).Any(t => t.Prop.Key == "imageName"),
            "State Table offers ImageName; a Color Table never does (colors only)");
        Check(new[] { "panel", "text", "indicator", "numeric", "button", "state", "multiState" }.All(t => VdObjects.FindProp(VdObjects.CommonDef(t), "imageName") is null), "no other classic element offers ImageName");

        // ---- matching and Default (View Designer Help: first match wins, otherwise Default)
        var o = Img();
        var before = o.ToJsonString();
        (JsonObject E, string K) Ev(object? v) => VdObjects.Evaluate(o, _ => v);
        Check(ReferenceEquals(Ev(0).E, o) && (string?)Ev(0).E["imageName"] == Off, "value 0 (no row): Default, the object itself, picture " + Off);
        Check((string?)Ev(1).E["imageName"] == On && Ev(1).K == "0", "value 1: row 1 picture motor_isa_on");
        Check((string?)Ev(2).E["imageName"] == Fault, "value 2: row 2 picture motor_isa_fault");
        Check((string?)Ev(4).E["imageName"] == Off && Ev(4).K == "2", "value 4 (range 3..5, blank picture): the row matches and keeps the Default picture");
        Check((string?)Ev("RUN").E["imageName"] == On && (string?)Ev("run").E["imageName"] == Off, "a quoted \"RUN\" matches exactly: RUN shows motor_isa_on, run shows Default");
        Check((string?)Ev(null).E["imageName"] == Off, "no data: Default picture");
        Check(o.ToJsonString() == before && (string?)o["imageName"] == Off, "evaluating never changes the stored element (ImageName stays the Default)");
        var anim = VdObjects.ReadAnimations(o)[0];
        Check(VdObjects.NewAnimation(o, def, VdObjects.StateTable, "T", 2, ["imageName"]).States.All(s => s.Set["imageName"] == Off), "a new State Table row starts from the element's current picture");
        var two = Img("imgTwo");
        VdObjects.WriteAnimations(two, [anim with { Name = "A", Value = "::PLC.N7:98" }, new(VdObjects.StateTable, "B", "::PLC.N7:99", ["imageName"], [St("7", ("imageName", Fault))])]);
        Check((string?)VdObjects.Evaluate(two, a => a is "::PLC.N7:99" ? 7 : 1).Effective["imageName"] == Fault, "two State Tables on one Image: the later table's picture wins (same rule as every property)");

        // ---- Designer preview (memory only)
        Check(ReferenceEquals(VdObjects.EffectivePreview(o), o), "preview: nothing picked shows the Default (the object itself)");
        VdObjects.SetPreview(o, "StateTable_001", 1);
        Check((string?)VdObjects.EffectivePreview(o)["imageName"] == Fault, "preview State 2 shows motor_isa_fault");
        Check(o.ToJsonString() == before, "the preview pick is not stored in the element");
        VdObjects.ClearPreview(o);
        Check(ReferenceEquals(VdObjects.EffectivePreview(o), o), "preview cleared: Default again");

        // ---- references: only named rows count (a blank row keeps Default)
        var slots = StateTables.ImageSlots(o).Select(s => (s.Where, Name: s.Get())).ToList();
        Check(slots.Count == 1 + 4 && slots.Count(s => s.Where.StartsWith("Animation StateTable_001 state")) == 4 && slots[0].Where == "ImageName" && slots.Count(s => s.Name.Length > 0) == 4, "ImageSlots: ImageName plus 4 picture rows (one blank): " + string.Join(", ", slots.Select(s => s.Where)));
        var refs = ImageLibrary.CollectRefs([("s1", [o])], null);
        Check(refs.Count == 4, "CollectRefs lists the Default and the 3 named rows, not the blank one (" + refs.Count + ")");
        Check(refs.Any(r => r.Where.Contains("Animation StateTable_001 state 2 picture") && r.Name == Fault) && !refs.Any(r => r.Where.Contains("state 3..5")), "the blank row is not a reference; the Fault row is, named by its table and state");
        Check(!ImageLibrary.ReferencedNames([new JsonObject { ["type"] = "panel", ["animations"] = o["animations"]!.DeepClone() }], null).Any(), "a non-Image element never contributes picture references");

        // ---- project: Validate, Save, rename, delete
        var lib = FindUp(Path.Combine("library", "images"));
        Check(lib is not null && File.Exists(Path.Combine(lib, "manifest.json")), "repo library/images/manifest.json found: " + lib);
        if (lib is null) return;
        var prev = BuiltinSymbols.RootOverride;
        BuiltinSymbols.UseRootForTests(lib);
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-animpics-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            var folder = CopyProject(projectFolder, root);
            var ep = EditableProject.Load(folder);
            var scr = ep.Screens.First(s => !s.IsPopup);
            var obj = Img("imgAnim");
            // builtin names, adopted on Save into images/Builtin
            string B(string f) => "builtin/ISASymbols/" + f;
            obj["imageName"] = B("motor_isa_off.png");
            VdObjects.WriteAnimations(obj, [new(VdObjects.StateTable, "StateTable_001", "::PLC.B3:0/15", ["imageName"], [St("1", ("imageName", B("motor_isa_on.png"))), St("2", ("imageName", B("motor_isa_fault.png")))])]);
            scr.Def.Objects.Add(obj);
            var saved = ProjectWriter.Save(ep, folder, backupPrev: false);
            var re = EditableProject.Load(saved.ManifestPath);
            var ro = re.Screens.First(s => s.Def.Id == scr.Def.Id).Def.Objects.First(x => (string?)x["id"] == "imgAnim");
            var rows = VdObjects.ReadAnimations(ro)[0].States.Select(s => s.Set["imageName"]).ToList();
            Check(rows.SequenceEqual([On, Fault]) && (string?)ro["imageName"] == Off, "Save adopts builtin/ names in the picture rows into images/Builtin/ (" + string.Join(", ", rows) + ")");
            Check(rows.All(n => ImageLibrary.Resolve(saved.Folder, n) is not null), "both state pictures are in the project folder after Save");
            var vr = re.Validate();
            Check(!vr.HasErrors, "project with a picture-per-state Image validates (" + string.Join("; ", vr.Errors.Take(3)) + ")");
            Check(StationProject.Open(saved.Folder).Validate(out _).Count == 0, "StationProject.Validate (the runtime --validate path) has no errors");
            Check(ScreenTags.Referenced(ro).Contains("::PLC.B3:0/15") && !ScreenTags.WriteTargets(ro).Any(), "the Value tag B3:0/15 is read by the table and is never a write target");
            Check(!File.ReadAllText(saved.ManifestPath).Contains("previewState") , "the manifest holds no preview state");

            // Validate errors on a scratch copy of the element
            string Errs(Action<JsonObject> mutate)
            {
                var copy = (JsonObject)ro.DeepClone(); copy["id"] = "imgBad";
                mutate(copy);
                var s2 = re.Screens.First(s => s.Def.Id == scr.Def.Id);
                s2.Def.Objects.Add(copy);
                var r = re.Validate();
                s2.Def.Objects.Remove(copy);
                return string.Join(" | ", r.Errors.Where(e => e.Contains("imgBad")));
            }
            void Row(JsonObject x, int i, string v) => x["animations"]![0]!["states"]![i]!["set"]!["imageName"] = v;
            var miss = Errs(x => Row(x, 1, "images/Builtin/ISASymbols/not_there.png"));
            Check(miss.Contains("Animation StateTable_001 state 2 picture") && miss.Contains("image not found in the project library: images/Builtin/ISASymbols/not_there.png"), "Validate: a picture row naming a missing file is an ERROR: " + miss);
            var bad = Errs(x => Row(x, 0, "../secret.png"));
            Check(bad.Contains("state 1 picture") && bad.Contains("cannot be an absolute path or contain '..'"), "Validate: a path with .. is an error: " + bad);
            var notProj = Errs(x => Row(x, 0, "builtin/ISASymbols/motor_isa_on.png"));
            Check(notProj.Contains("must be a project file under images/"), "Validate: a built-in name that was not adopted is an error: " + notProj);
            var binding = Errs(x => { x["bindings"] = new JsonObject { ["ImageName"] = "iif(::PLC.B3:0/15, \"images/a.png\", \"images/b.png\")" }; });
            Check(binding.Contains("ImageName is driven by StateTable_001 and also bound"), "Validate: ImageName driven by a table and also bound is an error: " + binding);
            var both = Errs(x => StateTables.Write(x, new StateTables.Table([new("0", Off, "off"), new("1", On, "on")], Off, null)));
            Check(both.Contains("Image State Table") && both.Contains("use one"), "Validate: the Animations picture and the 0.3.8 Image State Table on one Image is an error: " + both);
            var vcolor = Errs(x => x["animations"]![0]!["kind"] = VdObjects.ColorTable);
            Check(vcolor.Contains("is a Color Table but drives ImageName"), "Validate: a Color Table cannot drive ImageName: " + vcolor);
            var blank = Errs(x => Row(x, 1, ""));
            Check(blank.Length == 0, "Validate: a blank picture row is allowed (keeps Default)");
            var onNonImage = Errs(x => { x["type"] = "panel"; });
            Check(onNonImage.Contains("drives imageName, which this element does not have"), "Validate: a picture row on an element that is not an Image is an error: " + onNonImage);

            // Rename and delete-in-use see the rows
            var renamed = ImageLibrary.RenameImage(saved.Folder, On, "motor_running.png", re.Screens.SelectMany(s => s.Def.Objects), re.Sequences);
            var rows2 = VdObjects.ReadAnimations(ro)[0].States.Select(s => s.Set["imageName"]).ToList();
            Check(rows2[0] == renamed && renamed.EndsWith("motor_running.png") && rows2[1] == Fault, "renaming an image used by a picture row rewrites the row: " + renamed);
            try { ImageLibrary.DeleteImage(saved.Folder, Fault, re.ImageRefs()); Check(false, "delete of an image used by a picture row should be refused"); }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains("Animation StateTable_001 state 2 picture"), "delete is refused and names the table row: " + ex.Message.Split('\n')[0]); }
            Check(!re.Validate().HasErrors, "still validates after the rename");

            // Publish packages the picture rows (the used set includes them)
            var pubDir = Path.Combine(root, "pub");
            var spub = ProjectWriter.Save(re, pubDir, backupPrev: false, publish: true);
            Check(VdObjects.ReadAnimations(re.Screens.First(s => s.Def.Id == scr.Def.Id).Def.Objects.First(x => (string?)x["id"] == "imgAnim"))[0].States.All(s => ImageLibrary.Resolve(spub.Folder, s.Set["imageName"]) is not null),
                "Publish copies every picture row's file into the output folder");
        }
        finally
        {
            BuiltinSymbols.RootOverride = prev;
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
