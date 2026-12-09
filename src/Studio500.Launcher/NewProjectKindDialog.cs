// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Launcher 1.1.9 (the owner's feedback): New Project first asks which kind of Studio 500 project to create, a Logic
// project (ladder, .s5l, then the existing name / location / processor dialog) or a View project (HMI, .s5v, then the
// New View Project dialog that the View tile's Create New... also opens). Cancel creates nothing.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Desktop;

namespace Studio500.Launcher;

enum NewProjectKind { Logic, View }

sealed class NewProjectKindDialog : Window
{
    internal const string DialogTitle = "New Project";
    internal const string Prompt = "Choose the kind of Studio 500 project to create.";
    internal const string LogicTitle = "Logic project";
    internal const string LogicText = "Ladder logic for a MicroLogix 1100 or MicroLogix 1400 (.s5l). Next: name, customer, machine, and processor. Saved in <Customer>/<Machine>/Logic/.";
    internal const string ViewTitle = "View project";
    internal const string ViewText = "HMI screens for Studio 500 View (.s5v). Next: name, customer, machine, station id, and endpoint (the same dialog as the View tile's Create New...). Saved in <Customer>/<Machine>/View/.";
    internal const string ViewMissing = "Studio 500 View is not installed, so a View project cannot be opened after it is created.";
    internal const string LineTip = "Create a Logic project (ladder, .s5l) or a View project (HMI, .s5v).";

    public NewProjectKind? Result { get; private set; }

    public NewProjectKindDialog(bool viewInstalled = true)
    {
        Title = DialogTitle;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;

        var logic = Choice("logic", LogicTitle, LogicText, true, null, () => Pick(NewProjectKind.Logic));
        var view = Choice("hmi", ViewTitle, ViewText, viewInstalled, viewInstalled ? null : ViewMissing, () => Pick(NewProjectKind.View));
        var cancel = new Button { Content = new TextBlock { Text = "Cancel" }, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right };
        cancel.Click += (_, _) => Close();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key == Key.L) { Pick(NewProjectKind.Logic); e.Handled = true; }
            else if (e.Key == Key.V && viewInstalled) { Pick(NewProjectKind.View); e.Handled = true; }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = Prompt, FontSize = 13, TextWrapping = TextWrapping.Wrap },
                logic,
                view,
                cancel
            }
        };
    }

    void Pick(NewProjectKind k) { Result = k; Close(); }

    static Control Choice(string iconKey, string title, string text, bool enabled, string? note, Action pick)
    {
        Image? icon = null;
        try
        {
            icon = new Image
            {
                Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0),
                Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Studio500.Launcher/Assets/studio500-" + iconKey + "-32.png")))
            };
        }
        catch { }
        var words = new StackPanel { Spacing = 2 };
        words.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.TextBrush });
        words.Children.Add(new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush });
        if (note is not null) words.Children.Add(new TextBlock { Text = note, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.AmberTextBrush });
        var row = new DockPanel();
        if (icon is not null) { DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon); }
        row.Children.Add(words);
        var b = new Button
        {
            Content = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 10),
            IsEnabled = enabled,
        };
        ToolTip.SetTip(b, title);
        b.Click += (_, _) => pick();
        return b;
    }
}
