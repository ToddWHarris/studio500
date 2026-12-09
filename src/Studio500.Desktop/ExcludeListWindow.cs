// Copyright (c) Bartlow Enterprises. All rights reserved.
// Browse Exclude List (our own dialog; RSLinx Classic has no such list in the documents we hold). Addresses here are
// never contacted by Device Browser browse and their List Identity replies are dropped. The default list comes from blockIps in plc-access.json
// (shipped empty); entries can be removed and put back with Restore Defaults.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Plc;

namespace Studio500.Desktop;

static class ExcludeListWindow
{
    public const string Title = "Exclude List";

    public static async Task Show(Window owner, PlcConnectionFile file)
    {
        NetworkBrowse.EnsureShippedExclude(file);
        file.BrowseExclude ??= new();
        var list = new ListBox { MinHeight = 160 };
        var entry = new TextBox { Width = 200, PlaceholderText = "IPv4 address" };
        var err = new TextBlock { Foreground = StudioUi.DangerBrush, TextWrapping = TextWrapping.Wrap };
        void Fill() => list.ItemsSource = file.BrowseExclude!.Select(ip => NetworkBrowse.IsShippedExclude(ip) ? ip + "   (default from plc-access.json)" : ip).ToList();
        Fill();
        var add = new Button { Content = "Add", MinWidth = 80 };
        var remove = new Button { Content = "Remove", MinWidth = 80 };
        var close = new Button { Content = "OK", MinWidth = 80, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        add.Click += (_, _) =>
        {
            var why = NetworkBrowse.ValidateExcludeEntry(entry.Text);
            if (why is null && NetworkBrowse.TryIp(entry.Text, out var a) && file.BrowseExclude!.Any(x => NetworkBrowse.TryIp(x, out var b) && b.Equals(a)))
                why = "Already on the list.";
            if (why is not null) { err.Text = why; return; }
            NetworkBrowse.TryIp(entry.Text, out var ip);
            file.BrowseExclude!.Add(ip.ToString());
            entry.Text = ""; err.Text = ""; Fill();
        };
        remove.Click += (_, _) =>
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= file.BrowseExclude!.Count) return;
            file.BrowseExclude!.RemoveAt(i); err.Text = ""; Fill();
        };
        var restore = new Button { Content = "Restore Defaults", MinWidth = 120 };
        restore.Click += (_, _) => { NetworkBrowse.RestoreShippedExclude(file); err.Text = ""; Fill(); };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(entry); row.Children.Add(add); row.Children.Add(remove); row.Children.Add(restore);
        var stack = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        stack.Children.Add(new TextBlock
        {
            Text = "Device Browser never contacts these addresses, on any driver, and drops any List Identity reply from them. The default list comes from blockIps in plc-access.json (shipped empty); Restore Defaults puts the default entries back.",
            TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(list);
        stack.Children.Add(row);
        stack.Children.Add(err);
        stack.Children.Add(close);
        var w = new Window { Title = Title, Width = 480, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = stack };
        close.Click += (_, _) => w.Close();
        await w.ShowDialog(owner);
    }
}
