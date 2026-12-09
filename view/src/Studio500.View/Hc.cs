using Avalonia;
using Avalonia.Media;

namespace Studio500.View;

/// <summary>
/// Palette and type scale, styled after the View Designer r27 look (style reference only; no customer content).
/// Colors: HMI_Design_Standard_r3 section 3 and the r27 screen XML. Sizes: r27 XML values scaled from the
/// 800 x 552 user screen to our 1280 x 800 panel (x 1.6).
/// </summary>
static class Hc
{
    public static readonly IBrush Screen = B("#D6D6D6");        // std r3 3; S01 L11
    public static readonly IBrush Panel = B("#E4E4E4");         // std r3 3; S01 L33
    public static readonly IBrush PanelBorder = B("#6E6E6E");   // S01 L33 panel border
    public static readonly IBrush PanelHeader = B("#E4E4E4");
    public static readonly IBrush Bar = B("#3C4650");           // std r3 3; S01 L4337 title strip, L5565 nav bar
    public static readonly IBrush Bar2 = B("#3C4650");          // S01 L4471 mode text fill (AUTO)
    public static readonly IBrush BarEdge = B("#505050");
    public static readonly IBrush BarText = B("#FFFFFF");
    public static readonly IBrush BarMuted = B("#D0D5DA");
    public static readonly IBrush AlarmLine = B("#E4E4E4");     // S01 L4649 alarm line
    public static readonly IBrush Accent = B("#8C9BAA");        // std r3 3: pressed or selected; S01 L5587
    public static readonly IBrush Text = B("#202020");          // std r3 3
    public static readonly IBrush Muted = B("#505050");
    public static readonly IBrush Live = B("#0A3C78");          // std r3 3; S01 L115
    public static readonly IBrush Field = B("#FFFFFF");         // std r3 3: editable field
    public static readonly IBrush Outline = B("#6E6E6E");       // std r3 3
    public static readonly IBrush EquipIdle = B("#BEBEBE");
    public static readonly IBrush EquipRun = B("#9A9A9A");
    // 0.4.3: themeable chrome (RuntimeTheme, dark defaults); MainWindow applies the project's station.json "theme" at startup.
    public static IBrush TabFill = B("#282F47"), TabText = B("#F0F2F7"), TabBorder = B("#4A5578"), TabSel = B("#325996"),
        HdrFill = B("#282F47"), HdrText = B("#F0F2F7"), HdrBorder = B("#4A5578"),
        WFill = B("#282F47"), WText = B("#F0F2F7"), WMuted = B("#B8C2D8"), WBorder = B("#4A5578"), WRow = B("#1B2030"),
        WHead = B("#3C4561"), WHeadText = B("#F0F2F7"), WTile = B("#1B2030"), WTileOff = B("#3C4561"), WOn = B("#FF8000"), WOff = B("#3C4561"),
        BannerFill = B("#282F47"), BannerText = B("#F0F2F7"), BannerBorder = B("#4A5578"), IndOn = B("#FF8000"), IndOff = B("#1B2030"), IndOutline = B("#B8C2D8");
    // Text drawn straight on the screen background (not on a widget fill): dark on a light screen, the widget colors on a dark one.
    public static IBrush ScreenText = B("#202020"), ScreenMuted = B("#505050");
    public static void SetScreenBackground(string? hex)
    {
        bool light = !Studio500.View.Comms.RuntimeTheme.IsHex(hex) || Studio500.View.Comms.RuntimeTheme.Luminance(hex!) > 0.4;
        ScreenText = light ? Text : WText; ScreenMuted = light ? Muted : WMuted;
        ScreenIsLight = light;
    }
    /// <summary>Weekend V13: true when the current screen background is light (the r27 default). Widgets with no fill of
    /// their own pick their default box from this: the light field on a light screen, the theme widget fill on a dark one.</summary>
    public static bool ScreenIsLight { get; private set; } = true;
    public static void ApplyTheme(Studio500.View.Comms.RuntimeTheme t)
    {
        TabFill = B(t.TabFill); TabText = B(t.TabText); TabBorder = B(t.TabBorder); TabSel = B(t.TabSel);
        HdrFill = B(t.HeaderFill); HdrText = B(t.HeaderText); HdrBorder = B(t.HeaderBorder);
        WFill = B(t.WidgetFill); WText = B(t.WidgetText); WMuted = B(t.WidgetMuted); WBorder = B(t.WidgetBorder); WRow = B(t.WidgetRow);
        WHead = B(t.WidgetHead); WHeadText = B(t.WidgetHeadText); WTile = B(t.WidgetTile); WTileOff = B(t.WidgetTileOff);
        WOn = B(t.WidgetOn); WOff = B(t.WidgetOff);
        BannerFill = B(t.BannerFill); BannerText = B(t.BannerText); BannerBorder = B(t.BannerBorder);
        IndOn = B(t.IndicatorOn); IndOff = B(t.IndicatorOff); IndOutline = B(t.IndicatorOutline);
    }
    public static readonly IBrush Button = B("#C8C8C8");        // std r3 3; S01 L904
    public static readonly IBrush ButtonBorder = B("#505050");
    public static readonly IBrush ButtonPressed = B("#8C9BAA");
    public static readonly IBrush OnFill = B("#0A3C78");        // S01 L237 lamp on
    public static readonly IBrush OffFill = B("#FFFFFF");       // S01 L215 lamp off
    public static readonly IBrush Active = B("#0A3C78");        // S12 L181 selected bar
    public static readonly IBrush Disabled = Hatch();           // std r3 3: #A0A0A0 crosshatch
    public static readonly IBrush DisabledText = B("#505050");
    public static readonly IBrush P1 = B("#E00000");
    public static readonly IBrush P2 = B("#FF8C00");
    public static readonly IBrush P3 = B("#FFD200");
    public static readonly IBrush P4 = B("#00B4E6");
    public static readonly IBrush Shelved = B("#B464DC");
    public static readonly IBrush Manual = B("#00A0A0");        // std r3 3: teal plus MAN text
    public static readonly IBrush Example = B("#3C4650");       // our EXAMPLE tag, neutral
    public static readonly IBrush NavSel = B("#8C9BAA");
    public static readonly IBrush Dim = B("#E6505050");         // P_FP_Motor L11 popup backdrop #505050 (90 % here)
    public static readonly IBrush HelpArea = B("#F0F0F0");      // P_Help_S01_Overview L137

    // r27 XML font sizes x 1.6: title 16B -> 26, machine name 13B -> 21, panel title 12B -> 19, label 10 -> 16,
    // value 11B -> 18, button 11B -> 17. One family (Inter, embedded; r27 uses Arial Unicode MS).
    // Operator feedback (Jordan, 11/24 videos: "That needs to be a bigger HMI"): base sizes raised above r27 x 1.6,
    // values and prompts largest. Readable at arm's length on the 10.1 in panel.
    public const double Title = 28, Section = 21, Label = 20, Value = 26, Big = 52, Prompt = 34, Faceplate = 36, ButtonText = 20, Note = 17, Small = 14;
    public const double Radius = 0, BtnRadius = 3, Gap = 10;

    public static IBrush Priority(int p) => p switch { 1 => P1, 2 => P2, 3 => P3, _ => P4 };
    // P1 red meets 4.5:1 with white. P2/P3/P4 (amber, yellow, cyan) need dark text; white on P4 is 2.4:1.
    public static IBrush PriorityText(int p) => p == 1 ? BarText : Text;
    static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));

    static IBrush Hatch() => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute),
        EndPoint = new RelativePoint(8, 8, RelativeUnit.Absolute),
        SpreadMethod = GradientSpreadMethod.Repeat,
        GradientStops = { new GradientStop(Color.Parse("#B4B4B4"), 0), new GradientStop(Color.Parse("#B4B4B4"), 0.5), new GradientStop(Color.Parse("#A0A0A0"), 0.5), new GradientStop(Color.Parse("#A0A0A0"), 1) },
    };

    /// <summary>Weekend (v4 item 29): pictures are scaled with high-quality filtering, so a 128 px library symbol drawn at
    /// 96, 64 or 48 px stays clean instead of the jagged look of Avalonia's default low-quality filter.</summary>
    public static Avalonia.Controls.Image Smooth(Avalonia.Controls.Image img)
    {
        Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        return img;
    }
}
