using System.Text;
using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>v03128: 0.3.12.8 Project Images, compile image pruning, numeric 0 left digits, popup layout defaults, Designer chrome contrast scan.</summary>
static class V03128Tests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-v03128-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            ImagesTree(Check);
            CompilePrune(Check, root);
            NumericZeroDigits(Check);
            PopupDefaults(Check);
            RequiredSecurityLabels(Check);
            ChromeSourceAudit(Check);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* temp */ }
        }
    }

    static void ImagesTree(Action<bool, string> Check)
    {
        var none = ImageLibrary.AssetsList(null, null);
        Check(!none.Builtin && none.CanMutate && none.Heading == "Assets > Images",
            "parent Images still shows the project-images view (heading Assets > Images)");
        var proj = ImageLibrary.AssetsList(null, ImageLibrary.ProjectImagesKey);
        Check(!proj.Builtin && proj.CanMutate && proj.Heading == "Assets > Images > Project Images",
            "explicit Project Images child has heading Assets > Images > Project Images");
        Check(ImageLibrary.IsProjectImagesRoot(null) && ImageLibrary.IsProjectImagesRoot(ImageLibrary.ProjectImagesKey),
            "null and project-images are the Project Images root");
        Check(!ImageLibrary.IsProjectImagesRoot(ImageLibrary.BuiltinPrefix.TrimEnd('/')),
            "Built-in is not the Project Images root");
        var builtin = ImageLibrary.AssetsList(null, ImageLibrary.BuiltinPrefix.TrimEnd('/'));
        Check(builtin.Builtin && !builtin.CanMutate && builtin.Heading == "Assets > Images (Built-in)",
            "Built-in stays a read-only catalog beside Project Images");
    }

    static byte[] TinyPng()
    {
        // 1x1 opaque PNG
        return Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==");
    }

    static void CompilePrune(Action<bool, string> Check, string root)
    {
        var dest = Path.Combine(root, "Projects", "Plant", "PRUNE");
        Directory.CreateDirectory(dest);
        var p = NewProject.Create(new NewProjectOptions { Name = "PRUNE", Location = Path.Combine(root, "Projects", "Plant"), Title = "PRUNE", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
        var saved = ProjectWriter.Save(p, dest, backupPrev: false);
        var folder = saved.Folder;
        // Used static image + used state-table image + unused project + unused built-in copy
        var imgDir = Path.Combine(folder, "images", "Custom");
        Directory.CreateDirectory(imgDir);
        Directory.CreateDirectory(Path.Combine(folder, "images", "Builtin", "Arrows"));
        var used = TinyPng();
        var state = TinyPng(); state[state.Length - 8] ^= 0x11;
        var unused = TinyPng(); unused[unused.Length - 8] ^= 0x22;
        var unusedBi = TinyPng(); unusedBi[unusedBi.Length - 8] ^= 0x33;
        File.WriteAllBytes(Path.Combine(imgDir, "used.png"), used);
        File.WriteAllBytes(Path.Combine(imgDir, "state.png"), state);
        File.WriteAllBytes(Path.Combine(imgDir, "unused.png"), unused);
        File.WriteAllBytes(Path.Combine(folder, "images", "Builtin", "Arrows", "spare.png"), unusedBi);

        var scr = p.Screens.First(s => !s.IsPopup);
        scr.Def.Objects.Add(new JsonObject
        {
            ["id"] = "imgStatic", ["type"] = "image", ["x"] = 8, ["y"] = 8, ["w"] = 32, ["h"] = 32,
            ["imageName"] = "images/Custom/used.png"
        });
        p.Tags.Add(new TagDef { Address = "N7:0", Name = "STATE", Type = "INT16", Source = "test" });
        var lamp = new JsonObject
        {
            ["id"] = "imgState", ["type"] = "image", ["x"] = 48, ["y"] = 8, ["w"] = 32, ["h"] = 32,
            ["imageName"] = "images/Custom/used.png",
            ["bindings"] = new JsonObject { ["StateValue"] = "::PLC.N7:0" },
            ["stateTable"] = new JsonObject
            {
                ["default"] = "images/Custom/used.png",
                ["rows"] = new JsonArray
                {
                    new JsonObject { ["value"] = "0", ["imageName"] = "images/Custom/used.png" },
                    new JsonObject { ["value"] = "1", ["imageName"] = "images/Custom/state.png" }
                }
            }
        };
        scr.Def.Objects.Add(lamp);

        var s5v = p.S5vPath ?? Path.Combine(folder, "PRUNE.s5v");
        ViewFile.SaveS5v(p, s5v);
        var srcPay = S5Bin.Read(s5v);
        Check(srcPay.Get("assets/images/Custom/unused.png") is not null
            && srcPay.Get("assets/images/Builtin/Arrows/spare.png") is not null
            && srcPay.Get("assets/images/Custom/used.png") is not null
            && srcPay.Get("assets/images/Custom/state.png") is not null,
            "source .s5v contains used, state-table, unused project and unused built-in images");

        ViewFile.CompileResult cr;
        try { cr = ViewFile.Compile(s5v, null, "0.3.12.8+test"); }
        catch (Exception ex) { Check(false, "Compile should succeed (got " + ex.Message + ")"); return; }
        var rp = S5Bin.Read(cr.Path);
        var rt = JsonNode.Parse(rp.Get("runtime.json")!)!.AsObject();
        Check(rp.Get("assets/images/Custom/used.png") is byte[] u && u.SequenceEqual(used),
            "compiled .s5r keeps the referenced static image");
        Check(rp.Get("assets/images/Custom/state.png") is byte[] st && st.SequenceEqual(state),
            "compiled .s5r keeps the referenced state-table image");
        Check(rp.Get("assets/images/Custom/unused.png") is null,
            "compiled .s5r omits the unused project image");
        Check(rp.Get("assets/images/Builtin/Arrows/spare.png") is null,
            "compiled .s5r omits the unused built-in image");
        var omitted = rt["omittedImages"] as JsonArray;
        Check(omitted is not null
            && omitted.Any(n => (string?)n == "assets/images/Custom/unused.png")
            && omitted.Any(n => (string?)n == "assets/images/Builtin/Arrows/spare.png"),
            "runtime.json omittedImages lists unused project and unused built-in images");
        Check(rp.Get("station.json") is not null && rp.Get("tags.json") is not null && rp.Get("runtime.json") is not null,
            "non-image project entries are still packed with runtime.json");
    }

    static void NumericZeroDigits(Action<bool, string> Check)
    {
        var o = new JsonObject { ["integerDigits"] = 0, ["decimalPlaces"] = 2 };
        Check(NumericFormat.IntegerDigits(o) == 0 && NumericFormat.DecimalPlaces(o) == 2, "0 left digits is allowed when right digits is 2");
        Check(NumericFormat.Placeholder(o) == ".##", "placeholder for 0 left / 2 right is .##");
        Check(NumericFormat.Format(0.25, o) == ".25", "0.25 with 0 left / 2 right formats as .25");
        Check(NumericFormat.Format(1.25, o) == ".##", "1.25 overflows 0 left digits and shows the placeholder");
        var z = new JsonObject { ["integerDigits"] = 0, ["decimalPlaces"] = 0 };
        Check(NumericFormat.BothZeroClamped(z) && NumericFormat.IntegerDigits(z) == 1,
            "both 0 clamps left digits to 1");
        Check(NumericFormat.Placeholder(z) == "#", "clamped both-0 placeholder is a single #");
        Check(NumericFormat.Format(7, z) == "7", "clamped both-0 formats a single integer digit");
    }

    static void PopupDefaults(Action<bool, string> Check)
    {
        var s = new ScreenDef { Id = "p1", Title = "Tips", Kind = "popup", Width = 0, Height = 0 };
        Check(PopupLayout.IsPopup(s), "Kind popup is a popup");
        Check(PopupLayout.Width(s) == 480 && PopupLayout.Height(s) == 320, "empty size uses 480x320 defaults");
        Check(PopupLayout.Centered(s) && PopupLayout.Modal(s) && PopupLayout.ShowTitleBar(s) && PopupLayout.ShowCloseButton(s),
            "null chrome/behavior defaults: centered, modal, title bar, close button");
        Check(!PopupLayout.CloseOnOutsideTap(s) && PopupLayout.X(s) == 0 && PopupLayout.Y(s) == 0 && PopupLayout.BorderThickness(s) == 1,
            "null position defaults: not close-on-outside-tap, X/Y 0, border 1");

        var p = NewProject.Create(new NewProjectOptions { Name = "POP", Location = Path.Combine(Path.GetTempPath(), "studio500-view-v03128-pop-" + Guid.NewGuid().ToString("N")[..8]), Title = "POP", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
        var pop = ScreenOps.NewPopup(p, "Hints");
        Check(pop.Def.Width == 480 && pop.Def.Height == 320 && pop.Def.MinRole == 0,
            "New Popup is 480x320 with Required security None (0)");
        var json = System.Text.Json.JsonSerializer.Serialize(pop.Def, StationProject.Json);
        Check(!json.Contains("centered") && !json.Contains("modal") && !json.Contains("showTitleBar") && !json.Contains("backgroundColor"),
            "new popup JSON omits null chrome properties so older files stay compact");
        try { Directory.Delete(p.SourceFolder is null ? Path.GetTempPath() : Path.GetDirectoryName(Path.GetDirectoryName(p.SourceFolder!)) ?? p.SourceFolder, true); } catch { }
    }

    static void RequiredSecurityLabels(Action<bool, string> Check)
    {
        var labels = WidgetSecurity.RequiredSecurityChoices(null).Select(c => c.Label).ToList();
        Check(labels.Contains("None (0)") && labels.Contains("Operator (1)") && labels.Contains("Maintenance (2)") && labels.Contains("Engineer (3)"),
            "Required security choices are None (0), Operator (1), Maintenance (2), Engineer (3)");
    }

    static void ChromeSourceAudit(Action<bool, string> Check)
    {
        var repo = FindRepoRoot();
        Check(repo is not null, "repo root found for chrome audit (got " + (repo ?? "null") + ")");
        if (repo is null) return;
        var editor = Path.Combine(repo, "src", "Studio500.View", "Editor");
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ScreenCanvas.cs", "Dc.cs" };
        // Color-empty checkerboard in the picker is a swatch glyph, not chrome.
        var allowLine = new[] { "Checker()", "Brushes.White, Geometry", "Brushes.IndianRed" };
        var bad = new List<string>();
        foreach (var file in Directory.GetFiles(editor, "*.cs"))
        {
            if (allowed.Contains(Path.GetFileName(file))) continue;
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trim = line.Trim();
                if (trim.StartsWith("//") || trim.StartsWith("*")) continue;
                if (allowLine.Any(a => line.Contains(a))) continue;
                if (ContainsAny(line, "Hc.Text", "Hc.Muted", "Hc.Panel", "Hc.Screen", "Hc.Field")
                    && !line.Contains("DesignerUi."))
                    bad.Add($"{Path.GetFileName(file)}:{i + 1}: hardcoded HMI palette on Designer chrome: {trim}");
                if (ContainsAny(line, "Foreground = Brushes.Black", "Foreground = Brushes.DimGray",
                        "Foreground = Brushes.DarkGray", "Foreground = Brushes.Gray"))
                    bad.Add($"{Path.GetFileName(file)}:{i + 1}: dark/gray brush on text: {trim}");
                if (ContainsAny(line, "Background = Brushes.White", "Background = Hc.Field")
                    && !line.Contains("pill", StringComparison.OrdinalIgnoreCase))
                    bad.Add($"{Path.GetFileName(file)}:{i + 1}: hardcoded light chrome background: {trim}");
            }
        }
        Check(bad.Count == 0, bad.Count == 0
            ? "Designer chrome sources have no hardcoded Hc.Text/Panel/Screen or dark-on-dark Foregrounds (ScreenCanvas and Dc excepted)"
            : "Designer chrome contrast audit failed:\n  " + string.Join("\n  ", bad.Take(20)));
    }

    static bool ContainsAny(string line, params string[] needles) => needles.Any(n => line.Contains(n, StringComparison.Ordinal));

    static string? FindRepoRoot()
    {
        var d = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && d is not null; i++)
        {
            if (File.Exists(Path.Combine(d, "src", "Studio500.View.slnx"))) return d;
            d = Path.GetDirectoryName(d);
        }
        var cwd = Directory.GetCurrentDirectory();
        if (File.Exists(Path.Combine(cwd, "src", "Studio500.View.slnx"))) return cwd;
        return null;
    }
}
