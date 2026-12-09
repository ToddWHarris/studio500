// Copyright (c) Bartlow Enterprises. All rights reserved.
// Tools > Compare, "Go to" on a side that is NOT the project open in Logic (compare-gaps-20261205).
// Why a separate window: opening that project in the Logic editor would close the Compare window (CloseChildWindows), put a second
// project under the autosave and recovery timer, and offer Save on it. This window is a read-only view instead: it shows the
// side's own program (a snapshot the Compare window already loaded, never the file again), the same ladder drawing as the editor
// with no edit events attached, or a data file as text. Nothing here can be edited, saved or sent to a processor.
// RSLogix 500 shows the compare project's ladder and data files read-only in the Compare Results views (help 199587, 199590);
// this window and its layout are our design, unverified against RSLogix.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class CompareViewWindow : Window
{
    public const string TitlePrefix = "Compare view (read-only): ";
    readonly LadderProgram _program;
    public LadderView View { get; } = new() { Name = "CompareViewLadder", ShowEndRung = true };
    public ListBox DataList { get; } = new() { Name = "CompareViewData", FontFamily = new FontFamily("monospace"), IsVisible = false };
    public TextBlock Banner { get; } = new() { Name = "CompareViewBanner", TextWrapping = TextWrapping.Wrap };
    public TextBlock Where { get; } = new() { Name = "CompareViewWhere", FontWeight = FontWeight.SemiBold };
    readonly ScrollViewer _ladderScroll;
    public string SideLabel { get; }
    public int CurrentFile { get; private set; } = -1;
    public string? CurrentDataKey { get; private set; }
    public string? SelectedDataRow => DataList.SelectedItem as string;

    public CompareViewWindow(LadderProgram program, string sideLabel)
    {
        _program = program; SideLabel = sideLabel;
        Title = TitlePrefix + sideLabel; Width = 1040; Height = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Banner.Text = "Read-only view of " + sideLabel + ". This project is not open in Logic: nothing here can be edited or saved, and the project file is not touched.";
        Banner.Foreground = StudioUi.MutedBrush;
        _ladderScroll = new ScrollViewer { Content = View, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        _ladderScroll.SizeChanged += (_, e) => { View.ViewportWidth = Math.Max(0, e.NewSize.Width - 18); if (CurrentFile >= 0) View.Relayout(); };
        var close = new Button { Name = "CompareViewClose", Content = "Close", MinWidth = 90, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        var body = new Grid();
        body.Children.Add(_ladderScroll); body.Children.Add(DataList);
        var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(Banner); top.Children.Add(Where);
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(12) };
        root.Children.Add(top); Grid.SetRow(body, 1); root.Children.Add(body); Grid.SetRow(close, 2); root.Children.Add(close);
        Content = root;
    }

    /// <summary>Show a program file with a rung selected and scrolled to. False when the file or rung is not in this side's program.</summary>
    public bool ShowRung(int file, int rung)
    {
        var f = _program.FindFile(file);
        if (f is null || f.Rungs.Count == 0) { Where.Text = "LAD " + file + " is not in this project."; return false; }
        rung = Math.Clamp(rung, 0, f.Rungs.Count - 1);
        DataList.IsVisible = false; _ladderScroll.IsVisible = true; CurrentDataKey = null;
        if (CurrentFile != file || View.Program is null) { CurrentFile = file; View.SetProgram(_program, file); }
        View.Select(rung, null);
        Where.Text = "LAD " + file + (string.IsNullOrWhiteSpace(f.Name) ? "" : " " + f.Name) + ", rung " + rung;
        void Scroll() { _ladderScroll.Offset = new Vector(0, Math.Max(0, View.RungTop(rung) * View.Zoom - 8)); }
        Scroll();
        Dispatcher.UIThread.Post(Scroll, DispatcherPriority.Loaded);
        return true;
    }

    /// <summary>Show a data file as text (each element with its fields in decimal), optionally with one address selected.</summary>
    public bool ShowData(string key, string? address = null)
    {
        if (!_program.Data.TryGetValue(key, out var f)) { Where.Text = "Data file " + key + " is not in this project."; return false; }
        _ladderScroll.IsVisible = false; DataList.IsVisible = true; CurrentFile = -1; CurrentDataKey = key;
        var cols = DataTableEdit.Columns(f.TypeName, DataRadix.Decimal).Where(c => c.Kind != DataColumnKind.Label).ToList();
        int rows = DataTableEdit.RowCount(f, DataRadix.Decimal);
        var lines = new List<string>();
        for (int r = 0; r < rows; r++)
            lines.Add(DataTableEdit.OffsetText(f, r, DataRadix.Decimal).PadRight(10) + string.Join("  ", cols.Select(c => c.Id + " " + DataTableEdit.FormatCell(f, r, c, DataRadix.Decimal))));
        DataList.ItemsSource = lines;
        Where.Text = "Data file " + key + " (" + f.ElementCount + " elements)";
        int sel = 0;
        if (address is not null)
        {
            int at = lines.FindIndex(l => l.StartsWith(address + " ", StringComparison.OrdinalIgnoreCase));
            if (at < 0 && address.Contains('/')) at = lines.FindIndex(l => l.StartsWith(address[..address.IndexOf('/')] + " ", StringComparison.OrdinalIgnoreCase));
            if (at < 0 && address.Contains('.')) at = lines.FindIndex(l => l.StartsWith(address[..address.IndexOf('.')] + " ", StringComparison.OrdinalIgnoreCase));
            if (at >= 0) sel = at; else Where.Text += "; " + address + " was not found as a row, showing the first row";
        }
        if (lines.Count > 0) { DataList.SelectedIndex = sel; Dispatcher.UIThread.Post(() => DataList.ScrollIntoView(sel), DispatcherPriority.Loaded); }
        return true;
    }

    /// <summary>Carry out a Compare row jump here (the same CompareJump the Logic jump takes).</summary>
    public bool Go(CompareJump j)
    {
        switch (j.Kind)
        {
            case CompareJumpKind.Rung: return ShowRung(j.File, j.Rung);
            case CompareJumpKind.DataFile: return ShowData(j.Text ?? "");
            case CompareJumpKind.DataElement:
                var te = GotoResolver.Resolve(_program, j.Text ?? "", GotoMode.DataFile, Math.Max(CurrentFile, 0));
                if (!te.Ok) { Where.Text = te.Message; return false; }
                return te.DataKey is { } dk && ShowData(dk, te.CellCandidates?.FirstOrDefault() ?? j.Text);
            default:
                var t = GotoResolver.Resolve(_program, j.Text ?? "", GotoMode.Auto, Math.Max(CurrentFile, 0));
                if (!t.Ok) { Where.Text = t.Message; return false; }
                if (t.Kind is GotoKind.Rung or GotoKind.Address) return ShowRung(t.File, t.Rung);
                if (t.DataKey is { } k) return ShowData(k, t.CellCandidates?.FirstOrDefault() ?? j.Text);
                return false;
        }
    }
}
