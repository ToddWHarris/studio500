// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Screen size and resolution (View Designer: Project > Project Properties > Application tab > Type, Screen Scaling).
// Pure model code: the preset table, aspect ratio, fit mode, content height, resize with a backup copy first.
// Backward compatible: a project with no "display" in station.json is 1280x800, scale to fit (what View always did).
using System.Globalization;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>What the runtime does when the monitor is not the project's screen size. Same three choices as View Designer's
/// Screen Scaling: Scale with fixed aspect ratio, Stretch to fit, Do not scale.</summary>
public enum DisplayFit { Letterbox, Stretch, Actual }

/// <summary>station.json "display": the project screen size. Null in the file = 1280x800, letterbox.</summary>
public sealed class DisplayDef
{
    /// <summary>Preset id from <see cref="ScreenPresets"/> ("10.1-1280x800"), or "custom" / null.</summary>
    public string? Preset { get; set; }
    public int Width { get; set; } = DisplaySettings.DefaultWidth;
    public int Height { get; set; } = DisplaySettings.DefaultHeight;
    /// <summary>Diagonal in inches, informational (touch target size). Null = unknown.</summary>
    public double? DiagonalIn { get; set; }
    /// <summary>"letterbox" (default), "stretch" or "actual".</summary>
    public string? Fit { get; set; }
    /// <summary>Touch nav bar (opt in): the nav buttons share the whole bar and are 72 px high (12 mm is about 71 px on a 10.1 in
    /// 1280 x 800 panel) instead of the original 152 x 64. Null or false keeps the original buttons, so other projects do not change.</summary>
    public bool? NavTouch { get; set; }
}

public sealed record ScreenPreset(string Id, string Group, double DiagonalIn, int Width, int Height, string Models, string Source)
{
    public string Label => $"{Width} x {Height}  ({DisplaySettings.AspectLabel(Width, Height)})";
    public string Full => $"{DiagonalIn.ToString("0.0#", CultureInfo.InvariantCulture)} in  {Label}";
}

/// <summary>Standard industrial panel sizes, 7 to 15 inches. Every row is read from a maker's datasheet or product page;
/// the same list, with links, is in docs/screen-size-presets.md. Do not add a row without a source.</summary>
public static class ScreenPresets
{
    public const string Custom = "custom";

    public static readonly IReadOnlyList<ScreenPreset> All =
    [
        new("7.0-800x480",    "7 in",    7.0,   800,  480, "Maple HMI5070; Rockwell PanelView 5310 2713P-T7WD1 and 5510 2715P-T7WD", "maplesystems.com/download/43630; Rockwell 2713P-TD001"),
        new("7.0-1024x600",   "7 in",    7.0,  1024,  600, "Industrial Monitor Direct (IMD) 7 in monitors", "industrialmonitordirect.com/pages/touch-monitor-manual"),
        new("8.0-1024x768",   "8 in",    8.0,  1024,  768, "Industrial Monitor Direct (IMD) 8 in monitors", "industrialmonitordirect.com/pages/touch-monitor-manual"),
        new("9.0-800x480",    "9 in",    9.0,   800,  480, "Rockwell PanelView 5310 2713P-T9WD1 and 5510 2715P-T9WD", "Rockwell 2713P-TD001, 2715P-TD001"),
        new("10.1-1280x800",  "10.1 in", 10.1, 1280,  800, "Maple cMT3108XP and cMT3108XH; IMD 10.1 in monitors", "maplesystems.com/product/modelname/cmt3108xp; industrialmonitordirect.com"),
        new("10.1-1024x600",  "10.1 in", 10.1, 1024,  600, "Maple HMI5100Bv3 and cMT3102Xv2R", "maplesystems.com/product/modelname/hmi5100bv3"),
        new("10.1-1920x1200", "10.1 in", 10.1, 1920, 1200, "Advantech FPM-710SW monitor", "Advantech FPM-710SW datasheet"),
        new("10.4-800x600",   "10.4 in", 10.4,  800,  600, "Rockwell PanelView 5310 2713P-T10CD1 and 5510 2715P-T10CD; Maple HMI5104TH", "Rockwell 2713P-TD001; Maple technical note HMI5104TH"),
        new("10.4-1024x768",  "10.4 in", 10.4, 1024,  768, "Maple MON1010APv2 monitor; IMD 10.4 in monitors", "maplesystems.com/industrial-touchscreen-monitors"),
        new("12.1-1280x800",  "12.1 in", 12.1, 1280,  800, "Rockwell PanelView 5310 2713P-T12WD1 (the 5510 datasheet prints 1200 x 800); IMD 12.1 in", "Rockwell 2713P-TD001; industrialmonitordirect.com"),
        new("12.1-1024x768",  "12.1 in", 12.1, 1024,  768, "Maple HMI5120XL and MON1012APv2; Advantech FPM-7121T", "maplesystems.com/download/42798; Advantech FPM-7121T datasheet"),
        new("15.0-1024x768",  "15 in",   15.0, 1024,  768, "Rockwell PanelView 5510 2715P-T15CD; Maple HMI5150P and MON1015APv2; Advantech FPM-715; IMD 15 in", "Rockwell 2715P-TD001; maplesystems.com/download/43602; Advantech FPM-715 datasheet"),
    ];

    public static ScreenPreset? Find(string? id) =>
        All.FirstOrDefault(p => p.Id.Equals(id ?? "", StringComparison.OrdinalIgnoreCase));

    /// <summary>The preset with this exact size and diagonal, else the first preset with this exact size, else null.</summary>
    public static ScreenPreset? Match(int w, int h, double? diag = null) =>
        (diag is double d ? All.FirstOrDefault(p => p.Width == w && p.Height == h && Math.Abs(p.DiagonalIn - d) < 0.05) : null)
        ?? All.FirstOrDefault(p => p.Width == w && p.Height == h);

    public static IEnumerable<string> Groups => All.Select(p => p.Group).Distinct();
}

public static class DisplaySettings
{
    public const int DefaultWidth = 1280, DefaultHeight = 800;
    /// <summary>Locked chrome: title strip 64 + alarm line 40 above the content, nav bar 80 below it.</summary>
    public const int ContentTop = 104, NavHeight = 80;
    public const int MinWidth = 800, MinHeight = 480, MaxWidth = 3840, MaxHeight = 2400;
    /// <summary>Smallest comfortable touch target, in millimetres (the 10 inch brief: about 12 mm).</summary>
    public const double TouchMm = 12.0;

    public static string FitKey(DisplayFit f) => f switch { DisplayFit.Stretch => "stretch", DisplayFit.Actual => "actual", _ => "letterbox" };
    public static DisplayFit ParseFit(string? s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "stretch" => DisplayFit.Stretch,
        "actual" or "1:1" => DisplayFit.Actual,
        _ => DisplayFit.Letterbox,
    };

    /// <summary>View Designer's wording for each mode.</summary>
    public static string FitLabel(DisplayFit f) => f switch
    {
        DisplayFit.Stretch => "Stretch to fit",
        DisplayFit.Actual => "Do not scale (1:1)",
        _ => "Scale with fixed aspect ratio (letterbox)",
    };

    /// <summary>The project screen size and fit mode in effect. A missing or invalid "display" gives 1280x800, letterbox.</summary>
    public static (int W, int H, DisplayFit Fit) Resolve(StationFile? st)
    {
        var d = st?.Display;
        if (d is null) return (DefaultWidth, DefaultHeight, DisplayFit.Letterbox);
        return Check(d.Width, d.Height) is null ? (d.Width, d.Height, ParseFit(d.Fit)) : (DefaultWidth, DefaultHeight, ParseFit(d.Fit));
    }

    /// <summary>True when the project opted in to the touch nav bar (station.json display.navTouch).</summary>
    public static bool NavTouch(StationFile? st) => st?.Display?.NavTouch == true;

    /// <summary>Height of the area between the alarm line and the nav bar.</summary>
    public static int ContentHeight(int height) => height - ContentTop - NavHeight;

    /// <summary>Error text, or null when width x height can hold the locked chrome.</summary>
    public static string? Check(int w, int h)
    {
        if (w < MinWidth || w > MaxWidth) return $"Width must be {MinWidth} to {MaxWidth} pixels.";
        if (h < MinHeight || h > MaxHeight) return $"Height must be {MinHeight} to {MaxHeight} pixels.";
        if (ContentHeight(h) < 200) return "Height leaves less than 200 pixels for the screen content below the title strip and above the nav bar.";
        return null;
    }

    static readonly (int N, int D, string Name)[] Known =
        [(4, 3, "4:3"), (5, 4, "5:4"), (5, 3, "5:3"), (16, 10, "16:10"), (17, 10, "17:10"), (16, 9, "16:9"), (3, 2, "3:2"), (1, 1, "1:1")];

    /// <summary>"16:10 (1.60)", or "1.78 (near 16:9)" style text for sizes that are not an exact standard ratio.</summary>
    public static string AspectLabel(int w, int h)
    {
        if (w <= 0 || h <= 0) return "?";
        double r = (double)w / h;
        var rs = r.ToString("0.00", CultureInfo.InvariantCulture);
        foreach (var (n, d, name) in Known)
            if ((long)w * d == (long)h * n) return $"{name} ({rs})";
        var near = Known.OrderBy(k => Math.Abs((double)k.N / k.D - r)).First();
        return Math.Abs((double)near.N / near.D - r) < 0.03 ? $"{rs} (near {near.Name})" : rs;
    }

    /// <summary>Pixels per inch for a diagonal in inches, or null when the diagonal is unknown.</summary>
    public static double? Ppi(int w, int h, double? diagIn) =>
        diagIn is double d && d > 0 ? Math.Sqrt((double)w * w + (double)h * h) / d : null;

    /// <summary>Pixels in 12 mm on this panel, or null when the diagonal is unknown.</summary>
    public static int? TouchTargetPx(int w, int h, double? diagIn) =>
        Ppi(w, h, diagIn) is double p ? (int)Math.Round(TouchMm / 25.4 * p) : null;

    /// <summary>One line for the Designer: pixel size, aspect, content area, pixel density and the 12 mm touch target.</summary>
    public static string Describe(int w, int h, double? diagIn)
    {
        var s = $"{w} x {h}, aspect {AspectLabel(w, h)}, content area {w} x {ContentHeight(h)} between the title strip and the nav bar";
        if (Ppi(w, h, diagIn) is double p)
            s += $". At {diagIn!.Value.ToString("0.0#", CultureInfo.InvariantCulture)} in that is {p:0} pixels per inch, so a {TouchMm:0} mm touch target is about {TouchTargetPx(w, h, diagIn)} px";
        return s + ".";
    }

    /// <summary>The scale and offset the runtime uses to put a w x h design on a monitor of monW x monH.</summary>
    public static (double Sx, double Sy, double Dx, double Dy) Fit(DisplayFit fit, int w, int h, double monW, double monH)
    {
        if (w <= 0 || h <= 0 || monW <= 0 || monH <= 0) return (1, 1, 0, 0);
        switch (fit)
        {
            case DisplayFit.Stretch: return (monW / w, monH / h, 0, 0);
            case DisplayFit.Actual: return (1, 1, (monW - w) / 2, (monH - h) / 2);
            default:
                var s = Math.Min(monW / w, monH / h);
                return (s, s, (monW - w * s) / 2, (monH - h * s) / 2);
        }
    }
}

/// <summary>How objects move when the project screen size changes (View Designer: Scale with fixed aspect ratio, Stretch to
/// fit, Do not scale). Content anchors to the upper left, as View Designer does.</summary>
public enum ResizeMode { Proportional, Stretch, None }

public sealed record ResizeReport(int Screens, int Popups, int Objects, double Sx, double Sy, bool Fonts);

public static class DisplayResize
{
    /// <summary>Change the project screen size in memory: objects on base screens are scaled from the screen's own size to the
    /// new content area, popups from the old display to the new one. Callers back up first (<see cref="BackupSaved"/>) and
    /// then call <see cref="SetDisplay"/>.</summary>
    public static ResizeReport Apply(EditableProject p, int newW, int newH, ResizeMode mode, bool scaleFonts)
    {
        if (DisplaySettings.Check(newW, newH) is string why) throw new ArgumentException(why);
        var (oldW, oldH, _) = DisplaySettings.Resolve(p.Station);
        int newCH = DisplaySettings.ContentHeight(newH), oldCH = DisplaySettings.ContentHeight(oldH);
        int screens = 0, popups = 0, objects = 0;
        double lastSx = 1, lastSy = 1;
        foreach (var es in p.Screens)
        {
            var s = es.Def;
            bool popup = PopupLayout.IsPopup(s);
            double fromW = popup ? oldW : (s.Width > 0 ? s.Width : oldW);
            double fromH = popup ? oldH : (s.Height > 0 ? s.Height : oldCH);
            double toH = popup ? newH : newCH;
            var (sx, sy) = Factors(mode, fromW, fromH, newW, toH);
            double fs = mode == ResizeMode.Stretch ? Math.Min(sx, sy) : sx;
            foreach (var o in s.Objects)
            {
                objects++;
                Scale(o, "x", sx); Scale(o, "w", sx); Scale(o, "y", sy); Scale(o, "h", sy);
                if (scaleFonts) Scale(o, "fontSize", fs, min: 6);
                Scale(o, "cornerRadius", fs, min: 0);
                Scale(o, "padding", fs, min: 0);
            }
            if (popup)
            {
                if (s.Width > 0) s.Width = (int)Math.Max(80, Math.Round(s.Width * sx));
                if (s.Height > 0) s.Height = (int)Math.Max(80, Math.Round(s.Height * sy));
                if (s.X is int x) s.X = (int)Math.Round(x * sx);
                if (s.Y is int y) s.Y = (int)Math.Round(y * sy);
                popups++;
            }
            else { s.Width = newW; s.Height = newCH; screens++; }
            lastSx = sx; lastSy = sy;
        }
        return new ResizeReport(screens, popups, objects, lastSx, lastSy, scaleFonts);
    }

    static (double Sx, double Sy) Factors(ResizeMode mode, double fw, double fh, double tw, double th)
    {
        if (fw <= 0 || fh <= 0) return (1, 1);
        double sx = tw / fw, sy = th / fh;
        return mode switch
        {
            ResizeMode.Stretch => (sx, sy),
            ResizeMode.None => (1, 1),
            _ => (Math.Min(sx, sy), Math.Min(sx, sy)),
        };
    }

    static void Scale(JsonObject o, string key, double f, double min = 1)
    {
        if (!o.TryGetPropertyValue(key, out var n) || n is not JsonValue v) return;
        if (!v.TryGetValue<double>(out var d)) return;
        if (key is "x" or "y") min = int.MinValue;
        o[key] = (int)Math.Max(min, Math.Round(d * f));
    }

    /// <summary>Copy the saved project before a resize. A .s5v goes to backups/NAME.s5v.STAMP.size.bak; a folder project to
    /// NAME.STAMP.size.bak beside its folder (never a .s5l or .s5s). The original is not changed. Throws when the project
    /// was never saved or the target is not allowed (OneDrive).</summary>
    public static string BackupSaved(EditableProject p, DateTime? now = null)
    {
        var stamp = (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        if (p.S5vPath is string v && File.Exists(v))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(v))!;
            var bdir = Path.Combine(dir, "backups");
            if (ProjectWriter.Refuse(bdir) is string w1) throw new InvalidOperationException(w1);
            Directory.CreateDirectory(bdir);
            var bak = Path.Combine(bdir, Path.GetFileName(v) + "." + stamp + ".size.bak");
            for (int i = 2; File.Exists(bak); i++) bak = Path.Combine(bdir, Path.GetFileName(v) + "." + stamp + "-" + i + ".size.bak");
            File.Copy(v, bak);
            return bak;
        }
        if (p.SourceFolder is string f && Directory.Exists(f))
        {
            var src = Path.GetFullPath(f).TrimEnd('/', '\\');
            var dest = src + "." + stamp + ".size.bak";
            if (ProjectWriter.Refuse(dest) is string w2) throw new InvalidOperationException(w2);
            for (int i = 2; Directory.Exists(dest); i++) dest = src + "." + stamp + "-" + i + ".size.bak";
            CopyTree(src, dest);
            return dest;
        }
        throw new InvalidOperationException("Save the project before changing its screen size, so there is a file to back up.");
    }

    static void CopyTree(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(src, d)));
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            if (ProjectWriter.IsForeignFile(f)) continue;
            var to = Path.Combine(dest, Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to, overwrite: true);
        }
    }

    /// <summary>Write the chosen size into station.json (Display). The default 1280x800 letterbox with no preset is stored as
    /// null so an untouched project file stays byte-identical.</summary>
    public static void SetDisplay(StationFile st, int w, int h, string? presetId, double? diagIn, DisplayFit fit)
    {
        bool? navTouch = st.Display?.NavTouch;
        if (w == DisplaySettings.DefaultWidth && h == DisplaySettings.DefaultHeight && fit == DisplayFit.Letterbox && presetId is null && diagIn is null && navTouch != true)
        { st.Display = null; return; }
        st.Display = new DisplayDef
        {
            Preset = presetId, Width = w, Height = h, DiagonalIn = diagIn,
            Fit = fit == DisplayFit.Letterbox ? null : DisplaySettings.FitKey(fit),
            NavTouch = navTouch,
        };
    }
}
