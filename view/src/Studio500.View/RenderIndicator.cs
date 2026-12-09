using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-indicator DIR (0.3.12.1). The Studio 500 Logic 2x2 running-status indicator: the control's
/// exact colors, opacity, geometry (28x28 and 20x20 compact) and 250 ms steps, the timer only in Running and stopped on
/// detach; the run-time title strip slot (between ? and the comms pill, content still at y 104); the Designer toolbar
/// indicator following a real Test Run window open and close (poller never started, no socket). PNGs and
/// render-indicator.log.</summary>
static class RenderIndicator
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 150) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        static string Hex(Avalonia.Media.Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        static string MHex(Rgba c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        Directory.CreateDirectory(dir);
        life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            // 1. The control on its own.
            foreach (var compact in new[] { false, true })
            {
                var ind = new RunningStatusIndicator(compact);
                var host = new Window { Width = 120, Height = 80, Content = new StackPanel { Margin = new Thickness(20), Children = { ind } } };
                host.Show();
                await Settle(300);
                var g = RunIndicatorModel.Geometry(compact);
                var cells = ind.Children.OfType<Border>().ToArray();
                Check(ind.Bounds.Width == g.Size && ind.Bounds.Height == g.Size, $"compact={compact}: {ind.Bounds.Width}x{ind.Bounds.Height} (want {g.Size}x{g.Size})");
                double cell = (g.Size / 2) - 2 * g.CellMargin;
                Check(cells.Length == 4 && cells.All(c => c.Margin == new Thickness(g.CellMargin) && c.CornerRadius == new CornerRadius(g.CornerRadius)
                    && Math.Abs(c.Bounds.Width - cell) <= 1 && c.Bounds.Width == c.Bounds.Height && c.Bounds.Width == cells[0].Bounds.Width), $"compact={compact}: 4 equal rounded cells, nominal {cell}x{cell} (Avalonia layout rounding to whole pixels, same as Logic), margin {g.CellMargin}, radius {g.CornerRadius} (" + string.Join(" ", cells.Select(c => $"{c.Bounds.X},{c.Bounds.Y} {c.Bounds.Width}x{c.Bounds.Height}")) + ")");
                Check(Grid.GetRow(cells[0]) == 0 && Grid.GetColumn(cells[0]) == 0 && Grid.GetRow(cells[1]) == 0 && Grid.GetColumn(cells[1]) == 1
                    && Grid.GetRow(cells[2]) == 1 && Grid.GetColumn(cells[2]) == 0 && Grid.GetRow(cells[3]) == 1 && Grid.GetColumn(cells[3]) == 1, $"compact={compact}: cells 0 TL, 1 TR, 2 BL, 3 BR");
                Check(ind.State == RunIndicatorState.Stopped && !ind.Animating, $"compact={compact}: starts Stopped with no timer");
                bool Matches(RunIndicatorState s) => Enumerable.Range(0, 4).All(i => Hex(ind.CellColor(i)) == MHex(RunIndicatorModel.CellColor(s, i, ind.ActiveIndex)) && ind.CellOpacity(i) == RunIndicatorModel.Opacity(s));
                Check(Matches(RunIndicatorState.Stopped) && Hex(ind.CellColor(1)) == "#B21F8A4C" && Hex(ind.CellColor(2)) == "#8C1F8A4C" && ind.CellOpacity(0) == 0.55, $"compact={compact}: Stopped colors and 0.55 opacity");
                ind.SetState(RunIndicatorState.Running, "run");
                Check(ind.Animating && ind.ActiveIndex == 0 && Matches(RunIndicatorState.Running) && Hex(ind.CellColor(0)) == "#FF2ECC71" && Hex(ind.CellColor(3)) == "#6E1F8A4C", $"compact={compact}: Running starts the timer, cell 0 bright");
                await Task.Delay(RunIndicatorModel.StepMs * 3 + 120); Dispatcher.UIThread.RunJobs();
                Check(ind.ActiveIndex != 0, $"compact={compact}: the 250 ms timer stepped (active {ind.ActiveIndex})");
                ind.SetState(RunIndicatorState.Fault, "fault");
                Check(!ind.Animating && Matches(RunIndicatorState.Fault) && Enumerable.Range(0, 4).All(i => Hex(ind.CellColor(i)) == "#FF8A94A1"), $"compact={compact}: Fault stops the timer, all gray");
                ind.SetState(RunIndicatorState.Running);
                var st = ind.ActiveIndex;
                Check(st == 0, "Running again restarts at cell 0");
                ((StackPanel)host.Content!).Children.Remove(ind);
                await Settle();
                Check(!ind.Animating, $"compact={compact}: detach from the visual tree stops the timer");
                host.Close();
            }

            // 2. Run-time title strip.
            // 0.3.12.3: harness modes never start the real run-state file; a temp one follows the windows here.
            Check(Program.Harness && RunStateHost.File is null, "run-state: render test starts no file under ~/.local/state");
            var rsDir = Path.Combine(Path.GetTempPath(), "studio500-view-rs-" + Guid.NewGuid().ToString("N")[..8]);
            var rs = new RunStateFile(rsDir, running: false, mode: RunStateModes.Stopped, heartbeat: false);
            RunStateHost.Attach(rs);
            string RsMode() { try { using var d = System.Text.Json.JsonDocument.Parse(File.ReadAllText(rs.FilePath)); return d.RootElement.GetProperty("running").GetBoolean() + "/" + d.RootElement.GetProperty("mode").GetString(); } catch { return "?"; } }
            var project = StationProject.Open(projectFolder);
            var rt = new Runtime(project, null);
            rt.Poller.SeedForTest(new Dictionary<string, object>(), Quality.Good);
            var w = new MainWindow(rt, testRun: false, startPoller: false);
            life.MainWindow = w;
            w.Show();
            await Settle(600);
            var L = TitleStripLayout.Compute(false);
            var ri = w.RunIndicator;
            var p = ri.TranslatePoint(new Point(0, 0), (Visual)w.Content!);
            Check(p is { } pt && pt.X == L.Run.X && pt.Y == L.Run.Y && ri.Bounds.Width == 28 && ri.Bounds.Height == 28, $"run time: 28x28 at {p} in the title strip (slot {L.Run.X},{L.Run.Y})");
            Check(L.Run.Bottom <= TitleStripLayout.Height && MainWindow.ContentTop == 104, "run time: inside the 64 px title strip, HMI content still at y 104");
            Check(L.Help.Right + TitleStripLayout.Gap <= L.Run.X && L.Run.Right + TitleStripLayout.Gap <= L.Pill.X, "run time: between the ? and the comms pill with 8 px gaps");
            Check(!rt.Poller.IsPolling && ri.State == RunIndicatorState.Stopped && !ri.Animating, "run time: poller not started = Stopped, no timer");
            Check((ToolTip.GetTip(ri) as string)?.StartsWith("Stopped") == true, "run time tooltip: " + ToolTip.GetTip(ri));
            Check(RsMode() == "False/stopped", "run-state: Runtime not polling = running false, mode stopped (" + RsMode() + ")");
            var bmp = new RenderTargetBitmap(new PixelSize(MainWindow.W, MainWindow.H), new Vector(96, 96));
            bmp.Render((Control)w.Content!);
            bmp.Save(Path.Combine(dir, "01-runtime-stopped.png"));

            // 3. Designer toolbar, following a real Test Run window (poller never started).
            var dw = new Editor.DesignerWindow(null);
            dw.Show();
            await Settle(500);
            var di = dw.RunIndicator;
            Check(RsMode() == "False/edit", "run-state: Designer open, no Test Run = running false, mode edit (" + RsMode() + ")");
            var a0 = di.ActiveIndex;
            await Settle(900);
            Check(!di.Animating && di.ActiveIndex == a0 && di.State == RunIndicatorState.Stopped, "Designer idle / edit: indicator static, never animates");
            Check(TopLevel.GetTopLevel(di) == dw && di.Bounds.Width == 28 && di.State == RunIndicatorState.Stopped && !di.Animating, "Designer: 28x28 in the toolbar, Stopped, no timer");
            Check((ToolTip.GetTip(di) as string)?.StartsWith("Stopped") == true, "Designer tooltip: " + ToolTip.GetTip(di));
            var ep = EditableProject.Load(projectFolder);
            await Editor.TestRunHost.Start(dw, ep, null, startPoller: false);
            await Settle(500);
            Check(Editor.TestRunHost.IsRunning && di.State == RunIndicatorState.Running && di.Animating && ToolTip.GetTip(di) as string == RunIndicatorModel.DesignerTip(RunIndicatorState.Running), "Designer: Test Run open = Running, animating");
            Check(RsMode() == "True/test_run", "run-state: Test Run running = running true, mode test_run (" + RsMode() + ")");
            var tw = Editor.TestRunHost.Open!;
            Check(tw.RunIndicator.State == RunIndicatorState.Stopped, "the Test Run window's own indicator: its poller is not started = Stopped");
            Editor.TestRunHost.Stop();
            await Settle(400);
            Check(!Editor.TestRunHost.IsRunning && di.State == RunIndicatorState.Stopped && !di.Animating, "Designer: Stop Test Run = Stopped, timer stopped");
            Check(RsMode() == "False/edit", "run-state: Stop Test Run = back to edit (" + RsMode() + ")");
            await Editor.TestRunHost.Start(dw, ep, null, startPoller: false);
            await Settle(500);
            Check(di.State == RunIndicatorState.Running, "Designer: second Test Run = Running");
            Editor.TestRunHost.Open!.Close();
            await Settle(400);
            Check(di.State == RunIndicatorState.Stopped && !di.Animating, "Designer: closing the Test Run window = Stopped");
            Check(RsMode() == "False/edit", "run-state: closing the Test Run window = edit (" + RsMode() + ")");
            var b2 = new RenderTargetBitmap(new PixelSize((int)dw.Bounds.Width, (int)dw.Bounds.Height), new Vector(96, 96));
            b2.Render(dw);
            b2.Save(Path.Combine(dir, "02-designer-stopped.png"));
            dw.Close();
            rt.Dispose(); w.Close();
            RunStateHost.Stop();
            Check(!File.Exists(rs.FilePath) && RunStateHost.File is null, "run-state: Stop (clean exit) deletes view-<pid>.json");
            try { Directory.Delete(rsDir, true); } catch { /* ignore */ }
        }
        catch (Exception e) { Check(false, "render-test-indicator threw: " + e); }
        finally
        {
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-indicator.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
