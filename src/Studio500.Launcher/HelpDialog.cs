// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core;
using Studio500.Desktop;

namespace Studio500.Launcher;

static class HelpDialog
{
    public static void Show(Window owner, string title, string text)
    {
        var w = new Window
        {
            Title = title,
            Width = 560,
            Height = title.StartsWith("About", StringComparison.Ordinal) ? 520 : 480,
            MinWidth = 400,
            MinHeight = 240,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = StudioUi.Sans,
            Background = StudioUi.RegionBrush,
            Foreground = StudioUi.TextBrush
        };
        var body = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = title.Contains("Shortcuts", StringComparison.Ordinal) ? StudioUi.Mono : StudioUi.Sans,
            FontSize = 13,
            Foreground = StudioUi.TextBrush,
            Background = StudioUi.CardBrush,
            BorderThickness = new Thickness(0)
        };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        DockPanel.SetDock(ok, Dock.Bottom);
        w.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { ok, new ScrollViewer { Content = body, Margin = new Thickness(0, 0, 0, 12) } }
        };
        _ = w.ShowDialog(owner);
    }

    public static void Alert(Window owner, string title, string message)
    {
        var w = new Window
        {
            Title = title,
            Width = 460,
            Height = 200,
            MinHeight = 160,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = StudioUi.Sans,
            Background = StudioUi.RegionBrush,
            Foreground = StudioUi.TextBrush,
            SizeToContent = SizeToContent.Height
        };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.TextBrush },
                ok
            }
        };
        _ = w.ShowDialog(owner);
    }

    public static void About(Window owner) =>
        Show(owner, "About " + StudioProduct.Title(StudioProduct.AppLauncher), LauncherRevision.AboutText());

    public static void Contents(Window owner) =>
        Show(owner, "Contents", LauncherRevision.Contents());

    public static void Shortcuts(Window owner) =>
        Show(owner, "Keyboard Shortcuts", LauncherRevision.Shortcuts());

    public static void ReleaseNotes(Window owner)
    {
        var w = new Window
        {
            Title = "Release Notes",
            Width = 640,
            Height = 560,
            MinWidth = 400,
            MinHeight = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = StudioUi.Sans,
            Background = StudioUi.RegionBrush,
            Foreground = StudioUi.TextBrush
        };
        var body = new TextBox
        {
            Text = SuiteLaunch.ReadReleaseNotes(),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = StudioUi.Sans,
            FontSize = 13,
            Foreground = StudioUi.TextBrush,
            Background = StudioUi.CardBrush,
            BorderThickness = new Thickness(0)
        };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        DockPanel.SetDock(ok, Dock.Bottom);
        w.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { ok, new ScrollViewer { Content = body, Margin = new Thickness(0, 0, 0, 12) } }
        };
        _ = w.ShowDialog(owner);
    }
}
