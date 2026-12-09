// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// "Add Reference Manual" (Dec 2026). A person attaches their own PDF to the help: pick a file, it appears in "Your manuals",
// Open shows it in the computer's PDF viewer, Remove forgets it (the file is never deleted, moved or copied). Nothing is
// bundled. Shared by Logic's Reference manuals window and the Launcher (linked file).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

/// <summary>The "Your manuals" list with its Add Reference Manual button. Refreshes itself after Add and Remove.</summary>
public sealed class UserManualsPanel : StackPanel
{
    public const string AddButtonText = "Add Reference Manual...";
    public const string Heading = "YOUR MANUALS";
    public const string EmptyText = "None yet. Choose Add Reference Manual to attach a PDF you already have, for example a Rockwell manual you downloaded. Studio 500 only remembers where the file is. It never copies, changes or deletes it.";

    readonly Window _owner;
    readonly StackPanel _list = new() { Spacing = 4 };
    public Button AddButton { get; }

    public UserManualsPanel(Window owner)
    {
        _owner = owner;
        Spacing = 6;
        Children.Add(new TextBlock { Text = Heading, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = StudioUi.MutedBrush, Margin = new Thickness(0, 8, 0, 2) });
        Children.Add(_list);
        AddButton = new Button { Content = AddButtonText, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        AddButton.Click += async (_, _) => await AddFromPicker();
        Children.Add(AddButton);
        Refresh();
    }

    public void Refresh()
    {
        _list.Children.Clear();
        var items = UserManuals.Load();
        if (items.Count == 0)
        {
            _list.Children.Add(new TextBlock { Text = EmptyText, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = StudioUi.MutedBrush });
            return;
        }
        foreach (var m in items) _list.Children.Add(Row(m));
    }

    Control Row(UserManual m)
    {
        bool there = File.Exists(m.Path);
        var title = new TextBlock { Text = m.Title, FontWeight = FontWeight.SemiBold, FontSize = 13, Foreground = there ? StudioUi.TextBrush : StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
        var where = new TextBlock { Text = there ? m.Path : m.Path + "  (file not found)", FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
        var open = new Button { Content = "Open", MinWidth = 64, VerticalAlignment = VerticalAlignment.Center, IsEnabled = there };
        open.Click += async (_, _) =>
        {
            var err = UserManuals.Open(m.Path);
            if (err is not null) await Notice.Show(_owner, "Reference manuals", err);
        };
        var remove = new Button { Content = "Remove", MinWidth = 64, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(remove, "Takes it off this list. The PDF file stays where it is.");
        remove.Click += (_, _) => { UserManuals.Remove(m.Path); Refresh(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { open, remove } };
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(new StackPanel { Children = { title, where } });
        return row;
    }

    async Task AddFromPicker()
    {
        var files = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add Reference Manual",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("PDF manual") { Patterns = ["*.pdf", "*.PDF"] }]
        });
        foreach (var f in files)
        {
            var path = f.TryGetLocalPath();
            if (path is null) continue;
            var err = UserManuals.Add(path);
            if (err is not null) await Notice.Show(_owner, "Add Reference Manual", err);
        }
        Refresh();
    }
}

/// <summary>Stand-alone window for the Launcher: Your manuals, with Add Reference Manual.</summary>
public sealed class UserManualsWindow : Window
{
    public const string WindowTitle = "Reference Manuals";
    public UserManualsPanel Panel { get; }

    public UserManualsWindow()
    {
        Title = WindowTitle;
        Width = 640; Height = 460; MinWidth = 480; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = StudioUi.Sans; Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush;
        Panel = new UserManualsPanel(this);
        var close = new Button { Content = "Close", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        close.Click += (_, _) => Close();
        var intro = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Text = "Attach your own PDF manuals so they are one click away. Studio 500 does not include manuals from other companies." };
        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { Dock(close, Avalonia.Controls.Dock.Bottom), Dock(intro, Avalonia.Controls.Dock.Top), new ScrollViewer { Content = Panel } }
        };
        StudioUi.Changed += () => { Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; };
    }

    static Control Dock(Control c, Dock d) { DockPanel.SetDock(c, d); return c; }
}

/// <summary>A small OK dialog (shared; the Launcher has no common one for Desktop files).</summary>
static class Notice
{
    public static Task Show(Window owner, string title, string text)
    {
        var w = new Window
        {
            Title = title, Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = StudioUi.Sans, Background = StudioUi.RegionBrush, Foreground = StudioUi.TextBrush
        };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        w.Content = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.TextBrush }, ok } };
        return w.ShowDialog(owner);
    }
}
