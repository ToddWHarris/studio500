// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Help > Contents, Instruction Help, Keyboard Shortcuts, and About.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core;
using Studio500.Ladder;

namespace Studio500.Desktop;

static class HelpWindows
{
    public static void ShowContents(Window owner, string text) =>
        ShowText(owner, "Contents", text);

    public static void ShowShortcuts(Window owner, string text) =>
        ShowText(owner, "Keyboard Shortcuts", text);

    public static void ShowAbout(Window owner, string component, string text) =>
        ShowText(owner, "About " + StudioProduct.Title(component), text);

    public static void ShowInstructionHelp(Window owner, string? mnemonic)
    {
        var pick = new ComboBox { MinWidth = 160, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var m in InstructionTips.KnownMnemonics())
            pick.Items.Add(m);
        if (!string.IsNullOrWhiteSpace(mnemonic))
        {
            var key = mnemonic.Trim().ToUpperInvariant();
            if (!pick.Items.Contains(key)) pick.Items.Insert(0, key);
            pick.SelectedItem = key;
        }
        else if (pick.Items.Count > 0)
            pick.SelectedIndex = 0;

        var body = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Text = InstructionTips.HelpArticle(pick.SelectedItem as string)
        };
        pick.SelectionChanged += (_, _) => body.Text = InstructionTips.HelpArticle(pick.SelectedItem as string);

        var w = Dialog("Instruction Help", 520, 360);
        var top = RowBar(pick, w);
        DockPanel.SetDock(top, Dock.Top);
        w.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                top,
                new ScrollViewer { Content = body, Margin = new Thickness(0, 12, 0, 12) }
            }
        };
        _ = w.ShowDialog(owner);
    }

    static StackPanel RowBar(ComboBox pick, Window w)
    {
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Instruction", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 },
                pick,
                new TextBlock { Text = "  1763-RM001D Used To", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6, FontSize = 11 },
                ok
            }
        };
    }

    static void ShowText(Window owner, string title, string text)
    {
        var w = Dialog(title, 560, title.StartsWith("About", StringComparison.Ordinal) ? 520 : 480);
        var body = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily(title.Contains("Shortcuts", StringComparison.Ordinal) ? "Inter, DejaVu Sans Mono, monospace" : "Inter, IBM Plex Sans, Noto Sans, sans-serif"),
            FontSize = 13,
            Foreground = StudioUi.TextBrush,
            Background = StudioUi.CardBrush,
            BorderThickness = new Thickness(0)
        };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        w.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                OkDock(ok),
                new ScrollViewer { Content = body, Margin = new Thickness(0, 0, 0, 12) }
            }
        };
        _ = w.ShowDialog(owner);
    }

    static Window Dialog(string title, double width, double height) => new()
    {
        Title = title,
        Width = width,
        Height = height,
        MinWidth = 400,
        MinHeight = 240,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        FontFamily = StudioUi.Sans,
        Background = StudioUi.RegionBrush,
        Foreground = StudioUi.TextBrush
    };

    static Button OkDock(Button ok)
    {
        DockPanel.SetDock(ok, Dock.Bottom);
        return ok;
    }
}
