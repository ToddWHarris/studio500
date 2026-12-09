// Copyright (c) Bartlow Enterprises. All rights reserved.
// Search > Goto (Ctrl+G). RSLogix 500: one entry field; "an appropriate Go to What button is selected automatically as you
// type in the field. Make sure the correct item is selected."; then Go To (help 199716). The three Go to What choices here
// (Rung, Address in ladder, Data table element) and the live "Will go to" line are our design, unverified against the real dialog.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Ladder;

namespace Studio500.Desktop;

/// <summary>What Goto remembers between openings: the last text and which use of an address it went to.</summary>
public sealed class GotoState { public string LastKey = ""; public int Occurrence; public string Text = ""; }

public sealed class GotoWindow : Window
{
    public const string WindowTitle = "Goto";
    readonly LadderProgram _program;
    readonly int _currentFile;
    readonly Func<GotoTarget, int, bool> _go;
    public TextBox Entry { get; } = new() { Name = "GotoText", MinWidth = 280, Watermark = "2:15   B3:0/1   N7:3   N7   or a symbol" };
    public RadioButton RungButton { get; } = new() { Name = "GotoRung", Content = "Program file and rung  (2:15)", GroupName = "gotowhat" };
    public RadioButton AddressButton { get; } = new() { Name = "GotoAddress", Content = "Address in ladder  (first use; Go To again for the next)", GroupName = "gotowhat" };
    public RadioButton DataButton { get; } = new() { Name = "GotoData", Content = "Data table element  (opens the data file)", GroupName = "gotowhat" };
    public TextBlock Preview { get; } = new() { Name = "GotoPreview", TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
    public Button GoButton { get; } = new() { Name = "GotoGo", Content = "Go To", MinWidth = 90, IsDefault = true };
    bool _userPicked, _setting;
    int _occurrence;
    readonly GotoState _state;

    public GotoWindow(LadderProgram program, int currentFile, GotoState state, Func<GotoTarget, int, bool> go)
    {
        _program = program; _currentFile = currentFile; _go = go; _state = state;
        string? initialText = state.Text; _occurrence = 0;
        Title = WindowTitle; Width = 460; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var close = new Button { Name = "GotoClose", Content = "Close", MinWidth = 90, IsCancel = true };
        close.Click += (_, _) => Close();
        GoButton.Click += (_, _) => DoGo();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(GoButton); buttons.Children.Add(close);
        var what = new StackPanel { Spacing = 2, Margin = new Thickness(0, 4, 0, 0) };
        what.Children.Add(new TextBlock { Text = "Go to what", FontWeight = FontWeight.SemiBold });
        what.Children.Add(RungButton); what.Children.Add(AddressButton); what.Children.Add(DataButton);
        var stack = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        stack.Children.Add(new TextBlock { Text = "Enter a program file and rung, an address, a data file or a symbol:", TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(Entry);
        stack.Children.Add(what);
        stack.Children.Add(Preview);
        stack.Children.Add(buttons);
        Content = stack;
        RungButton.IsCheckedChanged += (_, _) => Picked();
        AddressButton.IsCheckedChanged += (_, _) => Picked();
        DataButton.IsCheckedChanged += (_, _) => Picked();
        Entry.TextChanged += (_, _) => Refresh();   // the key holds mode + text, so changed text starts again at use 1 by itself
        Entry.KeyDown += (_, e) => { if (e.Key == Key.Enter) { DoGo(); e.Handled = true; } };
        Opened += (_, _) => { Entry.Focus(); Entry.SelectAll(); };
        Entry.Text = initialText ?? "";
        Refresh();
    }

    string TextKey() => Mode + "|" + (Entry.Text ?? "").Trim().ToUpperInvariant();
    /// <summary>The use of an address Go To would go to now: the next one when the same text was just used.</summary>
    int NextOccurrence() => TextKey() == _state.LastKey ? _state.Occurrence + 1 : 0;

    void Picked() { if (!_setting) { _userPicked = true; Refresh(); } }

    public GotoMode Mode => RungButton.IsChecked == true ? GotoMode.Rung : AddressButton.IsChecked == true ? GotoMode.Address : GotoMode.DataFile;

    /// <summary>Tick the Go to What button the text looks like, unless the person chose one by hand.</summary>
    void Refresh()
    {
        if (!_userPicked)
        {
            _setting = true;
            var g = GotoResolver.Guess(_program, Entry.Text ?? "");
            RungButton.IsChecked = g == GotoMode.Rung; AddressButton.IsChecked = g == GotoMode.Address; DataButton.IsChecked = g == GotoMode.DataFile;
            _setting = false;
        }
        var t = GotoResolver.Resolve(_program, Entry.Text ?? "", Mode, _currentFile, NextOccurrence());
        Preview.Text = (t.Ok ? "Will go to: " : "") + t.Message;
        Preview.Foreground = t.Ok ? StudioUi.TextBrush : StudioUi.DangerBrush;
        GoButton.IsEnabled = t.Ok;
    }

    /// <summary>The Go To button (also Enter). Returns true when it went somewhere.</summary>
    public bool DoGo()
    {
        string key = TextKey();
        _occurrence = NextOccurrence();
        _state.LastKey = key; _state.Occurrence = _occurrence; _state.Text = Entry.Text ?? "";
        var t = GotoResolver.Resolve(_program, Entry.Text ?? "", Mode, _currentFile, _occurrence);
        if (!t.Ok) { Preview.Text = t.Message; Preview.Foreground = StudioUi.DangerBrush; return false; }
        bool ok = _go(t, _occurrence);
        if (ok) Close();
        return ok;
    }
}
