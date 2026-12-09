// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Copy the bundled BENCH_R0 sample into a named folder under a chosen location.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.Core.Config;
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Launcher;

sealed class SampleCopyDialog : Window
{
    readonly TextBox _name = new() { Text = "Sample", FontFamily = StudioUi.Sans };
    readonly TextBox _location = new() { FontFamily = StudioUi.Sans };
    readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.DangerBrush, FontSize = 12 };

    public string? ResultFolder { get; private set; }

    public SampleCopyDialog()
    {
        Title = "From Sample Project";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        _location.Text = StudioProject.DefaultParentFolder();

        var browse = new Button { Content = "Browse...", MinWidth = 90 };
        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Project location",
                AllowMultiple = false
            });
            if (folders.Count > 0) _location.Text = folders[0].Path.LocalPath;
        };
        var locRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(browse, Dock.Right);
        locRow.Children.Add(browse);
        locRow.Children.Add(_location);

        var copy = new Button { Content = "Copy and Open", MinWidth = 120, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        cancel.Click += (_, _) => Close();
        copy.Click += (_, _) => Accept();

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 6,
            Children =
            {
                new TextBlock
                {
                    Text = "Copies the bundled sample (a MicroLogix 1100 program) into a new folder and opens it in Studio 500 Logic.",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = StudioUi.TextBrush
                },
                Label("Name"),
                _name,
                Label("Location"),
                locRow,
                _error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { cancel, copy }
                }
            }
        };
    }

    static TextBlock Label(string t) => new()
    {
        Text = t,
        FontWeight = FontWeight.SemiBold,
        FontSize = 12,
        Foreground = StudioUi.TextBrush,
        Margin = new Thickness(0, 6, 0, 2)
    };

    void Accept()
    {
        var name = (_name.Text ?? "").Trim();
        var parent = (_location.Text ?? "").Trim();
        if (!ConfigStore.IsSafeName(name))
        {
            _error.Text = "Name may use letters, digits, '_', '-' and '.', up to 64 characters.";
            return;
        }
        if (string.IsNullOrWhiteSpace(parent))
        {
            _error.Text = "Choose a location.";
            return;
        }
        var folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(parent, name));
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            _error.Text = "The folder already exists and is not empty: " + folder;
            return;
        }
        ResultFolder = folder;
        Close();
    }
}
