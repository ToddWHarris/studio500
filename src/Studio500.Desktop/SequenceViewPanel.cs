// Copyright (c) Bartlow Enterprises. All rights reserved.
// Machine Sim / Logic sequence view: active step and the first false instruction on the
// advance rung. Stepping controls are Studio 500 extras and stay visible but greyed unless
// online to the emulator (serial EMU1 or EMU product name). The read-only list still
// updates from a real PLC live table.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed class SequenceViewPanel : UserControl
{
    readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 14 };
    readonly TextBlock _draft = new() { Foreground = StudioUi.AmberTextBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _active = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    readonly TextBlock _block = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly StackPanel _steps = new() { Spacing = 4 };
    readonly Button _rungStep;
    readonly Button _runTo;
    readonly TextBlock _stepNote = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = StudioUi.MutedBrush };

    SequenceDefinition? _def;
    LadderProgram? _program;
    LiveTable? _live;
    Func<string, string?>? _describe;
    Func<Task>? _onRungStep;
    Func<Task>? _onRunTo;

    public SequenceViewPanel()
    {
        _rungStep = MkBtn(StepThroughAccess.ExtraRungStep);
        _runTo = MkBtn(StepThroughAccess.ExtraRunToBreakpoint);
        _rungStep.Click += async (_, _) => { if (_onRungStep is not null) await _onRungStep(); };
        _runTo.Click += async (_, _) => { if (_onRunTo is not null) await _onRunTo(); };

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 6) };
        tools.Children.Add(_rungStep);
        tools.Children.Add(_runTo);

        var body = new StackPanel { Spacing = 6, Margin = new Thickness(10) };
        body.Children.Add(_title);
        body.Children.Add(_draft);
        body.Children.Add(_active);
        body.Children.Add(_block);
        body.Children.Add(tools);
        body.Children.Add(_stepNote);
        body.Children.Add(new TextBlock { Text = "Steps", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        body.Children.Add(_steps);

        Content = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };

        SetConnection(false, null);
        Bind(null, null, null, null, null, null);
    }

    static Button MkBtn(string text) => new()
    {
        Content = text,
        Padding = new Thickness(10, 4),
        FontSize = 12,
    };

    public void SetActions(Func<Task>? rungStep, Func<Task>? runTo)
    {
        _onRungStep = rungStep;
        _onRunTo = runTo;
    }

    /// <summary>Grey the stepping buttons unless online to the emulator. The list itself still refreshes.</summary>
    public void SetConnection(bool online, PlcIdentityInfo? id)
    {
        bool on = StepThroughAccess.ExtrasEnabled(online, id);
        string? tip = StepThroughAccess.ExtrasDisabledTooltip(online, id);
        foreach (var b in new[] { _rungStep, _runTo })
        {
            b.IsEnabled = on;
            ToolTip.SetTip(b, tip ?? (StepThroughAccess.ExtraLabel + ": " + (b.Content as string ?? "")));
            ToolTip.SetShowOnDisabled(b, true);
        }
        _stepNote.Text = on
            ? StepThroughAccess.ExtraLabel + ". Stepping waits on the emulator test-mode API."
            : StepThroughAccess.ExtraTooltip + ". The list still follows live data, including a real PLC.";
    }

    public void Bind(
        SequenceDefinition? def,
        LadderProgram? program,
        LiveTable? live,
        Func<string, string?>? describe,
        Func<Task>? rungStep = null,
        Func<Task>? runTo = null)
    {
        _def = def; _program = program; _live = live; _describe = describe;
        if (rungStep is not null || runTo is not null) SetActions(rungStep, runTo);
        Refresh();
    }

    public SequenceSnapshot? LastSnapshot { get; private set; }

    public void Refresh()
    {
        if (_def is null)
        {
            _title.Text = "Sequence";
            _draft.Text = "No sequence definition file (*.seq.json) is loaded.";
            _active.Text = "";
            _block.Text = "";
            _steps.Children.Clear();
            LastSnapshot = null;
            return;
        }
        _title.Text = string.IsNullOrWhiteSpace(_def.Title) ? _def.Station : _def.Title;
        _draft.Text = (_def.Draft ? "DRAFT. " : "") + (_def.Notes ?? "");
        var snap = SequenceBlocking.Evaluate(_def, _program, _live, _describe);
        LastSnapshot = snap;
        if (snap.Primary is { } p)
        {
            _active.Text = "Active step: " + p.Sequence.Name + " / " + p.Step.Name
                + FlagSuffix(p.Step.Flag ?? p.Sequence.Flag);
            _block.Text = p.Blocking is { } b
                ? "Blocking: " + b.Text + "  (" + b.File + ":" + b.Rung.ToString("0000") + ")"
                : (snap.LiveNote ?? "No blocking condition (the advance rung would be true, or has no unread/false input).");
        }
        else
        {
            _active.Text = snap.LiveNote ?? "No active step (no live bits match an activeWhen list).";
            _block.Text = "";
        }
        _steps.Children.Clear();
        string? lastSeq = null;
        foreach (var s in snap.Steps)
        {
            if (lastSeq != s.Sequence.Id)
            {
                lastSeq = s.Sequence.Id;
                _steps.Children.Add(new TextBlock
                {
                    Text = s.Sequence.Name + FlagSuffix(s.Sequence.Flag),
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(0, 6, 0, 0),
                });
            }
            bool isPri = snap.Primary is { } q && ReferenceEquals(q.Step, s.Step);
            var line = new TextBlock
            {
                Text = (isPri ? "> " : "  ") + s.Step.Name + FlagSuffix(s.Step.Flag)
                    + (s.Active == true ? "  (active)" : s.Active == false ? "" : "  (live unknown)")
                    + (s.Blocking is { } b && isPri ? "\n    " + b.Text : ""),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                FontWeight = isPri ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = isPri ? StudioUi.TextBrush : StudioUi.MutedBrush,
            };
            _steps.Children.Add(line);
        }
    }

    static string FlagSuffix(string? flag) => string.IsNullOrWhiteSpace(flag) ? "" : " [" + flag + "]";
}


public sealed class SequenceViewWindow : Window
{
    public SequenceViewPanel Panel { get; } = new();

    public SequenceViewWindow()
    {
        Title = "Studio 500 - Sequence";
        Width = 520;
        Height = 680;
        MinWidth = 360;
        MinHeight = 320;
        Background = StudioUi.RegionBrush;
        Foreground = StudioUi.TextBrush;
        FontFamily = StudioUi.Sans;
        Content = Panel;
    }
}
