// Copyright (c) Bartlow Enterprises. All rights reserved.
// "I/O modules" panel: one card per slot (embedded plus the expansion modules of the project I/O config) with a lamp per
// discrete point. Output lamps are live from the emulator (GET /sim/outputs). Input lamps are live where the sim itself
// owns the switch (a pushbutton or switch device); rule driven inputs show their driver and no live value, because the
// emulator does not publish the input image.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Desktop;

public sealed class IoModulesPanel : Border
{
    sealed record LampRef(SimIoLamp Lamp, Ellipse Dot, Border Box);
    readonly List<LampRef> _lamps = new();
    readonly StackPanel _body = new() { Spacing = 8 };
    readonly TextBlock _note = new() { FontSize = 11.5, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap };

    public IoModulesPanel()
    {
        Name = "io-modules";
        MaxWidth = 1000; HorizontalAlignment = HorizontalAlignment.Left;
        Margin = new Thickness(10, 4, 10, 10);
        Padding = new Thickness(12, 10);
        Background = StudioUi.CardBrush; BorderBrush = StudioUi.LineBrush; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(8);
        var sp = new StackPanel { Spacing = 6 };
        sp.Children.Add(new TextBlock { Text = "I/O MODULES", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush });
        sp.Children.Add(_note);
        sp.Children.Add(_body);
        Child = sp;
    }

    public int SlotCount { get; private set; }
    public int LampCount => _lamps.Count;

    public void Rebuild(SimDocument doc, SimIoLayout layout, ISimTable? table)
    {
        _lamps.Clear(); _body.Children.Clear();
        var slots = SimIoView.Build(doc, layout, table);
        SlotCount = slots.Count;
        int expansion = slots.Count(s => s.Slot > 0);
        _note.Text = expansion == 0
            ? "Embedded I/O only: this project has no expansion modules in its I/O config."
            : $"Embedded I/O plus {expansion} expansion module(s) from the project I/O config. Output lamps are live from the emulator. "
              + "Input lamps are live when the emulator lists the input image (Emulator 1.4.0 or newer), otherwise only for switches in the sim. An amber outline marks a forced point.";
        foreach (var s in slots)
        {
            var card = new StackPanel { Spacing = 3 };
            card.Children.Add(new TextBlock { Text = s.Title, FontWeight = FontWeight.SemiBold, Name = "slot-" + s.Slot });
            if (s.Inputs.Count > 0) card.Children.Add(Row("IN", s.Inputs));
            if (s.Outputs.Count > 0) card.Children.Add(Row("OUT", s.Outputs));
            if (s.Inputs.Count == 0 && s.Outputs.Count == 0)
                card.Children.Add(new TextBlock { Text = "No discrete points to show on this module.", FontSize = 11.5, Foreground = StudioUi.MutedBrush });
            if (s.OtherWords > 0)
                card.Children.Add(new TextBlock { Text = $"{s.OtherWords} analog or status word(s) on this module are not drawn as lamps.", FontSize = 11.5, Foreground = StudioUi.MutedBrush });
            _body.Children.Add(new Border { Child = card, Padding = new Thickness(0, 2, 0, 4), BorderBrush = StudioUi.LineBrush, BorderThickness = new Thickness(0, 0, 0, 1) });
        }
    }

    Control Row(string label, IReadOnlyList<SimIoLamp> lamps)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = label, Width = 34, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush, VerticalAlignment = VerticalAlignment.Center });
        bool multi = lamps.Select(x => x.Word).Distinct().Count() > 1;
        int prevWord = -1;
        foreach (var l in lamps)
        {
            if (multi && l.Word != prevWord)
                row.Children.Add(new TextBlock { Text = (l.IsInput ? "I:" : "O:") + (l.Slot) + "." + l.Word, FontSize = 10, Foreground = StudioUi.MutedBrush, Margin = new Thickness(prevWord < 0 ? 0 : 10, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            prevWord = l.Word;
            var dot = new Ellipse { Width = 14, Height = 14, StrokeThickness = 1.5, Stroke = StudioUi.MutedBrush, Fill = Brushes.Transparent };
            var num = new TextBlock { Text = l.Bit.ToString(), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Foreground = StudioUi.MutedBrush };
            var sp = new StackPanel { Spacing = 1 }; sp.Children.Add(dot); sp.Children.Add(num);
            var box = new Border { Child = sp, Margin = new Thickness(1, 0), Padding = new Thickness(2, 1), Width = 24 };
            ToolTip.SetTip(box, l.Address + (l.IsInput ? (l.Driver is null ? "  nothing in the sim drives this input" : "  driven by " + l.Driver) : "  PLC output"));
            row.Children.Add(box);
            _lamps.Add(new LampRef(l, dot, box));
        }
        return row;
    }

    static readonly IBrush OnBrush = new SolidColorBrush(Color.Parse("#2ECC71"));
    static readonly IBrush OutOnBrush = new SolidColorBrush(Color.Parse("#FFB020"));

    public void Update(bool connected, SimHostOutputs? outputs, IReadOnlyDictionary<string, string>? deviceStates, SimHostIo? io = null)
    {
        foreach (var r in _lamps)
        {
            bool forced = false;
            // GET /io (Emulator 1.4.0) has every input and output word; without it (older emulator) outputs come from /sim/outputs and
            // an input is live only when a switch in the sim drives it.
            bool? v = !connected ? null : SimIoView.IoValue(r.Lamp, io, out forced) ?? (r.Lamp.IsInput ? SimIoView.InputValue(r.Lamp, deviceStates) : SimIoView.OutputValue(r.Lamp, outputs));
            if (forced) { r.Box.BorderBrush = OutOnBrush; r.Box.BorderThickness = new Thickness(1); } else r.Box.BorderThickness = new Thickness(0);
            bool drivenInput = r.Lamp.IsInput && (r.Lamp.Driver is not null || io is not null);
            r.Dot.Fill = v == true ? (r.Lamp.IsInput ? OnBrush : OutOnBrush) : v == false ? new SolidColorBrush(Color.Parse("#2A2F3A")) : Brushes.Transparent;
            r.Dot.Stroke = v is null && !drivenInput ? StudioUi.LineBrush : StudioUi.MutedBrush;
            r.Box.Opacity = v is null && !drivenInput ? 0.55 : 1;
        }
    }
}
