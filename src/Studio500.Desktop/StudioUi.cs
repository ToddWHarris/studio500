// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Fluent theme with the Studio 500 palette. Dark mode follows Siemens TIA Portal V15.1
// (deep navy / slate-blue / orange). Light mode keeps the previous navy / emerald surfaces.
// Fonts: Inter is bundled (Avalonia.Fonts.Inter, SIL OFL). Monospace is a system
// fallback stack (IBM Plex Mono, JetBrains Mono, Noto Sans Mono, DejaVu Sans Mono);
// nothing is downloaded or installed at runtime.
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Studio500.Desktop;

static class StudioUi
{
    // Siemens TIA Portal V15.1 dark palette. Suite-wide dark chrome tokens.
    public static readonly Color TiaNavy = Color.Parse("#1B2030");
    public static readonly Color TiaNavyMid = Color.Parse("#282F47");
    public static readonly Color TiaSlate = Color.Parse("#3C4561");
    public static readonly Color TiaOrange = Color.Parse("#FF8000");
    public static readonly Color TiaSteel = Color.Parse("#325996");
    public static readonly Color TiaText = Color.Parse("#F0F2F7");
    public static readonly Color TiaMuted = Color.Parse("#B8C2D8");
    public static readonly Color TiaLine = Color.Parse("#4A5578");
    // Ladder workspace: slightly darker than primary chrome, never pure black.
    public static readonly Color TiaCanvas = Color.Parse("#161A26");

    // Light-mode brand navy. Dark chrome uses TiaNavy, not this bright blue.
    public static readonly Color Navy = Color.Parse("#0D326A");
    public static readonly Color NavyDeep = TiaNavy;
    public static readonly Color Emerald = Color.Parse("#1F8A4C");
    public static readonly Color EmeraldBright = Color.Parse("#2ECC71");

    public static readonly FontFamily Sans = new("Inter, fonts:Inter#Inter, IBM Plex Sans, Noto Sans, sans-serif");
    public static readonly FontFamily Mono = new("IBM Plex Mono, JetBrains Mono, Noto Sans Mono, DejaVu Sans Mono, Consolas, monospace");

    public static event Action? Changed;
    static readonly List<WeakReference<Border>> Cards = new();
    // Mutable so a theme switch recolors ListBox / TreeView selection and tabs.
    static readonly SolidColorBrush SharedText = new();
    static readonly SolidColorBrush SharedSelBg = new();
    static readonly SolidColorBrush SharedSelFg = new();
    static readonly SolidColorBrush SharedAccent = new();

    static string StatePath =>
        Studio500.Core.SuiteDataFolder.PathFor("ui-theme.txt");

    public static bool IsDark =>
        Application.Current?.ActualThemeVariant == ThemeVariant.Dark;

    public static ThemeVariant CurrentVariant =>
        Application.Current?.RequestedThemeVariant ?? ThemeVariant.Dark;

    public static Color Region => IsDark ? TiaNavy : Color.Parse("#F5F7F9");
    public static Color Card => IsDark ? TiaSlate : Color.Parse("#FFFFFF");
    public static Color Text => IsDark ? TiaText : Color.Parse("#1A2330");
    public static Color Muted => IsDark ? TiaMuted : Color.Parse("#5A6573");
    public static Color Line => IsDark ? TiaLine : Color.Parse("#D5DCE3");
    public static Color LineStrong => IsDark ? TiaSteel : Color.Parse("#C3CDD6");
    public static Color Canvas => IsDark ? TiaCanvas : Color.Parse("#FBFCFD");
    public static Color Rail => IsDark ? TiaText : Color.Parse("#1A2F4D");
    public static Color Wire => IsDark ? TiaMuted : Color.Parse("#7A8490");
    public static Color WireOn => IsDark ? Color.Parse("#2ECC71") : Color.Parse("#1F8A4C");
    public static Color BoxBg => IsDark ? TiaNavyMid : Color.Parse("#FFFFFF");
    public static Color BoxBorder => IsDark ? TiaMuted : Color.Parse("#2C3B4E");
    public static Color BoxHeader => IsDark ? TiaSlate : Color.Parse("#EEF2F6");
    public static Color Comment => IsDark ? Color.Parse("#3DDB86") : Color.Parse("#1F8A4C");
    public static Color TitleBar => IsDark ? TiaNavy : Navy;
    public static Color MenuBg => IsDark ? TiaNavy : Color.Parse("#FFFFFF");
    public static Color ToolbarBg => IsDark ? TiaNavy : Color.Parse("#F7F9FB");
    public static Color StatusBg => IsDark ? TiaNavyMid : Color.Parse("#FFFFFF");
    public static Color TreeHover => IsDark ? TiaSlate : Color.Parse("#EEF6F1");
    public static Color TreeSel => IsDark ? TiaSlate : Color.Parse("#E5F4EB");
    public static Color AmberBg => IsDark ? Color.Parse("#5C4A12") : Color.Parse("#F6E4A0");
    public static Color AmberText => IsDark ? Color.Parse("#F3D56A") : Color.Parse("#6A5200");
    public static Color Ok => IsDark ? Color.Parse("#2ECC71") : Color.Parse("#1F8A4C");
    public static Color Danger => IsDark ? Color.Parse("#FF8A80") : Color.Parse("#B42318");
    public static Color Info => IsDark ? TiaMuted : Navy;
    public static Color InfoBg => IsDark ? TiaNavyMid : Color.Parse("#E8EEF6");
    public static Color OkBg => IsDark ? Color.Parse("#1C3A2C") : Color.Parse("#E5F4EB");
    public static Color DangerBg => IsDark ? Color.Parse("#3A2428") : Color.Parse("#F8E0E0");
    public static Color BtnHover => IsDark ? TiaSlate : Color.Parse("#E8EEF4");
    public static Color Addr => IsDark ? TiaText : Navy;

    public static IBrush RegionBrush => new SolidColorBrush(Region);
    public static IBrush CardBrush => new SolidColorBrush(Card);
    public static IBrush TextBrush => new SolidColorBrush(Text);
    public static IBrush MutedBrush => new SolidColorBrush(Muted);
    public static IBrush LineBrush => new SolidColorBrush(Line);
    public static IBrush LineStrongBrush => new SolidColorBrush(LineStrong);
    public static IBrush CanvasBrush => new SolidColorBrush(Canvas);
    public static IBrush RailBrush => new SolidColorBrush(Rail);
    public static IBrush WireBrush => new SolidColorBrush(Wire);
    public static IBrush WireOnBrush => new SolidColorBrush(WireOn);
    public static IBrush BoxBgBrush => new SolidColorBrush(BoxBg);
    public static IBrush BoxBorderBrush => new SolidColorBrush(BoxBorder);
    public static IBrush BoxHeaderBrush => new SolidColorBrush(BoxHeader);
    public static IBrush CommentBrush => new SolidColorBrush(Comment);
    public static IBrush TitleBarBrush => new SolidColorBrush(TitleBar);
    public static IBrush MenuBgBrush => new SolidColorBrush(MenuBg);
    public static IBrush ToolbarBgBrush => new SolidColorBrush(ToolbarBg);
    public static IBrush StatusBgBrush => new SolidColorBrush(StatusBg);
    public static IBrush TreeSelBrush => new SolidColorBrush(TreeSel);
    public static IBrush AmberBgBrush => new SolidColorBrush(AmberBg);
    public static IBrush AmberTextBrush => new SolidColorBrush(AmberText);
    public static IBrush OkBrush => new SolidColorBrush(Ok);
    public static IBrush DangerBrush => new SolidColorBrush(Danger);
    public static IBrush InfoBrush => new SolidColorBrush(Info);
    public static IBrush InfoBgBrush => new SolidColorBrush(InfoBg);
    public static IBrush OkBgBrush => new SolidColorBrush(OkBg);
    public static IBrush DangerBgBrush => new SolidColorBrush(DangerBg);
    public static IBrush BtnHoverBrush => new SolidColorBrush(BtnHover);
    public static IBrush AddrBrush => new SolidColorBrush(Addr);
    public static IBrush NavyBrush => new SolidColorBrush(IsDark ? TiaNavy : Navy);
    public static Color Accent => IsDark ? TiaOrange : Emerald;
    public static IBrush AccentBrush => new SolidColorBrush(Accent);
    /// <summary>Text on navy chrome. Dark uses TIA primary text, not harsh white-on-black.</summary>
    public static Color OnNavy => IsDark ? TiaText : Color.Parse("#FFFFFF");
    public static IBrush OnNavyBrush => new SolidColorBrush(OnNavy);
    public static IBrush WireOnGlowBrush => new SolidColorBrush(IsDark ? Color.FromArgb(102, 46, 204, 113) : Color.FromArgb(82, 31, 138, 76));

    /// <summary>Map a layout text fill (#000, #333, #555 on a light printout) to a theme brush.</summary>
    public static IBrush PrimText(string fill)
    {
        var key = Norm(fill);
        if (key is "000" or "000000") return TextBrush;
        if (key is "333" or "333333" or "444" or "444444" or "555" or "555555" or "666" or "666666")
            return MutedBrush;
        var c = ParseHex(fill);
        if (IsDark && Luma(c) < 0.45) return TextBrush;
        return new SolidColorBrush(c);
    }

    /// <summary>Map a layout box fill (#fff body, #e6e6e6 header) to a theme brush.</summary>
    public static IBrush PrimFill(string fill)
    {
        var key = Norm(fill);
        if (key is "fff" or "ffffff") return BoxBgBrush;
        if (key is "e6e6e6" or "eee" or "eeeeee" or "e8e8e8" or "f0f0f0") return BoxHeaderBrush;
        var c = ParseHex(fill);
        if (IsDark && Luma(c) > 0.85) return BoxBgBrush;
        if (IsDark && Luma(c) > 0.65) return BoxHeaderBrush;
        return new SolidColorBrush(c);
    }

    static string Norm(string fill) => fill.Trim().TrimStart('#').ToLowerInvariant();

    static Color ParseHex(string fill)
    {
        var s = Norm(fill);
        if (s.Length == 3) s = string.Concat(s.Select(ch => $"{ch}{ch}"));
        return Color.FromRgb(Convert.ToByte(s[..2], 16), Convert.ToByte(s[2..4], 16), Convert.ToByte(s[4..6], 16));
    }

    static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    public static void Apply(Application app)
    {
        var fluent = new FluentTheme();
        fluent.Palettes[ThemeVariant.Light] = new ColorPaletteResources
        {
            Accent = Emerald,
            RegionColor = Color.Parse("#F5F7F9")
        };
        fluent.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
        {
            // TIA accent orange is the focus ring and selection-bar highlight.
            // Selected list and tree rows use TreeSel (TiaSlate) with TiaText so
            // contrast stays at 4.5:1+. White text on #FF8000 is only about 2.5:1,
            // so Accent is not used as a selected-row fill.
            Accent = TiaOrange,
            RegionColor = TiaNavy
        };
        app.Styles.Add(fluent);
        app.RequestedThemeVariant = Load();
        SyncSharedBrushes();
        Changed += SyncSharedBrushes;
        // Selected rows use TreeSel (TiaSlate #3C4561) with Text (TiaText #F0F2F7) and keep 4.5:1+.
        app.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected"))
        {
            Setters =
            {
                new Setter(ListBoxItem.BackgroundProperty, SharedSelBg),
                new Setter(ListBoxItem.ForegroundProperty, SharedSelFg),
            }
        });
        app.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>())
        {
            Setters =
            {
                new Setter(ContentPresenter.BackgroundProperty, SharedSelBg),
                new Setter(ContentPresenter.ForegroundProperty, SharedSelFg),
            }
        });
        app.Styles.Add(new Style(x => x.OfType<TreeViewItem>().Class(":selected"))
        {
            Setters =
            {
                new Setter(TreeViewItem.BackgroundProperty, SharedSelBg),
                new Setter(TreeViewItem.ForegroundProperty, SharedSelFg),
            }
        });
        app.Styles.Add(new Style(x => x.OfType<TreeViewItem>().Class(":selected").Template().OfType<Border>())
        {
            Setters = { new Setter(Border.BackgroundProperty, SharedSelBg) }
        });
        app.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected").Descendant().OfType<TextBlock>())
        {
            Setters = { new Setter(TextBlock.ForegroundProperty, SharedSelFg) }
        });
        app.Styles.Add(new Style(x => x.OfType<TreeViewItem>().Class(":selected").Descendant().OfType<TextBlock>())
        {
            Setters = { new Setter(TextBlock.ForegroundProperty, SharedSelFg) }
        });
        app.Styles.Add(new Style(x => x.OfType<TabItem>())
        {
            Setters = { new Setter(TabItem.ForegroundProperty, SharedText) }
        });
        app.Styles.Add(new Style(x => x.OfType<TabItem>().Class(":selected"))
        {
            Setters =
            {
                new Setter(TabItem.BackgroundProperty, SharedSelBg),
                new Setter(TabItem.ForegroundProperty, SharedSelFg),
                new Setter(TabItem.BorderBrushProperty, SharedAccent),
                new Setter(TabItem.BorderThicknessProperty, new Thickness(0, 0, 0, 2)),
            }
        });
        app.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected"))
        {
            Setters =
            {
                new Setter(ListBoxItem.BorderBrushProperty, SharedAccent),
                new Setter(ListBoxItem.BorderThicknessProperty, new Thickness(3, 0, 0, 0)),
            }
        });
        app.Styles.Add(new Style(x => x.OfType<TreeViewItem>().Class(":selected"))
        {
            Setters =
            {
                new Setter(TreeViewItem.BorderBrushProperty, SharedAccent),
                new Setter(TreeViewItem.BorderThicknessProperty, new Thickness(3, 0, 0, 0)),
            }
        });
        app.Styles.Add(new Style(x => x.Is<Button>())
        {
            Setters = { new Setter(Button.CornerRadiusProperty, new CornerRadius(7)) }
        });
        app.Styles.Add(new Style(x => x.Is<TextBox>())
        {
            Setters = { new Setter(TextBox.CornerRadiusProperty, new CornerRadius(7)) }
        });
        app.Styles.Add(new Style(x => x.Is<ComboBox>())
        {
            Setters = { new Setter(ComboBox.CornerRadiusProperty, new CornerRadius(7)) }
        });
        Application.Current!.ActualThemeVariantChanged += (_, _) => Changed?.Invoke();
        Changed += RecolorCards;
        try { app.Resources["content-font"] = Sans; } catch { /* font resource optional */ }
    }

    public static void Set(ThemeVariant variant)
    {
        if (Application.Current is { } app) app.RequestedThemeVariant = variant;
        try
        {
            var dir = Path.GetDirectoryName(StatePath);
            if (dir is not null) Directory.CreateDirectory(dir);
            var name = variant == ThemeVariant.Dark ? "Dark" : variant == ThemeVariant.Default ? "System" : "Light";
            File.WriteAllText(StatePath, name);
        }
        catch { /* local UI state */ }
        Changed?.Invoke();
    }

    static ThemeVariant Load()
    {
        try
        {
            if (!File.Exists(StatePath)) return ThemeVariant.Dark;
            return File.ReadAllText(StatePath).Trim() switch
            {
                "Dark" => ThemeVariant.Dark,
                "Light" => ThemeVariant.Light,
                "System" => ThemeVariant.Default,
                _ => ThemeVariant.Dark
            };
        }
        catch { return ThemeVariant.Dark; }
    }

    public static Border CardPanel(Control child, Thickness? padding = null)
    {
        var b = new Border
        {
            Background = CardBrush,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            Padding = padding ?? new Thickness(0),
            Child = child
        };
        Cards.Add(new WeakReference<Border>(b));
        return b;
    }

    static void SyncSharedBrushes()
    {
        SharedText.Color = Text;
        SharedSelBg.Color = TreeSel;
        SharedSelFg.Color = Text;
        SharedAccent.Color = Accent;
    }

    static void RecolorCards()
    {
        SyncSharedBrushes();
        for (int i = Cards.Count - 1; i >= 0; i--)
        {
            if (!Cards[i].TryGetTarget(out var b) || b is null)
            {
                Cards.RemoveAt(i);
                continue;
            }
            b.Background = CardBrush;
            b.BorderBrush = LineBrush;
        }
    }

    public static TextBlock SectionLabel(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 11,
        FontWeight = FontWeight.Bold,
        Foreground = MutedBrush,
        Margin = new Thickness(12, 8, 12, 4)
    };
}
