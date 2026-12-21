// Copyright (c) Bartlow Enterprises. All rights reserved.
// Fluent theme with the Studio 500 palette. Dark mode follows Siemens TIA Portal V15.1
// (deep navy / slate-blue / orange). Layout is unchanged.
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Studio500Emulator.Ui;

static class StudioUi
{
    public static readonly Color TiaNavy = Color.Parse("#1B2030");
    public static readonly Color TiaNavyMid = Color.Parse("#282F47");
    public static readonly Color TiaSlate = Color.Parse("#3C4561");
    public static readonly Color TiaOrange = Color.Parse("#FF8000");
    public static readonly Color TiaSteel = Color.Parse("#325996");
    public static readonly Color TiaText = Color.Parse("#F0F2F7");
    public static readonly Color TiaMuted = Color.Parse("#B8C2D8");
    public static readonly Color TiaLine = Color.Parse("#4A5578");
    public static readonly Color Navy = Color.Parse("#0D326A");
    public static readonly Color Emerald = Color.Parse("#1F8A4C");
    public static readonly Color EmeraldBright = Color.Parse("#2ECC71");

    public static readonly FontFamily Sans = new("Inter, fonts:Inter#Inter, IBM Plex Sans, Noto Sans, sans-serif");
    public static readonly FontFamily Mono = new("IBM Plex Mono, JetBrains Mono, Noto Sans Mono, DejaVu Sans Mono, Consolas, monospace");

    public static event Action? Changed;
    public static bool IsDark => Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
    public static Color Region => IsDark ? TiaNavy : Color.Parse("#F5F7F9");
    public static Color Card => IsDark ? TiaSlate : Color.Parse("#FFFFFF");
    public static Color Text => IsDark ? TiaText : Color.Parse("#1A2330");
    public static Color Muted => IsDark ? TiaMuted : Color.Parse("#5A6573");
    public static Color Ok => IsDark ? Color.Parse("#2ECC71") : Color.Parse("#1F8A4C");
    public static Color Danger => IsDark ? Color.Parse("#FF8A80") : Color.Parse("#B42318");
    public static IBrush RegionBrush => new SolidColorBrush(Region);
    public static IBrush CardBrush => new SolidColorBrush(Card);
    public static IBrush TextBrush => new SolidColorBrush(Text);
    public static IBrush MutedBrush => new SolidColorBrush(Muted);
    public static IBrush OkBrush => new SolidColorBrush(Ok);
    public static IBrush DangerBrush => new SolidColorBrush(Danger);
    public static Color TitleBar => IsDark ? TiaNavy : Navy;
    public static IBrush TitleBarBrush => new SolidColorBrush(TitleBar);
    public static Color Accent => IsDark ? TiaOrange : Emerald;
    public static IBrush AccentBrush => new SolidColorBrush(Accent);
    public static Color OnNavy => IsDark ? TiaText : Color.Parse("#FFFFFF");
    public static IBrush OnNavyBrush => new SolidColorBrush(OnNavy);

    static string StatePath =>
        Studio500.Core.SuiteDataFolder.PathFor("ui-theme.txt");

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
            Accent = TiaOrange,
            RegionColor = TiaNavy
        };
        app.Styles.Add(fluent);
        app.RequestedThemeVariant = Load();
        app.ActualThemeVariantChanged += (_, _) => Changed?.Invoke();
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
}
