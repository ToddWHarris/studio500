// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.4: Toolbox placement UX (0.3.8 B1/B2) and Project Explorer screen management.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.View.Comms;
using System.Globalization;

namespace Studio500.View.Editor;

sealed partial class DesignerWindow
{
    /// <summary>0.3.12.4 test hooks.</summary>
    internal IReadOnlyList<Button> ToolboxButtons => _toolbox.Select(t => t.Btn).ToList();
    /// <summary>0.4.5 automation: the Toolbox types and their button text.</summary>
    internal IReadOnlyList<(string Type, string Label)> ToolboxTypes => _toolbox.Select(t => (t.Type, t.Label)).ToList();
    internal string? PlaceType => _canvas.PlaceType;
    internal bool PlaceBannerVisible => _placeBanner.IsVisible;
    internal string PlaceBannerText => _placeBannerText.Text ?? "";
    public TreeView ProjectTree => _tree;

    internal static string PlaceCue(string label) =>
        "Placing " + label + ": click the canvas to place, or press Esc to cancel.";

    /// <summary>Enter Toolbox placement mode: highlight the button, show the canvas (keeping place mode),
    /// set the crosshair and the banner. Does nothing obvious-silent when no project is open.</summary>
    internal void StartPlace(string type, string label)
    {
        if (_project is null)
        {
            _ = DesignerUi.Alert(this, "No project open", "Open or create a project first, then click a Toolbox button and click the canvas to place a " + label + ".");
            return;
        }
        var id = _canvas.Screen is not null ? _canvas.Screen.Id : _project.Station.HomeScreen;
        ShowCanvas(id, preservePlace: true);
        _canvas.SetPlaceType(type);
        UpdatePlaceUi(label);
    }

    internal void CancelPlace()
    {
        _canvas.CancelPlace();
        UpdatePlaceUi(null);
    }

    internal void PlaceAtCenter()
    {
        if (_project is null || !_canvas.IsPlacing) return;
        _canvas.PlaceAtCenter();
        UpdatePlaceUi(null);
        if (_canvas.Selected is { } obj) _props.Show(obj);
    }

    /// <summary>Tests: the same path as clicking the canvas while a Toolbox type is armed.</summary>
    internal void PlaceOnCanvas(int x, int y)
    {
        if (_project is null || !_canvas.IsPlacing) return;
        _canvas.PlaceAt(x, y);
        UpdatePlaceUi(null);
        if (_canvas.Selected is { } obj) _props.Show(obj);
    }

    void UpdatePlaceUi(string? label)
    {
        foreach (var (typ, lab, btn) in _toolbox)
        {
            bool on = _canvas.PlaceType == typ;
            btn.Background = on ? Dc.TabActive : Avalonia.Media.Brushes.Transparent;
            btn.Foreground = on ? Dc.TabActiveText : DesignerUi.Text;
            btn.BorderBrush = on ? Dc.Accent : DesignerUi.Outline;
            btn.BorderThickness = new Thickness(on ? 2 : 1);
        }
        if (_canvas.IsPlacing && label is not null)
        {
            _placeBannerText.Text = PlaceCue(label);
            _placeBanner.IsVisible = true;
            _status.Text = PlaceCue(label);
            _status.Foreground = DesignerUi.Text;
        }
        else
        {
            _placeBanner.IsVisible = false;
            if (_project is not null) UpdateStatus();
        }
    }

    // ---------------------------------------------------------------- screen / popup management

    TreeViewItem ScreenNode(TreeViewItem n, EditableScreen s)
    {
        n.ContextMenu = ScreenMenu(s);
        return n;
    }

    ContextMenu RootMenu(bool popup)
    {
        var m = new ContextMenu();
        var item = new MenuItem { Header = popup ? "New Popup..." : "New Screen..." };
        item.Click += (_, _) => _ = (popup ? NewPopup() : NewScreen());
        m.Items.Add(item);
        return m;
    }

    ContextMenu ScreenMenu(EditableScreen s)
    {
        MenuItem Mi(string h, Func<Task> a) { var i = new MenuItem { Header = h }; i.Click += (_, _) => _ = a(); return i; }
        var m = new ContextMenu();
        if (s.IsPopup)
        {
            m.Items.Add(Mi("Rename...", () => RenamePopup(s)));
            m.Items.Add(Mi("Screen Properties...", () => { ShowScreenProperties(s); return Task.CompletedTask; }));
            m.Items.Add(Mi("Duplicate...", () => DuplicateScreen(s)));
            m.Items.Add(Mi("Delete...", () => DeleteScreen(s)));
        }
        else
        {
            m.Items.Add(Mi("Rename / Renumber...", () => RenameRenumber(s)));
            m.Items.Add(Mi("Screen Properties...", () => { ShowScreenProperties(s); return Task.CompletedTask; }));
            m.Items.Add(Mi("Duplicate Screen...", () => DuplicateScreen(s)));
            m.Items.Add(Mi("Delete Screen...", () => DeleteScreen(s)));
        }
        return m;
    }

    EditableScreen? SelectedScreen()
    {
        if (_project is null) return null;
        if ((_tree.SelectedItem as TreeViewItem)?.Tag is ValueTuple<string, string> t && t.Item1 is "screen" or "popup")
            return _project.Screens.FirstOrDefault(s => s.Def.Id.Equals(t.Item2, StringComparison.OrdinalIgnoreCase));
        return _canvas.Screen is { } cur ? _project.Screens.FirstOrDefault(s => s.Def.Id.Equals(cur.Id, StringComparison.OrdinalIgnoreCase)) : null;
    }

    internal Task NewScreen() => NewScreenOrPopup(false);
    internal Task NewPopup() => NewScreenOrPopup(true);
    internal Task RenameSelectedScreen()
    {
        var s = SelectedScreen();
        if (s is null) return DesignerUi.Alert(this, "Rename", "Select a screen or popup in the Project Explorer first.");
        return s.IsPopup ? RenamePopup(s) : RenameRenumber(s);
    }
    internal Task DuplicateSelectedScreen()
    {
        var s = SelectedScreen();
        if (s is null) return DesignerUi.Alert(this, "Duplicate", "Select a screen or popup in the Project Explorer first.");
        return DuplicateScreen(s);
    }
    internal Task DeleteSelectedScreen()
    {
        var s = SelectedScreen();
        if (s is null) return DesignerUi.Alert(this, "Delete", "Select a screen or popup in the Project Explorer first.");
        return DeleteScreen(s);
    }

    async Task NewScreenOrPopup(bool popup)
    {
        if (_project is null) { await DesignerUi.Alert(this, "No project open", "Open or create a project first."); return; }
        var next = ScreenNumbering.NextFree(_project.Screens.Select(s => s.Def), _project.Station.PlcScreenSelect);
        var r = await PromptScreen(popup ? "New Popup" : "New Screen", popup ? "Popup title:" : "New screen:",
            popup ? "New Popup" : "New Screen", next.ToString(CultureInfo.InvariantCulture), askNumber: !popup);
        if (r is null) return;
        try
        {
            EditableScreen? created = null;
            WithScreenUndo(popup ? "New popup" : "New screen", () =>
            {
                created = popup ? ScreenOps.NewPopup(_project, r.Value.Title) : ScreenOps.NewScreen(_project, r.Value.Number, r.Value.Title);
            });
            if (created is not null) AfterScreenChange(created.Def.Id);
        }
        catch (Exception ex) { await DesignerUi.Alert(this, popup ? "New Popup" : "New Screen", ex.Message); }
    }

    async Task RenameRenumber(EditableScreen s)
    {
        if (_project is null) return;
        var r = await PromptScreen("Rename / Renumber", "Title and screen number for " + ScreenNumbering.Label(s.Def) + ":",
            s.Def.Title, (s.Def.Number ?? ScreenNumbering.NextFree(_project.Screens.Select(x => x.Def), _project.Station.PlcScreenSelect)).ToString(CultureInfo.InvariantCulture), askNumber: true, exceptId: s.Def.Id);
        if (r is null) return;
        try
        {
            WithScreenUndo("Rename / renumber " + s.Def.Id, () => ScreenOps.RenameRenumber(_project, s.Def.Id, r.Value.Title, r.Value.Number));
            AfterScreenChange(s.Def.Id);
        }
        catch (Exception ex) { await DesignerUi.Alert(this, "Rename / Renumber", ex.Message); }
    }

    async Task RenamePopup(EditableScreen s)
    {
        if (_project is null) return;
        var r = await PromptScreen("Rename Popup", "New title for " + s.Def.Title + ":", s.Def.Title, "", askNumber: false);
        if (r is null) return;
        try
        {
            WithScreenUndo("Rename popup " + s.Def.Id, () => ScreenOps.RenamePopup(_project, s.Def.Id, r.Value.Title));
            AfterScreenChange(s.Def.Id);
        }
        catch (Exception ex) { await DesignerUi.Alert(this, "Rename Popup", ex.Message); }
    }

    async Task DuplicateScreen(EditableScreen s)
    {
        if (_project is null) return;
        var next = s.IsPopup ? 0 : ScreenNumbering.NextFree(_project.Screens.Select(x => x.Def), _project.Station.PlcScreenSelect);
        var r = await PromptScreen(s.IsPopup ? "Duplicate Popup" : "Duplicate Screen",
            "Copy of " + (s.IsPopup ? s.Def.Title : ScreenNumbering.Label(s.Def)) + ":",
            s.Def.Title + " copy", s.IsPopup ? "" : next.ToString(CultureInfo.InvariantCulture), askNumber: !s.IsPopup);
        if (r is null) return;
        try
        {
            EditableScreen? copy = null;
            WithScreenUndo("Duplicate " + s.Def.Id, () =>
            {
                copy = ScreenOps.Duplicate(_project, s.Def.Id, r.Value.Title, s.IsPopup ? null : r.Value.Number);
            });
            if (copy is not null) AfterScreenChange(copy.Def.Id);
        }
        catch (Exception ex) { await DesignerUi.Alert(this, "Duplicate", ex.Message); }
    }

    async Task DeleteScreen(EditableScreen s)
    {
        if (_project is null) return;
        var label = s.IsPopup ? s.Def.Title + " (" + s.Def.Id + ")" : ScreenNumbering.Label(s.Def);
        var refs = ScreenOps.References(_project, s.Def.Id);
        var body = "Delete " + label + "?" + (s.IsPopup ? "" : " A project needs at least one screen.");
        if (refs.Count > 0)
            body += "\n\nThis screen is used by:\n" + string.Join("\n", refs.Select(r => "  " + r.Where + ": " + r.What));
        if (!await DesignerUi.Confirm(this, s.IsPopup ? "Delete Popup" : "Delete Screen", body, "Delete")) return;
        try
        {
            WithScreenUndo("Delete " + s.Def.Id, () => ScreenOps.Delete(_project, s.Def.Id));
            var home = _project.Screens.FirstOrDefault(x => x.Def.Id == _project.Station.HomeScreen) ?? _project.Screens.FirstOrDefault(x => !x.IsPopup);
            AfterScreenChange(home?.Def.Id);
        }
        catch (Exception ex) { await DesignerUi.Alert(this, "Delete", ex.Message); }
    }

    void WithScreenUndo(string name, Action act)
    {
        if (_project is null) return;
        var before = new ScreenSetSnapshot(_project);
        act();
        var after = new ScreenSetSnapshot(_project);
        _undo.RecordAlreadyApplied(name, after.Restore, before.Restore);
    }

    void AfterScreenChange(string? selectId)
    {
        if (_project is null) return;
        RebuildTree();
        if (selectId is not null)
        {
            SelectTree(selectId);
            ShowCanvas(selectId);
        }
        if (_page == "screenselect" && ScreenSelect is not null) ScreenSelect.Load();
        MarkDirty();
        UpdateStatus();
        UpdateTitle();
    }

    void SelectTree(string id)
    {
        foreach (var root in _tree.Items.OfType<TreeViewItem>())
            foreach (var n in root.Items.OfType<TreeViewItem>())
                if (n.Tag is ValueTuple<string, string> t && t.Item2.Equals(id, StringComparison.OrdinalIgnoreCase))
                { _tree.SelectedItem = n; return; }
    }

    /// <summary>Number + title prompt (tests drive Prompt / PromptOk / PromptCancel / PromptBox).</summary>
    public static Window? OpenScreenPrompt { get; private set; }
    public static TextBox? OpenScreenTitleBox { get; private set; }
    public static TextBox? OpenScreenNumberBox { get; private set; }
    public static Button? OpenScreenOk { get; private set; }
    public static Button? OpenScreenCancel { get; private set; }

    internal static TextBlock? OpenScreenError { get; private set; }

    internal void ShowScreenProperties(EditableScreen? s = null)
    {
        s ??= SelectedScreen();
        if (s is null)
        {
            _ = DesignerUi.Alert(this, "Screen Properties", "Select a screen or popup in the Project Explorer first.");
            return;
        }
        ShowCanvas(s.Def.Id);
        _props.Show(null, s.Def);
    }

    internal async Task ImportProjectImage()
    {
        if (_project is null) { await DesignerUi.Alert(this, "Import Image", "Open or create a project first."); return; }
        var name = await SelectImageDialog.ImportExternal(this, _project);
        if (name is null) return;
        RebuildTree();
        ShowPage("images", ListEditors.Images(this, _project, MarkDirty, RebuildTree));
        Quiet("Imported " + name, true);
    }

    async Task<(string Title, int Number)?> PromptScreen(string title, string message, string initialTitle, string initialNumber, bool askNumber, string? exceptId = null)
    {
        ScreenCanvas.BeginModal();
        var w = new Window
        {
            Title = title, Width = 480, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface, Icon = AppIcon.Icon
        };
        DesignerUi.StyleWindow(w);
        var titleBox = new TextBox { Text = initialTitle };
        var numBox = new TextBox { Text = initialNumber, Width = 100, IsVisible = askNumber };
        var err = new TextBlock { Foreground = DesignerUi.Danger, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        (string Title, int Number)? result = null;
        var okb = DesignerUi.Btn("OK", (_, _) =>
        {
            var t = (titleBox.Text ?? "").Trim();
            if (t.Length == 0) { err.Text = "Title is required."; err.IsVisible = true; return; }
            int n = 0;
            if (askNumber)
            {
                if (!ScreenNumbering.TryParse(numBox.Text, out n))
                {
                    err.Text = "Screen number must be 1 to 32767.";
                    err.IsVisible = true;
                    return;
                }
                if (_project is not null)
                {
                    var msg = ScreenNumbering.Check(_project.Screens.Select(s => s.Def), _project.Station.PlcScreenSelect, n, exceptId);
                    if (msg is not null) { err.Text = msg; err.IsVisible = true; return; }
                }
            }
            result = (t, n);
            w.Close();
        });
        var cancel = DesignerUi.Btn("Cancel", (_, _) => w.Close());
        okb.IsDefault = true; cancel.IsCancel = true;
        okb.Name = "Ok"; cancel.Name = "Cancel"; titleBox.Name = "Title"; numBox.Name = "Number"; err.Name = "Error";
        var kids = new List<Control>
        {
            new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = DesignerUi.Text },
            DesignerUi.Label("Title"), titleBox
        };
        if (askNumber) { kids.Add(DesignerUi.Label("Screen number (1 to 32767, unique)")); kids.Add(numBox); }
        kids.Add(err);
        kids.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, okb } });
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        foreach (var c in kids) panel.Children.Add(c);
        w.Content = panel;
        OpenScreenPrompt = w; OpenScreenTitleBox = titleBox; OpenScreenNumberBox = askNumber ? numBox : null;
        OpenScreenOk = okb; OpenScreenCancel = cancel; OpenScreenError = err;
        try
        {
            if (IsVisible) await w.ShowDialog(this); else { var tcs = new TaskCompletionSource(); w.Closed += (_, _) => tcs.TrySetResult(); w.Show(); await tcs.Task; }
        }
        finally
        {
            OpenScreenPrompt = null; OpenScreenTitleBox = null; OpenScreenNumberBox = null; OpenScreenOk = null; OpenScreenCancel = null; OpenScreenError = null;
            ScreenCanvas.EndModal();
        }
        return result;
    }
}
