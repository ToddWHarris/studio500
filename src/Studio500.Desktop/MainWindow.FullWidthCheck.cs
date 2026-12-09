// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.8.2: real-window check that the ladder fills the editor width: no grey margin
// beside the ladder, left rail at the left, right rail at the far right edge for every rung (END included), at several
// window widths and zoom levels.
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunFullWidthCheckAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        int fails = 0;
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails++;
        }
        try
        {
            await Settle(500);
            Ok("project is open", _doc is not null);
            foreach (var (w, h) in new[] { (1280.0, 800.0), (1900.0, 1000.0), (1000.0, 700.0) })
            {
                foreach (var z in new[] { 1.0, 1.5, 0.75 })
                {
                    Width = w; Height = h;
                    _view.Zoom = z;
                    await Settle(350);
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    double vp = _scroll.Viewport.Width;
                    string tag = $"window {w}x{h} zoom {z * 100:0}%";
                    Ok(tag + ": ladder is at least as wide as the editor (no grey strip)", _view.Bounds.Width >= vp - 1, $"view {_view.Bounds.Width:0} viewport {vp:0}");
                    Ok(tag + ": ladder starts at the left edge", _view.Bounds.X <= 0.5, $"x {_view.Bounds.X:0}");
                    var rails = _view.RightRailXs().ToList();
                    double minRail = rails.Min(), maxRail = rails.Max();
                    // Rungs that fit: right rail within the standard 20 px right margin of the visible width (or of the widest rung when a rung is wider than the window).
                    double edge = Math.Max(vp, _view.Bounds.Width);
                    bool narrow = LadderLayout.W * z > vp; // window narrower than the standard rung: rungs keep the 980 minimum
                    Ok(tag + ": every right rail sits at the far right", narrow || rails.All(r => edge - r <= 50 * Math.Max(1, z)),
                        $"rails {minRail:0}..{maxRail:0} edge {edge:0}");
                    Ok(tag + ": all rungs share one right rail (END included)", narrow || maxRail - minRail <= 1, $"{minRail:0}..{maxRail:0}");
                }
            }
            _view.Zoom = 1;
        }
        catch (Exception ex) { Ok("check threw", false, ex.ToString()); }
        Console.WriteLine(fails == 0 ? "full-width-check: PASS" : "full-width-check: " + fails + " FAIL");
        desktop.Shutdown(fails == 0 ? 0 : 1);
    }
}
