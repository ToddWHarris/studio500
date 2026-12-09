// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Ctrl+K command palette: jump to an address or run a Logic command.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text.RegularExpressions;

namespace Studio500.Desktop;

static class CommandPalette
{
    public sealed record Item(string Title, string? Hint, Action Run, string? Group = null);

    public static async Task Show(Window owner, IReadOnlyList<Item> items, Action<string> jumpToAddress)
    {
        var box = new TextBox
        {
            PlaceholderText = "Jump to address or command",
            FontSize = 14,
            FontFamily = StudioUi.Sans
        };
        var list = new ListBox
        {
            FontFamily = StudioUi.Sans,
            FontSize = 13,
            MinHeight = 240,
            MaxHeight = 360
        };

        List<Item> visible = new();
        void Refill()
        {
            string q = (box.Text ?? "").Trim();
            list.Items.Clear();
            visible.Clear();
            if (LooksLikeAddress(q))
            {
                var jump = new Item("Go to " + q, "Open this address or program file", () => jumpToAddress(q), "Jump");
                visible.Add(jump);
                list.Items.Add(Row(jump, q));
            }
            foreach (var it in items)
            {
                if (q.Length == 0 || Match(it, q))
                {
                    visible.Add(it);
                    list.Items.Add(Row(it, q));
                }
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }

        var w = new Window
        {
            Title = "Jump to address or command",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            FontFamily = StudioUi.Sans,
            Content = new Border
            {
                Background = StudioUi.CardBrush,
                BorderBrush = StudioUi.LineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                Child = new DockPanel
                {
                    Children =
                    {
                        DockTop(box),
                        list
                    }
                }
            }
        };

        void RunSelected()
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < visible.Count)
            {
                var it = visible[list.SelectedIndex];
                w.Close();
                it.Run();
            }
        }

        box.TextChanged += (_, _) => Refill();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { w.Close(); e.Handled = true; }
            else if (e.Key == Key.Enter) { RunSelected(); e.Handled = true; }
            else if (e.Key == Key.Down && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Min(list.SelectedIndex + 1, list.Items.Count - 1);
                e.Handled = true;
            }
            else if (e.Key == Key.Up && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Max(list.SelectedIndex - 1, 0);
                e.Handled = true;
            }
        };
        list.DoubleTapped += (_, _) => RunSelected();
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { RunSelected(); e.Handled = true; }
            if (e.Key == Key.Escape) { w.Close(); e.Handled = true; }
        };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) { w.Close(); e.Handled = true; } };
        w.Opened += (_, _) => box.Focus();
        Refill();
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    static Control DockTop(Control c)
    {
        DockPanel.SetDock(c, Dock.Top);
        c.Margin = new Thickness(0, 0, 0, 8);
        return c;
    }

    static Control Row(Item it, string q)
    {
        var title = new TextBlock { Text = it.Title, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.TextBrush };
        var hint = new TextBlock
        {
            Text = it.Hint ?? "",
            FontSize = 11,
            Foreground = StudioUi.MutedBrush,
            Margin = new Thickness(0, 1, 0, 0)
        };
        var col = new StackPanel();
        col.Children.Add(title);
        if (!string.IsNullOrWhiteSpace(it.Hint)) col.Children.Add(hint);
        return new Border { Padding = new Thickness(8, 6), Child = col };
    }

    static bool Match(Item it, string q)
    {
        return (it.Title != null && it.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
            || (it.Hint != null && it.Hint.Contains(q, StringComparison.OrdinalIgnoreCase))
            || (it.Group != null && it.Group.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    public static bool LooksLikeAddress(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (Regex.IsMatch(t, @"^LAD\s*\d+$", RegexOptions.IgnoreCase)) return true;
        if (Regex.IsMatch(t, @"^[IOSBTNCFRN]\d*(:[0-9]+(/[0-9]+)?)?$", RegexOptions.IgnoreCase)) return true;
        if (Regex.IsMatch(t, @"^[IOSBTNCFRN]:[0-9]+(/[0-9]+)?$", RegexOptions.IgnoreCase)) return true;
        return false;
    }
}
