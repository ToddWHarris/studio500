using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>v03127: 0.3.12.7 unit checks (Assets Images vs Built-in, MinRole 0, numeric format, T/C .PRE whitelist).</summary>
static class V03127Tests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        Images(Check);
        SecurityDefaults(Check);
        NumericFmt(Check);
        PresetWhitelist(Check, projectFolder);
    }

    static void Images(Action<bool, string> Check)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-v03127-img-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var lib = Path.Combine(root, "module-library");
        var prev = BuiltinSymbols.RootOverride;
        try
        {
            BuiltinSymbols.WriteAll(lib);
            BuiltinSymbols.UseRootForTests(lib);
            var proj = NewProject.Create(new NewProjectOptions { Name = "ImgSplit", Location = root, Title = "IMAGES", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
            var saved = ProjectWriter.Save(proj, Path.Combine(root, "ImgSplit"), backupPrev: false);

            var none = ImageLibrary.AssetsList(saved.Folder, null);
            Check(!none.Builtin && none.CanMutate && none.Heading == "Assets > Images", "Assets > Images is the project-images view (not Built-in)");
            Check(none.Items.Count == 0 && none.ShowEmptyMessage, "Assets > Images is empty when the project has no imported images");
            Check(none.ShowEmptyMessage && ImageLibrary.EmptyProjectImagesMessage.Contains("Import Image", StringComparison.Ordinal),
                "empty-state text tells the user to click Import Image...");

            var builtin = ImageLibrary.AssetsList(saved.Folder, ImageLibrary.BuiltinPrefix.TrimEnd('/'));
            Check(builtin.Builtin && !builtin.CanMutate && builtin.Heading == "Assets > Images (Built-in)",
                "Built-in is a read-only catalog view");
            Check(builtin.Items.Count > 0 && builtin.Items.All(s => s.StartsWith("Built-in / ", StringComparison.Ordinal)),
                "Built-in lists only built-in library symbols (got " + builtin.Items.Count + ")");
            Check(!builtin.Items.Any(s => s.StartsWith("images/", StringComparison.OrdinalIgnoreCase)),
                "Built-in does not list project image paths");
            Check(none.Items.Count == 0 || none.Items.All(s => !s.StartsWith("Built-in / ", StringComparison.Ordinal)),
                "Assets > Images does not list Built-in symbols when empty");

            // Adopt a catalog symbol into images/Builtin/ and import a real project photo: Images must show only the photo.
            var sym = BuiltinSymbols.List().First();
            ImageLibrary.Adopt(saved.Folder, sym.ImageName);
            var adopted = ImageLibrary.ProjectImages(saved.Folder).Where(ImageLibrary.IsAdoptedBuiltin).ToList();
            Check(adopted.Count > 0, "adopting a catalog symbol writes under images/Builtin/");

            var srcPng = Path.Combine(root, "photo.png");
            var pix = new uint[8 * 8];
            Array.Fill(pix, 0xFF22C55Eu);
            ImageCodec.WritePngFile(srcPng, 8, 8, pix);
            var imported = ImageLibrary.Import(saved.Folder, null, srcPng);

            var after = ImageLibrary.AssetsList(saved.Folder, null);
            Check(after.Items.Count == 1 && after.Items[0] == imported && !after.ShowEmptyMessage,
                "Assets > Images lists only the imported project image, not adopted Built-in copies (got " + string.Join(", ", after.Items) + ")");
            Check(!after.Items.Any(ImageLibrary.IsAdoptedBuiltin), "Assets > Images excludes images/Builtin/");
            var stillBuiltin = ImageLibrary.AssetsList(saved.Folder, ImageLibrary.BuiltinPrefix.TrimEnd('/'));
            Check(stillBuiltin.Items.Count == builtin.Items.Count, "Built-in catalog count is unchanged after a project import");
        }
        finally
        {
            BuiltinSymbols.UseRootForTests(prev);
            try { Directory.Delete(root, true); } catch { }
        }
    }

    static void SecurityDefaults(Action<bool, string> Check)
    {
        Check(WidgetSecurity.NewItemMinRole == 0 && WidgetSecurity.NewPlacementMinRole == 0,
            "new-item MinRole constant is 0 (None, no login required)");
        Check(new TagDef().MinRole == 0, "a new tags.json TagDef defaults to MinRole 0");
        Check(new TagDbTag().MinRole == 0, "a new Tag Database tag defaults to MinRole 0");
        Check(new ScreenDef().MinRole == 0, "a new ScreenDef defaults to MinRole 0");

        var root = Path.Combine(Path.GetTempPath(), "studio500-view-v03127-sec-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            var p = NewProject.Create(new NewProjectOptions { Name = "SecSta", Location = root, Title = "SEC", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
            Check(p.Screens.All(s => s.Def.MinRole == 0), "New Project starter screens and popups have MinRole 0");

            var scr = ScreenOps.NewScreen(p, 20, "New Screen");
            Check(scr.Def.MinRole == 0, "New Screen... stores MinRole 0");
            var pop = ScreenOps.NewPopup(p, "New Popup");
            Check(pop.Def.MinRole == 0, "New Popup... stores MinRole 0");

            // A tags.json row that still has the old default 1 must not be stamped onto a newly created Tag Database tag.
            p.Tags.Add(new TagDef { Address = "N7:99", Name = "OLD_DEFAULT", Type = "INT16", Writable = true, MinRole = 1, Source = "test" });
            var plc = TagRefactor.NewPlcTag(p, "N7:99", "NEW_PLC");
            Check(plc.MinRole == 0, "New PLC tag / Create from tags.json defaults MinRole to 0, not the tags.json 1 (got " + plc.MinRole + ")");

            p.TagDb ??= new TagDatabase();
            var hmi = new TagDbTag { Name = "NEW_HMI", Folder = "HMI", DataType = "INT", Access = "ReadWrite", MinRole = WidgetSecurity.NewItemMinRole, InitialValue = JsonValue.Create(0) };
            Check(hmi.MinRole == 0, "New HMI tag stores MinRole 0");

            var csv = "Name,Folder,DataType,Access\nCSV_NEW,HMI,INT,ReadWrite\n";
            var preview = TagDbOps.PreviewCsv(p, csv);
            var row = preview.Single(r => r.Name == "CSV_NEW");
            Check(row.Tag is not null && row.Tag.MinRole == 0,
                "CSV import with no MinRole column defaults a new tag to 0 (got " + (row.Tag?.MinRole.ToString() ?? "null") + ")");

            var csv2 = "Name,Folder,DataType,Access,MinRole\nCSV_ENG,HMI,INT,ReadWrite,3\n";
            var preview2 = TagDbOps.PreviewCsv(p, csv2);
            var eng = preview2.Single(r => r.Name == "CSV_ENG");
            Check(eng.Tag is not null && eng.Tag.MinRole == 3, "CSV import still honors an explicit MinRole column (got " + (eng.Tag?.MinRole.ToString() ?? "null") + ")");

            // Widgets: ObjectFactory stores WidgetSecurity.NewPlacementMinRole on write controls (0.3.12.6 / 0.3.12.7).
            var btn = new JsonObject { ["type"] = "button", ["minRole"] = WidgetSecurity.NewPlacementMinRole };
            var num = new JsonObject { ["type"] = NumericInputs.Type, ["minRole"] = WidgetSecurity.NewPlacementMinRole };
            Check(WidgetSecurity.EffectiveMinRole(btn) == 0 && WidgetSecurity.EffectiveMinRole(num) == 0,
                "a newly placed Button or Numeric Input with stored minRole 0 is None (no login required)");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    static void NumericFmt(Action<bool, string> Check)
    {
        var legacy = new JsonObject { ["type"] = "numeric" };
        Check(!NumericFormat.UsesFormat(legacy), "an object with no format keys keeps the historical look");
        Check(NumericInputs.Confirm(new JsonObject { ["type"] = "numericInput" }), "missing confirm still means true (legacy)");
        Check(!NumericInputs.Confirm(new JsonObject { ["type"] = "numericInput", ["confirmWrite"] = false }), "confirmWrite false wins on a new Numeric Input");
        Check(NumericInputs.Confirm(new JsonObject { ["type"] = "numericInput", ["confirm"] = false, ["confirmWrite"] = true }), "confirmWrite wins over confirm");
        Check(NumericInputs.Min(new JsonObject { ["minValue"] = 10, ["min"] = 0 }) == 10 && NumericInputs.Max(new JsonObject { ["maxValue"] = 99 }) == 99,
            "minValue / maxValue are aliases of min / max");

        var o = new JsonObject
        {
            ["type"] = "numeric",
            ["integerDigits"] = NumericFormat.DefaultIntegerDigits,
            ["decimalPlaces"] = 2,
            ["leadingZeros"] = false
        };
        Check(NumericFormat.UsesFormat(o) && NumericFormat.IntegerDigits(o) == 5 && NumericFormat.DecimalPlaces(o) == 2, "new format keys: 5 integer digits, 2 decimal places");
        Check(NumericFormat.Placeholder(o) == "#####.##", "placeholder for 5.2 is #####.##");
        Check(NumericFormat.Format(123.4, o) == "123.40", "123.4 with 2 decimal places is 123.40");
        Check(NumericFormat.Format(123456.7, o) == "#####.##", "overflow (integer part wider than 5) shows the placeholder mask");
        Check(NumericFormat.Format(-123456.7, o) == "-#####.##", "negative overflow keeps a leading minus on the mask");
        o["leadingZeros"] = true;
        Check(NumericFormat.Placeholder(o) == "00000.00", "leading zeros placeholder is 00000.00");
        Check(NumericFormat.Format(12.5, o) == "00012.50", "leading zeros pads the integer part");
        o["integerDigits"] = 99;
        Check(NumericFormat.IntegerDigits(o) == NumericFormat.MaxIntegerDigits, "integerDigits is clamped to 10");
        o["decimalPlaces"] = -3;
        Check(NumericFormat.DecimalPlaces(o) == 0, "decimalPlaces is clamped to 0..6");
    }

    static void PresetWhitelist(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-v03127-pre-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            var folder = Path.Combine(root, "Sample-Station");
            CopyTree(projectFolder, folder);
            var ep = EditableProject.Load(folder);
            Check(ep.Station.WritablePresets is null, "Sample-Station station.json has no writablePresets (null = T and C on)");
            var pol = new WritePolicy(ep.ToStationProject());
            Check(pol.Check("T4:3.PRE", 3) is null && pol.Check("C5:3.PRE", 3) is null, "T4:3.PRE and C5:3.PRE validate as writable while the whitelist boxes are on");
            Check(pol.Check("T4:3.ACC", 3) is not null && pol.Check("T4:3/DN", 3) is not null, ".ACC and status bits stay refused");
            Check(pol.Check("B3:0/5", 3) is not null && pol.Check("B3:0/11", 3) is not null && pol.Check("B3:0/12", 3) is not null, "B3:0/5, /11 and /12 stay refused");
            Check(pol.Check("I:1.0", 3) is not null && pol.Check("O:2.0", 3) is not null && pol.Check("S:1", 3) is not null, "I, O and S stay refused");
            ep.Station.WritablePresets = new List<string> { "C" };
            var polC = new WritePolicy(ep.ToStationProject());
            Check(polC.Check("T4:3.PRE", 3) is string tOff && tOff.Contains("Timer") && tOff.Contains("unchecked"), "unchecking T refuses T4:3.PRE: " + polC.Check("T4:3.PRE", 3));
            Check(polC.Check("C5:3.PRE", 3) is null, "C5:3.PRE stays allowed when only C is checked");
            var addr = SlcAddress.Parse("T4:99.PRE");
            Check(PlcLinkOptions.DefaultTagWritable(addr), "a new .PRE tag defaults to writable");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    static void CopyTree(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(src, dst));
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(src, dst), overwrite: true);
    }
}
