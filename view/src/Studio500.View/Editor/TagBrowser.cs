using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Layout;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>Pick a project tag, or type an address (normalized like Logic: b3:0/0 -> B3:0/0, bits use a slash).</summary>
sealed class TagBrowser : Window
{
    readonly EditableProject _project;
    readonly TextBox _filter = new() { PlaceholderText = "Filter or type an address" };
    readonly ListBox _list = new();
    readonly TextBlock _err = new() { Foreground = DesignerUi.Danger, TextWrapping = TextWrapping.Wrap };
    public string? SelectedAddress { get; private set; }

    public TagBrowser(EditableProject project, string? current)
    {
        DesignerUi.StyleWindow(this);
        _project = project;
        Title = "Tag Browser";
        Width = 560; Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = DesignerUi.Surface;
        _filter.Text = current ?? "";
        Fill();
        _filter.TextChanged += (_, _) => Fill();
        _list.DoubleTapped += (_, _) => TryAccept();
        var ok = DesignerUi.Btn("OK", (_, _) => TryAccept());
        var cancel = DesignerUi.Btn("Cancel", (_, _) => Close());
        Content = new DockPanel
        {
            Margin = new Thickness(12),
            LastChildFill = true,
            Children =
            {
                Dock("Top", DesignerUi.Label("Search or type a PCCC address")),
                Dock("Top", _filter),
                Dock("Top", DesignerUi.Hint("Bit addresses use a slash: B3:0/0. Typed letters are capitalized.")),
                Dock("Bottom", _err),
                Dock("Bottom", new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0),
                    Children = { cancel, ok }
                }),
                _list
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { TryAccept(); e.Handled = true; }
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };
    }

    static Control Dock(string side, Control c)
    {
        if (side == "Top") Avalonia.Controls.DockPanel.SetDock(c, Avalonia.Controls.Dock.Top);
        else Avalonia.Controls.DockPanel.SetDock(c, Avalonia.Controls.Dock.Bottom);
        return c;
    }

    void Fill()
    {
        var q = (_filter.Text ?? "").Trim();
        _list.Items.Clear();
        foreach (var t in _project.Tags)
        {
            var desc = string.Equals(t.Name, t.Description, StringComparison.OrdinalIgnoreCase) ? "" : (t.Description ?? "");
            var line = t.Address + (string.IsNullOrWhiteSpace(t.Name) ? "" : "  " + t.Name) + (string.IsNullOrWhiteSpace(desc) ? "" : "  " + desc);
            if (q.Length > 0 && line.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && t.Address.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            _list.Items.Add(new ListBoxItem { Content = line, Tag = t.Address });
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    void TryAccept()
    {
        _err.Text = "";
        string? addr = null;
        if (_list.SelectedItem is ListBoxItem { Tag: string a }) addr = a;
        var typed = (_filter.Text ?? "").Trim();
        if (!string.IsNullOrEmpty(typed) && typed.Contains(':'))
        {
            try { addr = SlcAddress.Parse(typed).Canonical; }
            catch (Exception ex)
            {
                // If it looks like word.bit, say so, matching Logic R3.
                if (System.Text.RegularExpressions.Regex.IsMatch(typed, @"^[A-Za-z]+\d*:\d+\.\d+$"))
                { _err.Text = "Bit addresses use a slash: B3:0/0 (word 0, bit 0)."; return; }
                _err.Text = ex.Message; return;
            }
        }
        if (string.IsNullOrWhiteSpace(addr)) { _err.Text = "Select a tag or type an address."; return; }
        SelectedAddress = addr;
        Close();
    }

    /// <summary>With a PLC project file (.s5l) set in Station, opens the Address Browser over it; otherwise the tags.json list.</summary>
    public static async Task<string?> Pick(Window owner, EditableProject project, string? current, bool forWrite = false)
    {
        if (!string.IsNullOrWhiteSpace(project.Station.PlcProjectFile))
        {
            var db = PlcLink.TryLoad(project, out var err);
            if (db is not null) return await AddressBrowser.Pick(owner, project, db, current, forWrite);
            await DesignerUi.Alert(owner, "Tag Browser", (err ?? "Cannot read the PLC project file.") + " Showing the tags.json list instead.");
        }
        var w = new TagBrowser(project, current);
        if (owner.IsVisible) await w.ShowDialog(owner); else w.Show();
        return w.SelectedAddress;
    }
}
