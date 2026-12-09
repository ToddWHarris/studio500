using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;

namespace Studio500.View.Editor;

/// <summary>0.4.3: --design --project X.s5v --capture-project DIR. Captures the Designer canvas of the opened project, then
/// runs Test Run against the project's own endpoint (read-only polling) and captures every nav screen, the Engineer screen,
/// the About and Help popups and the PIN keypad. Names are descriptive; nothing is written to the project.</summary>
static class CaptureProject
{
    public static async Task Run(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(2000);
        Dispatcher.UIThread.RunJobs();
        async Task Shot(Control c, string name)
        {
            await Task.Delay(1000);
            Dispatcher.UIThread.RunJobs();
            c.UpdateLayout();
            int bw = Math.Max(16, (int)Math.Ceiling(c.Bounds.Width)), bh = Math.Max(16, (int)Math.Ceiling(c.Bounds.Height));
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(c);
            var path = Path.Combine(dir, name + ".png");
            bmp.Save(path);
            Console.WriteLine("wrote " + path);
        }
        if (w.Project is null) { Console.Error.WriteLine("capture-project: no project opened (use --project)"); life.Shutdown(); return; }
        // 0.4.4: Designer canvas of Overview, Timers and Security, each with one widget selected.
        foreach (var (sid, pick) in new[] { ("main", "n7"), ("timers", "t0acc"), ("security", "login") })
        {
            var es = w.Project.Screens.FirstOrDefault(x => x.Def.Id == sid);
            if (es is null) continue;
            w.Canvas.Bind(es.Def);
            await Task.Delay(500);
            w.Canvas.Select(pick);
            await Shot(w, "designer-canvas-" + (sid == "main" ? "overview" : sid) + "-selected-" + pick);
        }

        await TestRunHost.Start(w, w.Project, null);
        await Task.Delay(2500);
        var mw = TestRunHost.Open;
        if (mw is null) { Console.Error.WriteLine("capture-project: Test Run did not open"); life.Shutdown(); return; }
        var rt = mw.Runtime;
        async Task Run(string name) => await Shot(mw, "testrun-" + name);
        foreach (var id in rt.Project.Station.NavBar)
        {
            mw.Navigate(id);
            await Run(id);
        }
        rt.LoginAs("admin", 3);
        mw.Navigate("engineer"); await Run("engineer");
        rt.Logout();
        mw.Navigate("main");
        if (rt.Project.Screens.TryGetValue("about", out var about)) { mw.ShowProjectPopup(about); await Run("about-popup"); mw.ClosePopup(); }
        Popups.Help(rt, mw, "main"); await Run("help-popup"); mw.ClosePopup();
        Popups.Pin(rt, mw, null); await Run("pin-keypad"); mw.ClosePopup();
        TestRunHost.Stop();
        life.Shutdown();
    }
}
