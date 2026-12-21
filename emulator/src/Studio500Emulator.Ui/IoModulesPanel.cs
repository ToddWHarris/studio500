// Copyright (c) Bartlow Enterprises. All rights reserved.
// Emulator 1.4.0: the configured I/O slots (embedded I/O plus the expansion modules of the loaded program) with their catalogs
// and every I/O point. Built only from EmulatorHost.IoSlots(), which reads the program's I/O configuration; nothing is invented.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500Emulator;

namespace Studio500Emulator.Ui;

sealed class IoModulesPanel : StackPanel
{
    readonly EmulatorHost _host;
    readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 13 };
    readonly TextBlock _source = new() { Opacity = 0.7, FontSize = 11, TextWrapping = TextWrapping.Wrap };
    readonly StackPanel _slots = new() { Spacing = 8 };
    string _signature = "";
    readonly List<Action<IReadOnlyDictionary<string, IoWordView>>> _updaters = new();

    /// <summary>Number of slot blocks currently shown (box check).</summary>
    public int SlotCount { get; private set; }
    /// <summary>Text of every slot header, for the box check.</summary>
    public List<string> SlotHeaders { get; } = new();

    public IoModulesPanel(EmulatorHost host)
    {
        _host = host;
        Spacing = 4;
        Margin = new Thickness(16, 0, 16, 12);
        _title.Text = "I/O modules";
        Children.Add(_title);
        Children.Add(_source);
        Children.Add(_slots);
    }

    static string Sig(IReadOnlyList<IoSlotView> s) => string.Join("|", s.Select(x => $"{x.Slot}:{x.Catalog}:{x.Inputs.Count}:{x.Outputs.Count}"));

    public void Refresh()
    {
        var slots = _host.IoSlots();
        string sig = Sig(slots) + "#" + _host.LayoutSource;
        if (sig != _signature) { _signature = sig; Rebuild(slots); }
        var map = new Dictionary<string, IoWordView>();
        foreach (var s in slots) foreach (var w in s.Inputs.Concat(s.Outputs)) map[w.Address] = w;
        foreach (var u in _updaters) u(map);
    }

    void Rebuild(IReadOnlyList<IoSlotView> slots)
    {
        _slots.Children.Clear(); _updaters.Clear(); SlotHeaders.Clear();
        int exp = slots.Count(s => !s.Embedded);
        _source.Text = (exp == 0 ? "No expansion modules in this program's I/O configuration" : exp + " expansion module" + (exp == 1 ? "" : "s") + " in this program's I/O configuration")
            + (string.IsNullOrEmpty(_host.LayoutSource) ? "" : "  (from " + _host.LayoutSource + ")") + ". Click an input point to toggle it.";
        foreach (var s in slots)
        {
            string head = s.Embedded ? $"Slot 0 (embedded): {s.Catalog}" : $"Slot {s.Slot}: {s.Catalog}";
            SlotHeaders.Add(head);
            var box = new StackPanel { Spacing = 3 };
            box.Children.Add(new TextBlock { Text = head, FontWeight = FontWeight.SemiBold });
            foreach (var group in new[] { s.Inputs, s.Outputs })
            {
                foreach (var w in group.Where(x => x.Kind != "Reserved")) AddWord(box, w);
                var res = group.Where(x => x.Kind == "Reserved").Select(x => x.Address).ToList();
                if (res.Count > 0)
                    box.Children.Add(new TextBlock { Text = (res.Count == 1 ? res[0] : res[0] + " to " + res[^1]) + " reserved (meaning not documented, not simulated)", Opacity = 0.55, FontSize = 11 });
            }
            _slots.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(StudioUi.TiaLine), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6), Child = box
            });
        }
        SlotCount = slots.Count;
    }

    void AddWord(StackPanel box, IoWordView w)
    {
        bool input = w.Dir == "I";
        if (w.Kind == "Reserved")
        {
            box.Children.Add(new TextBlock { Text = w.Address + "  reserved (meaning not documented, not simulated)", Opacity = 0.55, FontSize = 11 });
            return;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new TextBlock { Text = w.Address, Width = 58, VerticalAlignment = VerticalAlignment.Center, FontSize = 11, FontWeight = FontWeight.SemiBold });
        if (w.Kind == "Discrete")
        {
            var leds = new Ellipse[16];
            for (int b = 0; b < 16; b++)
            {
                bool exists = (w.PointMask & (1 << b)) != 0;
                var e = new Ellipse { Width = 12, Height = 12, StrokeThickness = 1, Stroke = new SolidColorBrush(StudioUi.TiaLine), Fill = new SolidColorBrush(StudioUi.TiaNavy), Opacity = exists ? 1 : 0.15 };
                ToolTip.SetTip(e, exists ? $"{w.Address}/{b}" + (input ? "  (click to toggle)" : "") : $"{w.Address}/{b} (no terminal on this module)");
                if (exists && input)
                {
                    int bit = b; e.Cursor = new Cursor(StandardCursorType.Hand);
                    string addr = w.Address; int slot = w.Slot, word = w.WordInSlot;
                    e.PointerPressed += (_, _) =>
                    {
                        var cur = _host.IoSlots().SelectMany(x => x.Inputs).FirstOrDefault(x => x.Address == addr);
                        bool on = cur is null || ((cur.Value >> bit) & 1) == 0;
                        try { _host.SetSimInput(slot, word, bit, on, null); } catch (Exception) { }
                    };
                }
                leds[b] = e; row.Children.Add(e);
                if (b == 7) row.Children.Add(new Border { Width = 6 });
            }
            _updaters.Add(m =>
            {
                if (!m.TryGetValue(w.Address, out var v)) return;
                for (int b = 0; b < 16; b++)
                {
                    bool on = ((v.Value >> b) & 1) != 0, forced = ((v.ForceMask >> b) & 1) != 0;
                    leds[b].Fill = new SolidColorBrush(on ? Color.Parse("#2ECC71") : StudioUi.TiaNavy);
                    leds[b].Stroke = new SolidColorBrush(forced ? Color.Parse("#F5A623") : StudioUi.TiaLine);
                    leds[b].StrokeThickness = forced ? 2 : 1;
                }
            });
        }
        else
        {
            var val = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 48, FontSize = 12, Text = "0" };
            row.Children.Add(val);
            string range = w.RangeKnown() ? $"raw {w.RawMin} to {w.RawMax}" : "raw range not verified (needs the module configuration words)";
            if (input)
            {
                var tb = new TextBox { Width = 80, Height = 24, MinHeight = 24, FontSize = 11, Watermark = "raw", Padding = new Thickness(4, 2) };
                ToolTip.SetTip(tb, w.Address + " analog input, " + range + ". Enter sets it.");
                string addr = w.Address; int slot = w.Slot, word = w.WordInSlot;
                tb.KeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter) return;
                    if (int.TryParse(tb.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int raw))
                        try { _host.SetSimInput(slot, word, null, false, raw); tb.Foreground = null; } catch (Exception) { tb.Foreground = Brushes.IndianRed; }
                };
                row.Children.Add(tb);
            }
            row.Children.Add(new TextBlock { Text = range, Opacity = 0.6, FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
            _updaters.Add(m => { if (m.TryGetValue(w.Address, out var v)) val.Text = (w.Dir == "I" ? v.Value : v.Value).ToString(CultureInfo.InvariantCulture); });
        }
        box.Children.Add(row);
    }
}

static class IoWordViewExt
{
    public static bool RangeKnown(this IoWordView w) => w.Kind != "Analog" || w.RawMin != w.RawMax;
}
