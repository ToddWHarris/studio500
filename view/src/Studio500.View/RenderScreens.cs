using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>--render-test-screens DIR [--project P]: render every screen and popup of a project with the real ScreenRenderer
/// and fixed seeded values (no PLC; the poller is never started), twice (comms Good, comms Bad). Writes one PNG and one text
/// signature per screen (every TextBlock text, visibility, position). Used to prove a project renders identically
/// before and after a change: run the old and new builds and compare the signature files.</summary>
static class RenderScreens
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        int rc = 0;
        try
        {
            var project = StationProject.Open(projectFolder);
            var rt = new Runtime(project, null);   // never connects: Poller.Start is not called
            var vals = PreviewSeed.Values(project);   // deterministic values for every address the project knows
            var win = new Window { Width = 1280, Height = 616, Title = "Studio 500 View render screens", CanResize = false };
            life.MainWindow = win;
            win.Show();
            foreach (var q in new[] { Quality.Good, Quality.Bad })
                foreach (var s in project.Screens.Values.OrderBy(s => s.Kind).ThenBy(s => s.Id, StringComparer.Ordinal))
                {
                    var canvas = new Canvas { Width = 1280, Height = 616, Background = Hc.Screen };
                    win.Content = canvas;
                    var up = new List<Action>();
                    new ScreenRenderer(rt, null!).Render(s, canvas, up);
                    rt.Poller.SeedForTest(vals, q);
                    foreach (var a in up) a();
                    await Task.Delay(150);
                    Dispatcher.UIThread.RunJobs();
                    win.UpdateLayout();
                    var name = $"{s.Kind}-{s.Id}-{q}".ToLowerInvariant();
                    var bmp = new RenderTargetBitmap(new PixelSize(1280, 616), new Vector(96, 96));
                    bmp.Render(canvas);
                    bmp.Save(Path.Combine(dir, name + ".png"));
                    var sb = new StringBuilder();
                    foreach (var ctl in canvas.GetLogicalDescendants().OfType<Control>())
                    {
                        if (ctl is TextBlock tb) sb.Append("T ").Append(tb.Text).Append(" | ");
                        else sb.Append(ctl.GetType().Name).Append(' ');
                        var b = ctl.Bounds;
                        sb.Append($"v={ctl.IsVisible} o={ctl.Opacity:0.##} {b.X:0},{b.Y:0},{b.Width:0},{b.Height:0}");
                        if (ctl is Border bd && bd.Background is ISolidColorBrush sc) sb.Append(" bg=").Append(sc.Color);
                        if (ctl is TextBlock t2 && t2.Foreground is ISolidColorBrush fc) sb.Append(" fg=").Append(fc.Color);
                        sb.Append('\n');
                    }
                    File.WriteAllText(Path.Combine(dir, name + ".txt"), sb.ToString());
                    Console.WriteLine("wrote " + name);
                }
            rt.Dispose();
        }
        catch (Exception e) { Console.Error.WriteLine("render-test-screens: " + e); rc = 1; }
        Environment.ExitCode = rc;
        life.Shutdown(rc);
    }
}
