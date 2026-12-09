// Copyright (c) Bartlow Enterprises. All rights reserved.
// Controller > Controller Properties (ML1400 job, 11/24/2026): processor type from the .SLC, the catalog number
// (kept in NAME.controller.json, see Studio500.Ladder.ControllerSidecar), embedded I/O and file sizes, all cited.
// Never talks to a controller itself: the PLC identity is the one OnlineMonitor read on Go Online (List Identity).

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class ControllerPropertiesWindow : Window
{
    readonly LadderDocument _doc;
    readonly ComboBox _catalog = new() { MinWidth = 260 };
    readonly TextBlock _detail = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    readonly string? _family;

    readonly Studio500.Core.Plc.PlcIdentityInfo? _id;
    readonly bool _online;
    readonly Border _mismatch = new() { Background = new SolidColorBrush(Color.Parse("#FFF4C2")), BorderBrush = new SolidColorBrush(Color.Parse("#E0B400")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Margin = new Thickness(0, 10, 0, 0), IsVisible = false };
    readonly TextBlock _mismatchText = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black };
    readonly Button _usePlc = new() { Content = "Use PLC identity", Margin = new Thickness(0, 6, 0, 0) };

    /// <param name="identity">The identity read on Go Online (OnlineMonitor.Identity, or the last one read when offline). Null: never online.</param>
    /// <param name="online">Online: the catalog is read-only and comes from the PLC. Offline: the dropdown works (Bul.1766 only).</param>
    public ControllerPropertiesWindow(LadderDocument doc, Studio500.Core.Plc.PlcIdentityInfo? identity = null, bool online = false)
    {
        _doc = doc;
        _id = identity;
        _online = online;
        var p = doc.Program;
        _family = InstructionSets.ProcessorOf(p);
        Title = "Controller Properties";
        Width = 760; Height = 640; MinWidth = 560; MinHeight = 420;
        CanResize = true; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = StudioUi.RegionBrush; Foreground = StudioUi.TextBrush; FontFamily = StudioUi.Sans;

        var body = new StackPanel { Margin = new Thickness(14, 12) };
        body.Children.Add(Line($"Program: {p.Name ?? "(no name)"}"));
        body.Children.Add(Line($"Source: {p.SourceKind}  {p.Source}"));
        body.Children.Add(Line($"Processor type (.SLC): {p.Processor ?? "not in the source"}"));
        body.Children.Add(Line($"Processor: {_family ?? "unknown"} ({InstructionSets.ProcessorSource(p)})"));

        var (plcCat, plcSeries, plcFrn) = Studio500.Core.Plc.PlcIdentityProbe.ParseProductName(_id?.ProductName);
        bool fixedCat = ControllerIdentityCheck.IsFixedCatalog(p);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(new TextBlock { Text = "Catalog number:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        if (_online)
        {
            // Online: read-only, from the PLC's List Identity product name. The dropdown is offline only.
            row.Children.Add(new TextBlock
            {
                Text = plcCat ?? (_id?.ProductName is { } pn ? pn + " (no catalog number in the product name)" : "identity not read from the PLC"),
                FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            });
            ToolTip.SetTip(row, "Online: read from the PLC (EtherNet/IP List Identity). Go offline to change the project's catalog.");
        }
        else if (fixedCat)
        {
            // Bul.1763 (MicroLogix 1100): no catalog choice; the four 1763-L16 catalogs share the embedded file sizes.
            row.Children.Add(new TextBlock
            {
                Text = p.ControllerCatalog ?? "MicroLogix 1100 (Bul.1763), fixed",
                FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else
        {
            foreach (var c in Catalogs(_family)) _catalog.Items.Add(c.Catalog);
            if (p.ControllerCatalog is { } cc && _catalog.Items.Contains(cc)) _catalog.SelectedItem = cc;
            _catalog.PlaceholderText = "Choose the catalog";
            _catalog.SelectionChanged += (_, _) => Fill();
            ToolTip.SetTip(_catalog, "The .SLC processor type does not name the catalog. The choice is saved beside the .SLC as NAME.controller.json.");
            row.Children.Add(_catalog);
        }
        body.Children.Add(row);
        if (_id is not null)
            body.Children.Add(Line($"PLC identity ({(_online ? "online" : "last read " + _id.ReadUtc.ToLocalTime().ToString("h:mm tt"))}): {_id.ProductName ?? "not read"}; "
                + $"vendor {(_id.Vendor?.ToString() ?? "-")}, product code {(_id.ProductCode?.ToString() ?? "-")}, rev {_id.Revision ?? "-"}, serial {_id.SerialText}; {_id.TargetLabel}"
                + (plcSeries is null ? "" : $"; series {plcSeries}, FRN {plcFrn}") + "."));
        if (!fixedCat)
            body.Children.Add(new TextBlock
            {
                Text = "The .SLC processor type line does not name the catalog number (for example 1766-L32BWA and 1766-L32BWAA export the same \"Bul.1766 MicroLogix 1400\" line; the series comes from the file or the PLC). "
                     + "Logic keeps the catalog in NAME.controller.json next to the .SLC; RSLogix 500 ignores that file. Machine Sim uses it for the embedded I/O.",
                TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush, FontSize = 11, Margin = new Thickness(0, 4, 0, 0),
            });

        var mm = ControllerIdentityCheck.Mismatches(p, _id?.ProductName, plcCat, plcSeries);
        if (mm.Count > 0)
        {
            var mp = new StackPanel();
            _mismatchText.Text = "The project and the PLC identity differ:\n" + string.Join("\n", mm);
            mp.Children.Add(_mismatchText);
            string? why = ControllerIdentityCheck.CanUsePlcCatalog(p, plcCat);
            _usePlc.IsEnabled = !_online && why is null;
            ToolTip.SetTip(_usePlc, _online ? "Go offline first: \"Use PLC identity\" changes the project (offline save only)."
                : why ?? $"Set the project catalog to {plcCat} (saved in NAME.controller.json on Save). The .SLC processor line is not changed.");
            _usePlc.Click += (_, _) =>
            {
                if (_online || plcCat is null || ControllerIdentityCheck.CanUsePlcCatalog(_doc.Program, plcCat) is not null) return;
                _doc.Edit($"Controller catalog {plcCat} (from PLC identity)", q => q.ControllerCatalog = plcCat);
                _usePlc.IsEnabled = false;
                _mismatchText.Text += "\n\nCatalog set to " + plcCat + ". Save to write NAME.controller.json.";
            };
            mp.Children.Add(_usePlc);
            _mismatch.Child = mp;
            _mismatch.IsVisible = true;
        }
        body.Children.Add(_mismatch);
        body.Children.Add(_detail);

        var ok = new Button { Content = "OK", MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => { if (!_online) Apply(); Close(); };
        var cancel = new Button { Content = "Cancel", MinWidth = 88 };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 8) };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        // the owner window X with changed fields asks Save / Don't Save / Cancel (Save = OK).
        UnsavedGuard.ForForm(this, ok, "Controller Properties");
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = body });
        Content = root;
        Fill();
    }

    static IReadOnlyList<ControllerCatalogEntry> Catalogs(string? family)
        => family is null ? ControllerCatalog.All : ControllerCatalog.ForFamily(family);

    static TextBlock Line(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1) };

    public string? SelectedCatalog => _catalog.SelectedItem as string;

    /// <summary>The detail text for a catalog (also used by Verify through DetailText).</summary>
    public static string DetailText(LadderProgram p, string? catalog)
    {
        var sb = new System.Text.StringBuilder();
        IoConfiguration? cfg = null;
        try { cfg = IoConfiguration.FromProgram(p); } catch (InvalidDataException) { }
        if (cfg is not null)
        {
            var s0 = cfg.Slot0;
            sb.AppendLine($"Embedded I/O file sizes in this program (SLOT 0 line): I:0 {s0.InWords} words (SCAN_IN), O:0 {s0.OutWords} words (SCAN_OUT).");
            sb.AppendLine($"Expansion: {cfg.ExpansionCount} of {cfg.MaxModules} slots used (I/O Configuration).");
        }
        var e = ControllerCatalog.Find(catalog);
        if (e is null && ControllerIdentityCheck.IsFixedCatalog(p))
        {
            sb.AppendLine("MicroLogix 1100 (Bul.1763): the catalog is fixed for Logic. All four 1763-L16 catalogs have I:0 6 and O:0 4 words; Machine Sim sizes slot 0 from the 1100 layout.");
            sb.AppendLine("Source: 1763-UM001G lines 420, 457-472, 500; SLOTS.SLC line 5 and the BENCH_R0 upload.");
            return sb.ToString();
        }
        if (e is null)
        {
            sb.AppendLine("Choose the catalog number to see its embedded I/O. Until then Machine Sim cannot size slot 0 for this project.");
            return sb.ToString();
        }
        sb.AppendLine();
        sb.AppendLine($"{e.Catalog}: input power {e.Power}; {e.DiscreteIo}.");
        sb.AppendLine($"Embedded I/O: {e.Summary}{(e.AnalogRange is null ? "" : $", analog raw {e.AnalogRange}")}.");
        sb.AppendLine($"Embedded I/O file sizes: I:0 {e.EmbeddedInWords} words, O:0 {e.EmbeddedOutWords} words ({e.SizesProvenance}). Expansion modules: up to {e.MaxExpansion}.");
        if (cfg is not null && (cfg.Slot0.InWords != e.EmbeddedInWords || cfg.Slot0.OutWords != e.EmbeddedOutWords))
            sb.AppendLine($"Note: this program's SLOT 0 line ({cfg.Slot0.InWords}/{cfg.Slot0.OutWords}) differs from the export sizes above; Logic keeps the program's line unchanged.");
        sb.AppendLine("Embedded addresses:");
        foreach (var l in e.EmbeddedAddressLines()) sb.AppendLine("  " + l);
        sb.AppendLine("Source: " + e.Source);
        if (e.AnalogConflictNote is { } an) sb.AppendLine(an);
        if (e.Family == "ML1400")
        {
            sb.AppendLine();
            sb.AppendLine("1100 to 1400 file differences in the manuals (listed only; this build adds none of them):");
            foreach (var d in ControllerCatalog.FileDifferences) sb.AppendLine("  " + d);
        }
        return sb.ToString();
    }

    void Fill() => _detail.Text = DetailText(_doc.Program, _online ? Studio500.Core.Plc.PlcIdentityProbe.ParseProductName(_id?.ProductName).Catalog ?? _doc.Program.ControllerCatalog : SelectedCatalog ?? _doc.Program.ControllerCatalog);

    void Apply()
    {
        if (ControllerIdentityCheck.IsFixedCatalog(_doc.Program)) return;
        var sel = SelectedCatalog;
        if (sel == _doc.Program.ControllerCatalog) return;
        if (ControllerCatalog.CheckFits(_doc.Program, sel) is { } why) { _detail.Text = why; return; }
        _doc.Edit(sel is null ? "Controller catalog cleared" : $"Controller catalog {sel}", q => q.ControllerCatalog = sel);
    }
}
