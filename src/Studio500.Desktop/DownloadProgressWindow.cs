// Copyright (c) Bartlow Enterprises. All rights reserved.
// Download and upload progress popup (1.6.4). Strings are RSLogix 500 12.00 RSLGX500.dll string-table text
// (RsLogixProgressText; docs/rslogix-download-phase-strings.md). Download popup matched to the owner's RSLogix 500 bench screenshot 2026-11-24 4:35 PM
// (bench/captures/screens/20261124-1635-download-progress.png): title "Downloading Processor Image", close X,
// a Cancel button, a status line ("Writing Data Tables" is the only captured phase string; the others are Logic's,
// see DownloadPhases) and a segmented blue bar. Driven by PlcDownloadSession.Progress (acknowledged request bytes).
// Cancel is shown greyed: no RSLogix capture shows a download cancelled part way, and stopping between Logic's PCCC
// steps after the first file write leaves the processor in Remote Program with a partial, uncommitted image whose
// state on a real ML1100 is UNKNOWN (the emulator drops its staging on 0x12). The close X does nothing until done.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Studio500.Core.Plc;

namespace Studio500.Desktop;

sealed class DownloadProgressWindow : Window
{
    public const string WindowTitle = RsLogixProgressText.DownloadTitle;          // 10173, captured
    public const string UploadTitle = RsLogixProgressText.UploadTitle;            // 10172, not screen-captured
    /// <summary>Upload is read-only (0xA2), so Cancel there stops between file reads and leaves the PLC unchanged.</summary>
    public const string UploadCancelTip = "Stops the upload between file reads. Upload only reads (PCCC 0xA2), so the processor is unchanged; the partial backup folder is deleted.";
    readonly CancellationTokenSource? _cts;
    public const string CancelWhyGreyed = "Cancel is not available: no capture shows RSLogix 500 cancelling part way, and stopping after the first write would leave the processor in Remote Program with a partial image (state UNKNOWN).";
    public const int Segments = 26;
    static readonly IBrush SegBlue = new SolidColorBrush(Color.FromRgb(0x1E, 0x6F, 0xD9));
    readonly Rectangle[] _segs = new Rectangle[Segments];
    readonly TextBlock _phase = new() { Text = "", HorizontalAlignment = HorizontalAlignment.Center };
    bool _done;
    public int LastPercent { get; private set; }
    public string LastPhase { get; private set; } = "";

    public DownloadProgressWindow(string? title = null, CancellationTokenSource? uploadCancel = null)
    {
        _cts = uploadCancel;
        Title = title ?? WindowTitle;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // Download: greyed (CancelWhyGreyed). Upload: live, cancels between reads.
        var cancel = new Button { Content = "Cancel", Width = 80, HorizontalAlignment = HorizontalAlignment.Center, IsEnabled = _cts is not null };
        ToolTip.SetTip(cancel, _cts is null ? CancelWhyGreyed : UploadCancelTip);
        if (_cts is not null) cancel.Click += (_, _) => { _cts.Cancel(); cancel.IsEnabled = false; _phase.Text = "Cancelling..."; };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        for (int i = 0; i < Segments; i++) bar.Children.Add(_segs[i] = new Rectangle { Width = 8, Height = 14, Fill = Brushes.Transparent });
        var frame = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Padding = new Thickness(2), Child = bar, HorizontalAlignment = HorizontalAlignment.Center };
        var col = new StackPanel { Margin = new Thickness(16, 10), Spacing = 10, Width = 300 };
        col.Children.Add(cancel);
        col.Children.Add(_phase);
        col.Children.Add(frame);
        Content = col;
        Closing += (_, e) => { if (!_done) e.Cancel = true; };
    }

    public static int Percent(long done, long total) => total <= 0 ? 100 : (int)Math.Clamp(done * 100 / total, 0, 100);
    public static int Lit(int percent) => (int)Math.Round(percent * Segments / 100.0);

    /// <summary>Thread-safe; call from the session's Progress callback. Never goes backwards.</summary>
    public void Report(long done, long total)
    {
        int p = Percent(done, total);
        Dispatcher.UIThread.Post(() =>
        {
            if (p < LastPercent) return;
            LastPercent = p;
            int lit = Lit(p);
            for (int i = 0; i < Segments; i++) _segs[i].Fill = i < lit ? SegBlue : Brushes.Transparent;
        });
    }

    /// <summary>Thread-safe; call from the session's Phase callback.</summary>
    public void SetPhase(string text) => Dispatcher.UIThread.Post(() => { LastPhase = text; _phase.Text = text; });

    public void Finish() { _done = true; Close(); }
}
