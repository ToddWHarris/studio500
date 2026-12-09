using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Studio500.View.Comms;

/// <summary>v043: 0.4.3 themeable runtime chrome with TIA dark defaults, contrast, project overrides, old projects unchanged.</summary>
static class V043Tests
{
    public static void Run(Action<bool, string> Check)
    {
        var d = RuntimeTheme.Default;
        var low = d.ContrastPairs().Where(p => RuntimeTheme.Contrast(p.Fg, p.Bg) < 4.5).Select(p => p.Name + " " + RuntimeTheme.Contrast(p.Fg, p.Bg).ToString("0.0")).ToList();
        Check(low.Count == 0, "default theme: every text on fill pair is at least 4.5:1 " + string.Join(", ", low));
        var props = typeof(RuntimeTheme).GetProperties().Where(p => p.PropertyType == typeof(string)).Select(p => ((string)p.GetValue(d)!).ToUpperInvariant()).ToList();
        Check(props.All(RuntimeTheme.IsHex), "every default is a #RRGGBB color");
        Check(!props.Contains("#000000"), "no default is pure black");
        var palette = new HashSet<string> { "#1B2030", "#282F47", "#3C4561", "#FF8000", "#325996", "#F0F2F7", "#B8C2D8", "#4A5578" };
        Check(props.All(palette.Contains), "defaults use only the TIA dark palette");
        Check(RuntimeTheme.Contrast("#F0F2F7", "#1B2030") > 12 && Math.Abs(RuntimeTheme.Luminance("#FFFFFF") - 1) < 1e-9, "contrast helper sanity (text on bg above 12:1, white luminance 1)");

        var t = RuntimeTheme.Parse(JsonNode.Parse("{\"tabFill\":\"#112233\",\"tabText\":\"red\",\"widgetOn\":\"#abcdef\",\"bogus\":\"#FFFFFF\"}"));
        Check(t.TabFill == "#112233" && t.WidgetOn == "#ABCDEF", "a project theme overrides named colors (hex, any case)");
        Check(t.TabText == d.TabText && t.HeaderFill == d.HeaderFill, "bad values and unknown keys fall back to the dark defaults");
        Check(RuntimeTheme.Parse(null).TabFill == d.TabFill && RuntimeTheme.Parse(JsonNode.Parse("[1]")).WidgetFill == d.WidgetFill, "no theme (old projects) or a malformed one gives the defaults");

        var s = new StationFile();
        var json = JsonSerializer.Serialize(s, StationProject.Json);
        Check(!json.Contains("\"theme\"", StringComparison.OrdinalIgnoreCase), "a project without a theme saves no theme key (old projects stay byte-stable)");
        var s2 = JsonSerializer.Deserialize<StationFile>("{\"station\":\"X\",\"theme\":{\"tabSel\":\"#325996\"}}", StationProject.Json)!;
        Check(RuntimeTheme.Parse(s2.Theme).TabSel == "#325996" && JsonSerializer.Serialize(s2, StationProject.Json).Contains("tabSel"), "station.json theme round-trips");
        var back = JsonSerializer.Deserialize<StationFile>(JsonSerializer.Serialize(JsonSerializer.Deserialize<StationFile>("{\"station\":\"X\"}", StationProject.Json), StationProject.Json), StationProject.Json)!;
        Check(back.Theme is null, "an old station.json loads with Theme null");

        var repo = FindRepoRoot();
        var rend = File.ReadAllText(Path.Combine(repo, "src", "Studio500.View", "ScreenRenderer.cs"));
        int a = rend.IndexOf("void IoMonitor(", StringComparison.Ordinal), b = rend.IndexOf("void IssueList(", StringComparison.Ordinal);
        var seg = a >= 0 && b > a ? rend[a..b] : "";
        Check(seg.Length > 500 && !Regex.IsMatch(seg, @"Hc\.(Panel|Text|Muted|Field|Button|ButtonPressed|ButtonBorder|Bar|BarText|OnFill|OffFill|Live|Disabled|PanelBorder)\b"),
            "I/O monitor, alarm summary and comms widgets read only themeable colors (no light Hc palette)");
        var main = File.ReadAllText(Path.Combine(repo, "src", "Studio500.View", "MainWindow.cs"));
        var hdr = main[main.IndexOf("static Border MakeHeaderArrow", StringComparison.Ordinal)..];
        hdr = hdr[..hdr.IndexOf("Cursor = new Cursor(StandardCursorType.Hand)\n        };\n    }", hdr.IndexOf("MakeHeaderButton", StringComparison.Ordinal), StringComparison.Ordinal)];
        Check(!Regex.IsMatch(hdr, @"Hc\.(Button|ButtonBorder|Text)\b"), "Help, Back and Forward header controls use the themeable header colors");
        Check(main.Contains("Hc.ApplyTheme(RuntimeTheme.Parse(rt.Project.Station.Theme))") && main.Contains("Hc.TabSel : Hc.TabFill"), "the runtime applies the project theme; nav tabs use the tab colors");
    }

    static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "src", "Directory.Build.props"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }
}
