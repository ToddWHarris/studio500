// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>Project Properties > Screen size (View Designer: Project Properties, Application tab: Type, Screen Scaling).
/// A size picker (7 in to 15 in presets, grouped by size, plus Custom), the aspect ratio and touch target info, what the
/// runtime does on a monitor of another size, and Change screen size, which scales the objects after a backup copy of the
/// saved project. Shown at the top of the Station page.</summary>
static class ScreenSizeEditor
{
    sealed record SizeItem(string Group, double Diag);

    /// <summary>State the section edits before Apply. Exposed so the render test can drive it.</summary>
    public sealed class Model
    {
        public int Width, Height;
        public double? Diag;
        public string? PresetId;
        public DisplayFit Fit;
        public ResizeMode Mode = ResizeMode.Proportional;
        public bool ScaleFonts = true;
    }

    public sealed class Handle
    {
        public required Control Root { get; init; }
        public required Model State { get; init; }
        public required ComboBox Size { get; init; }
        public required ComboBox Resolution { get; init; }
        public required NumericUpDown CustomW { get; init; }
        public required NumericUpDown CustomH { get; init; }
        public required NumericUpDown CustomDiag { get; init; }
        public required ComboBox Fit { get; init; }
        public required ComboBox Mode { get; init; }
        public required CheckBox Fonts { get; init; }
        public required TextBlock Info { get; init; }
        public required Func<Task<string>> Apply { get; init; }
    }

    const string CustomGroup = "Custom";

    public static Control Section(Window owner, EditableProject p, Action dirty) => Build(owner, p, dirty, null).Root;

    /// <summary>confirm: a test seam; null shows the normal Confirm dialog.</summary>
    public static Handle Build(Window owner, EditableProject p, Action dirty, Func<string, Task<bool>>? confirm)
    {
        var (w0, h0, fit0) = DisplaySettings.Resolve(p.Station);
        var d = p.Station.Display;
        var m = new Model { Width = w0, Height = h0, Diag = d?.DiagonalIn, PresetId = d?.Preset, Fit = fit0 };

        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = DesignerUi.Muted };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = DesignerUi.Text };
        var size = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var res = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var cw = new NumericUpDown { Minimum = DisplaySettings.MinWidth, Maximum = DisplaySettings.MaxWidth, Value = w0, Increment = 8, FormatString = "0", Width = 170, MinWidth = 170 };
        var ch = new NumericUpDown { Minimum = DisplaySettings.MinHeight, Maximum = DisplaySettings.MaxHeight, Value = h0, Increment = 8, FormatString = "0", Width = 170, MinWidth = 170 };
        var cd = new NumericUpDown { Minimum = 3, Maximum = 30, Value = (decimal?)m.Diag ?? 10.1m, Increment = 0.1m, FormatString = "0.0", Width = 170, MinWidth = 170 };
        var custom = new StackPanel
        {
            Spacing = 2, IsVisible = false,
            Children = { DesignerUi.Label("Width (pixels)"), cw, DesignerUi.Label("Height (pixels)"), ch, DesignerUi.Label("Diagonal (inches, optional, for the touch target size)"), cd }
        };
        var fitBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { DisplayFit.Letterbox, DisplayFit.Stretch, DisplayFit.Actual }.Select(DisplaySettings.FitLabel).ToList() };
        fitBox.SelectedIndex = (int)fit0;
        var modeBox = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { "Scale with fixed aspect ratio (default)", "Stretch to fit", "Do not scale (keep sizes and positions)" }
        };
        modeBox.SelectedIndex = 0;
        var fonts = new CheckBox { Content = "Scale fonts with the objects", IsChecked = true };
        bool updating = false;

        void Refresh()
        {
            info.Text = DisplaySettings.Describe(m.Width, m.Height, m.Diag);
            custom.IsVisible = m.PresetId is null or ScreenPresets.Custom;
        }
        void FillResolutions(string group)
        {
            updating = true;
            var items = ScreenPresets.All.Where(x => x.Group == group).ToList();
            res.ItemsSource = items.Select(x => x.Label).ToList();
            int ix = Math.Max(0, items.FindIndex(x => x.Id == m.PresetId));
            res.SelectedIndex = items.Count == 0 ? -1 : ix;
            updating = false;
        }

        var groups = ScreenPresets.Groups.Append(CustomGroup).ToList();
        size.ItemsSource = groups;
        var cur = m.PresetId is not null && ScreenPresets.Find(m.PresetId) is { } cp ? cp.Group
            : ScreenPresets.Match(w0, h0, m.Diag)?.Group ?? CustomGroup;
        updating = true; size.SelectedItem = cur; updating = false;
        if (cur == CustomGroup) { m.PresetId = ScreenPresets.Custom; res.ItemsSource = new[] { "Width and height below" }; res.SelectedIndex = 0; res.IsEnabled = false; }
        else { FillResolutions(cur); if (m.PresetId is null && ScreenPresets.Match(w0, h0, m.Diag) is { } mm) { m.PresetId = mm.Id; m.Diag ??= mm.DiagonalIn; } }
        Refresh();

        size.SelectionChanged += (_, _) =>
        {
            if (updating || size.SelectedItem is not string g) return;
            if (g == CustomGroup)
            {
                m.PresetId = ScreenPresets.Custom;
                res.IsEnabled = false; updating = true; res.ItemsSource = new[] { "Width and height below" }; res.SelectedIndex = 0; updating = false;
            }
            else
            {
                res.IsEnabled = true; FillResolutions(g);
                var first = ScreenPresets.All.First(x => x.Group == g);
                var pick = ScreenPresets.All.Where(x => x.Group == g).ElementAtOrDefault(Math.Max(0, res.SelectedIndex)) ?? first;
                m.PresetId = pick.Id; m.Width = pick.Width; m.Height = pick.Height; m.Diag = pick.DiagonalIn;
            }
            Refresh();
        };
        res.SelectionChanged += (_, _) =>
        {
            if (updating || size.SelectedItem is not string g || g == CustomGroup) return;
            var pick = ScreenPresets.All.Where(x => x.Group == g).ElementAtOrDefault(res.SelectedIndex);
            if (pick is null) return;
            m.PresetId = pick.Id; m.Width = pick.Width; m.Height = pick.Height; m.Diag = pick.DiagonalIn;
            Refresh();
        };
        void FromCustom() { if (updating || m.PresetId != ScreenPresets.Custom) return; m.Width = (int)(cw.Value ?? w0); m.Height = (int)(ch.Value ?? h0); m.Diag = (double?)cd.Value; Refresh(); }
        cw.ValueChanged += (_, _) => FromCustom(); ch.ValueChanged += (_, _) => FromCustom(); cd.ValueChanged += (_, _) => FromCustom();
        fitBox.SelectionChanged += (_, _) => { if (fitBox.SelectedIndex >= 0) m.Fit = (DisplayFit)fitBox.SelectedIndex; };
        modeBox.SelectionChanged += (_, _) => { if (modeBox.SelectedIndex >= 0) m.Mode = (ResizeMode)modeBox.SelectedIndex; };
        fonts.IsCheckedChanged += (_, _) => m.ScaleFonts = fonts.IsChecked == true;

        async Task<string> ApplyAsync()
        {
            if (DisplaySettings.Check(m.Width, m.Height) is string bad) return bad;
            var (cw0, ch0, _) = DisplaySettings.Resolve(p.Station);
            bool sizeChanged = m.Width != cw0 || m.Height != ch0;
            string? preset = m.PresetId == ScreenPresets.Custom ? null : m.PresetId;
            if (!sizeChanged)
            {
                DisplayResize.SetDisplay(p.Station, m.Width, m.Height, preset, m.Diag, m.Fit);
                dirty();
                (owner as DesignerWindow)?.ApplyDisplaySize();
                return "Screen size unchanged. The runtime fit is now: " + DisplaySettings.FitLabel(m.Fit) + ". Save to keep it.";
            }
            if (p.Dirty && p.S5vPath is null && p.SourceFolder is null)
                return "Save the project first. A backup copy is made from the saved project before the screen size changes.";
            if (p.Dirty)
                return "Save the project first (File > Save). A backup copy is made from the saved project before the screen size changes.";
            var q = $"Change the screen size from {cw0} x {ch0} to {m.Width} x {m.Height}?\n\n"
                + $"{p.Screens.Count} screens and popups are "
                + (m.Mode switch { ResizeMode.Stretch => "stretched to fit", ResizeMode.None => "left at their current size and position", _ => "scaled proportionally" })
                + (m.Mode != ResizeMode.None ? (m.ScaleFonts ? ", fonts included" : ", fonts kept") : "")
                + ".\n\nA backup copy of the saved project is made first. Like View Designer, this cannot be undone; to go back, change to the original size or restore the backup.";
            bool ok = confirm is not null ? await confirm(q) : await DesignerUi.Confirm(owner, "Change screen size", q, "Change size");
            if (!ok) return "Cancelled. Nothing was changed.";
            string bak;
            try { bak = DisplayResize.BackupSaved(p); }
            catch (Exception ex) { return "Not changed: " + ex.Message; }
            var rep = DisplayResize.Apply(p, m.Width, m.Height, m.Mode, m.ScaleFonts);
            DisplayResize.SetDisplay(p.Station, m.Width, m.Height, preset, m.Diag, m.Fit);
            dirty();
            (owner as DesignerWindow)?.ApplyDisplaySize();
            return $"Screen size is now {m.Width} x {m.Height}. {rep.Screens} screens and {rep.Popups} popups, {rep.Objects} objects resized. Backup: {bak}. Save to keep the change.";
        }
        var apply = DesignerUi.Btn("Change screen size", async (_, _) => status.Text = await ApplyAsync(), 160);
        apply.Name = "ChangeScreenSize";

        var root = new Border
        {
            BorderBrush = DesignerUi.Outline, BorderThickness = new Thickness(1), Padding = new Thickness(8),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = "Project Properties > Screen size", FontWeight = FontWeight.SemiBold, Foreground = DesignerUi.Text },
                    DesignerUi.Hint("Like View Designer's Project Properties: pick the panel size, then the project is laid out for that screen. Presets are standard 7 to 15 inch industrial panels (see docs/screen-size-presets.md)."),
                    DesignerUi.Label("Screen size (inches)"), size,
                    DesignerUi.Label("Resolution"), res,
                    custom,
                    info,
                    DesignerUi.Label("On a monitor that is not this size (runtime)"), fitBox,
                    DesignerUi.Hint("Scale with fixed aspect ratio keeps the shape and adds bars. Stretch to fit fills the monitor and distorts. Do not scale draws it 1:1 in the middle."),
                    DesignerUi.Label("When the size changes, the objects"), modeBox, fonts,
                    DesignerUi.Hint("A backup copy of the saved project is made first. The title strip, alarm line and nav bar always keep their height."),
                    apply, status
                }
            }
        };
        return new Handle { Root = root, State = m, Size = size, Resolution = res, CustomW = cw, CustomH = ch, CustomDiag = cd, Fit = fitBox, Mode = modeBox, Fonts = fonts, Info = info, Apply = ApplyAsync };
    }
}
