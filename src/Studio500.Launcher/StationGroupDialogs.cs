// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Launcher 1.1.14: small centered dialogs for station groups: New / Rename (name), Edit (name + stations)
// and Delete (Delete Group / Cancel, Cancel focused, no typing). Groups are Launcher config only; project files are
// never created, moved, renamed or deleted here.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Studio;
using Studio500.Desktop;

namespace Studio500.Launcher;

static class StationGroupDialogs
{
    static Window Shell(string title, double width) => new()
    {
        Title = title, Width = width, SizeToContent = SizeToContent.Height, CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = StudioUi.Sans,
        Background = StudioUi.RegionBrush, Foreground = StudioUi.TextBrush, ShowInTaskbar = false
    };

    static StackPanel Buttons(params Button[] b)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var x in b) { x.MinWidth = 96; p.Children.Add(x); }
        return p;
    }

    /// <summary>New Group / Rename Group: a name box. Returns the trimmed name, or null on Cancel.</summary>
    public static async Task<string?> AskName(Window owner, string title, string? initial, Func<string, string?> problem)
    {
        var w = Shell(title, 400);
        var box = new TextBox { Text = initial ?? "", FontFamily = StudioUi.Sans };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        string? result = null;
        ok.Click += (_, _) => { var p = problem(box.Text ?? ""); if (p is not null) { err.Text = p; return; } result = (box.Text ?? "").Trim(); w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Content = new StackPanel { Margin = new Thickness(16), Spacing = 6, Children = { new TextBlock { Text = "Group name" }, box, err, Buttons(ok, cancel) } };
        w.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        await w.ShowDialog(owner);
        return result;
    }

    /// <summary>Edit Group: name plus a checked list of stations. Returns (name, checked machine dirs) or null on Cancel.</summary>
    public static async Task<(string Name, List<string> Dirs)?> Edit(Window owner, StationGroup g, IReadOnlyList<StationRow> all, Func<string, string?> problem)
    {
        var w = Shell("Edit Group", 480);
        var box = new TextBox { Text = g.Customer, FontFamily = StudioUi.Sans };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var checks = new StackPanel { Spacing = 2 };
        foreach (var r in all)
        {
            var cb = new CheckBox { Content = r.Title + (r.HasFiles ? "" : "   (" + StationRow.NoFilesText + ")"), IsChecked = g.Rows.Any(x => x.MachineDir == r.MachineDir), Tag = r.MachineDir };
            ToolTip.SetTip(cb, r.MachineDir);
            checks.Children.Add(cb);
        }
        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        (string, List<string>)? result = null;
        ok.Click += (_, _) =>
        {
            var p = problem(box.Text ?? ""); if (p is not null) { err.Text = p; return; }
            result = ((box.Text ?? "").Trim(), checks.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag!).ToList());
            w.Close();
        };
        cancel.Click += (_, _) => w.Close();
        w.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 6,
            Children =
            {
                new TextBlock { Text = "Group name" }, box,
                new TextBlock { Text = "Stations in this group (unchecked stations go back to their folder group)", Margin = new Thickness(0, 8, 0, 0) },
                new ScrollViewer { MaxHeight = 280, Content = checks },
                new TextBlock { Text = "Launcher config only: no project files are moved or changed.", FontSize = 11, Foreground = StudioUi.MutedBrush },
                err, Buttons(ok, cancel)
            }
        };
        w.Opened += (_, _) => box.Focus();
        await w.ShowDialog(owner);
        return result;
    }

    /// <summary>Delete Group confirmation: Delete Group / Cancel, Cancel focused, no typing.</summary>
    public static async Task<bool> ConfirmDelete(Window owner, StationGroup g)
    {
        var w = Shell("Delete Group", 460);
        var del = new Button { Content = "Delete Group" };
        var cancel = new Button { Content = "Cancel", IsCancel = true, IsDefault = true };
        bool yes = false;
        del.Click += (_, _) => { yes = true; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Delete the group \"" + g.Customer + "\" (" + g.Rows.Count + (g.Rows.Count == 1 ? " station" : " stations") + ")?", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = StationGroupStore.DeleteNote, TextWrapping = TextWrapping.Wrap },
                Buttons(del, cancel)
            }
        };
        w.Opened += (_, _) => cancel.Focus();
        await w.ShowDialog(owner);
        return yes;
    }
}

/// <summary>Launcher 1.1.14: Settings > Station groups. Create, rename, edit (pick stations), delete
/// groups and move a station into a group. Each change is saved to the Launcher config right away; project files on
/// disk are never touched.</summary>
sealed class StationGroupsPanel : StackPanel
{
    readonly Func<Window> _owner;
    readonly StackPanel _list = new() { Spacing = 4 };
    readonly ComboBox _station = new() { MinWidth = 240, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox _target = new() { MinWidth = 160 };
    readonly TextBlock _msg = new() { FontSize = 12, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };
    StationGroupConfig _cfg = new();
    IReadOnlyList<StationRow> _rows = [];

    /// <summary>Groups shown (checks).</summary>
    public IReadOnlyList<StationGroup> Groups { get; private set; } = [];

    public StationGroupsPanel(Func<Window> owner)
    {
        _owner = owner;
        Spacing = 6;
        var add = new Button { Content = "+ New Group", MinWidth = 110 };
        add.Click += async (_, _) =>
        {
            var name = await StationGroupDialogs.AskName(_owner(), "New Group", "", n => StationGroupStore.NameProblem(_cfg, _rows, n, null));
            if (name is null) return;
            StationGroupStore.Create(_cfg, name);
            Save("Group \"" + name + "\" added.");
        };
        var move = new Button { Content = "Move", MinWidth = 80 };
        move.Click += (_, _) =>
        {
            if (_station.SelectedItem is not ComboBoxItem { Tag: StationRow r } || _target.SelectedItem is not ComboBoxItem { Tag: string key }) { _msg.Text = "Pick a station and a group."; return; }
            StationGroupStore.Move(_cfg, r, key);
            Save(r.Title + " moved to " + StationGroupStore.NameOf(_cfg, key) + ".");
        };
        var moveRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(move, Dock.Right); DockPanel.SetDock(_target, Dock.Right);
        _target.Margin = new Thickness(8, 0); 
        moveRow.Children.Add(move); moveRow.Children.Add(_target); moveRow.Children.Add(_station);
        Children.Add(new TextBlock { Text = "Station groups", FontWeight = FontWeight.SemiBold, FontSize = 14, Margin = new Thickness(0, 12, 0, 0) });
        Children.Add(new TextBlock { Text = "Groups start from each customer folder under the Projects folder (for example a customer name). Changes here are saved at once in the Launcher config (" + StationGroupStore.FilePath + ") and never change project files.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = StudioUi.MutedBrush });
        Children.Add(new ScrollViewer { MaxHeight = 200, Content = _list });
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { add } });
        Children.Add(new TextBlock { Text = "Move a station to a group", FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
        Children.Add(moveRow);
        Children.Add(_msg);
        Refresh();
    }

    void Save(string? msg)
    {
        try { StationGroupStore.Save(_cfg); _msg.Text = msg ?? ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _msg.Text = "Could not save station groups: " + ex.Message; }
        Refresh();
    }

    public void Refresh()
    {
        string root; try { root = ProjectsFolder.Current(); } catch { root = ""; }
        _rows = StationFolders.Scan(root);
        _cfg = StationGroupStore.Load();
        Groups = StationGroupStore.Group(_cfg, _rows);
        _list.Children.Clear();
        if (Groups.Count == 0) _list.Children.Add(new TextBlock { Text = "No stations or groups yet.", FontSize = 12, Foreground = StudioUi.MutedBrush });
        foreach (var g in Groups) _list.Children.Add(Row(g));
        var keepS = (_station.SelectedItem as ComboBoxItem)?.Tag as StationRow;
        _station.Items.Clear();
        foreach (var r in _rows) _station.Items.Add(new ComboBoxItem { Content = r.Title + "  (" + StationGroupStore.NameOf(_cfg, StationGroupStore.KeyOf(_cfg, r)) + ")", Tag = r });
        _station.SelectedIndex = keepS is null ? (_rows.Count > 0 ? 0 : -1) : _rows.ToList().FindIndex(r => r.MachineDir == keepS.MachineDir);
        _target.Items.Clear();
        foreach (var g in Groups) _target.Items.Add(new ComboBoxItem { Content = g.Customer, Tag = g.Key });
        foreach (var k in _rows.Select(r => StationGroupStore.FolderKey(r.Customer)).Distinct().Where(k => Groups.All(g => g.Key != k)))
            _target.Items.Add(new ComboBoxItem { Content = StationGroupStore.NameOf(_cfg, k) + " (folder default)", Tag = k });
        _target.SelectedIndex = _target.Items.Count > 0 ? 0 : -1;
    }

    Control Row(StationGroup g)
    {
        Button B(string t, Func<Task> act) { var b = new Button { Content = t, FontSize = 12, Padding = new Thickness(8, 2) }; b.Click += (_, _) => _ = act(); return b; }
        var del = B("Delete...", async () =>
        {
            if (!await StationGroupDialogs.ConfirmDelete(_owner(), g)) return;
            StationGroupStore.Delete(_cfg, g.Key);
            Save("Group \"" + g.Customer + "\" removed from the Launcher. No project files were changed.");
        });
        del.IsEnabled = StationGroupStore.IsCustom(g.Key) || _cfg.Renames.ContainsKey(g.Key) || _cfg.Assign.ContainsValue(g.Key);
        ToolTip.SetTip(del, del.IsEnabled ? "Remove this Launcher group (config only)." : "A folder group with no changes comes from the Projects folder; nothing to delete.");
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children =
            {
                B("Rename...", async () =>
                {
                    var n = await StationGroupDialogs.AskName(_owner(), "Rename Group", g.Customer, x => StationGroupStore.NameProblem(_cfg, _rows, x, g.Key));
                    if (n is null) return;
                    StationGroupStore.Rename(_cfg, g.Key, n); Save(null);
                }),
                B("Edit...", async () =>
                {
                    var r = await StationGroupDialogs.Edit(_owner(), g, _rows, x => StationGroupStore.NameProblem(_cfg, _rows, x, g.Key));
                    if (r is not { } res) return;
                    StationGroupStore.Rename(_cfg, g.Key, res.Name);
                    StationGroupStore.SetMembers(_cfg, _rows, g.Key, res.Dirs); Save(null);
                }),
                del
            }
        };
        var d = new DockPanel { Tag = g };
        DockPanel.SetDock(buttons, Dock.Right);
        d.Children.Add(buttons);
        d.Children.Add(new TextBlock { Text = g.Header + (StationGroupStore.IsCustom(g.Key) ? "" : "   (folder)"), VerticalAlignment = VerticalAlignment.Center, FontSize = 13 });
        return d;
    }
}
