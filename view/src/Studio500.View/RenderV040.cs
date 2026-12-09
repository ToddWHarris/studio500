using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.LogicalTree;
using Studio500.View.Comms;
using Studio500.View.Editor;

namespace Studio500.View;

/// <summary>--render-test-v040 DIR: 0.4.0 TIA Portal V15.1 Dark Mode palette, workspace backdrop, status bar,
/// panel borders, and a Designer screenshot for visual inspection. HMI canvas stays WYSIWYG.</summary>
static class RenderV040
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 200) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }

        Directory.CreateDirectory(dir);
        life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-render-v040-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var p = NewProject.Create(new NewProjectOptions
            {
                Name = "V040", Location = root, Title = "V040",
                EndpointHost = "127.0.0.1", EndpointPort = 44878
            });
            var screen = p.Screens.First(s => !s.IsPopup).Def;
            screen.Objects.Add(new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = "btnGo", ["type"] = "button", ["x"] = 40, ["y"] = 80, ["w"] = 160, ["h"] = 56,
                ["text"] = "GO"
            });
            var dest = Path.Combine(root, "View");
            Directory.CreateDirectory(dest);
            var s5v = Path.Combine(dest, "V040.s5v");
            ViewFile.SaveS5v(p, s5v);

            var dw = new DesignerWindow(s5v);
            life.MainWindow = dw;
            dw.Show();
            await Settle(400);
            dw.UpdateLayout();
            await Settle(200);

            Check(dw.RequestedThemeVariant == ThemeVariant.Dark || dw.ActualThemeVariant == ThemeVariant.Dark,
                "Designer window requests ThemeVariant.Dark (requested " + dw.RequestedThemeVariant + ", actual " + dw.ActualThemeVariant + ")");
            Check(dw.Classes.Contains("designerChrome"), "Designer window has designerChrome class for TIA control styles");
            Check(IsHex(Dc.Surface, Dc.SurfaceHex) && IsHex(Dc.Bar, Dc.BarHex),
                "Dc.Surface and Dc.Bar are deep navy " + Dc.SurfaceHex);
            Check(IsHex(Dc.Panel, Dc.PanelHex) && IsHex(Dc.Field, Dc.FieldHex),
                "Dc.Panel and Dc.Field are medium navy " + Dc.PanelHex);
            Check(IsHex(Dc.Card, Dc.CardHex) && IsHex(Dc.Workspace, Dc.WorkspaceHex),
                "Dc.Card and Dc.Workspace are slate-blue " + Dc.CardHex);
            Check(IsHex(Dc.Accent, Dc.AccentHex) && IsHex(Dc.TabAccent, Dc.TabAccentHex),
                "Dc.Accent and TabAccent are TIA orange " + Dc.AccentHex);
            Check(IsHex(Dc.Text, Dc.TextHex) && IsHex(Dc.Muted, Dc.MutedHex) && IsHex(Dc.Outline, Dc.OutlineHex),
                "text/muted/outline are " + Dc.TextHex + " / " + Dc.MutedHex + " / " + Dc.OutlineHex);
            Check(IsHex(dw.Background, Dc.SurfaceHex) || IsDark(dw.Background),
                "Designer window background is deep navy chrome (got " + HexOf(dw.Background) + ")");
            Check(IsHex(DesignerUi.Text, Dc.TextHex) && IsLight(DesignerUi.Text),
                "DesignerUi.Text is crisp light " + Dc.TextHex + " (got " + HexOf(DesignerUi.Text) + ")");

            var status = Descendants(dw).OfType<Border>().FirstOrDefault(b =>
                Math.Abs(b.Height - 28) < 0.5 && IsHex(b.Background, Dc.BarHex));
            Check(status is not null, "bottom status bar uses deep navy " + Dc.BarHex + " (not a black or HMI bar)");
            if (status is not null)
                Check(IsHex(status.BorderBrush, Dc.OutlineHex),
                    "status bar top border is subtle steel " + Dc.OutlineHex + " (got " + HexOf(status.BorderBrush) + ")");

            var workspace = Descendants(dw).OfType<ContentControl>().FirstOrDefault(c => IsHex(c.Background, Dc.WorkspaceHex));
            Check(workspace is not null,
                "center workspace backdrop is slate-blue " + Dc.WorkspaceHex + " around the HMI canvas");

            var canvas = Descendants(dw).OfType<ScreenCanvas>().FirstOrDefault();
            Check(canvas is not null, "HMI ScreenCanvas is present in the Designer");
            if (canvas is not null)
                Check(IsHex(canvas.Background, "#D6D6D6") || HexOf(canvas.Background).Equals("#D6D6D6", StringComparison.OrdinalIgnoreCase),
                    "HMI screen canvas stays WYSIWYG panel gray #D6D6D6 (got " + HexOf(canvas.Background) + ", not inverted to navy)");

            foreach (var tb in Descendants(dw).OfType<TextBlock>().Take(60))
            {
                if (string.IsNullOrWhiteSpace(tb.Text)) continue;
                if (tb.Foreground is not ISolidColorBrush fg) continue;
                // Place-banner navy-on-orange is intentional and high contrast; skip the HMI canvas.
                if (tb.FindAncestorOfType<ScreenCanvas>() is not null) continue;
                if (Luma(fg.Color) < 0.25 && NearBg(tb) is { } bg && Luma(bg) < 0.25)
                    Check(false, "dark-on-dark chrome text \"" + tb.Text + "\" fg=" + HexOf(fg) + " bg=#" + bg);
            }

            var shot = Path.Combine(dir, "designer-dark-tia.png");
            var bw = Math.Max(16, (int)Math.Ceiling(dw.Bounds.Width));
            var bh = Math.Max(16, (int)Math.Ceiling(dw.Bounds.Height));
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(dw);
            bmp.Save(shot);
            Check(File.Exists(shot) && new FileInfo(shot).Length > 1000, "wrote Designer Dark Mode screenshot " + shot);

            File.WriteAllLines(Path.Combine(dir, "render-v040.log"), log);
            dw.Close();
        }
        catch (Exception ex)
        {
            Check(false, "render-v040 threw: " + ex);
            try { File.WriteAllLines(Path.Combine(dir, "render-v040.log"), log.Append("EX " + ex)); } catch { }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }

    static IEnumerable<Control> Descendants(Control root)
    {
        var stack = new Stack<Control>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            yield return c;
            foreach (var ch in c.GetVisualChildren().OfType<Control>())
                stack.Push(ch);
            foreach (var ch in c.GetLogicalChildren().OfType<Control>())
                if (!stack.Contains(ch)) stack.Push(ch);
        }
    }

    static bool IsHex(IBrush? b, string hex)
    {
        if (b is not ISolidColorBrush s) return false;
        return string.Equals(HexOf(s), hex, StringComparison.OrdinalIgnoreCase);
    }

    static string HexOf(IBrush? b)
    {
        if (b is not ISolidColorBrush s) return b?.ToString() ?? "null";
        var c = s.Color;
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    static bool IsDark(IBrush? b) => b is ISolidColorBrush s && Luma(s.Color) < 0.45;
    static bool IsLight(IBrush? b) => b is ISolidColorBrush s && Luma(s.Color) > 0.55;
    static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    static Color? NearBg(Control c)
    {
        Avalonia.Visual? v = c;
        while (v is not null)
        {
            if (v is Panel p && p.Background is ISolidColorBrush s) return s.Color;
            if (v is Border b && b.Background is ISolidColorBrush sb) return sb.Color;
            if (v is Window w && w.Background is ISolidColorBrush sw) return sw.Color;
            if (v is Avalonia.Controls.Primitives.TemplatedControl tc && tc.Background is ISolidColorBrush st) return st.Color;
            v = v.GetVisualParent();
        }
        return null;
    }
}
