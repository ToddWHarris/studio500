// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Navy application header for Studio 500 Logic: icon, name, file, Online pill,
// jump field (Ctrl+K), and Light/Dark toggle. Does not replace the OS window chrome.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Studio500.Core;

namespace Studio500.Desktop;

sealed class LogicTitleBar : Border
{
    readonly TextBlock _file = new()
    {
        FontSize = 13,
        Foreground = StudioUi.OnNavyBrush,
        Opacity = 0.88,
        VerticalAlignment = VerticalAlignment.Center
    };
    readonly Ellipse _pillDot = new() { Width = 7, Height = 7 };
    readonly TextBlock _pillText = new()
    {
        FontSize = 11,
        FontWeight = FontWeight.SemiBold,
        VerticalAlignment = VerticalAlignment.Center
    };
    readonly Border _pill;
    readonly Border _lightBtn;
    readonly Border _darkBtn;
    readonly Action _openPalette;

    public LogicTitleBar(Action openPalette)
    {
        _openPalette = openPalette;
        Height = 44;
        Background = StudioUi.TitleBarBrush;
        Padding = new Thickness(12, 0, 10, 0);

        Image? icon = null;
        try
        {
            var uri = new Uri("avares://Studio500.Desktop/Assets/studio500-32.png");
            icon = new Image
            {
                Width = 28,
                Height = 28,
                Source = new Bitmap(AssetLoader.Open(uri)),
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        catch { /* icon is optional */ }

        var name = new TextBlock
        {
            Text = StudioProduct.Title(StudioProduct.AppLogic),
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioUi.OnNavyBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        var sep = new Border
        {
            Width = 1,
            Height = 16,
            Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
            Margin = new Thickness(4, 0)
        };

        _pillDot.Fill = new SolidColorBrush(StudioUi.EmeraldBright);
        _pillText.Text = "Offline";
        _pillText.Foreground = new SolidColorBrush(Color.Parse("#D0D7DE"));
        var pillRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        pillRow.Children.Add(_pillDot);
        pillRow.Children.Add(_pillText);
        _pill = new Border
        {
            Height = 22,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(7, 0, 9, 0),
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            Child = pillRow,
            VerticalAlignment = VerticalAlignment.Center
        };

        var searchHint = new TextBlock
        {
            Text = "Jump to address or command",
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center
        };
        var kbd = new Border
        {
            CornerRadius = new CornerRadius(5),
            BorderBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            Padding = new Thickness(6, 1),
            Child = new TextBlock { Text = "Ctrl+K", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.OnNavyBrush }
        };
        var search = new Border
        {
            Height = 28,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 0, 8, 0),
            MaxWidth = 420,
            MinWidth = 200,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        var searchRow = new DockPanel();
        DockPanel.SetDock(kbd, Dock.Right);
        searchRow.Children.Add(kbd);
        searchRow.Children.Add(searchHint);
        search.Child = searchRow;
        search.PointerPressed += (_, e) => { _openPalette(); e.Handled = true; };

        _lightBtn = ThemeBtn("Light");
        _darkBtn = ThemeBtn("Dark");
        _lightBtn.PointerPressed += (_, e) => { StudioUi.Set(ThemeVariant.Light); e.Handled = true; };
        _darkBtn.PointerPressed += (_, e) => { StudioUi.Set(ThemeVariant.Dark); e.Handled = true; };
        var seg = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            Padding = new Thickness(2),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { _lightBtn, _darkBtn } }
        };

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) left.Children.Add(icon);
        left.Children.Add(name);
        left.Children.Add(sep);
        left.Children.Add(_file);
        left.Children.Add(_pill);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 0, 0, 0)
        };
        right.Children.Add(seg);

        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(left);
        row.Children.Add(right);
        row.Children.Add(new Border { Child = search, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        Child = row;

        SyncThemeButtons();
        StudioUi.Changed += () =>
        {
            Background = StudioUi.TitleBarBrush;
            SyncThemeButtons();
        };
    }

    static Border ThemeBtn(string label) => new()
    {
        Height = 22,
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(9, 0),
        Child = new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255))
        }
    };

    void SyncThemeButtons()
    {
        bool dark = StudioUi.IsDark;
        StyleSeg(_lightBtn, !dark);
        StyleSeg(_darkBtn, dark);
    }

    static void StyleSeg(Border b, bool on)
    {
        b.Background = on ? new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)) : Brushes.Transparent;
        if (b.Child is TextBlock t)
            t.Foreground = on ? new SolidColorBrush(StudioUi.TitleBar) : new SolidColorBrush(Color.FromArgb(180, 255, 255, 255));
    }

    public void SetFile(string? name) =>
        _file.Text = string.IsNullOrWhiteSpace(name) ? "untitled" : name;

    public void SetOnline(bool online, string? mode = null, bool emulator = false)
    {
        _pillText.Text = online ? (emulator ? "Online (emulator)" : "Online") : "Offline";
        _pillText.Foreground = online ? new SolidColorBrush(Color.Parse("#B8F5D0")) : new SolidColorBrush(Color.Parse("#D0D7DE"));
        _pillDot.Fill = new SolidColorBrush(online ? StudioUi.EmeraldBright : Color.Parse("#8A94A1"));
        _pillDot.Effect = online ? new DropShadowEffect
        {
            BlurRadius = 6,
            Color = StudioUi.EmeraldBright,
            Opacity = 0.55,
            OffsetX = 0,
            OffsetY = 0
        } : null;
        _pill.Background = new SolidColorBrush(online
            ? Color.FromArgb(46, 46, 204, 113)
            : Color.FromArgb(40, 255, 255, 255));
    }
}
