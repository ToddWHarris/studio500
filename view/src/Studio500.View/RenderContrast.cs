using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;
using Studio500.View.Editor;

namespace Studio500.View;

/// <summary>--render-test-contrast DIR. WCAG AA 4.5:1 (3:1 for large text) for View and editor text. Covers the
/// Re-sync / From symbol / SET DATE AND TIME fixes, plus remaining Binding-family dialogs, binding chips, and alarm
/// priority text. Writes before and after PNGs. No PLC, no clock file change.</summary>
static class RenderContrast
{
    public static async Task Run(string projectFolder, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        int fails = 0;
        var log = new List<string>();
        void Check(bool ok, string what) { var l = (ok ? "PASS " : "FAIL ") + what; log.Add(l); Console.WriteLine(l); if (!ok) fails++; }
        async Task Settle(int ms = 200) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }

        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(Path.GetTempPath(), "studio500-view-render-contrast-" + Guid.NewGuid().ToString("N")[..8]);
        var factory = Runtime.ClockFactory;
        try
        {
            Directory.CreateDirectory(tmp);
            var report = "Line1 Station10.s5l: 164 in sync, 1 updated from the .s5l, 0 missing\n(flagged, nothing deleted).\nUPDATED S:1 description: \"\" -> \"Processor Mode Status/ Control\"";

            var host = new Window { Title = "contrast-host", Width = 400, Height = 200 };
            DesignerUi.StyleWindow(host);
            life.MainWindow = host;
            host.Show();
            await Settle();

            // Before: the unstyled Surface window used before StyleWindow (dark field, default Light-theme TextBox).
            var beforeResync = UnstyledResync(report);
            beforeResync.Show();
            await Settle(300);
            Shot(beforeResync, Path.Combine(dir, "before-resync-report.png"));
            beforeResync.Close();

            var afterResync = ResyncDialog.CreateWindow(report);
            afterResync.Show();
            await Settle(300);
            Shot(afterResync, Path.Combine(dir, "after-resync-report.png"));
            var afterBox = afterResync.GetLogicalDescendants().OfType<TextBox>().First();
            var afterClose = afterResync.GetLogicalDescendants().OfType<Button>().First(b => (b.Content as string) == "Close");
            LogPair(log, "after Re-sync report TextBox", afterBox.Foreground, afterBox.Background);
            LogPair(log, "after Re-sync Close button", afterClose.Foreground, afterClose.Background);
            Check(Ratio(afterBox.Foreground, afterBox.Background) >= 4.5, $"Re-sync report text contrast {Ratio(afterBox.Foreground, afterBox.Background):0.00}:1 (>= 4.5)");
            Check(Ratio(afterClose.Foreground, afterClose.Background) >= 4.5, $"Re-sync Close contrast {Ratio(afterClose.Foreground, afterClose.Background):0.00}:1 (>= 4.5)");
            afterResync.Close();

            // Before: From symbol window with Surface background and no designerChrome (the 0.4.11+d9ae218 construction).
            var beforeSym = UnstyledSymbol();
            beforeSym.Show();
            await Settle(400);
            Shot(beforeSym, Path.Combine(dir, "before-from-symbol.png"));
            beforeSym.Close();

            // Owner must not be visible, otherwise PickSymbol waits on ShowDialog.
            var hidden = new Window { Width = 80, Height = 80 };
            DesignerUi.StyleWindow(hidden);
            var pick = SelectImageDialog.PickSymbol(hidden);
            await Settle(500);
            var afterSym = SelectImageDialog.LastDialog;
            Check(afterSym is not null, "From symbol dialog opened");
            if (afterSym is not null)
            {
                Shot(afterSym, Path.Combine(dir, "after-from-symbol.png"));
                foreach (var label in new[] { "Cancel", "OK" })
                {
                    var btn = afterSym.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string) == label);
                    Check(btn is not null, "From symbol has " + label);
                    if (btn is null) continue;
                    LogPair(log, "after From symbol " + label, btn.Foreground, btn.Background);
                    Check(Ratio(btn.Foreground, btn.Background) >= 4.5, $"From symbol {label} contrast {Ratio(btn.Foreground, btn.Background):0.00}:1 (>= 4.5)");
                }
                afterSym.Close();
            }
            else
                try { await pick; } catch { /* ignore */ }

            // Palette math for the known before/after pairs (does not depend on theme application).
            double beforeNote = HexRatio("#202020", "#282F47");
            double beforeMuted = HexRatio("#505050", "#282F47");
            double afterNote = HexRatio("#F0F2F7", "#282F47");
            double afterMuted = HexRatio("#B8C2D8", "#282F47");
            log.Add($"ratio before SET DATE AND TIME note (Hc.Text #202020 on WFill #282F47): {beforeNote:0.00}:1");
            log.Add($"ratio before SET DATE AND TIME message (Hc.Muted #505050 on WFill #282F47): {beforeMuted:0.00}:1");
            log.Add($"ratio after SET DATE AND TIME note (Hc.WText #F0F2F7 on WFill #282F47): {afterNote:0.00}:1");
            log.Add($"ratio after SET DATE AND TIME message (Hc.WMuted #B8C2D8 on WFill #282F47): {afterMuted:0.00}:1");
            Check(beforeNote < 4.5 && beforeMuted < 4.5, "before: the note and message on the popup fill failed WCAG AA");
            Check(afterNote >= 4.5 && afterMuted >= 4.5, $"after: note {afterNote:0.00}:1 and message {afterMuted:0.00}:1 meet AA");

            // Visual before replica (same colors as 0.4.11+d9ae218) and the real keypad after the fix.
            Shot(BeforeClockReplica(), Path.Combine(dir, "before-set-date-and-time-note.png"), 560, 240);

            Runtime.ClockFactory = p => new HmiClock(Path.Combine(tmp, "clock-offset.json"));
            var project = StationProject.Open(projectFolder);
            var rt = new Runtime(project, null);
            rt.TestWire = (_, _) => "no writes in this test";
            rt.Poller.SeedForTest(new Dictionary<string, object> { ["N7:10"] = (short)0 }, Quality.Good);
            var w = new MainWindow(rt, testRun: true, startPoller: false);
            w.Show();
            await Settle(500);
            rt.LoginAs("eng", 3);
            ClockKeypad.Open(rt, w);
            await Settle(400);
            var k = ClockKeypad.Last;
            Check(k is not null, "SET DATE AND TIME keypad opened");
            var texts = w.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            Check(texts.Any(t => t.Contains("The PC (Linux) clock is not changed")), "the keypad note is present");
            var nowTb = w.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(t => (t.Text ?? "").Contains("The PC (Linux) clock is not changed"));
            if (nowTb is not null)
            {
                LogPair(log, "after SET DATE AND TIME note vs WFill", nowTb.Foreground, Hc.WFill);
                Check(Ratio(nowTb.Foreground, Hc.WFill) >= 4.5, $"live note contrast {Ratio(nowTb.Foreground, Hc.WFill):0.00}:1 (>= 4.5)");
            }
            Shot((Control)w.Content!, Path.Combine(dir, "after-set-date-and-time-note.png"), MainWindow.W, MainWindow.H);
            k?.Press("CANCEL");
            w.Close();
            rt.Dispose();

            // Priority banner/icon text: P4 used white on cyan (2.4:1). Icon numbers are ~11 pt, so 4.5:1 applies.
            for (int pr = 1; pr <= 4; pr++)
            {
                LogPair(log, $"P{pr} PriorityText", Hc.PriorityText(pr), Hc.Priority(pr));
                var r = Ratio(Hc.PriorityText(pr), Hc.Priority(pr));
                Check(r >= 4.5, $"P{pr} priority text contrast {r:0.00}:1 (>= 4.5)");
            }
            Check(Ratio(Hc.Text, Hc.P3) >= 4.5, $"TEST RUN / TAGS NOT IN PLC badge {Ratio(Hc.Text, Hc.P3):0.00}:1 (>= 4.5)");
            log.Add("skip: disabled / inactive text (WCAG 1.4.3 exception), including DisText on DisFill and DisabledText on the hatch");

            // Binding chips (11 pt, so 4.5:1). White on SYS / PROP / fx / ERR / PLC was below AA.
            var kinds = new[] { BindingKind.Plc, BindingKind.Tag, BindingKind.Sys, BindingKind.Expression, BindingKind.Prop, BindingKind.Invalid };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(16) };
            foreach (var kind in kinds) row.Children.Add(BindingUi.Chip(kind, 48));
            var chipWin = new Window { Title = "binding chips", Width = 520, Height = 90, Background = DesignerUi.Surface, Content = row };
            DesignerUi.StyleWindow(chipWin);
            chipWin.Show();
            await Settle(200);
            Shot(chipWin, Path.Combine(dir, "after-binding-chips.png"));
            foreach (var child in row.Children.OfType<Border>())
            {
                var tb = child.Child as TextBlock;
                var name = "chip " + (tb?.Text ?? "?");
                LogPair(log, name, tb?.Foreground, child.Background);
                var r = Ratio(tb?.Foreground, child.Background);
                Check(r >= 4.5, $"{name} contrast {r:0.00}:1 (>= 4.5)");
            }
            chipWin.Close();

            // Binding dialog: unstyled TextBox on Designer Surface (same class as the old Re-sync report).
            var beforeBind = UnstyledBinding();
            beforeBind.Show();
            await Settle(300);
            Shot(beforeBind, Path.Combine(dir, "before-binding-dialog.png"));
            var beforeBox = beforeBind.GetLogicalDescendants().OfType<TextBox>().First();
            var beforeBg = SolidOr(beforeBox.Background, DesignerUi.Surface);
            LogPair(log, "before Binding TextBox", beforeBox.Foreground, beforeBg);
            // The Light-theme TextBox itself is black on white (passes AA). The Cancel/OK buttons do not:
            // they pick up the Light theme on the dark Surface and fall below 4.5:1.
            bool beforeBtnFail = false;
            foreach (var label in new[] { "OK", "Cancel" })
            {
                var btn = beforeBind.GetLogicalDescendants().OfType<Button>().First(b => (b.Content as string) == label);
                var bbg = SolidOr(btn.Background, beforeBind.Background);
                LogPair(log, "before Binding " + label, btn.Foreground, bbg);
                if (Ratio(btn.Foreground, bbg) < 4.5) beforeBtnFail = true;
            }
            Check(beforeBtnFail, "before: Binding Cancel/OK on the dark Surface failed WCAG AA");
            beforeBind.Close();

            var hiddenBind = new Window { Width = 80, Height = 80 };
            DesignerUi.StyleWindow(hiddenBind);
            var ep = EditableProject.Load(projectFolder);
            var editTask = BindingUi.Edit(hiddenBind, ep, null, null, "Value", PropType.Number, "::PLC.N7:250", write: false);
            await Settle(500);
            var afterBind = BindingUi.LastDialog;
            Check(afterBind is not null, "Binding dialog opened");
            if (afterBind is not null)
            {
                Shot(afterBind, Path.Combine(dir, "after-binding-dialog.png"));
                var box = afterBind.GetLogicalDescendants().OfType<TextBox>().First();
                var bg = SolidOr(box.Background, afterBind.Background);
                LogPair(log, "after Binding TextBox", box.Foreground, bg);
                Check(Ratio(box.Foreground, bg) >= 4.5, $"Binding TextBox contrast {Ratio(box.Foreground, bg):0.00}:1 (>= 4.5)");
                foreach (var label in new[] { "OK", "Cancel" })
                {
                    var btn = afterBind.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string) == label);
                    Check(btn is not null, "Binding has " + label);
                    if (btn is null) continue;
                    LogPair(log, "after Binding " + label, btn.Foreground, btn.Background);
                    Check(Ratio(btn.Foreground, btn.Background) >= 4.5, $"Binding {label} contrast {Ratio(btn.Foreground, btn.Background):0.00}:1 (>= 4.5)");
                }
                afterBind.Close();
            }
            try { await editTask; } catch { /* closed */ }

            host.Close();
        }
        catch (Exception e) { Check(false, "render-test-contrast threw: " + e); }
        finally
        {
            Runtime.ClockFactory = factory;
            try { Directory.Delete(tmp, true); } catch { /* ignore */ }
            log.Add(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            Console.WriteLine(log[^1]);
            File.WriteAllLines(Path.Combine(dir, "render-contrast.log"), log);
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }

    static Window UnstyledResync(string report)
    {
        var w = new Window
        {
            Title = "Re-sync with PLC project", Width = 720, Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface
        };
        var close = DesignerUi.Btn("Close", (_, _) => w.Close());
        var body = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { close } };
        DockPanel.SetDock(btns, Dock.Bottom); body.Children.Add(btns);
        body.Children.Add(new TextBox { Text = report, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace"), FontSize = 12 });
        w.Content = body;
        return w;
    }

    static IBrush SolidOr(IBrush? b, IBrush fallback) =>
        b is ISolidColorBrush s && s.Color.A > 0 ? b : fallback;

    static Window UnstyledBinding()
    {
        var w = new Window
        {
            Title = "Binding: Value", Width = 680, Height = 240,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = DesignerUi.Surface
        };
        var box = new TextBox { Text = "::PLC.N7:250", AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, MinHeight = 60, FontFamily = new FontFamily("DejaVu Sans Mono, Consolas, monospace"), BorderThickness = new Thickness(2) };
        var ok = DesignerUi.Btn("OK", (_, _) => w.Close());
        var cancel = DesignerUi.Btn("Cancel", (_, _) => w.Close());
        var body = new DockPanel { Margin = new Thickness(12) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { cancel, ok } };
        DockPanel.SetDock(btns, Dock.Bottom); body.Children.Add(btns);
        body.Children.Add(box);
        w.Content = body;
        return w;
    }

    static Window UnstyledSymbol()
    {
        var list = new ListBox { MinHeight = 360, MinWidth = 480 };
        list.Items.Add(new ListBoxItem { Content = "sample symbol row" });
        var w = new Window { Title = "From symbol", Width = 980, Height = 560, CanResize = true, Background = DesignerUi.Surface };
        var ok = DesignerUi.Btn("OK", (_, _) => w.Close(), 90);
        var cancel = DesignerUi.Btn("Cancel", (_, _) => w.Close());
        var hint = DesignerUi.Hint("Every state picture is copied into the project's images/Builtin/ folder.");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } };
        var body = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(hint, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom);
        body.Children.Add(hint); body.Children.Add(buttons); body.Children.Add(list);
        w.Content = body;
        return w;
    }

    static Control BeforeClockReplica()
    {
        var now = new TextBlock
        {
            Text = "HMI time 2026-12-04 05:15:27, from the PLC clock (S:37-S:42)\nPC time 2026-12-04 09:37:48. The PC (Linux) clock is not changed.",
            FontSize = 15, Foreground = Hc.Text, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        var msg = new TextBlock
        {
            Text = "Time comes from the PLC (station clock source: PLC). Set the PLC clock in RSLogix 500; the HMI never writes S.",
            FontSize = 15, Foreground = Hc.Muted, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        var sp = new StackPanel { Margin = new Thickness(24, 16), Spacing = 12, Children = { now, msg } };
        return new Border { Background = Hc.WFill, Width = 560, Height = 240, Child = sp };
    }

    static void Shot(Control c, string path, int? w = null, int? h = null)
    {
        c.UpdateLayout();
        var bw = w ?? (int)Math.Ceiling(Math.Max(c.Bounds.Width, 16));
        var bh = h ?? (int)Math.Ceiling(Math.Max(c.Bounds.Height, 16));
        if (c.Bounds.Width >= 16 && c.Bounds.Height >= 16 && w is null)
        {
            bw = (int)Math.Ceiling(c.Bounds.Width);
            bh = (int)Math.Ceiling(c.Bounds.Height);
        }
        if (bw < 16) bw = 720;
        if (bh < 16) bh = 460;
        var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
        bmp.Render(c);
        bmp.Save(path);
        Console.WriteLine("wrote " + path);
    }

    static Color Of(IBrush? b) => b is ISolidColorBrush s ? s.Color : Colors.Transparent;

    static double Ratio(IBrush? fg, IBrush? bg) => Contrast(Of(fg), Of(bg));

    static double HexRatio(string a, string b) => Contrast(Color.Parse(a), Color.Parse(b));

    static double Contrast(Color a, Color b)
    {
        double L(Color c)
        {
            double f(double v) { v /= 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }
        var l1 = L(a); var l2 = L(b);
        var hi = Math.Max(l1, l2); var lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    static void LogPair(List<string> log, string name, IBrush? fg, IBrush? bg)
    {
        var a = Of(fg); var b = Of(bg);
        log.Add($"{name}: #{a.R:X2}{a.G:X2}{a.B:X2} on #{b.R:X2}{b.G:X2}{b.B:X2} = {Contrast(a, b):0.00}:1");
    }
}
