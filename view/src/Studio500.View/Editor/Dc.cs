using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;

namespace Studio500.View.Editor;

/// <summary>
/// 0.4.0: Designer chrome colors sampled from the owner's Siemens TIA Portal V15.1 Dark Mode screenshot.
/// The HMI screen canvas and Runtime keep the Hc panel palette and are not inverted (strictly WYSIWYG).
/// ThemeDictionaries also provide a high-contrast Light set if a Designer window is toggled to Light.
/// Dark mode uses no harsh pure-black (#000000) and no bright blue accents.
/// </summary>
static class Dc
{
    public const string TextHex = "#F0F2F7";
    public const string MutedHex = "#B8C2D8";
    public const string SurfaceHex = "#1B2030";
    public const string PanelHex = "#282F47";
    public const string CardHex = "#3C4561";
    public const string WorkspaceHex = "#3C4561";
    public const string OutlineHex = "#4A5578";
    public const string FieldHex = "#282F47";
    public const string FieldTextHex = "#F0F2F7";
    public const string BarHex = "#1B2030";
    public const string AccentHex = "#FF8000";
    public const string SteelHex = "#325996";
    public const string DangerHex = "#F87171";
    public const string TabActiveHex = "#3C4561";
    public const string TabInactiveHex = "#282F47";
    public const string TabHoverHex = "#3C4561";
    public const string TabAccentHex = "#FF8000";
    public const string TabActiveTextHex = "#F0F2F7";
    public const string TabInactiveTextHex = "#B8C2D8";
    public const string BannerHex = "#3A2A10";
    public const string BannerTextHex = "#FDE68A";
    public const string BannerBorderHex = "#D97706";

    public const string TextKey = "DesignerTextBrush";
    public const string MutedKey = "DesignerMutedBrush";
    public const string SurfaceKey = "DesignerSurfaceBrush";
    public const string PanelKey = "DesignerPanelBrush";
    public const string CardKey = "DesignerCardBrush";
    public const string WorkspaceKey = "DesignerWorkspaceBrush";
    public const string OutlineKey = "DesignerOutlineBrush";
    public const string FieldKey = "DesignerFieldBrush";
    public const string FieldTextKey = "DesignerFieldTextBrush";
    public const string BarKey = "DesignerBarBrush";
    public const string AccentKey = "DesignerAccentBrush";
    public const string SteelKey = "DesignerSteelBrush";
    public const string DangerKey = "DesignerDangerBrush";
    public const string TabActiveKey = "DesignerTabActiveBrush";
    public const string TabInactiveKey = "DesignerTabInactiveBrush";
    public const string TabHoverKey = "DesignerTabHoverBrush";
    public const string TabAccentKey = "DesignerTabAccentBrush";
    public const string TabActiveTextKey = "DesignerTabActiveTextBrush";
    public const string TabInactiveTextKey = "DesignerTabInactiveTextBrush";
    public const string BannerKey = "DesignerBannerBrush";
    public const string BannerTextKey = "DesignerBannerTextBrush";
    public const string BannerBorderKey = "DesignerBannerBorderBrush";

    public static readonly IBrush Text = B(TextHex);
    public static readonly IBrush Muted = B(MutedHex);
    public static readonly IBrush Surface = B(SurfaceHex);
    public static readonly IBrush Panel = B(PanelHex);
    public static readonly IBrush Card = B(CardHex);
    public static readonly IBrush Workspace = B(WorkspaceHex);
    public static readonly IBrush Outline = B(OutlineHex);
    public static readonly IBrush Field = B(FieldHex);
    public static readonly IBrush FieldText = B(FieldTextHex);
    public static readonly IBrush Bar = B(BarHex);
    public static readonly IBrush Accent = B(AccentHex);
    public static readonly IBrush Steel = B(SteelHex);
    public static readonly IBrush Danger = B(DangerHex);
    public static readonly IBrush TabActive = B(TabActiveHex);
    public static readonly IBrush TabInactive = B(TabInactiveHex);
    public static readonly IBrush TabHover = B(TabHoverHex);
    public static readonly IBrush TabAccent = B(TabAccentHex);
    public static readonly IBrush TabActiveText = B(TabActiveTextHex);
    public static readonly IBrush TabInactiveText = B(TabInactiveTextHex);
    public static readonly IBrush Banner = B(BannerHex);
    public static readonly IBrush BannerText = B(BannerTextHex);
    public static readonly IBrush BannerBorder = B(BannerBorderHex);

    public static void Install(Application app)
    {
        var dark = Palette(
            text: TextHex, muted: MutedHex, surface: SurfaceHex, panel: PanelHex, card: CardHex, workspace: WorkspaceHex,
            outline: OutlineHex, field: FieldHex, fieldText: FieldTextHex, bar: BarHex, accent: AccentHex, steel: SteelHex,
            danger: DangerHex, tabActive: TabActiveHex, tabInactive: TabInactiveHex, tabHover: TabHoverHex,
            tabAccent: TabAccentHex, tabActiveText: TabActiveTextHex, tabInactiveText: TabInactiveTextHex,
            banner: BannerHex, bannerText: BannerTextHex, bannerBorder: BannerBorderHex);
        AddFluentDarkOverrides(dark);
        var light = Palette(
            text: "#111827", muted: "#4B5563", surface: "#F3F4F6", panel: "#FFFFFF", card: "#EEF0F3", workspace: "#E5E7EB",
            outline: "#D1D5DB", field: "#FFFFFF", fieldText: "#111827", bar: "#1F2937", accent: "#2563EB", steel: "#325996",
            danger: "#B91C1C", tabActive: "#DBEAFE", tabInactive: "#E5E7EB", tabHover: "#F3F4F6",
            tabAccent: "#2563EB", tabActiveText: "#111827", tabInactiveText: "#374151",
            banner: "#FEF3C7", bannerText: "#92400E", bannerBorder: "#D97706");
        var td = new ResourceDictionary();
        td.ThemeDictionaries[ThemeVariant.Dark] = dark;
        td.ThemeDictionaries[ThemeVariant.Light] = light;
        app.Resources.MergedDictionaries.Add(td);
        app.Styles.Add(DesignerControlStyles());
    }

    /// <summary>Replace Fluent Dark's near-black System* colors with the TIA navy/slate/orange palette.</summary>
    static void AddFluentDarkOverrides(ResourceDictionary d)
    {
        void C(string key, string hex) => d[key] = Color.Parse(hex.Length == 7 ? "#FF" + hex[1..] : hex);
        void Br(string key, string hex) => d[key] = B(hex);

        C("SystemAccentColor", AccentHex);
        C("SystemAccentColorDark1", "#CC6600");
        C("SystemAccentColorDark2", "#994C00");
        C("SystemAccentColorDark3", "#663300");
        C("SystemAccentColorLight1", "#FF9933");
        C("SystemAccentColorLight2", "#FFB366");
        C("SystemAccentColorLight3", "#FFCC99");

        C("SystemAltHighColor", SurfaceHex);
        C("SystemAltMediumHighColor", SurfaceHex);
        C("SystemAltMediumColor", PanelHex);
        C("SystemAltMediumLowColor", PanelHex);
        C("SystemAltLowColor", CardHex);

        C("SystemBaseHighColor", TextHex);
        C("SystemBaseMediumHighColor", MutedHex);
        C("SystemBaseMediumColor", MutedHex);
        C("SystemBaseMediumLowColor", OutlineHex);
        C("SystemBaseLowColor", OutlineHex);

        C("SystemChromeLowColor", SurfaceHex);
        C("SystemChromeMediumLowColor", PanelHex);
        C("SystemChromeMediumColor", PanelHex);
        C("SystemChromeHighColor", OutlineHex);
        C("SystemChromeAltLowColor", PanelHex);
        C("SystemChromeDisabledHighColor", OutlineHex);
        C("SystemChromeDisabledLowColor", PanelHex);
        C("SystemChromeGrayColor", OutlineHex);
        C("SystemChromeWhiteColor", TextHex);
        // Former Fluent *Black* chrome keys: map to navy with alpha, never #000000.
        C("SystemChromeBlackHighColor", SurfaceHex);
        C("SystemChromeBlackMediumColor", "#CC1B2030");
        C("SystemChromeBlackMediumLowColor", "#991B2030");
        C("SystemChromeBlackLowColor", "#331B2030");

        C("SystemListLowColor", CardHex);
        C("SystemListMediumColor", CardHex);
        C("SystemRegionColor", SurfaceHex);
        C("SystemErrorTextColor", DangerHex);
        C("SystemRevealFocusVisualColor", AccentHex);

        Br("ThemeBackgroundBrush", SurfaceHex);
        Br("ThemeForegroundBrush", TextHex);
        Br("ThemeBorderLowBrush", OutlineHex);
        Br("ThemeBorderMidBrush", OutlineHex);
        Br("ThemeBorderHighBrush", OutlineHex);
        Br("ThemeControlMidBrush", PanelHex);
        Br("ThemeControlHighBrush", CardHex);
        Br("ThemeControlLowBrush", PanelHex);
        Br("SystemControlBackgroundAltHighBrush", SurfaceHex);
        Br("SystemControlBackgroundChromeMediumLowBrush", PanelHex);
        Br("SystemControlBackgroundChromeMediumBrush", PanelHex);
        Br("SystemControlBackgroundBaseLowBrush", PanelHex);
        Br("SystemControlBackgroundListLowBrush", CardHex);
        Br("SystemControlBackgroundListMediumBrush", CardHex);
        Br("SystemControlForegroundBaseHighBrush", TextHex);
        Br("SystemControlForegroundBaseMediumBrush", MutedHex);
        Br("SystemControlForegroundBaseMediumHighBrush", MutedHex);
        Br("SystemControlForegroundChromeWhiteBrush", TextHex);
        Br("SystemControlHighlightAccentBrush", AccentHex);
        Br("SystemControlHighlightListAccentLowBrush", CardHex);
        Br("SystemControlHighlightListAccentMediumBrush", CardHex);
        Br("SystemControlHighlightListAccentHighBrush", SteelHex);
        Br("SystemControlHighlightListAccentVeryHighBrush", AccentHex);
        Br("SystemControlFocusVisualPrimaryBrush", AccentHex);
        Br("SystemControlFocusVisualSecondaryBrush", SteelHex);
    }

    static Styles DesignerControlStyles()
    {
        var styles = new Styles();
        void Add<T>(params Setter[] setters) where T : Control
        {
            var st = new Style(x => x.OfType<Window>().Class("designerChrome").Descendant().OfType<T>());
            foreach (var s in setters) st.Setters.Add(s);
            styles.Add(st);
        }

        Add<TextBox>(
            Set(TextBox.BackgroundProperty, FieldKey),
            Set(TextBox.ForegroundProperty, FieldTextKey),
            Set(TextBox.BorderBrushProperty, OutlineKey),
            Set(TextBox.CaretBrushProperty, TextKey),
            Set(TextBox.SelectionBrushProperty, SteelKey));
        Add<ComboBox>(
            Set(ComboBox.BackgroundProperty, FieldKey),
            Set(ComboBox.ForegroundProperty, FieldTextKey),
            Set(ComboBox.BorderBrushProperty, OutlineKey));
        Add<ComboBoxItem>(
            Set(ComboBoxItem.BackgroundProperty, PanelKey),
            Set(ComboBoxItem.ForegroundProperty, TextKey));
        Add<Button>(
            Set(Button.BackgroundProperty, PanelKey),
            Set(Button.ForegroundProperty, TextKey),
            Set(Button.BorderBrushProperty, OutlineKey));
        var accentBtn = new Style(x => x.OfType<Window>().Class("designerChrome").Descendant().OfType<Button>().Class("accent"));
        accentBtn.Setters.Add(Set(Button.BackgroundProperty, AccentKey));
        accentBtn.Setters.Add(Set(Button.ForegroundProperty, SurfaceKey));
        accentBtn.Setters.Add(Set(Button.BorderBrushProperty, AccentKey));
        styles.Add(accentBtn);
        Add<CheckBox>(
            Set(CheckBox.ForegroundProperty, TextKey));
        Add<TreeView>(
            Set(TreeView.BackgroundProperty, PanelKey),
            Set(TreeView.ForegroundProperty, TextKey),
            Set(TreeView.BorderBrushProperty, OutlineKey));
        Add<TreeViewItem>(
            Set(TreeViewItem.ForegroundProperty, TextKey));
        var treeSel = new Style(x => x.OfType<Window>().Class("designerChrome").Descendant().OfType<TreeViewItem>().Class(":selected"));
        treeSel.Setters.Add(Set(TreeViewItem.BackgroundProperty, CardKey));
        treeSel.Setters.Add(Set(TreeViewItem.ForegroundProperty, TextKey));
        styles.Add(treeSel);
        Add<ListBox>(
            Set(ListBox.BackgroundProperty, PanelKey),
            Set(ListBox.ForegroundProperty, TextKey),
            Set(ListBox.BorderBrushProperty, OutlineKey));
        Add<ListBoxItem>(
            Set(ListBoxItem.ForegroundProperty, TextKey));
        var listSel = new Style(x => x.OfType<Window>().Class("designerChrome").Descendant().OfType<ListBoxItem>().Class(":selected"));
        listSel.Setters.Add(Set(ListBoxItem.BackgroundProperty, CardKey));
        listSel.Setters.Add(Set(ListBoxItem.ForegroundProperty, TextKey));
        styles.Add(listSel);
        Add<Menu>(
            Set(Menu.BackgroundProperty, BarKey),
            Set(Menu.ForegroundProperty, TextKey));
        Add<MenuItem>(
            Set(MenuItem.BackgroundProperty, BarKey),
            Set(MenuItem.ForegroundProperty, TextKey));
        Add<TabItem>(
            Set(TabItem.ForegroundProperty, TextKey),
            Set(TabItem.BackgroundProperty, TabInactiveKey));
        Add<ScrollBar>(
            Set(ScrollBar.BackgroundProperty, SurfaceKey));
        Add<ToolTip>(
            Set(ToolTip.BackgroundProperty, CardKey),
            Set(ToolTip.ForegroundProperty, TextKey),
            Set(ToolTip.BorderBrushProperty, OutlineKey));
        return styles;
    }

    static Setter Set(AvaloniaProperty prop, string key) =>
        new(prop, new DynamicResourceExtension(key));

    static ResourceDictionary Palette(
        string text, string muted, string surface, string panel, string card, string workspace, string outline,
        string field, string fieldText, string bar, string accent, string steel, string danger,
        string tabActive, string tabInactive, string tabHover, string tabAccent,
        string tabActiveText, string tabInactiveText, string banner, string bannerText, string bannerBorder)
        => new()
        {
            [TextKey] = B(text),
            [MutedKey] = B(muted),
            [SurfaceKey] = B(surface),
            [PanelKey] = B(panel),
            [CardKey] = B(card),
            [WorkspaceKey] = B(workspace),
            [OutlineKey] = B(outline),
            [FieldKey] = B(field),
            [FieldTextKey] = B(fieldText),
            [BarKey] = B(bar),
            [AccentKey] = B(accent),
            [SteelKey] = B(steel),
            [DangerKey] = B(danger),
            [TabActiveKey] = B(tabActive),
            [TabInactiveKey] = B(tabInactive),
            [TabHoverKey] = B(tabHover),
            [TabAccentKey] = B(tabAccent),
            [TabActiveTextKey] = B(tabActiveText),
            [TabInactiveTextKey] = B(tabInactiveText),
            [BannerKey] = B(banner),
            [BannerTextKey] = B(bannerText),
            [BannerBorderKey] = B(bannerBorder),
        };

    static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
}
