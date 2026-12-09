// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.4.3: themeable runtime chrome (nav tabs, header buttons, VIEW button, comms / alarm summary / I/O monitor widgets)
// with TIA dark defaults. A project may override any color with station.json "theme": { "tabFill": "#282F47", ... }.
// Object colors on screens are not affected: the HMI canvas stays WYSIWYG to each object's own fill and font colors.
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

public sealed class RuntimeTheme
{
    // Nav tabs. The active tab and the ALARMS alarm flash keep a highlight.
    public string TabFill { get; set; } = "#282F47";
    public string TabText { get; set; } = "#F0F2F7";
    public string TabBorder { get; set; } = "#4A5578";
    public string TabSel { get; set; } = "#325996";
    // Header Help / Back / Forward / STOP / WHY and the VIEW button on the alarm banner.
    public string HeaderFill { get; set; } = "#282F47";
    public string HeaderText { get; set; } = "#F0F2F7";
    public string HeaderBorder { get; set; } = "#4A5578";
    // Comms, alarm summary and I/O monitor widgets.
    public string WidgetFill { get; set; } = "#282F47";
    public string WidgetText { get; set; } = "#F0F2F7";
    public string WidgetMuted { get; set; } = "#B8C2D8";
    public string WidgetBorder { get; set; } = "#4A5578";
    public string WidgetRow { get; set; } = "#1B2030";
    public string WidgetHead { get; set; } = "#3C4561";
    public string WidgetHeadText { get; set; } = "#F0F2F7";
    public string WidgetTile { get; set; } = "#1B2030";
    public string WidgetTileOff { get; set; } = "#3C4561";
    public string WidgetOn { get; set; } = "#FF8000";
    public string WidgetOff { get; set; } = "#3C4561";

    // 0.4.4: the idle "No active alarms" strip and the ON / OFF squares on indicators.
    public string BannerFill { get; set; } = "#282F47";
    public string BannerText { get; set; } = "#F0F2F7";
    public string BannerBorder { get; set; } = "#4A5578";
    public string IndicatorOn { get; set; } = "#FF8000";
    public string IndicatorOff { get; set; } = "#1B2030";
    public string IndicatorOutline { get; set; } = "#B8C2D8";

    static readonly Regex HexRx = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);
    public static bool IsHex(string? s) => s is not null && HexRx.IsMatch(s);

    public static RuntimeTheme Default => new();

    /// <summary>Defaults, then each valid #RRGGBB the project's "theme" object names (unknown keys and bad values are ignored).</summary>
    public static RuntimeTheme Parse(JsonNode? node)
    {
        var t = new RuntimeTheme();
        if (node is not JsonObject o) return t;
        foreach (var p in typeof(RuntimeTheme).GetProperties().Where(p => p.PropertyType == typeof(string)))
        {
            var key = char.ToLowerInvariant(p.Name[0]) + p.Name[1..];
            if (o[key] is JsonValue v && v.TryGetValue<string>(out var s) && IsHex(s)) p.SetValue(t, s.ToUpperInvariant());
        }
        return t;
    }

    /// <summary>Text on its fill, the pairs that must keep 4.5:1.</summary>
    public IEnumerable<(string Name, string Fg, string Bg)> ContrastPairs()
    {
        yield return ("tab text on tab", TabText, TabFill);
        yield return ("tab text on active tab", TabText, TabSel);
        yield return ("header text on header button", HeaderText, HeaderFill);
        yield return ("widget text on widget", WidgetText, WidgetFill);
        yield return ("widget muted on widget", WidgetMuted, WidgetFill);
        yield return ("widget text on row", WidgetText, WidgetRow);
        yield return ("widget muted on row", WidgetMuted, WidgetRow);
        yield return ("widget head text on head", WidgetHeadText, WidgetHead);
        yield return ("widget text on tile", WidgetText, WidgetTile);
        yield return ("widget text on off tile", WidgetText, WidgetTileOff);
        yield return ("idle alarm strip text on strip", BannerText, BannerFill);
        yield return ("indicator outline on OFF square", IndicatorOutline, IndicatorOff);
        yield return ("indicator ON square on OFF square", IndicatorOn, IndicatorOff);
    }

    public static double Luminance(string hex)
    {
        double C(int i) { var c = Convert.ToInt32(hex.Substring(1 + i * 2, 2), 16) / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        return 0.2126 * C(0) + 0.7152 * C(1) + 0.0722 * C(2);
    }

    public static double Contrast(string a, string b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}
