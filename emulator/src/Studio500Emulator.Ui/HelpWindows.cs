// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Help > Contents, Keyboard Shortcuts, and About for the emulator panel.
// Instruction Help lives in Studio 500 Logic only.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core;
using Studio500Emulator;

namespace Studio500Emulator.Ui;

static class HelpWindows
{
    public static void ShowContents(Window owner) =>
        ShowText(owner, "Contents", EmulatorRevision.Contents(owner is StatusWindow sw ? sw.ModelName : null));

    public static void ShowShortcuts(Window owner) =>
        ShowText(owner, "Keyboard Shortcuts", EmulatorRevision.Shortcuts());

    public static void ShowAbout(Window owner) =>
        ShowText(owner, "About " + StudioProduct.Title(StudioProduct.AppEmulator), EmulatorRevision.AboutText());

    static void ShowText(Window owner, string title, string text)
    {
        var w = new Window
        {
            Title = title,
            Width = 640,
            Height = title.StartsWith("About", StringComparison.Ordinal) ? 520 : 560,
            MinWidth = 400,
            MinHeight = 240,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = new FontFamily("Inter, IBM Plex Sans, Noto Sans, sans-serif")
        };
        var body = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily(title.Contains("Shortcuts", StringComparison.Ordinal) ? "Inter, DejaVu Sans Mono, monospace" : "Inter, IBM Plex Sans, Noto Sans, sans-serif"),
            FontSize = 13,
            BorderThickness = new Thickness(0)
        };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        DockPanel.SetDock(ok, Dock.Bottom);
        w.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                ok,
                new ScrollViewer { Content = body, Margin = new Thickness(0, 0, 0, 12) }
            }
        };
        if (owner.IsVisible) _ = w.ShowDialog(owner);
        else w.Show();
    }
}
