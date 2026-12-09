namespace Studio500.View.Comms;

/// <summary>Named industrial HMI colors and a standard tint/shade grid for the Designer color picker (0.3.12.6).</summary>
public readonly record struct ColorSwatch(string Name, string Hex);

public static class ColorPalette
{
    public static readonly ColorSwatch[] Industrial =
    [
        new("Run Green", "#16A34A"),
        new("Ready / Lime", "#22C55E"),
        new("Fault / Stop Red", "#DC2626"),
        new("Alarm Bright Red", "#EF4444"),
        new("Warning Amber", "#F59E0B"),
        new("Caution Yellow", "#EAB308"),
        new("Info / Auto Blue", "#2563EB"),
        new("Cyan", "#06B6D4"),
        new("Neutral Light Gray", "#D1D5DB"),
        new("Steel Gray", "#6B7280"),
        new("Panel Charcoal", "#1F2937"),
        new("Slate", "#334155"),
        new("Pure White", "#FFFFFF"),
        new("Pure Black", "#000000"),
    ];

    /// <summary>8 columns by 5 rows of tints and shades (light to dark in each hue column).</summary>
    public static IReadOnlyList<string> Standard { get; } = BuildStandard();

    public const int StandardColumns = 8;
    public const int StandardRows = 5;

    static IReadOnlyList<string> BuildStandard()
    {
        // Hue columns: red, orange, yellow, green, cyan, blue, purple, gray (light to dark).
        string[] row0 = ["#FEE2E2", "#FFEDD5", "#FEF9C3", "#DCFCE7", "#CFFAFE", "#DBEAFE", "#F3E8FF", "#F3F4F6"];
        string[] row1 = ["#FCA5A5", "#FDBA74", "#FDE047", "#86EFAC", "#67E8F9", "#93C5FD", "#D8B4FE", "#D1D5DB"];
        string[] row2 = ["#EF4444", "#F97316", "#EAB308", "#22C55E", "#06B6D4", "#3B82F6", "#A855F7", "#9CA3AF"];
        string[] row3 = ["#B91C1C", "#C2410C", "#A16207", "#15803D", "#0E7490", "#1D4ED8", "#7E22CE", "#4B5563"];
        string[] row4 = ["#7F1D1D", "#7C2D12", "#713F12", "#14532D", "#164E63", "#1E3A8A", "#581C87", "#111827"];
        return [.. row0, .. row1, .. row2, .. row3, .. row4];
    }

    public static string Format(int r, int g, int b) =>
        $"#{Clamp(r):X2}{Clamp(g):X2}{Clamp(b):X2}";

    public static bool TryParse(string? text, out int r, out int g, out int b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 3 && IsHex(s))
        {
            r = Expand(s[0]); g = Expand(s[1]); b = Expand(s[2]);
            return true;
        }
        if (s.Length == 6 && IsHex(s))
        {
            r = Convert.ToInt32(s[0..2], 16);
            g = Convert.ToInt32(s[2..4], 16);
            b = Convert.ToInt32(s[4..6], 16);
            return true;
        }
        return false;
    }

    /// <summary>Empty or whitespace becomes "". A valid color becomes #RRGGBB. Invalid returns null.</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        return TryParse(text, out var r, out var g, out var b) ? Format(r, g, b) : null;
    }

    static int Clamp(int v) => v < 0 ? 0 : v > 255 ? 255 : v;
    static bool IsHex(string s)
    {
        foreach (var c in s)
            if (c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f') and not (>= 'A' and <= 'F')) return false;
        return true;
    }
    static int Expand(char c)
    {
        int v = c is >= '0' and <= '9' ? c - '0' : c is >= 'A' and <= 'F' ? c - 'A' + 10 : c - 'a' + 10;
        return (v << 4) | v;
    }
}
