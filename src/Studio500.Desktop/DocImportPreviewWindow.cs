// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.19.0 (proposed): the preview shown before documentation is imported from a CSV, .EAS or .ERP. It lists every difference
// (added, changed, removed) and every row that would be skipped, and nothing is applied until Apply is clicked. Apply is
// one undo step in the Logic window. Never clicked by a person yet (see branches.md).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;
using Studio500.Ladder.Reports;

namespace Studio500.Desktop;

public sealed class DocImportPreviewWindow : Window
{
    readonly Func<bool, DocPlan> _plan;
    readonly StackPanel _list = new() { Spacing = 1 };
    readonly TextBlock _summary = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    readonly CheckBox _remove = new() { Content = "Also remove documentation that is not in the file (off by default)" };
    readonly Button _apply = new() { Content = "Apply (one undo step)", MinWidth = 150 };

    /// <summary>Checks: called when the window opens, so a check can tick the option and press Apply without a mouse.</summary>
    internal static Action<DocImportPreviewWindow>? OpenedHook { get; set; }
    internal void SetRemoveMissing(bool on) => _remove.IsChecked = on;
    internal void PressApply() { if (_apply.IsEnabled) { Applied = true; Close(); } }
    internal void PressCancel() => Close();
    public bool Applied { get; private set; }
    public DocPlan Plan { get; private set; }

    public DocImportPreviewWindow(string title, string source, Func<bool, DocPlan> plan)
    {
        _plan = plan;
        Title = title;
        Width = 900; Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush;
        Plan = plan(false);
        var root = new DockPanel { Margin = new Thickness(16) };
        var head = new StackPanel { Spacing = 4 };
        head.Children.Add(new TextBlock { Text = "Source: " + source, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        head.Children.Add(_summary);
        head.Children.Add(new TextBlock { Text = "Nothing has been changed yet. The source file is only read. Rungs are never added or removed.", Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });
        head.Children.Add(_remove);
        DockPanel.SetDock(head, Dock.Top);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        cancel.Click += (_, _) => Close();
        _apply.Click += (_, _) => { Applied = true; Close(); };
        bar.Children.Add(cancel); bar.Children.Add(_apply);
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(head); root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = _list, Margin = new Thickness(0, 8, 0, 0) });
        Content = root;
        _remove.IsCheckedChanged += (_, _) => { Plan = _plan(_remove.IsChecked == true); Fill(); };
        Fill();
        Opened += (_, _) => OpenedHook?.Invoke(this);
    }

    /// <summary>Checks: the lines shown, in order.</summary>
    internal List<string> Lines { get; } = new();

    void Fill()
    {
        _list.Children.Clear(); Lines.Clear();
        _summary.Text = Plan.Summary;
        _apply.IsEnabled = Plan.Changes.Count > 0;
        void Add(string text, string? color, bool mono = true)
        {
            Lines.Add(text);
            _list.Children.Add(new TextBlock { Text = text, FontFamily = mono ? StudioUi.Mono : StudioUi.Sans, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Foreground = color is null ? StudioUi.TextBrush : new SolidColorBrush(Color.Parse(color)) });
        }
        foreach (var i in Plan.Issues.OrderByDescending(x => x.Severity == Severity.Error)) Add(i.ToString(), i.Severity == Severity.Error ? "#D9534F" : "#C98A00");
        foreach (var c in Plan.Changes)
        {
            Add($"{c.Kind.ToString().ToUpperInvariant(),-8} {c.Key}", c.Kind switch { DocChangeKind.Added => "#2E9E5B", DocChangeKind.Removed => "#D9534F", _ => "#3A7BD5" });
            Add("   before: " + c.Before, null);
            Add("   after:  " + c.After, null);
        }
        if (Plan.Changes.Count == 0 && Plan.Issues.Count == 0) Add("No differences: the file matches the program.", null, false);
    }
}
