using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>v040: 0.4.0 TIA Portal V15.1 Dark Mode palette, 3-part version, chrome audit, WCAG contrast.</summary>
static class V040Tests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        VersionIsThreePart040(Check);
        PaletteConstants(Check);
        ContrastChecks(Check);
        ChromeSourceAudit(Check);
        DarkSourceHasNoForbiddenChrome(Check);
    }

    static void VersionIsThreePart040(Action<bool, string> Check)
    {
        var repo = FindRepoRoot();
        Check(repo is not null, "repo root found for version check (got " + (repo ?? "null") + ")");
        if (repo is null) return;
        var props = File.ReadAllText(Path.Combine(repo, "src", "Directory.Build.props"));
        var m = Regex.Match(props, @"<Version>([^<]+)</Version>");
        Check(m.Success, "Directory.Build.props has a <Version> element");
        if (!m.Success) return;
        var ver = m.Groups[1].Value.Trim();
        Check(System.Text.RegularExpressions.Regex.IsMatch(ver, @"^0\.4\.\d+$"), "product version is 0.4.x 3-part (got " + ver + ")");
        Check(Regex.IsMatch(ver, @"^\d+\.\d+\.\d+$"), "version format is exactly Major.Minor.Patch (got " + ver + ")");
        Check(ver.Count(c => c == '.') == 2, "version has exactly two dots (no 4-part build number)");
    }

    static void PaletteConstants(Action<bool, string> Check)
    {
        var repo = FindRepoRoot();
        Check(repo is not null, "repo root found for palette constants");
        if (repo is null) return;
        var src = File.ReadAllText(Path.Combine(repo, "src", "Studio500.View", "Editor", "Dc.cs"));
        void Has(string name, string hex) =>
            Check(src.Contains($"public const string {name} = \"{hex}\"", StringComparison.Ordinal),
                "Dc." + name + " is " + hex);
        Has("SurfaceHex", "#1B2030");
        Has("BarHex", "#1B2030");
        Has("PanelHex", "#282F47");
        Has("FieldHex", "#282F47");
        Has("TabInactiveHex", "#282F47");
        Has("CardHex", "#3C4561");
        Has("WorkspaceHex", "#3C4561");
        Has("TabActiveHex", "#3C4561");
        Has("AccentHex", "#FF8000");
        Has("TabAccentHex", "#FF8000");
        Has("SteelHex", "#325996");
        Has("TextHex", "#F0F2F7");
        Has("FieldTextHex", "#F0F2F7");
        Has("MutedHex", "#B8C2D8");
        Has("OutlineHex", "#4A5578");
        Check(src.Contains("WorkspaceHex", StringComparison.Ordinal) && src.Contains("center", StringComparison.OrdinalIgnoreCase) || src.Contains("Workspace"),
            "Dc exposes a Workspace brush for the center backdrop around the HMI canvas");
    }

    static void ContrastChecks(Action<bool, string> Check)
    {
        void Pair(string fg, string bg, string name)
        {
            var r = Contrast(fg, bg);
            Check(r >= 4.5, name + " contrast is " + r.ToString("0.00", CultureInfo.InvariantCulture) + ":1 (need >= 4.5:1) for " + fg + " on " + bg);
        }
        Pair("#F0F2F7", "#1B2030", "primary text on deep navy chrome / status bar");
        Pair("#F0F2F7", "#282F47", "primary text on medium navy secondary surfaces");
        Pair("#F0F2F7", "#3C4561", "primary text on slate-blue elevated / workspace");
        Pair("#B8C2D8", "#1B2030", "muted text on deep navy chrome");
        Pair("#B8C2D8", "#282F47", "muted text on medium navy");
        Pair("#B8C2D8", "#3C4561", "muted text on slate-blue workspace");
        Pair("#1B2030", "#FF8000", "navy text on TIA orange accent (place banner / accent buttons)");
    }

    static void ChromeSourceAudit(Action<bool, string> Check)
    {
        var repo = FindRepoRoot();
        Check(repo is not null, "repo root found for 0.4.0 chrome audit");
        if (repo is null) return;
        var editor = Path.Combine(repo, "src", "Studio500.View", "Editor");
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ScreenCanvas.cs", "Dc.cs" };
        var allowLine = new[] { "Checker()", "Brushes.White, Geometry", "Brushes.IndianRed", "ChipBrush", "ChipText", "BindingKind." };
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
                if (ContainsAny(line, "Hc.Text", "Hc.Muted", "Hc.Panel", "Hc.Screen", "Hc.Field",
                        "Hc.HelpArea", "Hc.Bar", "Hc.BarMuted", "Hc.BarText", "Hc.Live")
                    && !line.Contains("DesignerUi."))
                    bad.Add($"{Path.GetFileName(file)}:{i + 1}: HMI/legacy palette on Designer chrome: {trim}");
                if (ContainsAny(line, "Foreground = Brushes.Black", "Foreground = Brushes.DimGray",
                        "Foreground = Brushes.DarkGray", "Foreground = Brushes.Gray"))
                    bad.Add($"{Path.GetFileName(file)}:{i + 1}: dark/gray brush on text: {trim}");
                if (ContainsAny(line, "Background = Brushes.White", "Background = Hc.Field")
                    && !line.Contains("pill", StringComparison.OrdinalIgnoreCase))
                    bad.Add($"{Path.GetFileName(file)}:{i + 1}: hardcoded light chrome background: {trim}");
            }
        }
        Check(bad.Count == 0, bad.Count == 0
            ? "Designer chrome sources use the TIA Dc palette (no leftover Hc.HelpArea/Bar/Live or dark-on-dark Foregrounds; ScreenCanvas excepted)"
            : "0.4.0 chrome audit failed:\n  " + string.Join("\n  ", bad.Take(20)));
    }

    static void DarkSourceHasNoForbiddenChrome(Action<bool, string> Check)
    {
        var repo = FindRepoRoot();
        if (repo is null) { Check(false, "repo root for forbidden-color scan"); return; }
        var src = File.ReadAllText(Path.Combine(repo, "src", "Studio500.View", "Editor", "Dc.cs"));
        var darkStart = src.IndexOf("var dark = Palette(", StringComparison.Ordinal);
        var lightStart = src.IndexOf("var light = Palette(", StringComparison.Ordinal);
        Check(darkStart >= 0 && lightStart > darkStart, "Dc.Install has distinct dark and light palettes");
        if (darkStart < 0 || lightStart <= darkStart) return;
        var dark = src[darkStart..lightStart];
        foreach (var hex in new[] { "#000000", "#3B82F6", "#2563EB", "#0078D4" })
            Check(!dark.Contains(hex, StringComparison.OrdinalIgnoreCase),
                "Dark palette / Fluent Dark overrides do not use forbidden " + hex);
        var constHexes = new List<string>();
        foreach (var line in src[..darkStart].Split('\n'))
        {
            var trim = line.Trim();
            if (trim.StartsWith("//") || trim.StartsWith("*") || trim.StartsWith("///")) continue;
            var m = System.Text.RegularExpressions.Regex.Match(trim, @"public const string \w+Hex = ""(#[0-9A-Fa-f]+)""");
            if (m.Success) constHexes.Add(m.Groups[1].Value);
        }
        foreach (var hex in new[] { "#000000", "#3B82F6", "#2563EB", "#0078D4" })
            Check(!constHexes.Any(h => h.Equals(hex, StringComparison.OrdinalIgnoreCase)),
                "no public Dark Dc hex constant is " + hex + " (consts: " + string.Join(", ", constHexes) + ")");
    }

    static double Contrast(string a, string b)
    {
        var la = RelLum(a);
        var lb = RelLum(b);
        var hi = Math.Max(la, lb);
        var lo = Math.Min(la, lb);
        return (hi + 0.05) / (lo + 0.05);
    }

    static double RelLum(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 8) hex = hex[2..];
        var r = int.Parse(hex[0..2], NumberStyles.HexNumber) / 255.0;
        var g = int.Parse(hex[2..4], NumberStyles.HexNumber) / 255.0;
        var b = int.Parse(hex[4..6], NumberStyles.HexNumber) / 255.0;
        double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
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
