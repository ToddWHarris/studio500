// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.16 work (5 Dec 2026): Search > Find / Replace window with Find All results (click a row to go to the rung).
// Engine and citations: Studio500.Ladder/FindReplace.cs (LG500-GR002J-EN-E "Search and replace instructions").
// The window layout is Logic's own (RSLogix 500 dialog not captured; NOT VERIFIED).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

sealed class FindReplaceWindow : Window
{
    readonly Func<LadderProgram?> _program;
    readonly Func<int> _currentFile;
    readonly Func<(int File, int Rung, int Ins)> _caret;
    readonly Action<FindHit> _goTo;
    readonly Func<ReplacePlan, Task<string?>> _applyReplace;

    internal readonly TextBox FindBox = new() { Width = 300, Watermark = "address, symbol, mnemonic, XIC B3/4, or description text" };
    internal readonly TextBox ReplaceBox = new() { Width = 300, Watermark = "new address (or symbol with Include symbols)" };
    internal readonly ComboBox KindBox = new() { Width = 160, ItemsSource = new[] { "Any (auto)", "Address", "Symbol", "Mnemonic", "Description text" }, SelectedIndex = 0 };
    internal readonly ComboBox ScopeBox = new() { Width = 160, ItemsSource = new[] { "All program files", "Current file", "Selected files" }, SelectedIndex = 0 };
    internal readonly TextBox FilesBox = new() { Width = 120, Watermark = "e.g. 2,3,5", IsEnabled = false };
    internal readonly CheckBox MatchCase = new() { Content = "Match case (text)" };
    internal readonly CheckBox IncludeBits = new() { Content = "Include bits and sub-elements" };
    internal readonly CheckBox IncludeComments = new() { Content = "Include rung comments", IsChecked = true };
    internal readonly CheckBox IncludeSymbols = new() { Content = "Include symbols (Find What / Replace With may be symbols)" };
    readonly StackPanel _rows = new();
    readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 4) };
    internal FindResult? Result { get; private set; }
    internal ReplacePlan? LastPlan { get; private set; }
    internal string LastMessage => _summary.Text ?? "";

    public FindReplaceWindow(Func<LadderProgram?> program, Func<int> currentFile, Func<(int, int, int)> caret, Action<FindHit> goTo,
        Func<ReplacePlan, Task<string?>> applyReplace, bool replaceMode)
    {
        _program = program; _currentFile = currentFile; _caret = caret; _goTo = goTo; _applyReplace = applyReplace;
        Title = replaceMode ? "Replace" : "Find";
        Width = 780; Height = 560; MinWidth = 600; MinHeight = 360;
        FontFamily = StudioUi.Sans; Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; ShowInTaskbar = false;
        ScopeBox.SelectionChanged += (_, _) => FilesBox.IsEnabled = ScopeBox.SelectedIndex == 2;

        var findNext = new Button { Content = "Find Next (F3)", MinWidth = 110 };
        findNext.Click += (_, _) => FindNext();
        var findAll = new Button { Content = "Find All", MinWidth = 90 };
        findAll.Click += (_, _) => FindAll();
        var check = new Button { Content = "Check Replace", MinWidth = 110 };
        check.Click += (_, _) => CheckReplace();
        var replaceAll = new Button { Content = "Replace All...", MinWidth = 110 };
        replaceAll.Click += async (_, _) => await ReplaceAllAsync();
        var close = new Button { Content = "Close", MinWidth = 80 };
        close.Click += (_, _) => Close();
        ToolTip.SetTip(replaceAll, "Checks first, shows every change, then applies them as one Undo step. Offline only. Never writes a file; Save is separate.");
        ToolTip.SetTip(IncludeBits, "Find: also list bits and sub-elements of a word or element (B3:1/4 for B3:1).\nReplace: move them too (B3:1/4 becomes B3:9/4).");

        var form = new StackPanel { Spacing = 6, Margin = new Thickness(10, 10, 10, 4) };
        form.Children.Add(Ui.LabeledRow("Find What:", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { FindBox, KindBox } }));
        form.Children.Add(Ui.LabeledRow("Replace With:", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ReplaceBox } }));
        form.Children.Add(Ui.LabeledRow("Search in:", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ScopeBox, FilesBox } }));
        form.Children.Add(new WrapPanel { Children = { MatchCase, IncludeBits, IncludeComments, IncludeSymbols }, Margin = new Thickness(110, 0, 0, 0) });
        form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(110, 4, 0, 0), Children = { findNext, findAll, check, replaceAll, close } });
        form.Children.Add(new TextBlock { Text = FindReplace.Unverified + " " + FindReplace.DocsNotMoved, FontSize = 11, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap });

        var header = Row(FindReplace.ResultColumns, bold: true);
        var scroll = new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var table = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        table.Children.Add(header); table.Children.Add(scroll);
        var border = new Border { BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(1), Margin = new Thickness(10, 0, 10, 10), Child = table, Background = StudioUi.CardBrush };
        var root = new DockPanel();
        DockPanel.SetDock(form, Dock.Top); DockPanel.SetDock(_summary, Dock.Top);
        root.Children.Add(form); root.Children.Add(_summary); root.Children.Add(border);
        Content = root;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F3) { FindNext(); e.Handled = true; }
            else if (e.Key == Key.Enter) { FindAll(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        };
        Opened += (_, _) => FindBox.Focus();
    }

    static readonly double[] Widths = { 50, 110, 56, 70, 110, 130, 220 };

    Control Row(IReadOnlyList<string> cells, bool bold)
    {
        var g = new Grid();
        for (int i = 0; i < cells.Count; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(i < Widths.Length ? Widths[i] : 120, GridUnitType.Pixel));
            var t = new TextBlock { Text = cells[i], Margin = new Thickness(4, 2), FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(t, i); g.Children.Add(t);
        }
        return new Border { Child = g, BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Background = bold ? StudioUi.BoxHeaderBrush : Brushes.Transparent };
    }

    internal FindScope Scope()
    {
        return ScopeBox.SelectedIndex switch
        {
            1 => new FindScope(FindScopeKind.CurrentFile, _currentFile()),
            2 => new FindScope(FindScopeKind.SelectedFiles, _currentFile(), ParseFiles(FilesBox.Text)),
            _ => FindScope.All,
        };
    }

    internal static List<int> ParseFiles(string? s)
        => (s ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var n) ? n : -1).Where(n => n >= 0).Distinct().ToList();

    FindOptions Options() => new((FindKind)Math.Clamp(KindBox.SelectedIndex, 0, 4), MatchCase.IsChecked == true, IncludeBits.IsChecked == true, IncludeComments.IsChecked == true);

    internal FindResult? FindAll()
    {
        var p = _program();
        if (p is null) { _summary.Text = "Open a project first."; return null; }
        Result = FindReplace.Find(p, FindBox.Text ?? "", Scope(), Options());
        _rows.Children.Clear();
        if (!Result.Ok) { _summary.Text = Result.Error; return Result; }
        foreach (var h in Result.Hits)
        {
            var row = Row(FindReplace.Row(h), bold: false);
            var hit = h;
            row.Cursor = hit.CanJump ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            ToolTip.SetTip(row, hit.CanJump ? "Click to go to file " + hit.File + " rung " + hit.Rung : "Documentation only: no instruction in this scope uses this address.");
            row.PointerPressed += (_, _) => { if (hit.CanJump) _goTo(hit); };
            _rows.Children.Add(row);
        }
        _summary.Text = Result.Hits.Count + " found (" + Result.Explanation + ", " + Scope().Label + "). Click a row to go to the rung.";
        return Result;
    }

    internal FindHit? FindNext()
    {
        var r = Result is { } prev && prev.Query == (FindBox.Text ?? "").Trim() ? prev : FindAll();
        if (r is null || !r.Ok) return null;
        var (f, rung, ins) = _caret();
        var h = FindReplace.Next(r, f, rung, ins);
        if (h is null) { _summary.Text = "Not found in " + Scope().Label + "."; return null; }
        _goTo(h);
        return h;
    }

    internal ReplacePlan? CheckReplace()
    {
        var p = _program();
        if (p is null) { _summary.Text = "Open a project first."; return null; }
        LastPlan = FindReplace.Plan(p, FindBox.Text ?? "", ReplaceBox.Text ?? "", Scope(), IncludeSymbols.IsChecked == true, IncludeBits.IsChecked == true);
        _summary.Text = LastPlan.Errors.Count > 0
            ? "Replace refused: " + string.Join(" ", LastPlan.Errors.Take(3)) + (LastPlan.Errors.Count > 3 ? $" (+{LastPlan.Errors.Count - 3} more)" : "")
            : $"Check OK: {LastPlan.Changes.Count} operand(s) would change in {LastPlan.Scope.Label}" + (LastPlan.Skipped.Count > 0 ? $", {LastPlan.Skipped.Count} indirect skipped" : "") + ". Nothing changed yet.";
        return LastPlan;
    }

    async Task ReplaceAllAsync()
    {
        var plan = CheckReplace();
        if (plan is null) return;
        if (!plan.CanApply) { await Ui.Message(this, "Replace", FindReplace.Summary(plan)); return; }
        var text = FindReplace.Summary(plan);
        if (text.Length > 3000) text = text[..3000] + "\n...";
        if (await Ui.Ask(this, "Replace", text + "\nApply these changes as one Undo step?", "Replace", "Cancel") != "Replace") return;
        var err = await _applyReplace(plan);
        _summary.Text = err ?? $"Replaced {plan.Changes.Count} operand(s). Edit > Undo reverts all of them. Save to keep them.";
        if (err is null) FindAll();
    }
}
