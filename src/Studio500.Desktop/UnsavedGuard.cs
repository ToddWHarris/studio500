// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.9 / Launcher 1.1.12: the Save / Don't Save / Cancel prompt and the
// Window.Closing guard shared by every editable Studio 500 window. Rule and decision logic: Studio500.Core.Studio.UnsavedChanges.
// Avalonia's Closing event cannot await, so the guard cancels the first close, shows the prompt, and when Save succeeds or
// Don't Save is chosen sets its allow flag and calls Close() again (no re-entry, no second prompt).
// Linked into Studio500.Launcher (Settings). Uses only Avalonia and StudioUi.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core.Studio;

namespace Studio500.Desktop;

public sealed class UnsavedGuard
{
    readonly Window _w;
    readonly Func<bool> _isDirty;
    readonly Func<Task<bool>> _save;
    readonly Func<string> _name;
    readonly bool _userCloseOnly;
    readonly bool _saveCloses;
    bool _allow, _asking;

    static readonly List<UnsavedGuard> Live = new();

    /// <summary>Check aid (box GUI checks only): answers the prompt instead of showing it. Arguments: owner, question.</summary>
    public static Func<Window, string, Task<string?>>? AskOverride { get; set; }
    /// <summary>Every question asked so far in this process (check aid).</summary>
    public static List<string> Asked { get; } = new();

    public Window Window => _w;
    public bool IsDirty { get { Flush(_w); return _isDirty(); } }
    /// <summary>Guards of the windows open now (Logic resolves its child editors before it exits or switches project).</summary>
    public static IReadOnlyList<UnsavedGuard> Open => Live.ToList();
    public static UnsavedGuard? Of(Window w) => Live.FirstOrDefault(g => g._w == w);

    UnsavedGuard(Window w, Func<bool> isDirty, Func<Task<bool>> save, Func<string> name, bool userCloseOnly, bool saveCloses)
    {
        _w = w; _isDirty = isDirty; _save = save; _name = name; _userCloseOnly = userCloseOnly; _saveCloses = saveCloses;
        w.Closing += OnClosing;
        Live.Add(this);
        w.Closed += (_, _) => Live.Remove(this);
    }

    /// <summary>A document editor (Machine Sim, Setup): every close is guarded (X, File &gt; Exit / Close, owner or app
    /// shutdown). <paramref name="save"/> returns false when the save was cancelled or failed (the window stays).</summary>
    public static UnsavedGuard Attach(Window w, Func<bool> isDirty, Func<Task<bool>> save, Func<string> name)
        => new(w, isDirty, save, name, userCloseOnly: false, saveCloses: false);

    /// <summary>An OK / Cancel (or Apply / Close) dialog: dirty = any field differs from when the dialog opened. Only the
    /// window X (and Alt+F4) is guarded; the dialog's own Cancel / Close button is an explicit discard and its OK / Apply /
    /// Save button an explicit save. Save in the prompt clicks <paramref name="ok"/> (its own checks still run; when they
    /// refuse, the dialog stays open with the edits).</summary>
    public static UnsavedGuard ForForm(Window w, Button ok, string name, Func<bool>? extraDirty = null)
    {
        List<string>? opened = null;
        w.Opened += (_, _) => Dispatcher.UIThread.Post(() => opened = Snapshot(w), DispatcherPriority.Background);
        return new UnsavedGuard(w,
            () => UnsavedChanges.Differs(opened, Snapshot(w)) || (extraDirty?.Invoke() ?? false),
            async () =>
            {
                // Save = the dialog's own OK / Apply / Save button (each closes the dialog when it succeeds). Saved = the
                // dialog closed; when its own checks refused (message shown), it stays open with the edits.
                if (!ok.IsEffectivelyEnabled) return false;
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int t = 0; t < 40 && w.IsVisible; t++) await Task.Delay(50);
                return !w.IsVisible;
            },
            () => name, userCloseOnly: true, saveCloses: true);
    }

    /// <summary>Field values of the editable controls in the window, in tree order (read-only and disabled fields skipped).</summary>
    public static List<string> Snapshot(Control root)
    {
        var list = new List<string>();
        int i = 0;
        foreach (var c in root.GetLogicalDescendants().OfType<Control>())
        {
            string? v = c switch
            {
                TextBox t when !t.IsReadOnly => "text=" + (t.Text ?? ""),
                NumericUpDown n => "num=" + (n.Value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""),
                ComboBox cb => "combo=" + cb.SelectedIndex + ":" + (cb.SelectedItem is ComboBoxItem ci ? ci.Content : cb.SelectedItem),
                CheckBox ch => "check=" + ch.IsChecked,
                RadioButton rb => "radio=" + rb.IsChecked,
                _ => null
            };
            if (v is not null) list.Add(c.GetType().Name + "#" + i++ + "=" + v);
        }
        return list;
    }

    /// <summary>Commit a field that is still being typed in (several editors apply on LostFocus).</summary>
    static void Flush(Window w)
    {
        try
        {
            var fm = w.FocusManager;
            if (fm?.GetFocusedElement() is TextBox or NumericUpDown) fm.Focus(null);
        }
        catch (InvalidOperationException) { }
    }

    /// <summary>The close was decided elsewhere (explicit button, or the owner already asked): close with no prompt.</summary>
    public void CloseNow() { _allow = true; _w.Close(); }

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allow) return;
        if (_userCloseOnly && e.IsProgrammatic && e.CloseReason != WindowCloseReason.OwnerWindowClosing) return;
        if (!IsDirty) return;
        e.Cancel = true;
        if (_asking) return;
        _ = AskThenClose();
    }

    async Task AskThenClose()
    {
        // Save on a form dialog already closed it (its OK button); Don't Save, or Save on a document, closes here.
        if (await ConfirmAsync("close", closing: true) && _w.IsVisible) CloseNow();
    }

    /// <summary>Ask before a close or a switch (New, Open, Recent, Import). True = go ahead. With closing = true and a
    /// form dialog, Save also closes the dialog (its OK button), and a go-ahead lets the next close through.</summary>
    public async Task<bool> ConfirmAsync(string action, bool closing)
    {
        if (_asking) return false;
        _asking = true;
        try
        {
            var outcome = await UnsavedChanges.Resolve(IsDirty, () => AskAsync(_w, UnsavedChanges.Question(_name(), action)), _save);
            bool go = outcome == UnsavedChanges.Outcome.Proceed;
            if (go && closing) _allow = true;
            return go;
        }
        finally { _asking = false; }
    }

    /// <summary>The prompt: title "Save changes?", buttons Save / Don't Save / Cancel. Returns the button caption, or null
    /// when the prompt was closed (same as Cancel).</summary>
    public static async Task<string?> AskAsync(Window owner, string question)
    {
        Asked.Add(question);
        if (AskOverride is { } o) return await o(owner, question);
        string? result = null;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new DockPanel { Margin = new Thickness(16) };
        var w = new Window
        {
            Title = UnsavedChanges.Title, Width = 480, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = StudioUi.RegionBrush, Foreground = StudioUi.TextBrush, FontFamily = StudioUi.Sans, Content = panel,
        };
        foreach (var cap in UnsavedChanges.Buttons)
        {
            var b = new Button { Content = cap, MinWidth = 90, IsDefault = cap == UnsavedChanges.Save, IsCancel = cap == UnsavedChanges.Cancel };
            var chosen = cap;
            b.Click += (_, _) => { result = chosen; w.Close(); };
            bar.Children.Add(b);
        }
        DockPanel.SetDock(bar, Dock.Bottom);
        panel.Children.Add(bar);
        panel.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) });
        if (owner.IsVisible) await w.ShowDialog(owner);
        else
        {
            var done = new TaskCompletionSource();
            w.Closed += (_, _) => done.TrySetResult();
            w.Show();
            await done.Task;
        }
        return result;
    }
}
