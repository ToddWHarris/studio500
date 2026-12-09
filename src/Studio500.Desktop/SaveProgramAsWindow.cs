// Copyright (c) Bartlow Enterprises. All rights reserved.
// "Save Program As..." shown before a download of an unsaved or changed project (the owner RSLogix capture 2026-11-24
// 3:47 PM). Fields as captured: Path:, Save in, File name, Save as type, Save/Cancel/Help, File PLC Information
// (Processor Name editable, Processor Type read-only, Station #), Revision Note, Version:. Differences: Save as type
// is our .SLC (RSLogix writes .RSS, which Logic cannot write); default folder ~/Bartlow/Projects (RSLogix defaulted to
// OneDrive\Documents\RSLogix500, deliberately not matched); the greyed ACD options group and the external
// database export and save items are skipped (unsourced). Station # meaning is
// UNCONFIRMED; it shows the captured "0d".
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Studio500.Ladder;

namespace Studio500.Desktop;

sealed record SaveProgramAsResult(string Path, string ProcessorName, string? RevisionNote, int Version);

sealed class SaveProgramAsWindow : Window
{
    public const string SaveAsType = "Studio 500 Logic project (*.s5l)";
    public const string StationText = "0d";
    public static string DefaultFolder => Studio500.Core.Studio.ProjectsFolder.Current();

    readonly TextBox _folder = new() { MinWidth = 340 };
    readonly TextBlock _path = new();
    readonly TextBox _file = new() { MinWidth = 340 };
    readonly TextBox _procName = new() { MinWidth = 200 };
    readonly TextBox _note = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = 70, MinWidth = 340 };
    readonly NumericUpDown _ver = new() { Minimum = 0, Maximum = 9999, Increment = 1, FormatString = "0", Width = 120 };
    readonly TextBlock _err = new() { Foreground = Avalonia.Media.Brushes.DarkRed, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    SaveProgramAsResult? _result;

    public SaveProgramAsWindow(LadderDocument doc)
    {
        Title = "Save Program As...";
        Width = 560; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        string folder = doc.CurrentPath is string cur ? System.IO.Path.GetDirectoryName(cur)! : DefaultFolder;
        string name = doc.CurrentPath is string c2 ? System.IO.Path.GetFileNameWithoutExtension(c2)
            : (LadderApi.SafeProjectName(doc.Program.Name) is { Length: > 0 } n ? n : "UNTITLED");
        _folder.Text = folder; _file.Text = name;
        _procName.Text = doc.Program.Name ?? "";
        _note.Text = doc.Program.RevisionNote ?? "";
        _ver.Value = doc.Program.RevisionVersion ?? 0;
        _folder.TextChanged += (_, _) => UpdatePath(); _file.TextChanged += (_, _) => UpdatePath();
        UpdatePath();

        var browse = new Button { Content = "Browse..." };
        browse.Click += async (_, _) =>
        {
            IStorageFolder? start = null;
            try { Directory.CreateDirectory(_folder.Text ?? DefaultFolder); start = await StorageProvider.TryGetFolderFromPathAsync(_folder.Text ?? DefaultFolder); } catch { }
            var got = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Save in", SuggestedStartLocation = start });
            if (got.Count > 0) _folder.Text = got[0].Path.LocalPath;
        };
        var type = new ComboBox { ItemsSource = new[] { SaveAsType }, SelectedIndex = 0, MinWidth = 340 };
        string procType = doc.Program.Processor?.Trim() is { Length: > 0 } pt ? pt
            : ControllerCatalog.Find(doc.Program.ControllerCatalog)?.ProcessorType ?? "not in the project";

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        void Row(int r, string label, Control c, Control? extra = null)
        {
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            Grid.SetRow(l, r); Grid.SetRow(c, r); Grid.SetColumn(c, 1); grid.Children.Add(l); grid.Children.Add(c);
            c.Margin = new Thickness(0, 4);
            if (extra is not null) { Grid.SetRow(extra, r); Grid.SetColumn(extra, 2); extra.Margin = new Thickness(6, 4, 0, 4); grid.Children.Add(extra); }
        }
        Row(0, "Path:", _path); Row(1, "Save in:", _folder, browse); Row(2, "File name:", _file); Row(3, "Save as type:", type);

        var info = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        void IRow(int r, string label, Control c)
        {
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 8, 3) };
            Grid.SetRow(l, r); Grid.SetRow(c, r); Grid.SetColumn(c, 1); c.Margin = new Thickness(0, 3); info.Children.Add(l); info.Children.Add(c);
        }
        IRow(0, "Processor Name:", _procName);
        IRow(1, "Processor Type:", new TextBlock { Text = procType, VerticalAlignment = VerticalAlignment.Center });
        IRow(2, "Station #:", new TextBlock { Text = StationText, VerticalAlignment = VerticalAlignment.Center });
        var plcCol = new StackPanel();
        plcCol.Children.Add(new TextBlock { Text = "File PLC Information", FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        plcCol.Children.Add(info);
        var plc = new Border { BorderBrush = Avalonia.Media.Brushes.Gray, BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = plcCol };

        var save = new Button { Content = "Save", IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var help = new Button { Content = "Help", MinWidth = 80 };
        save.Click += (_, _) => TrySave();
        cancel.Click += (_, _) => Close();
        help.Click += async (_, _) => await Ui.Message(this, "Save Program As...",
            "Saves the project before the download, as RSLogix 500 does for an unsaved project (RSLogix capture 2026-11-24). "
            + "Logic saves its own project (.s5l); RSLogix saves .RSS. Revision Note and Version are kept in the project. Use File > Export > RSLogix 500 (.SLC) for RSLogix. Cancel stops the download.");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(save); buttons.Children.Add(cancel); buttons.Children.Add(help);

        var ver = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        ver.Children.Add(new TextBlock { Text = "Version:", VerticalAlignment = VerticalAlignment.Center }); ver.Children.Add(_ver);
        var col = new StackPanel { Margin = new Thickness(14) };
        col.Children.Add(grid); col.Children.Add(plc);
        col.Children.Add(new TextBlock { Text = "Revision Note", Margin = new Thickness(0, 8, 0, 2) }); col.Children.Add(_note);
        col.Children.Add(ver); col.Children.Add(_err); col.Children.Add(buttons);
        Content = col;
    }

    void UpdatePath() => _path.Text = FullPath();

    string FullPath()
    {
        var f = (_file.Text ?? "").Trim();
        if (f.Length > 0 && f.EndsWith(".slc", StringComparison.OrdinalIgnoreCase)) f = f[..^4];
        if (f.Length > 0 && !f.EndsWith(".s5l", StringComparison.OrdinalIgnoreCase)) f += ".s5l";
        return System.IO.Path.Combine((_folder.Text ?? "").Trim(), f);
    }

    void TrySave()
    {
        var folder = (_folder.Text ?? "").Trim();
        var file = (_file.Text ?? "").Trim();
        if (folder.Length == 0 || file.Length == 0) { _err.Text = "Enter a folder and a file name."; return; }
        if (folder.Contains("OneDrive", StringComparison.OrdinalIgnoreCase)) { _err.Text = "Projects are not saved to OneDrive. Use ~/Bartlow/Projects."; return; }
        if ((_procName.Text ?? "").Trim().Length == 0) { _err.Text = "Enter a processor name."; return; }
        try { Directory.CreateDirectory(folder); } catch (Exception ex) { _err.Text = "Cannot create " + folder + ": " + ex.Message; return; }
        var note = _note.Text ?? "";
        _result = new SaveProgramAsResult(FullPath(), _procName.Text!.Trim(), note.Length == 0 ? null : note, (int)(_ver.Value ?? 0));
        Close();
    }

    public async Task<SaveProgramAsResult?> ShowFor(Window owner)
    {
        if (owner.IsVisible) await ShowDialog(owner); else Show();
        return _result;
    }
}
