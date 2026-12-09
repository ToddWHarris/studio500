// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Suite Settings, opened from the launch view. The Projects folder is stored in
// the suite local config (~/.config/studio500/settings.json or
// %APPDATA%\Studio500\settings.json), not under OneDrive or Documents.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Launcher;

sealed class SettingsDialog : Window
{
    readonly TextBox _folder = new() { FontFamily = StudioUi.Sans };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = StudioUi.MutedBrush };
    readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = StudioUi.DangerBrush };

    /// <summary>Settings > Station groups (Launcher 1.1.14).</summary>
    public StationGroupsPanel Groups { get; }

    public SettingsDialog()
    {
        Groups = new StationGroupsPanel(() => this);
        Title = "Settings";
        Width = 620;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = StudioUi.Sans;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        _folder.Text = ProjectsFolder.Current();
        RefreshStatus();

        var browse = new Button { Content = "Browse...", MinWidth = 90 };
        browse.Click += async (_, _) => await Browse();
        var locRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(browse, Dock.Right);
        locRow.Children.Add(browse);
        locRow.Children.Add(_folder);

        var create = new Button { Content = "Create folder", MinWidth = 110 };
        create.Click += (_, _) => TryCreate();
        var save = new Button { Content = "Save", MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        cancel.Click += (_, _) => Close();
        save.Click += (_, _) => TrySave();
        // the owner window X with a changed Projects folder asks Save / Don't Save / Cancel (Save = Save).
        Studio500.Desktop.UnsavedGuard.ForForm(this, save, "the Launcher settings");
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { create, cancel, save }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Projects folder", FontWeight = FontWeight.SemiBold, FontSize = 14 },
                new TextBlock
                {
                    Text = "Logic, Machine Sim, View, and the launcher start Open and Save As in this folder. Default is " + ProjectsFolder.DefaultPath() + ". The path is saved in the suite local config (" + ProjectsFolder.SettingsPath() + "), not in OneDrive or Documents.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = StudioUi.MutedBrush
                },
                locRow,
                _status,
                _error,
                // Launcher 1.1.14: station group management lives here, not on the main screen.
                Groups,
                buttons
            }
        };
    }

    void RefreshStatus()
    {
        var path = (_folder.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            _status.Text = "Enter a folder path.";
            return;
        }
        try
        {
            var full = Path.GetFullPath(path);
            _status.Text = Directory.Exists(full) ? "This folder exists: " + full : "This folder does not exist yet. Save will offer to create it, or click Create folder.";
        }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    async Task Browse()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Projects folder",
            AllowMultiple = false
        });
        if (folders.Count == 0) return;
        _folder.Text = folders[0].Path.LocalPath;
        RefreshStatus();
    }

    void TryCreate()
    {
        _error.Text = "";
        try
        {
            var full = Path.GetFullPath((_folder.Text ?? "").Trim());
            Directory.CreateDirectory(full);
            _folder.Text = full;
            RefreshStatus();
        }
        catch (Exception ex) { _error.Text = ex.Message; }
    }

    void TrySave()
    {
        _error.Text = "";
        try
        {
            var full = Path.GetFullPath((_folder.Text ?? "").Trim());
            if (!Directory.Exists(full))
            {
                _error.Text = "That folder does not exist. Click Create folder, then Save.";
                return;
            }
            ProjectsFolder.Set(full);
            Close();
        }
        catch (Exception ex) { _error.Text = ex.Message; }
    }
}
