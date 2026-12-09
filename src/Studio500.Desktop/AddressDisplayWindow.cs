// Copyright (c) Bartlow Enterprises. All rights reserved.
// View > Properties > Address Display, using RSLogix 500 help wording (RSLX500/199294, 224320).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class AddressDisplayWindow : Window
{
    public AddressDisplayWindow()
    {
        Title = "Address Display Options";
        Width = 620;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        AddressDisplay.Load();
        var box = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        box.Children.Add(new TextBlock
        {
            Text = "View > Properties, Address Display tab (RSLogix 500). These choices change how the ladder is drawn; they do not rewrite the program.",
            TextWrapping = TextWrapping.Wrap
        });
        var group = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        RadioButton Radio(IndirectDisplayMode mode, string? note = null)
        {
            var r = new RadioButton
            {
                Content = AddressDisplay.ModeLabel(mode),
                IsChecked = AddressDisplay.Mode == mode,
                GroupName = "indirect-display"
            };
            r.IsCheckedChanged += (_, _) =>
            {
                if (r.IsChecked == true) AddressDisplay.Mode = mode;
            };
            group.Children.Add(r);
            if (note is not null)
                group.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 0, 0, 6), Foreground = StudioUi.MutedBrush, FontSize = 12 });
            return r;
        }
        Radio(IndirectDisplayMode.AsWritten, "Show the address as entered, for example B3/[C5:0.ACC] or N7:[N10:0].");
        Radio(IndirectDisplayMode.DisplayValueForIndirectAddress, AddressDisplay.DisplayValueHelp);
        Radio(IndirectDisplayMode.ResolvedAddress, "Show the formed logical address, for example B3/55 when C5:0.ACC is 55.");
        Radio(IndirectDisplayMode.ResolvedValue, "When online (or when a data value is known), show the value at the resolved address.");
        box.Children.Add(new TextBlock { Text = "Indirect address display", FontWeight = FontWeight.SemiBold });
        box.Children.Add(group);
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => { AddressDisplay.Save(); Close(); };
        box.Children.Add(ok);
        Content = box;
        Closed += (_, _) => AddressDisplay.Save();
    }
}
