using Studio500.View.Comms;

/// <summary>v041: 0.4.1 generic New Project (one blank Main, no popups, no example users), canvas overlap, legacy warning.</summary>
static class V041Tests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-v041-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            FreshProject(Check, root);
            LegacyExampleUsersStillWarn(Check, projectFolder);
            Version041(Check);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* temp */ }
        }
    }

    static void FreshProject(Action<bool, string> Check, string root)
    {
        var p = NewProject.Create(new NewProjectOptions { Name = "DemoProject", Location = root, Title = "Demo Project", EndpointHost = "127.0.0.1", EndpointPort = 44878 });
        var screens = p.Screens.Where(s => !s.IsPopup).ToList();
        Check(screens.Count == 1, "fresh project has exactly one base screen");
        var main = screens[0].Def;
        Check(main.Id == "main" && main.Title == "Main" && main.Number == 1 && main.MinRole == 0,
            "the screen is Main, number 1, MinRole 0 (None)");
        Check(!p.Screens.Any(s => s.IsPopup) && p.Screens.All(s => s.Def.Id != "confirm"),
            "fresh project has no popups (no CONFIRM)");
        Check(!p.Screens.Any(s => s.Def.Id is "overview" or "production" or "io" or "alarms" or "diag" or "login"),
            "fresh project is not the old station-specific starter set");
        Check(p.Users.Count == 0 && !p.Users.Any(u => u.Example), "fresh project seeds no example users");
        Check(p.Station.HomeScreen == "main" && p.Station.NavBar.SequenceEqual(["main"]),
            "HomeScreen and nav bar point at Main only");
        Check(main.Objects.Count == 0, "Main is blank (no sample GO button or other widgets)");
        Check(!Overlaps(main.Objects), "no overlapping widgets on the starter canvas");
        var report = p.Validate();
        Check(!report.HasErrors, "fresh project validates with 0 errors");
        Check(!report.Warnings.Any(w => w.Contains("example users", StringComparison.Ordinal)),
            "fresh project has no 'example users are still in the project' warning");
    }

    static void LegacyExampleUsersStillWarn(Action<bool, string> Check, string projectFolder)
    {
        var ep = EditableProject.Load(projectFolder);
        var report = ep.Validate();
        Check(ep.Users.Any(u => u.Example), "Sample-Station (legacy) still holds example users");
        Check(report.Warnings.Any(w => w.Contains("example users are still in the project", StringComparison.Ordinal)),
            "legacy project with example users still warns");
        Check(ep.Screens.Any(s => s.Def.Id == "overview") && ep.Screens.Any(s => s.IsPopup && s.Def.Id == "confirm"),
            "Sample-Station screens and CONFIRM popup load unchanged");
    }

    static void Version041(Action<bool, string> Check)
    {
        var d = Directory.GetCurrentDirectory();
        var props = Path.Combine(d, "src", "Directory.Build.props");
        if (!File.Exists(props))
        {
            var walk = d;
            for (int i = 0; i < 8 && walk is not null; i++)
            {
                var cand = Path.Combine(walk, "src", "Directory.Build.props");
                if (File.Exists(cand)) { props = cand; break; }
                walk = Path.GetDirectoryName(walk);
            }
        }
        var text = File.Exists(props) ? File.ReadAllText(props) : "";
        Check(System.Text.RegularExpressions.Regex.IsMatch(text, @"<Version>0\.4\.\d+</Version>"), "Directory.Build.props Version is a 0.4.x 3-part version");
    }

    static bool Overlaps(IEnumerable<System.Text.Json.Nodes.JsonObject> objects)
    {
        var boxes = objects.Select(o => (
            X: (int?)o["x"] ?? 0, Y: (int?)o["y"] ?? 0,
            W: Math.Max(1, (int?)o["w"] ?? 1), H: Math.Max(1, (int?)o["h"] ?? 1)
        )).ToList();
        for (int i = 0; i < boxes.Count; i++)
        for (int j = i + 1; j < boxes.Count; j++)
        {
            var a = boxes[i]; var b = boxes[j];
            if (a.X < b.X + b.W && a.X + a.W > b.X && a.Y < b.Y + b.H && a.Y + a.H > b.Y)
                return true;
        }
        return false;
    }
}
