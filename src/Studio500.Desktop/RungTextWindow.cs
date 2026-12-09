// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.14.0: "Edit rung as text..." / "Insert rung from text..." dialog. The text is checked as you type
// (RungText.Check, the same checks Accept Rung uses) and OK stays disabled while there is an error, so a person
// sees exactly what is wrong before anything changes. Offline editor only.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class RungTextWindow : Window
{
    readonly TextBox _text;
    readonly TextBlock _problems;
    readonly Button _ok;
    readonly Func<string, RungTextResult> _check;
    readonly string? _help;
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public bool Confirmed { get; private set; }
    public string Value => _text.Text ?? "";
    /// <summary>Checks: the result shown for the current text.</summary>
    internal RungTextResult? LastResult { get; private set; }
    internal bool OkEnabledForCheck => _ok.IsEnabled;
    internal void SetTextForCheck(string t) { _text.Text = t; Recheck(); }

    public RungTextWindow(string title, string initial, Func<string, RungTextResult> check, string? help = null)
    {
        _check = check;
        _help = help;
        Title = title;
        Width = 760; Height = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = true;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;

        var root = new DockPanel { Margin = new Thickness(16) };
        var prompt = new TextBlock { Text = help ?? RungText.Help, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(prompt, Dock.Top);
        _text = new TextBox
        {
            Text = initial, AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, FontFamily = StudioUi.Mono, MinHeight = 90,
            Background = StudioUi.BoxBgBrush, Foreground = StudioUi.TextBrush, CaretBrush = StudioUi.TextBrush,
        };
        DockPanel.SetDock(_text, Dock.Top);
        _problems = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new Button { Content = "Cancel" };
        _ok = new Button { Content = "OK", MinWidth = 80 };
        cancel.Click += (_, _) => Close(false);
        _ok.Click += (_, _) => { Recheck(); if (LastResult?.Ok != true) return; Confirmed = true; Close(true); };
        buttons.Children.Add(cancel); buttons.Children.Add(_ok);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(prompt); root.Children.Add(_text); root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = _problems });
        Content = root;
        _debounce.Tick += (_, _) => { _debounce.Stop(); Recheck(); };
        _text.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(false); e.Handled = true; }
            else if (e.Key == Key.Enter) { _ok.Focus(); Recheck(); if (_ok.IsEnabled) { Confirmed = true; Close(true); } e.Handled = true; }
        };
        Opened += (_, _) => { _text.Focus(); _text.CaretIndex = (_text.Text ?? "").Length; };
        Recheck();
    }

    void Recheck()
    {
        var r = _check(_text.Text ?? "");
        LastResult = r;
        _ok.IsEnabled = r.Ok;
        if (r.Problems.Count == 0) { _problems.Text = _help is null ? "OK: the rung checks clean." : "OK"; _problems.Foreground = StudioUi.MutedBrush; return; }
        _problems.Text = string.Join("\n", r.Problems.Select(p => (p.Severity == Severity.Error ? "Error: " : "Warning: ") + p.Message));
        _problems.Foreground = r.Ok ? StudioUi.MutedBrush : Brushes.OrangeRed;
    }
}
