// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.19.0 (proposed): File > Print / Reports... The options dialog for the Studio 500 report set (sections, ladder files,
// rung comments / symbols / descriptions, page range). "Save PDF..." writes a PDF; "Print..." writes a temporary PDF and
// opens it in the system PDF viewer, whose Print command is the operating system's print dialog. Studio 500 itself has
// no printer code. Read-only: the program is never changed. Never clicked by a person yet (see branches.md).
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Studio500.Ladder;
using Studio500.Ladder.Reports;

namespace Studio500.Desktop;

public sealed class ReportOptionsWindow : Window
{
    readonly LadderProgram _program;
    readonly Dictionary<ReportSection, CheckBox> _sections = new();
    readonly TextBox _title = new(), _by = new(), _files = new() { Text = "all" }, _range = new();
    readonly CheckBox _comments = new() { Content = "Rung comments and page titles", IsChecked = true };
    readonly CheckBox _symbols = new() { Content = "Symbols on the ladder", IsChecked = true };
    readonly CheckBox _descs = new() { Content = "Address descriptions on the ladder", IsChecked = true };
    readonly ComboBox _scale = new();
    readonly TextBlock _info = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = StudioUi.MutedBrush };
    readonly Button _save = new() { Content = "Save PDF...", MinWidth = 110 }, _print = new() { Content = "Print...", MinWidth = 90 };
    ReportResult? _last;
    ReportOptions? _lastOptions;
    readonly string _producer;

    /// <summary>Checks: the PDF path written by the last Save (null when none).</summary>
    public string? SavedPath { get; private set; }
    /// <summary>Checks: the page count of the last build.</summary>
    public int LastPageCount => _last?.Pages.Count ?? 0;
    /// <summary>Checks: answers the Save dialog with a path (null = cancelled) so a check never opens a picker.</summary>
    internal Func<string, string?>? SavePathOverride { get; set; }
    /// <summary>Checks: replaces the system PDF viewer launch (Print) so a check starts no program.</summary>
    internal Func<string, bool>? ViewerOverride { get; set; }
    /// <summary>Checks: the message line at the bottom of the dialog.</summary>
    internal string InfoText => _info.Text ?? "";
    internal Task RunForCheck(bool print) => Run(print);
    internal void SetForCheck(string files, string range, ReportSection sections, int? ladderScale = null)
    {
        _files.Text = files; _range.Text = range;
        foreach (var kv in _sections) kv.Value.IsChecked = sections.HasFlag(kv.Key);
        if (ladderScale is int pct)
        {
            var item = _scale.Items.OfType<ScaleItem>().FirstOrDefault(i => i.Percent == LadderScales.Clamp(pct));
            if (item is not null) _scale.SelectedItem = item;
        }
    }

    /// <summary>Checks: the selected ladder scale percent.</summary>
    internal int SelectedScalePercent => (_scale.SelectedItem as ScaleItem)?.Percent ?? LadderScales.DefaultPercent;

    public ReportOptionsWindow(LadderProgram program, string defaultTitle, string producer)
    {
        _program = program; _producer = producer;
        Title = "Print / Reports";
        Width = 580; Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush;
        _title.Text = defaultTitle;
        var root = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
        root.Children.Add(new TextBlock { Text = "Report sections", FontWeight = Avalonia.Media.FontWeight.SemiBold });
        foreach (var (sec, name) in ReportSections.Names)
        {
            var cb = new CheckBox { Content = name, IsChecked = true };
            _sections[sec] = cb; root.Children.Add(cb);
        }
        root.Children.Add(Row("Ladder files (numbers, e.g. 2,3,5-7; or all)", _files));
        root.Children.Add(_comments); root.Children.Add(_symbols); root.Children.Add(_descs);
        _scale.ItemsSource = LadderScales.Choices.Select(p => new ScaleItem(p)).ToList();
        _scale.SelectedItem = _scale.Items.OfType<ScaleItem>().First(i => i.Percent == LadderScales.DefaultPercent);
        _scale.HorizontalAlignment = HorizontalAlignment.Stretch;
        _scale.Foreground = StudioUi.TextBrush; _scale.Background = StudioUi.BoxBgBrush;
        root.Children.Add(Row("Ladder scale (smaller puts more rungs on each page; 60% is the default)", _scale));
        root.Children.Add(Row("Report title", _title));
        root.Children.Add(Row("Prepared by (optional)", _by));
        root.Children.Add(Row("Pages (blank = all, e.g. 1-3,5,8-)", _range));
        root.Children.Add(_info);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 8, 16, 12) };
        var cancel = new Button { Content = "Close" };
        cancel.Click += (_, _) => Close();
        _save.Click += async (_, _) => await Run(false);
        _print.Click += async (_, _) => await Run(true);
        bar.Children.Add(cancel); bar.Children.Add(_print); bar.Children.Add(_save);
        DockPanel.SetDock(bar, Dock.Bottom);   // the buttons stay in view; only the options scroll
        Content = new DockPanel { Children = { bar, new ScrollViewer { Content = root } } };
        _info.Text = "Page numbers count the title page as page 1. The report only reads the program; nothing in it changes.";
    }

    static Control Row(string label, Control box)
    {
        var p = new StackPanel { Spacing = 2 };
        p.Children.Add(new TextBlock { Text = label, Foreground = StudioUi.MutedBrush });
        p.Children.Add(box);
        return p;
    }

    sealed record ScaleItem(int Percent)
    {
        public override string ToString() => LadderScales.Label(Percent);
    }

    /// <summary>Program file numbers from text like "2,3,5-7" or "all"; null means all; an error text when it does not read.</summary>
    public static List<int>? ParseFiles(string? text, LadderProgram p, out string? error)
    {
        error = null;
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t.Equals("all", StringComparison.OrdinalIgnoreCase)) return null;
        var max = p.Files.Count == 0 ? 0 : p.Files.Max(f => f.Number);
        if (!PageRanges.TryParse(t, Math.Max(max, 1), out var nums, out var err)) { error = "Ladder files: " + (err ?? "no file selected."); return null; }
        var have = nums.Where(n => p.FindFile(n) is not null).ToList();
        if (have.Count == 0) error = "Ladder files: none of those program files exist.";
        return have;
    }

    internal ReportOptions Collect(out string? error)
    {
        var o = new ReportOptions
        {
            Sections = _sections.Where(k => k.Value.IsChecked == true).Aggregate(ReportSection.None, (a, k) => a | k.Key),
            PageRange = _range.Text ?? "", ShowRungComments = _comments.IsChecked == true, ShowSymbols = _symbols.IsChecked == true,
            ShowDescriptions = _descs.IsChecked == true, Title = _title.Text ?? "", PreparedBy = _by.Text ?? "", Printed = DateTime.Now, Producer = _producer,
            LadderScalePercent = (_scale.SelectedItem as ScaleItem)?.Percent ?? LadderScales.DefaultPercent,
        };
        o.LadderFiles = ParseFiles(_files.Text, _program, out error);
        if (error is null && o.Sections == ReportSection.None) error = "Tick at least one report section.";
        return o;
    }

    async Task Run(bool print)
    {
        _save.IsEnabled = _print.IsEnabled = false;
        try
        {
            var o = Collect(out var err);
            if (err is not null) { _info.Text = err; return; }
            _info.Text = "Building the report...";
            var res = await Task.Run(() => ReportBuilder.Build(_program, o));
            _last = res; _lastOptions = o;
            byte[] pdf;
            try { pdf = ReportBuilder.ToPdf(res, _program, o); }
            catch (ArgumentException ex) { _info.Text = $"The report is {res.Pages.Count} pages. {ex.Message}"; return; }
            PageRanges.TryParse(o.PageRange, res.Pages.Count, out var pages, out _);
            string basis = (string.IsNullOrWhiteSpace(o.Title) ? "report" : o.Title).Trim();
            foreach (var c in Path.GetInvalidFileNameChars()) basis = basis.Replace(c, '_');
            if (print)
            {
                var tmp = Path.Combine(Path.GetTempPath(), $"Studio500-{basis}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
                await File.WriteAllBytesAsync(tmp, pdf);
                SavedPath = tmp;
                string why = "";
                if (!(ViewerOverride?.Invoke(tmp) ?? OpenInViewer(tmp, out why))) { _info.Text = why; return; }
                _info.Text = $"Opened {pages.Count} page(s) in the PDF viewer. Use the viewer's Print command (the system print dialog). The temporary file is {tmp}.";
                return;
            }
            string? path;
            if (SavePathOverride is { } ov) path = ov(basis + " report.pdf");
            else
            {
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Save report as PDF", SuggestedFileName = basis + " report.pdf", DefaultExtension = "pdf",
                    FileTypeChoices = new[] { new FilePickerFileType("PDF") { Patterns = new[] { "*.pdf" } } },
                });
                path = file?.Path.LocalPath;
            }
            if (path is null) { _info.Text = "Not saved."; return; }
            if (File.Exists(path)) { _info.Text = "That file already exists. Studio 500 never overwrites a file: pick a new name."; return; }
            await using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) await fs.WriteAsync(pdf);
            SavedPath = path;
            _info.Text = $"Saved {pages.Count} of {res.Pages.Count} page(s) to {path}.";
        }
        catch (Exception ex) { _info.Text = "The report failed: " + ex.Message; }
        finally { _save.IsEnabled = _print.IsEnabled = true; }
    }

    /// <summary>Open a file in the system viewer: the default app on Windows, xdg-open on Linux. False with a message when there is none.</summary>
    internal static bool OpenInViewer(string path, out string message)
    {
        message = "";
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true })?.Dispose();
            else
            {
                var psi = new ProcessStartInfo { FileName = "xdg-open", UseShellExecute = false };
                psi.ArgumentList.Add(path);
                Process.Start(psi)?.Dispose();
            }
            return true;
        }
        catch (Exception ex)
        {
            message = "No PDF viewer could be started (" + ex.Message + "). The PDF is at " + path + ". Open it yourself and print from there.";
            return false;
        }
    }
}
