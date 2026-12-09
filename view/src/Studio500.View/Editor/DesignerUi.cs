using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;

namespace Studio500.View.Editor;

static class DesignerUi
{
    /// <summary>0.3.11.2: the folder a file or folder dialog starts in (null when it cannot be resolved; the dialog then
    /// uses its own default).</summary>
    public static async Task<IStorageFolder?> StartFolder(TopLevel owner, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return null;
        try { return await owner.StorageProvider.TryGetFolderFromPathAsync(path); } catch { return null; }
    }

    public static readonly IBrush Bar = Dc.Bar;
    public static readonly IBrush Text = Dc.Text;
    public static readonly IBrush Muted = Dc.Muted;
    public static readonly IBrush Danger = Dc.Danger;
    public static readonly IBrush Surface = Dc.Surface;
    public static readonly IBrush Card = Dc.Card;
    public static readonly IBrush Outline = Dc.Outline;
    public static readonly IBrush Panel = Dc.Panel;
    public static readonly IBrush Workspace = Dc.Workspace;
    public static readonly IBrush Steel = Dc.Steel;
    public static readonly IBrush Field = Dc.Field;
    public static readonly IBrush FieldText = Dc.FieldText;

    /// <summary>0.3.12.8: Designer windows use ThemeVariant.Dark; Runtime MainWindow stays on the app Light theme.</summary>
    public static void StyleWindow(Window w)
    {
        w.RequestedThemeVariant = ThemeVariant.Dark;
        w.Classes.Add("designerChrome");
        w.Bind(Window.BackgroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(Dc.SurfaceKey));
    }

    public static void BindText(Control c, AvaloniaProperty prop, bool muted = false)
    {
        c.SetValue(prop, muted ? Muted : Text);
    }

    public static Button Btn(string text, EventHandler<Avalonia.Interactivity.RoutedEventArgs> ev, int minWidth = 90)
    {
        var b = new Button { Content = text, MinWidth = minWidth, MinHeight = 28, Padding = new Thickness(10, 4) };
        b.Click += ev;
        return b;
    }

    public static TextBlock Label(string text)
    {
        var t = new TextBlock
        {
            Text = text, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
            Foreground = Text, Margin = new Thickness(0, 8, 0, 2)
        };
        BindText(t, TextBlock.ForegroundProperty);
        return t;
    }

    /// <summary>0.4.15 Min role as a dropdown of role names (None / View (0), Operator (1), Maintenance (2), Engineer (3)),
    /// the same choices as the Screen / Popup Required security dropdown. Tag holds the level list; SelectedLevel reads it back.
    /// A stored value outside 0..3 is kept as its own item so a round trip never changes it.</summary>
    public static ComboBox RoleCombo(IEnumerable<Studio500.View.Comms.RoleDef>? roles, int value, Action<int>? changed = null)
    {
        var choices = Studio500.View.Comms.WidgetSecurity.MinRoleChoices(roles, value);
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 200, Tag = choices.Select(c => c.Level).ToList() };
        foreach (var c in choices) box.Items.Add(c.Label);
        box.SelectedIndex = Math.Max(0, choices.FindIndex(c => c.Level == value));
        if (changed is not null) box.SelectionChanged += (_, _) => { if (SelectedLevel(box) is int l) changed(l); };
        return box;
    }

    /// <summary>Sets a RoleCombo to a level (adds a "Role N (N)" item for a level outside the list).</summary>
    public static void SetRole(ComboBox box, int value)
    {
        if (box.Tag is not List<int> levels) return;
        int i = levels.IndexOf(value);
        if (i < 0) { levels.Add(value); box.Items.Add("Role " + value + " (" + value + ")"); i = levels.Count - 1; }
        box.SelectedIndex = i;
    }

    public static int? SelectedLevel(ComboBox box) =>
        box.Tag is List<int> levels && box.SelectedIndex >= 0 && box.SelectedIndex < levels.Count ? levels[box.SelectedIndex] : null;

    public static TextBlock Hint(string text)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap,
            Foreground = Muted, Margin = new Thickness(0, 0, 0, 4)
        };
        BindText(t, TextBlock.ForegroundProperty, muted: true);
        return t;
    }

    /// <summary>0.3.12.3 test seam: when set, Alert records (title, message) here and shows no window, so headless
    /// render tests never block on a dialog.</summary>
    public static Action<string, string>? AlertSink { get; set; }

    static async Task WithModal(Func<Task> show)
    {
        ScreenCanvas.BeginModal();
        try { await show(); }
        finally { ScreenCanvas.EndModal(); }
    }

    public static async Task Alert(Window owner, string title, string message)
    {
        if (AlertSink is { } sink) { sink(title, message); return; }
        var w = new Window
        {
            Title = title, Width = 480, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Surface
        };
        StyleWindow(w);
        var close = Btn("OK", (_, _) => w.Close());
        w.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Text },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { close } }
            }
        };
        await WithModal(async () => { if (owner.IsVisible) await w.ShowDialog(owner); else w.Show(); });
    }

    public static async Task<bool> Confirm(Window owner, string title, string message, string ok = "OK")
    {
        var w = new Window
        {
            Title = title, Width = 480, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Surface
        };
        StyleWindow(w);
        bool yes = false;
        var okb = Btn(ok, (_, _) => { yes = true; w.Close(); });
        var cancel = Btn("Cancel", (_, _) => w.Close());
        okb.Name = "Ok"; cancel.Name = "Cancel";
        w.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Text },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, okb } }
            }
        };
        OpenConfirm = w;   // 0.3.12.3: tests drive its buttons
        try { await WithModal(async () => { if (owner.IsVisible) await w.ShowDialog(owner); else w.Show(); }); }
        finally { if (OpenConfirm == w) OpenConfirm = null; }
        return yes;
    }

    /// <summary>0.3.12.3: the Confirm dialog while it is open (tests).</summary>
    public static Window? OpenConfirm { get; private set; }

    /// <summary>0.3.12.3: the dialog while it is open (tests drive its buttons).</summary>
    public static Window? OpenSaveChanges { get; private set; }

    /// <summary>0.3.12.3 (the owner's standing rule): Save / Don't Save / Cancel before closing or switching away from edits.
    /// Save is the default (Enter); Escape and the dialog's own X are Cancel.</summary>
    public static async Task<SaveChangesChoice> SaveChanges(Window owner, string projectName, string when = "closing")
    {
        var w = new Window
        {
            Title = "Unsaved changes", Width = 480, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Surface
        };
        StyleWindow(w);
        var choice = SaveChangesChoice.Cancel;
        var save = Btn("Save", (_, _) => { choice = SaveChangesChoice.Save; w.Close(); });
        save.IsDefault = true;
        save.Classes.Add("accent");
        var dont = Btn("Don't Save", (_, _) => { choice = SaveChangesChoice.DontSave; w.Close(); });
        var cancel = Btn("Cancel", (_, _) => { choice = SaveChangesChoice.Cancel; w.Close(); });
        cancel.IsCancel = true;
        save.Name = "Save"; dont.Name = "DontSave"; cancel.Name = "Cancel";
        w.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { choice = SaveChangesChoice.Cancel; w.Close(); e.Handled = true; } };
        w.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                new TextBlock { Text = SaveChangesText(projectName, when), TextWrapping = TextWrapping.Wrap, Foreground = Text, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "Your changes are lost if you don't save them.", TextWrapping = TextWrapping.Wrap, Foreground = Text },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { save, dont, cancel } }
            }
        };
        OpenSaveChanges = w;
        try
        {
            await WithModal(async () => { if (owner.IsVisible) await w.ShowDialog(owner); else { var tcs = new TaskCompletionSource(); w.Closed += (_, _) => tcs.TrySetResult(); w.Show(); await tcs.Task; } });
        }
        finally { OpenSaveChanges = null; }
        return choice;
    }

    public static string SaveChangesText(string projectName, string when) =>
        $"Save changes to {(string.IsNullOrWhiteSpace(projectName) ? "the project" : projectName)} before {when}?";

    public static async Task<string?> Prompt(Window owner, string title, string message, string initial = "")
    {
        var w = new Window
        {
            Title = title, Width = 480, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Surface
        };
        StyleWindow(w);
        var box = new TextBox { Text = initial };
        string? result = null;
        var okb = Btn("OK", (_, _) => { result = box.Text ?? ""; w.Close(); });
        var cancel = Btn("Cancel", (_, _) => w.Close());
        w.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Text },
                box,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, okb } }
            }
        };
        await WithModal(async () => { if (owner.IsVisible) await w.ShowDialog(owner); else w.Show(); });
        return result;
    }
}

/// <summary>0.3.12.3: the answer of DesignerUi.SaveChanges.</summary>
public enum SaveChangesChoice { Save, DontSave, Cancel }
