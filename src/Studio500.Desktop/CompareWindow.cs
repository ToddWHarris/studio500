// Copyright (c) Bartlow Enterprises. All rights reserved.
// Tools > Compare window (5 Dec 2026). Read-only: it never writes either project (see Studio500.Ladder/ProjectCompare.cs for what
// is cited from RSLogix 500 and what is our design). Layout: a base project and a compare project, Compare, a results tree
// (red cross on a file or data file that differs, like RSLogix's project tree, help 199331 and 204000), a side-by-side detail pane
// for the selected row, and Go to buttons that jump the Logic editor (click-to-jump, double-click a row).
// A selected rung row shows both rungs drawn side by side (the Ladder tab) with the instructions that differ outlined; the Text tab
// keeps the rung text. Go to base / Go to compare jump the Logic editor when that side is the open project, and otherwise open
// a read-only CompareViewWindow on the side's own program (opening it in Logic would close this window and put a second project
// under autosave and Save).
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public enum CompareJumpKind { Rung, Text, DataFile, DataElement }

/// <summary>Where a result row points. Side true = base project.</summary>
public sealed record CompareJump(bool BaseSide, CompareJumpKind Kind, int File, int Rung, string? Text);

public sealed class CompareWindow : Window
{
    public const string WindowTitle = "Compare";
    public const string Cross = "\u2717";   // ballot X, the red X of RSLogix's compare tree (our glyph)

    sealed record Node(string Kind, FileDiff? File, RungDiff? Rung, DataFileDiff? Data, ElementDiff? Element, TextDiff? Text, IoDiff? Io = null, ForceDiff? Force = null);

    public TextBox BasePath { get; } = new() { Name = "CompareBasePath", MinWidth = 420 };
    public TextBox RightPath { get; } = new() { Name = "CompareRightPath", MinWidth = 420 };
    public CheckBox OnlyDiffs { get; } = new() { Name = "CompareOnlyDiffs", Content = "Show only differences", IsChecked = true };
    public TreeView Tree { get; } = new() { Name = "CompareTree", MinHeight = 260, MinWidth = 380 };
    public TextBox LeftDetail { get; } = new() { Name = "CompareLeftDetail", IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace"), MinHeight = 120 };
    public TextBox RightDetail { get; } = new() { Name = "CompareRightDetail", IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace"), MinHeight = 120 };
    public TabControl DetailTabs { get; } = new() { Name = "CompareDetailTabs" };
    public TabItem LadderTab { get; } = new() { Name = "CompareLadderTab", Header = "Ladder" };
    public TabItem TextTab { get; } = new() { Name = "CompareTextTab", Header = "Text" };
    public LadderView LadderLeft { get; } = new() { Name = "CompareLadderLeft", ShowEndRung = false };
    public LadderView LadderRight { get; } = new() { Name = "CompareLadderRight", ShowEndRung = false };
    public TextBlock LadderLeftHeader { get; } = new() { Name = "CompareLadderLeftHeader", FontWeight = FontWeight.SemiBold };
    public TextBlock LadderRightHeader { get; } = new() { Name = "CompareLadderRightHeader", FontWeight = FontWeight.SemiBold };
    public TextBlock LadderDelta { get; } = new() { Name = "CompareLadderDelta", TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace") };
    ScrollViewer? _lsv, _rsv;
    readonly Dictionary<bool, CompareViewWindow> _viewers = new();
    /// <summary>The read-only view opened by the last Go to on a side that is not open in Logic (null when none is open). Side true = base.</summary>
    public CompareViewWindow? Viewer(bool baseSide) => _viewers.TryGetValue(baseSide, out var v) && v.IsVisible ? v : null;
    public TextBlock Status { get; } = new() { Name = "CompareStatus", TextWrapping = TextWrapping.Wrap };
    public Button CompareButton { get; } = new() { Name = "CompareRun", Content = "Compare", MinWidth = 90, IsDefault = true };
    public Button GoBase { get; } = new() { Name = "CompareGoBase", Content = "Go to base", MinWidth = 100, IsEnabled = false };
    public Button GoRight { get; } = new() { Name = "CompareGoRight", Content = "Go to compare", MinWidth = 110, IsEnabled = false };
    public Button SaveButton { get; } = new() { Name = "CompareSaveReport", Content = "Save report...", MinWidth = 110, IsEnabled = false };

    readonly Func<CompareJump, bool> _jump;
    readonly Func<LadderProgram?> _openProgram;   // snapshot of the open project (base default), or null
    readonly Func<string?> _openPath;             // full path of the open project, or null
    public CompareResult? Result { get; private set; }
    LadderProgram? _left, _right;
    string? _openText;   // the text UseOpenProject put in the base box; the base is the open project only while the box still says that
    bool _baseIsOpen => _openText is not null && BasePath.Text == _openText;
    string _rightFull = "";
    public string LastReportPath { get; private set; } = "";

    public CompareWindow(Func<LadderProgram?> openProgram, Func<string?> openPath, Func<CompareJump, bool> jump)
    {
        _openProgram = openProgram; _openPath = openPath; _jump = jump;
        Title = WindowTitle; Width = 1380; Height = 860;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var useOpen = new Button { Name = "CompareUseOpen", Content = "Use open project", MinWidth = 120 };
        var browseBase = new Button { Name = "CompareBrowseBase", Content = "Browse...", MinWidth = 90 };
        var browseRight = new Button { Name = "CompareBrowseRight", Content = "Browse...", MinWidth = 90 };
        var uploadRight = new Button { Name = "CompareUploadFolder", Content = "Upload folder...", MinWidth = 120 };
        var close = new Button { Name = "CompareClose", Content = "Close", MinWidth = 90, IsCancel = true };
        useOpen.Click += (_, _) => UseOpenProject();
        browseBase.Click += async (_, _) => { if (await PickFile("Base project (.s5l or read-only .RSS)") is { } p) { BasePath.Text = p; } };
        browseRight.Click += async (_, _) => { if (await PickFile("Compare project (.s5l or read-only .RSS)") is { } p) RightPath.Text = p; };
        uploadRight.Click += async (_, _) => { if (await PickFolder() is { } p) RightPath.Text = p; };
        CompareButton.Click += async (_, _) => await RunAsync();
        OnlyDiffs.IsCheckedChanged += (_, _) => { if (Result is not null) Fill(); };
        GoBase.Click += (_, _) => JumpSelected(true);
        GoRight.Click += (_, _) => JumpSelected(false);
        SaveButton.Click += async (_, _) => await SaveReportDialog();
        close.Click += (_, _) => Close();
        Tree.SelectionChanged += (_, _) => ShowDetail();
        Tree.DoubleTapped += (_, _) => DoubleClickSelected();

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,6,1.5*,Auto,Auto"), Margin = new Thickness(12) };
        StackPanel Row(string label, Control box, params Control[] more)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2) };
            s.Children.Add(new TextBlock { Text = label, Width = 120, VerticalAlignment = VerticalAlignment.Center });
            s.Children.Add(box);
            foreach (var m in more) s.Children.Add(m);
            return s;
        }
        grid.Children.Add(Row("Base project", BasePath, useOpen, browseBase));
        var r2 = Row("Compare project", RightPath, browseRight, uploadRight); Grid.SetRow(r2, 1); grid.Children.Add(r2);
        var opts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 4) };
        opts.Children.Add(CompareButton); opts.Children.Add(OnlyDiffs);
        opts.Children.Add(new TextBlock { Text = "Read-only: nothing is written to either project.", VerticalAlignment = VerticalAlignment.Center, Foreground = StudioUi.MutedBrush });
        Grid.SetRow(opts, 2); grid.Children.Add(opts);
        var detail = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,*") };
        var hl = new TextBlock { Text = "Base project", FontWeight = FontWeight.SemiBold }; var hr = new TextBlock { Text = "Compare project", FontWeight = FontWeight.SemiBold };
        Grid.SetColumn(hr, 1); Grid.SetRow(LeftDetail, 1); Grid.SetRow(RightDetail, 1); Grid.SetColumn(RightDetail, 1);
        detail.Children.Add(hl); detail.Children.Add(hr); detail.Children.Add(LeftDetail); detail.Children.Add(RightDetail);
        TextTab.Content = detail;
        ScrollViewer Scroller(LadderView v)
        {
            var sv = new ScrollViewer { Content = v, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, MinHeight = 120 };
            sv.SizeChanged += (_, e) => { v.ViewportWidth = Math.Max(0, e.NewSize.Width - 18); v.Relayout(); };
            return sv;
        }
        _lsv = Scroller(LadderLeft); _rsv = Scroller(LadderRight);
        var lad = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6,*"), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetColumn(LadderRightHeader, 2); Grid.SetRow(_lsv, 1); Grid.SetRow(_rsv, 1); Grid.SetColumn(_rsv, 2);
        Grid.SetRow(LadderDelta, 2); Grid.SetColumnSpan(LadderDelta, 3);
        lad.Children.Add(LadderLeftHeader); lad.Children.Add(LadderRightHeader); lad.Children.Add(_lsv); lad.Children.Add(_rsv); lad.Children.Add(LadderDelta);
        LadderTab.Content = lad;
        DetailTabs.Items.Add(LadderTab); DetailTabs.Items.Add(TextTab);
        DetailTabs.SelectedItem = TextTab;
        var sv0 = new ScrollViewer { Content = Tree }; Grid.SetRow(sv0, 3); grid.Children.Add(sv0);
        var sp = new GridSplitter { Height = 6, HorizontalAlignment = HorizontalAlignment.Stretch }; Grid.SetRow(sp, 4); grid.Children.Add(sp);
        Grid.SetRow(DetailTabs, 5); grid.Children.Add(DetailTabs);
        Grid.SetRow(Status, 6); grid.Children.Add(Status);
        var btn = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        btn.Children.Add(GoBase); btn.Children.Add(GoRight); btn.Children.Add(SaveButton); btn.Children.Add(close);
        Grid.SetRow(btn, 7); grid.Children.Add(btn);
        Content = grid;
        UseOpenProject();
        Status.Text = "Pick the compare project (a .s5l, a read-only RSLogix 500 .RSS, or an upload folder), then Compare. " + ProjectCompare.Cite + ".";
    }

    bool _internalSet;
    public void UseOpenProject()
    {
        _internalSet = true;
        var p = _openProgram();
        if (p is not null)
        {
            BasePath.Text = _openPath() ?? "(open project, not saved yet)";
            _openText = BasePath.Text;
        }
        _internalSet = false;
    }

    async Task<string?> PickFile(string title)
    {
        var f = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Studio 500 project or RSLogix 500 .RSS") { Patterns = new[] { "*.s5l", "*.S5L", "*.rss", "*.RSS" } } },
        });
        return f.Count > 0 ? f[0].Path.LocalPath : null;
    }

    async Task<string?> PickFolder()
    {
        var f = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Upload folder (read-only)", AllowMultiple = false });
        return f.Count > 0 ? f[0].Path.LocalPath : null;
    }

    /// <summary>Compare button. Loads both sides (only reading), compares, and fills the tree.</summary>
    public async Task<CompareResult?> RunAsync()
    {
        try
        {
            string bp = BasePath.Text?.Trim() ?? "", rp = RightPath.Text?.Trim() ?? "";
            if (rp.Length == 0 || (bp.Length == 0)) { Status.Text = "Choose both a base project and a compare project."; return null; }
            Status.Text = "Comparing...";
            string baseLabel, rightLabel;
            LadderProgram l, r; string rk;
            if (_baseIsOpen && _openProgram() is { } open)
            {
                l = open; baseLabel = (_openPath() is { } op ? Path.GetFileName(op) : "open project") + " (open project, as shown in Logic now)";
            }
            else
            {
                var (pl, kind) = await Task.Run(() => CompareSources.Open(bp));
                l = pl; baseLabel = Path.GetFileName(bp.TrimEnd('/', '\\')) + " (" + kind + ")";
            }
            var (pr, rkind) = await Task.Run(() => CompareSources.Open(rp));
            r = pr; rk = rkind; rightLabel = Path.GetFileName(rp.TrimEnd('/', '\\')) + " (" + rk + ")";
            _rightFull = Path.GetFullPath(rp);
            _left = l; _right = r;
            Result = ProjectCompare.Compare(l, r, baseLabel, rightLabel);
            Fill();
            SaveButton.IsEnabled = true;
            Status.Text = Result.Summary + (Result.DataNotCompared is null ? "" : " " + Result.DataNotCompared);
            return Result;
        }
        catch (Exception ex)
        {
            Result = null; Tree.ItemsSource = null; SaveButton.IsEnabled = false;
            Status.Text = "Compare failed, nothing was changed: " + ex.Message;
            return null;
        }
    }

    TreeViewItem Item(string header, Node? tag, bool bad = false)
    {
        var tb = new TextBlock { Text = header };
        if (bad) tb.Foreground = StudioUi.DangerBrush;
        return new TreeViewItem { Header = tb, Tag = tag, IsExpanded = false };
    }

    /// <summary>Rebuild the tree from <see cref="Result"/>, honoring "Show only differences".</summary>
    public void Fill()
    {
        if (Result is not { } r) return;
        bool only = OnlyDiffs.IsChecked == true;
        var roots = new List<TreeViewItem>();
        roots.Add(Item("Processor information" + (r.Processor.Any(p => p.Differs) ? "  " + Cross : ""), new Node("proc", null, null, null, null, null), r.Processor.Any(p => p.Differs)));
        var files = Item("Program files  (" + r.FilesWithDifferences + " with differences)", null, r.FilesWithDifferences > 0);
        files.IsExpanded = true;
        foreach (var f in r.Files)
        {
            if (only && f.Status == FileStatus.Same) continue;
            string tag = f.Status switch { FileStatus.LeftOnly => "  (base project only)", FileStatus.RightOnly => "  (compare project only)", _ => "" };
            var fi = Item((f.Status != FileStatus.Same ? Cross + " " : "   ") + f.Label + tag + (f.DifferenceCount > 0 ? "  (" + f.DifferenceCount + " rung difference" + (f.DifferenceCount == 1 ? "" : "s") + ")" : ""),
                new Node("file", f, null, null, null, null), f.Status != FileStatus.Same);
            foreach (var d in f.Rungs)
            {
                if (only && d.Change == RungChange.Same) continue;
                fi.Items.Add(Item("[" + (d.Code.Length == 0 ? " " : d.Code) + "] " + (d.LeftRung is int a ? "base " + a : "base -") + " | " + (d.RightRung is int b ? "compare " + b : "compare -") + "   " + Clip(d.LeftText.Length > 0 ? d.LeftText : d.RightText),
                    new Node("rung", f, d, null, null, null), d.Change != RungChange.Same));
            }
            if (fi.Items.Count > 0 && f.Status == FileStatus.Different) fi.IsExpanded = true;
            files.Items.Add(fi);
        }
        roots.Add(files);
        if (r.DataNotCompared is not null) roots.Add(Item("Data files: not compared (read-only .RSS has no data values)", new Node("datanote", null, null, null, null, null)));
        else
        {
            var data = Item("Data files  (" + r.DataFilesWithDifferences + " with differences)", null, r.DataFilesWithDifferences > 0);
            data.IsExpanded = true;
            foreach (var d in r.Data)
            {
                if (only && d.Status == DataStatus.Same) continue;
                var di = Item((d.Status != DataStatus.Same ? Cross + " " : "   ") + d.Label + (d.Elements.Count > 0 ? "  (" + d.Elements.Count + " element difference" + (d.Elements.Count == 1 ? "" : "s") + ")" : ""),
                    new Node("data", null, null, d, null, null), d.Status != DataStatus.Same);
                foreach (var e in d.Elements.Take(500)) di.Items.Add(Item(e.Address + "   " + e.Summary, new Node("element", null, null, d, e, null), true));
                if (d.Elements.Count > 500) di.Items.Add(Item("... " + (d.Elements.Count - 500) + " more (the saved report lists all)", null));
                data.Items.Add(di);
            }
            roots.Add(data);
        }
        // I/O configuration and forces: compared only when both sides carry them.
        if (r.IoNotCompared is not null) roots.Add(Item("I/O configuration: not compared (select this row for the reason)", new Node("ionote", null, null, null, null, null)));
        else if (r.Io.Count > 0 || !only)
        {
            var io = Item("I/O configuration  (" + r.Io.Count + " difference" + (r.Io.Count == 1 ? "" : "s") + " in " + r.IoSlotsCompared + " slots)" + (r.Io.Count > 0 ? "  " + Cross : ""), null, r.Io.Count > 0);
            foreach (var d in r.Io) io.Items.Add(Item("Slot " + d.Slot + " " + d.Item + ": " + d.Left + " | " + d.Right, new Node("io", null, null, null, null, null, d), true));
            roots.Add(io);
        }
        else roots.Add(Item("I/O configuration: compared (" + r.IoSlotsCompared + " slot" + (r.IoSlotsCompared == 1 ? "" : "s") + "), no differences", null));
        if (r.ForcesNotCompared is not null) roots.Add(Item("Forces: not compared (select this row for the reason)", new Node("forcenote", null, null, null, null, null)));
        else if (r.Forces.Count > 0 || !only)
        {
            var fo = Item("Forces  (" + r.Forces.Count + " difference" + (r.Forces.Count == 1 ? "" : "s") + "; base " + r.ForcesBase + ", compare " + r.ForcesCompare + " installed)" + (r.Forces.Count > 0 ? "  " + Cross : ""), null, r.Forces.Count > 0);
            if (r.ForcesScope is not null) fo.Items.Add(Item(r.ForcesScope, null));
            foreach (var d in r.Forces) fo.Items.Add(Item(d.Address + ": " + d.Left + " | " + d.Right, new Node("force", null, null, null, null, null, null, d), true));
            roots.Add(fo);
        }
        else roots.Add(Item("Forces: compared (base " + r.ForcesBase + ", compare " + r.ForcesCompare + " installed), no differences" + (r.ForcesScope is not null ? "; " + r.ForcesScope : ""), null));
        var notes = r.Notes.Where(x => x != r.DataNotCompared && x != r.IoNotCompared && x != r.ForcesNotCompared && x != r.ForcesScope).Distinct().ToList();
        if (notes.Count > 0)
        {
            var nn = Item("Notes on what is and is not compared  (" + notes.Count + ")", null);
            foreach (var t in notes) nn.Items.Add(Item(t, null));
            roots.Add(nn);
        }
        void Text(string title, List<TextDiff> l)
        {
            if (l.Count == 0 && only) return;
            var n = Item(title + "  (" + l.Count + ")", null, l.Count > 0);
            foreach (var t in l) n.Items.Add(Item(t.Key + ": " + (t.Left ?? "(none)") + " | " + (t.Right ?? "(none)"), new Node("text", null, null, null, null, t), true));
            roots.Add(n);
        }
        Text("Symbols", r.Symbols); Text("Descriptions", r.Descriptions); Text("Data file comments", r.DataFileComments); Text("Program file names", r.FileNames);
        Tree.ItemsSource = roots;
    }

    static string Clip(string s) => s.Length <= 90 ? s : s[..87] + "...";

    Node? Selected => (Tree.SelectedItem as TreeViewItem)?.Tag as Node;

    void ShowDetail()
    {
        var n = Selected;
        LeftDetail.Text = RightDetail.Text = "";
        GoBase.IsEnabled = GoRight.IsEnabled = false;
        ClearLadders();
        if (n is null) return;
        var l = new StringBuilder(); var rr = new StringBuilder();
        switch (n.Kind)
        {
            case "proc":
                foreach (var p in Result!.Processor)
                {
                    string mark = p.Differs ? "* " : p.OneSided ? "? " : "  ";
                    l.AppendLine(mark + p.Item + ": " + p.Left); rr.AppendLine(mark + p.Item + ": " + p.Right);
                }
                l.AppendLine(); rr.AppendLine();
                l.AppendLine("* differs.  ? only one side carries it, so it is not compared (an upload or .RSS has no catalog number, say).");
                break;
            case "file":
                l.AppendLine(n.File!.Label); l.AppendLine(n.File.LeftRungCount + " rungs" + (n.File.Status == FileStatus.RightOnly ? " (file not in base)" : ""));
                rr.AppendLine(n.File.Label); rr.AppendLine(n.File.RightRungCount + " rungs" + (n.File.Status == FileStatus.LeftOnly ? " (file not in compare)" : ""));
                break;
            case "rung":
                var d = n.Rung!;
                l.AppendLine(d.LeftRung is int a ? "LAD " + n.File!.Number + " rung " + a : "(no rung here)"); l.AppendLine(d.LeftText); if (d.LeftComment is not null) { l.AppendLine(); l.AppendLine("Comment: " + d.LeftComment); }
                rr.AppendLine(d.RightRung is int b ? "LAD " + n.File!.Number + " rung " + b : "(no rung here)"); rr.AppendLine(d.RightText); if (d.RightComment is not null) { rr.AppendLine(); rr.AppendLine("Comment: " + d.RightComment); }
                l.Insert(0, "[" + (d.Code.Length == 0 ? "same" : d.Code) + "]  ");
                ShowLadders(n.File!, d);
                break;
            case "data":
                l.AppendLine(n.Data!.Key + ": " + n.Data.LeftElements + " elements"); rr.AppendLine(n.Data.Key + ": " + n.Data.RightElements + " elements");
                break;
            case "element":
                l.AppendLine(n.Element!.Address); rr.AppendLine(n.Element.Address);
                foreach (var f in n.Element.Fields) { l.AppendLine(f.Field.PadRight(11) + f.Left); rr.AppendLine(f.Field.PadRight(11) + f.Right); }
                l.AppendLine(); rr.AppendLine();
                l.AppendLine("words (hex): " + n.Element.Left); rr.AppendLine("words (hex): " + n.Element.Right);
                if (_right?.SourceKind == ProgramSourceKind.BinaryUpload || _left?.SourceKind == ProgramSourceKind.BinaryUpload)
                { l.AppendLine(); l.AppendLine("An upload holds the values the processor had when it was uploaded."); }
                break;
            case "io": l.AppendLine("Slot " + n.Io!.Slot + " " + n.Io.Item); l.AppendLine(n.Io.Left); rr.AppendLine("Slot " + n.Io.Slot + " " + n.Io.Item); rr.AppendLine(n.Io.Right); break;
            case "force": l.AppendLine(n.Force!.Address); l.AppendLine(n.Force.Left); rr.AppendLine(n.Force.Address); rr.AppendLine(n.Force.Right); break;
            case "ionote": l.AppendLine(Result!.IoNotCompared); break;
            case "forcenote": l.AppendLine(Result!.ForcesNotCompared); break;
            case "text": l.AppendLine(n.Text!.Kind + " " + n.Text.Key); l.AppendLine(n.Text.Left ?? "(none)"); rr.AppendLine(n.Text.Kind + " " + n.Text.Key); rr.AppendLine(n.Text.Right ?? "(none)"); break;
            case "datanote": l.AppendLine(Result!.DataNotCompared); break;
        }
        LeftDetail.Text = l.ToString(); RightDetail.Text = rr.ToString();
        GoBase.IsEnabled = JumpFor(true, n) is not null && (_left is not null);
        GoRight.IsEnabled = JumpFor(false, n) is not null && (_right is not null);
        DetailTabs.SelectedItem = n.Kind == "rung" ? LadderTab : TextTab;
    }

    void ClearLadders()
    {
        LadderLeft.SetProgram(null, 0); LadderRight.SetProgram(null, 0);
        LadderLeft.DiffElements = new(ReferenceEqualityComparer.Instance); LadderRight.DiffElements = new(ReferenceEqualityComparer.Instance);
        LadderLeftHeader.Text = LadderRightHeader.Text = ""; LadderDelta.Text = "";
    }

    /// <summary>Draw both rungs of a rung difference side by side (read-only), outline the instructions that are not in the other rung, and list them.</summary>
    void ShowLadders(FileDiff f, RungDiff d)
    {
        if (_left is null || _right is null) return;
        var (lr, rr) = ProjectCompare.RungsOf(_left, _right, f, d);
        var (onlyL, onlyR) = ProjectCompare.InstructionDelta(lr, rr);
        void Side(LadderView v, TextBlock head, LadderProgram prog, Rung? rung, int? num, string who, List<string> only)
        {
            head.Text = who + ": " + (rung is null ? "(no rung on this side)" : "LAD " + f.Number + " rung " + num);
            if (rung is null) { v.SetProgram(null, 0); return; }
            var mini = prog.Clone(); mini.Files.Clear();
            var copy = rung.Clone();
            mini.Files.Add(new ProgramFile(f.Number, prog.FindFile(f.Number)?.Name, new[] { copy }));
            v.DiffElements = ProjectCompare.UnmatchedInstructions(copy, only).Cast<LadderElement>().ToHashSet(ReferenceEqualityComparer.Instance as IEqualityComparer<LadderElement>);
            v.SetProgram(mini, f.Number);
        }
        Side(LadderLeft, LadderLeftHeader, _left, lr, d.LeftRung, "Base project", onlyL);
        Side(LadderRight, LadderRightHeader, _right, rr, d.RightRung, "Compare project", onlyR);
        LadderDelta.Text = "Only in base:    " + (onlyL.Count == 0 ? "(none)" : string.Join("; ", onlyL)) + "\nOnly in compare: " + (onlyR.Count == 0 ? "(none)" : string.Join("; ", onlyR))
            + (d.LeftComment != d.RightComment ? "\nComment: " + (d.LeftComment ?? "(none)") + " | " + (d.RightComment ?? "(none)") : "")
            + "\nOutlined in red: instructions that are not in the other rung. Timer and counter preset and accumulated values are data table values, compared under Data files.";
    }

    /// <summary>Base is jumpable when it is the open project; the compare side only when its path is the open project's path.</summary>
    bool CanJump(bool baseSide) => baseSide ? _baseIsOpen
        : _openPath() is { } op && _rightFull.Length > 0 && string.Equals(Path.GetFullPath(op), _rightFull, StringComparison.OrdinalIgnoreCase);

    CompareJump? JumpFor(bool baseSide, Node n)
    {
        switch (n.Kind)
        {
            case "file":
                var f = n.File!;
                if (baseSide ? f.Status == FileStatus.RightOnly : f.Status == FileStatus.LeftOnly) return null;
                return (baseSide ? f.LeftRungCount : f.RightRungCount) > 0 ? new CompareJump(baseSide, CompareJumpKind.Rung, f.Number, 0, null) : null;
            case "rung":
                var fd = n.File!;
                if (baseSide ? fd.Status == FileStatus.RightOnly : fd.Status == FileStatus.LeftOnly) return null;
                if ((baseSide ? fd.LeftRungCount : fd.RightRungCount) == 0) return null;
                return new CompareJump(baseSide, CompareJumpKind.Rung, fd.Number, baseSide ? n.Rung!.LeftTarget : n.Rung!.RightTarget, null);
            case "data":
                if (baseSide ? n.Data!.Status == DataStatus.RightOnly : n.Data!.Status == DataStatus.LeftOnly) return null;
                return new CompareJump(baseSide, CompareJumpKind.DataFile, 0, 0, n.Data!.Key);
            case "element":
                return new CompareJump(baseSide, CompareJumpKind.DataElement, 0, 0, n.Element!.Address);   // the data value, even when the address is also used in a rung
            case "text":
                // A symbol or description row is keyed by address; a file name or data file comment by "LAD n" / "File n".
                var k = n.Text!.Key;
                if (System.Text.RegularExpressions.Regex.Match(k, @"^LAD (\d+)$") is { Success: true } m1)
                    return (baseSide ? _left : _right)?.FindFile(int.Parse(m1.Groups[1].Value)) is { Rungs.Count: > 0 } ? new CompareJump(baseSide, CompareJumpKind.Rung, int.Parse(m1.Groups[1].Value), 0, null) : null;
                if (System.Text.RegularExpressions.Regex.Match(k, @"^File (\d+)$") is { Success: true } m2)
                {
                    var prog = baseSide ? _left : _right;
                    var dk = prog?.Data.Keys.FirstOrDefault(x => x.Length > 1 && x[1..] == m2.Groups[1].Value);
                    return dk is null ? null : new CompareJump(baseSide, CompareJumpKind.DataFile, 0, 0, dk);
                }
                return new CompareJump(baseSide, CompareJumpKind.Text, 0, 0, k);
        }
        return null;
    }

    /// <summary>Double-click on a row: jump to the base side, else the compare side (what the tree's DoubleTapped event runs).</summary>
    public bool DoubleClickSelected() => JumpSelected(true) || JumpSelected(false);

    /// <summary>Click-to-jump for the selected row. False when the side is not the open project or the row has no target on that side.</summary>
    public bool JumpSelected(bool baseSide)
    {
        if (Selected is not { } n) return false;
        if (JumpFor(baseSide, n) is not { } j) { Status.Text = "That row has nothing on the " + (baseSide ? "base" : "compare") + " side to go to."; return false; }
        string what = j.Kind == CompareJumpKind.Rung ? "LAD " + j.File + " rung " + j.Rung : j.Text ?? "";
        if (CanJump(baseSide))
        {
            bool ok = _jump(j);
            if (ok) Status.Text = "Went to " + what + " in Logic.";
            return ok;
        }
        // Not the open project: a read-only view of that side's own program (never the Logic editor; see CompareViewWindow).
        var prog = baseSide ? _left : _right;
        if (prog is null) { Status.Text = "Compare first."; return false; }
        if (!_viewers.TryGetValue(baseSide, out var v) || !v.IsVisible)
        {
            v = new CompareViewWindow(prog.Clone(), (baseSide ? "base project " : "compare project ") + (baseSide ? Result?.LeftLabel : Result?.RightLabel));
            _viewers[baseSide] = v;
            v.Show(this);
        }
        bool shown = v.Go(j);
        Status.Text = shown ? "Showing " + what + " in a read-only view: that project is not open in Logic, so nothing was opened or changed." : "Could not show " + what + ": " + v.Where.Text;
        return shown;
    }

    /// <summary>Checks: select a node by its text (substring) and show its detail.</summary>
    public bool SelectContaining(string text)
    {
        TreeViewItem? Find(IEnumerable<TreeViewItem> items)
        {
            foreach (var i in items)
            {
                if ((i.Header as TextBlock)?.Text?.Contains(text, StringComparison.Ordinal) == true && i.Tag is Node) return i;
                if (Find(i.Items.OfType<TreeViewItem>()) is { } c) { i.IsExpanded = true; return c; }
            }
            return null;
        }
        var hit = Find(Tree.Items.OfType<TreeViewItem>());
        if (hit is null) return false;
        Tree.SelectedItem = hit; ShowDetail();
        return true;
    }

    public IEnumerable<string> TreeTexts()
    {
        IEnumerable<string> Walk(IEnumerable<TreeViewItem> items) => items.SelectMany(i => new[] { (i.Header as TextBlock)?.Text ?? "" }.Concat(Walk(i.Items.OfType<TreeViewItem>())));
        return Walk(Tree.Items.OfType<TreeViewItem>());
    }

    async Task SaveReportDialog()
    {
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save compare report", SuggestedFileName = "compare-report.txt", DefaultExtension = "txt" });
        if (f is null) return;
        SaveReport(f.Path.LocalPath);
    }

    /// <summary>Write the text report to a local path (never OneDrive, never an .RSS, .SLC or .s5l).</summary>
    public bool SaveReport(string path)
    {
        if (Result is null) { Status.Text = "Compare first."; return false; }
        var full = Path.GetFullPath(path);
        if (AutoRecovery.IsOneDrive(full)) { Status.Text = "Not saved: pick a folder on the local drive, not OneDrive."; return false; }
        var ext = Path.GetExtension(full).ToLowerInvariant();
        if (ext is ".rss" or ".slc" or ".s5l") { Status.Text = "Not saved: a report is text (.txt); it never replaces a project file."; return false; }
        if (File.Exists(full) && _rightFull.Length > 0 && string.Equals(full, _rightFull, StringComparison.OrdinalIgnoreCase)) { Status.Text = "Not saved: that is the compare project."; return false; }
        File.WriteAllText(full, ProjectCompare.Report(Result));
        LastReportPath = full;
        Status.Text = "Report saved: " + full;
        return true;
    }
}
