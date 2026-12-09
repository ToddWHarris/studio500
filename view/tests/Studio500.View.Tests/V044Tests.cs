using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Studio500.View.Comms;

/// <summary>v044: 0.4.4 themed idle alarm strip and indicator squares, WHY NOT RUNNING? hidden in the Designer preview,
/// Designer canvas drawn by the runtime renderer.</summary>
static class V044Tests
{
    public static void Run(Action<bool, string> Check)
    {
        var d = RuntimeTheme.Default;
        Check(RuntimeTheme.Contrast(d.BannerText, d.BannerFill) >= 4.5, "idle alarm strip text on its fill is at least 4.5:1");
        Check(RuntimeTheme.Contrast(d.IndicatorOutline, d.IndicatorOff) >= 4.5, "indicator outline on the OFF square is at least 4.5:1");
        Check(RuntimeTheme.Contrast(d.IndicatorOn, d.IndicatorOff) >= 3.0, "ON square against the OFF square is at least 3:1");
        Check(d.ContrastPairs().Count(p => p.Name.Contains("alarm strip") || p.Name.Contains("indicator")) >= 3, "the new pairs are in the contrast list the default test checks");
        var white = new[] { d.BannerFill, d.IndicatorOff, d.IndicatorOn }.All(h => !h.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase) && !h.Equals("#E4E4E4", StringComparison.OrdinalIgnoreCase));
        Check(white, "no default is the old light gray / white (strip #E4E4E4, OFF square white)");
        var t = RuntimeTheme.Parse(JsonNode.Parse("{\"bannerFill\":\"#101010\",\"indicatorOn\":\"nope\",\"indicatorOff\":\"#0a0b0c\"}"));
        Check(t.BannerFill == "#101010" && t.IndicatorOff == "#0A0B0C" && t.IndicatorOn == d.IndicatorOn, "banner and indicator colors are overridable; a bad value falls back");

        var repo = FindRepoRoot();
        var canvas = File.ReadAllText(Path.Combine(repo, "src", "Studio500.View", "Editor", "ScreenCanvas.cs"));
        Check(!Regex.IsMatch(canvas, @"Btn\(L\.Why"), "Designer chrome preview draws no WHY NOT RUNNING? badge");
        Check(canvas.Contains("RenderObject(this, o, up)") && canvas.Contains("public Runtime? Preview"), "the canvas draws objects with the shared runtime renderer");
        Check(canvas.Contains("Hc.BannerFill") && !canvas.Contains("Hc.AlarmLine"), "the canvas idle alarm strip is themed");
        var rend = File.ReadAllText(Path.Combine(repo, "src", "Studio500.View", "ScreenRenderer.cs"));
        int a = rend.IndexOf("    void Indicator(", StringComparison.Ordinal), b = rend.IndexOf("    void Numeric(", StringComparison.Ordinal);
        var seg = rend[a..b];
        Check(seg.Contains("Hc.IndOn") && seg.Contains("Hc.IndOff") && !Regex.IsMatch(seg, @"Hc\.(OnFill|OffFill|Disabled)\b"), "indicator squares read the themed colors");
        var main = File.ReadAllText(Path.Combine(repo, "src", "Studio500.View", "MainWindow.cs"));
        Check(main.Contains("_banner.Background = Hc.BannerFill") && !main.Contains("Hc.AlarmLine"), "runtime idle alarm strip uses the themed fill");
    }

    static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "src", "Directory.Build.props"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }
}
