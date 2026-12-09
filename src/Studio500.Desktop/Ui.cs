// Copyright (c) Bartlow Enterprises. All rights reserved.
// Shared Avalonia dialogs and small helpers for Studio500.Desktop.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Studio500.Desktop;

static class Ui
{
    public const string OfflineWriteGate = "is view only (force writes are not built yet)";

    public static async Task Message(Window owner, string title, string text)
    {
        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 80 };
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(ok, Dock.Bottom);
        panel.Children.Add(ok);
        panel.Children.Add(body);
        var w = new Window
        {
            Title = title,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = panel
        };
        ok.Click += (_, _) => w.Close();
        Track(w, title, text);
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    /// <summary>Modal warning: yellow warning triangle, the text, one OK button (the RSLogix "You must be offline to download"
    /// box, the owner RSLogix capture 2026-11-24). Our title, not "RSLogix 500".</summary>
    public static async Task Warning(Window owner, string title, string text)
    {
        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 80, IsDefault = true };
        var tri = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M 16,1 L 31,29 L 1,29 Z"),
            Fill = new SolidColorBrush(Color.Parse("#FFD700")), Stroke = Brushes.Black, StrokeThickness = 1, Width = 32, Height = 30
        };
        var bang = new TextBlock { Text = "!", FontWeight = FontWeight.Bold, FontSize = 18, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
        var icon = new Grid { Width = 32, Height = 30, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.Children.Add(tri); icon.Children.Add(bang);
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon); row.Children.Add(body);
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(ok, Dock.Bottom);
        panel.Children.Add(ok);
        panel.Children.Add(row);
        var w = new Window { Title = title, Width = 360, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false, Content = panel };
        ok.Click += (_, _) => w.Close();
        Track(w, title, text);
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
    }

    public enum Icon { Warning, Question }

    static Control IconControl(Icon kind)
    {
        var shape = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(kind == Icon.Warning ? "M 16,1 L 31,29 L 1,29 Z" : "M 16,1 A 15,15 0 1 1 15.99,1 Z"),
            Fill = new SolidColorBrush(kind == Icon.Warning ? Color.Parse("#FFD700") : StudioUi.TiaSteel),
            Stroke = kind == Icon.Warning ? Brushes.Black : null, StrokeThickness = 1, Width = 32, Height = 31
        };
        var glyph = new TextBlock
        {
            Text = kind == Icon.Warning ? "!" : "?", FontWeight = FontWeight.Bold, FontSize = 18,
            Foreground = kind == Icon.Warning ? Brushes.Black : Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = kind == Icon.Warning ? VerticalAlignment.Bottom : VerticalAlignment.Center
        };
        var g = new Grid { Width = 32, Height = 31, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        g.Children.Add(shape); g.Children.Add(glyph);
        return g;
    }

    /// <summary>RSLogix-style box: icon, text, buttons (the first is the default). Returns the clicked caption, or null if closed.</summary>
    public static async Task<string?> IconAsk(Window owner, string title, string text, Icon icon, params string[] buttons)
    {
        if (buttons.Length == 0) buttons = new[] { "OK" };
        string? result = null;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var ic = IconControl(icon);
        DockPanel.SetDock(ic, Dock.Left);
        row.Children.Add(ic); row.Children.Add(body);
        var panel = new DockPanel { Margin = new Thickness(16) };
        var w = new Window { Title = title, Width = 460, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false, Content = panel };
        for (int i = 0; i < buttons.Length; i++)
        {
            var cap = buttons[i];
            var b = new Button { Content = cap, MinWidth = 80, IsDefault = i == 0 };
            b.Click += (_, _) => { result = cap; w.Close(); };
            bar.Children.Add(b);
        }
        DockPanel.SetDock(bar, Dock.Bottom);
        panel.Children.Add(bar);
        panel.Children.Add(row);
        Track(w, title, text);
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
        return result;
    }

    /// <summary>Returns the caption of the button the user clicked, or null if the window was closed.</summary>
    public static async Task<string?> Ask(Window owner, string title, string text, params string[] buttons)
    {
        if (buttons.Length == 0) buttons = new[] { "OK" };
        string? result = null;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) };
        var panel = new DockPanel { Margin = new Thickness(16) };
        var w = new Window
        {
            Title = title,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = panel
        };
        foreach (var cap in buttons)
        {
            var b = new Button { Content = cap, MinWidth = 80 };
            var chosen = cap;
            b.Click += (_, _) => { result = chosen; w.Close(); };
            bar.Children.Add(b);
        }
        DockPanel.SetDock(bar, Dock.Bottom);
        panel.Children.Add(bar);
        panel.Children.Add(body);
        Track(w, title, text);
        if (owner.IsVisible) await w.ShowDialog(owner);
        else w.Show();
        return result;
    }

    /// <summary>/ (Logic 1.9.0): every open message box, so checks and the local automation port can read it and
    /// press one of its real buttons (the same Click the mouse raises).</summary>
    public sealed record OpenDialog(int Id, string Title, string Text, Window Window)
    {
        public IReadOnlyList<Button> ButtonControls => Window.GetVisualDescendants().OfType<Button>().ToList();
        public IReadOnlyList<string> Buttons => ButtonControls.Select(b => b.Content?.ToString() ?? "").ToList();
        /// <summary>Raise the named button's Click. False when the dialog has no such button.</summary>
        public bool Press(string caption)
        {
            var b = ButtonControls.FirstOrDefault(x => string.Equals(x.Content?.ToString(), caption, StringComparison.OrdinalIgnoreCase));
            if (b is null || !b.IsEffectivelyEnabled) return false;
            b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            return true;
        }
    }

    static readonly List<OpenDialog> _open = new();
    static int _nextDialog;
    public static IReadOnlyList<OpenDialog> OpenDialogs { get { lock (_open) return _open.ToList(); } }
    public static event Action<OpenDialog>? DialogOpened;

    /// <summary>Register any dialog window (message boxes here, and other modal windows that opt in).</summary>
    public static void Track(Window w, string title, string text)
    {
        var d = new OpenDialog(Interlocked.Increment(ref _nextDialog), title, text, w);
        lock (_open) _open.Add(d);
        w.Closed += (_, _) => { lock (_open) _open.Remove(d); };
        w.Opened += (_, _) => DialogOpened?.Invoke(d);
    }

    public static T Labeled<T>(string label, T field, int labelWidth = 110) where T : Control
    {
        // caller typically puts this in a wrap or grid
        _ = label; _ = labelWidth;
        return field;
    }

    public static StackPanel LabeledRow(string label, Control field, int labelWidth = 110)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2) };
        row.Children.Add(new TextBlock { Text = label, Width = labelWidth, VerticalAlignment = VerticalAlignment.Center });
        field.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(field);
        return row;
    }

    public static IBrush MonoBg => StudioUi.CanvasBrush;
    public static FontFamily Mono => StudioUi.Mono;
}
