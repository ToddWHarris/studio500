using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Studio500.View.Comms;
using System.Text;

namespace Studio500.View.Editor;

/// <summary>--design --capture-systags DIR (Phase 3): the HMI Device root of Select tag, the Project Events page and the
/// Screen select and screen tags page, on a temp copy of Sample-Station. PNGs and systags-ui.log; no PLC, no Test Run.</summary>
static class CaptureSysTags
{
    public static async Task Run(DesignerWindow w, string dir, IClassicDesktopStyleApplicationLifetime life)
    {
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        int fails = 0, n = 1;
        void L(string s) { log.AppendLine(s); Console.WriteLine(s); }
        void Check(bool ok, string what) { L((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
        async Task Settle(int ms = 300) { await Task.Delay(ms); Dispatcher.UIThread.RunJobs(); }
        async Task Shot(Control c, string name)
        {
            await Settle(400);
            c.UpdateLayout();
            int bw = Math.Max(16, (int)Math.Ceiling(c.Bounds.Width)), bh = Math.Max(16, (int)Math.Ceiling(c.Bounds.Height));
            var bmp = new RenderTargetBitmap(new PixelSize(bw, bh), new Vector(96, 96));
            bmp.Render(c);
            var path = System.IO.Path.Combine(dir, $"{n++:00}-{name}.png");
            using (var fs = File.Create(path)) bmp.Save(fs);
            L("wrote " + path);
        }
        static IEnumerable<T> All<T>(Control root) => new[] { root }.Concat(root.GetLogicalDescendants().OfType<Control>()).OfType<T>();

        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "studio500-view-systags-ui-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await Settle(1200);
            var sample = Program.FindSample();
            if (sample is null) { Check(false, "Sample-Station sample found"); return; }
            var saved = ProjectWriter.Save(EditableProject.Load(sample), System.IO.Path.Combine(tmp, Program.SampleName), backupPrev: false);
            w.OpenPath(saved.ManifestPath);
            await Settle(600);
            var p = w.Project!;
            Check(All<TreeViewItem>(w).Any(t => t.Header as string == "Project Events") && All<TreeViewItem>(w).Any(t => t.Header as string == "Screen select and screen tags"), "project tree has Project Events and Screen select and screen tags");

            // Select tag: HMI Device root
            _ = BindingUi.SelectRef(w, p, write: false);
            await Settle(500);
            var dlg = BindingUi.LastDialog!;
            var sys = All<TreeViewItem>(dlg).First(t => (t.Header as string)?.StartsWith("HMI Device") == true);
            sys.IsExpanded = true;
            var items = sys.Items.OfType<TreeViewItem>().ToList();
            string? H(string name) => items.Select(i => i.Header as string).FirstOrDefault(h => h?.StartsWith(name + "   ") == true);
            Check(items.Count == SystemTagCatalog.All.Count, $"HMI Device lists all {SystemTagCatalog.All.Count} View Designer names");
            Check(H("Display.CurrentScreenName")?.Contains("   R   ") == true, "CurrentScreenName shows R");
            Check(H("Display.CurrentScreenId")?.Contains("R/W") == true && H("Display.CurrentScreenId")!.Contains("Studio 500 View extension"), "CurrentScreenId shows R/W, Studio 500 View extension");
            Check(H("DateTime.TimeConfig")?.Contains("R/W") == true && H("DateTime.TimeZoneConfig")?.Contains("   R   ") == true, "TimeConfig shows R/W (0.3.11, sets the HMI clock); TimeZoneConfig shows R");
            Check(items.Where(i => (i.Header as string)?.StartsWith("Display.BacklightIntensity") == true).All(i => !i.IsEnabled && i.Tag is null), "Backlight is greyed and cannot be picked");
            await Shot(dlg, "select-tag-hmi-device");
            dlg.Close(); await Settle();
            _ = BindingUi.SelectRef(w, p, write: true);
            await Settle(500);
            var wd = BindingUi.LastDialog!;
            var wsys = All<TreeViewItem>(wd).First(t => (t.Header as string)?.StartsWith("HMI Device") == true);
            var wnames = wsys.Items.OfType<TreeViewItem>().Select(i => (i.Header as string ?? "").Split("   ")[0]).ToList();
            Check(wnames.Contains("Display.CurrentScreenId") && wnames.Contains("Display.CurrentScreenNumber") && !wnames.Contains("Display.CurrentScreenName") && wnames.Contains("DateTime.TimeConfig") && !wnames.Contains("DateTime.TimeZoneConfig"), "for a write target only writable system tags are listed: " + string.Join(", ", wnames));
            wd.Close(); await Settle();

            // Project Events
            w.ShowProjectEvents();
            await Settle(400);
            var ev = w.EventsPage!;
            Check(ev.Count == 0 && All<TextBlock>(ev).Any(t => t.Text?.StartsWith("No project events") == true), "empty Project Events page");
            var e = ev.NewEvent("RemoteRR")!;
            await Settle();
            Check(e is not null && ev.Count == 1 && p.Events?.Events.Count == 1, "New Project Event adds RemoteRR");
            ev.Work!.ExecuteWhen = "::PLC.N7:10 ==";
            Check(ev.ApplyNow() is string syn && p.Events!.Events[0].ExecuteWhen == "", "a syntax error is refused and nothing is stored: " + ev.LastMessage);
            ev.Work!.ExecuteWhen = "::PLC.N7:10 == 16";
            ev.Work.Commands[0].Screen = "rr";
            ev.Work.Commands.Add(new ProjectEventCommand { Type = "write", Target = "B3:0/5", Value = "1" });
            Check(ev.ApplyNow() is null && p.Events!.Events[0].ExecuteWhen == "::PLC.N7:10 == 16" && p.Events.Events[0].Commands[1].Target == "::PLC.B3:0/5", "Apply stores the event (a bare target is stored as ::PLC.B3:0/5)");
            Check(ev.LastMessage.Contains("refused") && ev.LastMessage.Contains("B3:0/5"), "the page shows Validate's refusal of the B3:0/5 write: " + ev.LastMessage);
            Check(p.Validate().Errors.Any(x => x.Contains("project event RemoteRR") && x.Contains("B3:0/5")), "Validate: write to B3:0/5 refused (an error)");
            await Settle();
            await Shot(w, "project-events");
            w.UndoForTest(); await Settle();
            Check(p.Events!.Events[0].ExecuteWhen == "" && p.Events.Events[0].Commands.Count == 1, "Undo takes the edit back");
            ev = w.EventsPage!;
            ev.Select("RemoteRR"); await Settle();
            ev.Work!.ExecuteWhen = "::PLC.N7:10 == 16"; ev.Work.Commands[0].Screen = "rr";
            Check(ev.ApplyNow() is null && !p.Validate().HasErrors, "the corrected event validates with no errors");
            var toType = All<ComboBox>(ev).FirstOrDefault(c => c.ItemsSource is IEnumerable<string> l && l.Contains("Screen Navigate"));
            Check(toType is not null, "command rows have a command type list (Screen Navigate, Write, Toggle, Increment, Logoff, Acknowledge all alarms)");

            // Screen select and screen tags
            w.ShowScreenSelect();
            await Settle(400);
            var ss = w.ScreenSelect!;
            Check(ss.HasSelect && ss.Word == "N7:10" && ss.Rows.Count == 6, "Screen select shows N7:10 with the sample's 6 rows (one table)");
            Check(ss.ScreenTagsWritable && ss.ReportTo == "" && !ss.ReportEnabled, "defaults: screen tags writable, report off (Enable unchecked, no target)");
            Check(All<CheckBox>(ss).Any(c => c.Content as string == "Report the screen number to the PLC (Enable)" && c.IsChecked != true), "the Enable check box is shown and off (0.3.9, #14)");
            var tabHeaders = All<TabItem>(ss).Select(ScreenSelectPage.TabTitle).ToList();
            Check(tabHeaders.Count == 3 && tabHeaders[0] == "PLC Screen Select" && tabHeaders[1] == "Screen Number Report" && tabHeaders[2] == "HMI Date & Time",
                "Screen select has three tabs: PLC Screen Select, Screen Number Report, HMI Date & Time (" + string.Join(" | ", tabHeaders) + ")");
            // 1080p: the Report and Date & Time tabs are first-class tabs, so their fields are not below the fold.
            ss.Width = 1280; ss.Height = 1080;
            ss.UpdateLayout();
            ss.Tabs.SelectedIndex = 1; await Settle(); ss.UpdateLayout();
            var enableBox = All<CheckBox>(ss).First(c => c.Content as string == "Report the screen number to the PLC (Enable)");
            var enablePt = enableBox.TranslatePoint(new Point(0, enableBox.Bounds.Height), ss);
            Check(enableBox.IsVisible && enablePt is { } ep1 && ep1.Y < 1080 && ep1.Y >= 0, "Screen Number Report Enable is on-screen at 1080p, not below the fold (Y=" + (enablePt?.Y.ToString("0") ?? "?") + ")");
            ss.Tabs.SelectedIndex = 2; await Settle(); ss.UpdateLayout();
            var clkBox = All<CheckBox>(ss).First(c => (c.Content as string ?? "").StartsWith("Take the HMI date and time from the PLC clock"));
            var clkPt = clkBox.TranslatePoint(new Point(0, clkBox.Bounds.Height), ss);
            Check(clkBox.IsVisible && clkPt is { } ep2 && ep2.Y < 1080 && ep2.Y >= 0, "HMI Date & Time checkbox is on-screen at 1080p, not below the fold (Y=" + (clkPt?.Y.ToString("0") ?? "?") + ")");

            // 0.3.12.7 item 7: Enable with an empty target focuses and highlights the field, and does not trap navigation.
            ss.Tabs.SelectedIndex = 1; await Settle();
            enableBox.IsChecked = true; await Settle();
            Check(ss.ReportEnabled && string.IsNullOrWhiteSpace(ss.ReportTo), "ticking Enable with an empty target keeps the working copy (not yet Applied)");
            Check(ss.ReportTargetCallout.IsVisible && ss.ReportTargetCallout.Text == "Enter a writable PLC/HMI tag or address",
                "an inline callout asks for a writable PLC/HMI tag or address");
            Check(ss.ReportTargetBox.BorderThickness.Left >= 2, "the empty target field is highlighted");
            w.ShowProjectEvents(); await Settle();
            Check(w.EventsPage is not null, "Enable on with an empty target does not trap the user on the Screen select page");
            w.ShowScreenSelect(); await Settle();
            ss = w.ScreenSelect!;
            Check(!ss.ReportEnabled, "leaving without Apply leaves the saved setting off");
            await Shot(w, "screen-select");
            // Weekend #20 (v4 item 20): tabs bordered, active tab highlighted; rows 22-29 scroll clear of Apply.
            {
                var tabItems = All<TabItem>(ss).ToList();
                var hdrs = tabItems.Select(t => t.Header as Border).ToList();
                Check(hdrs.All(h => h is not null && h.BorderThickness.Left >= 1 && h.BorderThickness.Right >= 1), "#20 every Screen select tab header has a border");
                Check(hdrs[0]!.BorderThickness.Top >= 3 && hdrs[1]!.BorderThickness.Top == 1 && !Equals(hdrs[0]!.Background, hdrs[1]!.Background), "#20 the active tab has the 3 px accent top border and its own fill; inactive tabs keep a 1 px border");
                var sv = ss.SelectedBodyScroll!;
                sv.Offset = new Vector(0, sv.Extent.Height); await Settle(); ss.UpdateLayout();
                var rowBoxes = All<TextBox>(ss).Where(t => t.Width == 60 && int.TryParse(t.Text, out var rv) && rv >= 22 && rv <= 29 && t.IsEffectivelyVisible).ToList();
                var applyTop = ss.ApplyButton!.TranslatePoint(new Point(0, 0), ss)!.Value.Y;
                var svTop = sv.TranslatePoint(new Point(0, 0), ss)!.Value.Y;
                var svBottom = sv.TranslatePoint(new Point(0, sv.Bounds.Height), ss)!.Value.Y;
                var bodyBorder = (Border)sv.Parent!;
                var borderBottom = bodyBorder.TranslatePoint(new Point(0, bodyBorder.Bounds.Height), ss)!.Value.Y;
                Check(svBottom <= borderBottom + 0.5, $"#20 the tab-body scroll viewer fits inside its outline (bottom {svBottom:0.0} <= {borderBottom:0.0})");
                // Scroll each row 22-29 into view the way a user would (wheel to the end) and check it is fully inside the viewport and above Apply.
                int seen = 0;
                // Every row of the Sample-Station table (10 to 30).
                var late = ss.Rows.Select(r => int.TryParse(r.Value, out var x) ? x : -1).Where(x => x >= 10).ToList();
                foreach (var rv in late)
                {
                    var box = All<TextBox>(ss).FirstOrDefault(t => t.Width == 60 && t.Text == rv.ToString());
                    if (box is null) continue;
                    box.BringIntoView(); await Settle(150); ss.UpdateLayout();
                    var top = box.TranslatePoint(new Point(0, 0), ss)!.Value.Y;
                    var bot = box.TranslatePoint(new Point(0, box.Bounds.Height), ss)!.Value.Y;
                    if (top >= svTop - 0.5 && bot <= svBottom + 0.5 && bot <= applyTop) seen++;
                    else L($"#20 row {rv}: top {top:0} bottom {bot:0} viewport {svTop:0}-{svBottom:0} Apply top {applyTop:0}");
                }
                Check(late.Count >= 6 && seen == late.Count, $"#20 rows {string.Join(",", late)} each scroll fully into view above Apply ({seen}/{late.Count})");
                sv.Offset = new Vector(0, sv.Extent.Height); await Settle();
                await Shot(w, "screen-select-rows-22-29");
                ss.Tabs.SelectedIndex = 1; await Settle();
                await Shot(w, "screen-number-report-tab");
                ss.Tabs.SelectedIndex = 2; await Settle();
                await Shot(w, "hmi-date-time-tab");
                ss.Tabs.SelectedIndex = 0; await Settle();
                sv.Offset = new Vector(0, 0); await Settle();
            }
            ss.ReportTo = "B3:0/5";
            Check(ss.ApplyNow() is string r5 && r5.Contains("N word") && p.Station.ReportScreenNumberTo is null, "report to B3:0/5 refused: " + ss.LastMessage);
            ss.ReportTo = "N7:10";
            Check(ss.ApplyNow() is string r10 && r10.Contains("refused") && p.Station.ReportScreenNumberTo is null, "report to N7:10 refused (not writable in tags.json): " + ss.LastMessage);
            ss.ReportTo = "";
            ss.ReportEnabled = true;
            Check(ss.ApplyNow() is string ren && ren.Contains("Enable is on") && p.Station.ReportScreenNumber is null, "Enable on with no target is refused: " + ss.LastMessage);
            ss.ReportTo = "T4:3.PRE";
            Check(ss.ApplyNow() is string rpre && rpre.Contains("N word") && p.Station.ReportScreenNumber is null, "a preset is refused as the report target: " + ss.LastMessage);
            ss.ReportEnabled = false; ss.ReportTo = "";
            var overviewBefore = p.Screens.First(s => s.Def.Id == "overview").Def.Number;
            var tagsWritableBefore = p.Station.ScreenTagsWritable;
            ss.Numbers["overview"] = "1";
            ss.ScreenTagsWritable = false;
            Check(ss.ApplyNow() is null && p.Screens.First(s => s.Def.Id == "overview").Def.Number == 1 && p.Station.ScreenTagsWritable == false, "Apply: overview number 1, screen tags read-only");
            ss = w.ScreenSelect!;
            ss.Numbers["jobs"] = "1";
            Check(ss.ApplyNow() is string dup && dup.Contains("twice"), "a duplicate number is refused");
            w.UndoForTest(); await Settle();
            Check(p.Screens.First(s => s.Def.Id == "overview").Def.Number == overviewBefore && p.Station.ScreenTagsWritable == tagsWritableBefore, "Undo restores the number and the setting");
            // 0.3.11 (#15): HMI date and time settings on the same page
            ss = w.ScreenSelect!;
            Check(!ss.ClockFromPlc && ss.ClockSeconds == "10" && ss.ClockRole == "3" && All<CheckBox>(ss).Any(c => (c.Content as string ?? "").StartsWith("Take the HMI date and time from the PLC clock")), "clock defaults: PC clock plus HMI offset, PLC read 10 s, set role 3");
            ss.ClockSeconds = "1";
            Check(ss.ApplyNow() is string cs1 && cs1.Contains("2 to 3600") && p.Station.ClockSource is null, "PLC read every 1 s refused: " + ss.LastMessage);
            ss = w.ScreenSelect!;
            ss.ClockFromPlc = true; ss.ClockSeconds = "10";
            Check(ss.ApplyNow() is null && p.Station.ClockSource == "plc" && p.Station.ClockPlcSeconds is null && p.Station.ClockSetMinRole is null, "Apply: clockSource plc (defaults stay unset)");
            await Shot(w, "screen-select-clock");
            w.UndoForTest(); await Settle();
            Check(p.Station.ClockSource is null, "Undo: back to the HMI clock");

            var folder = System.IO.Path.Combine(tmp, Program.SampleName);
            ProjectWriter.Save(p, folder, backupPrev: false);
            var re = EditableProject.Load(folder);
            Check(re.Events?.Events.Single().Name == "RemoteRR" && File.Exists(System.IO.Path.Combine(folder, ProjectEventFile.FileName)), "Save and reload keeps the project event");
            Check(!re.Validate().HasErrors, "the saved project validates");
        }
        catch (Exception x) { Check(false, "capture-systags threw: " + x); }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
            L(fails == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({fails})");
            File.WriteAllText(System.IO.Path.Combine(dir, "systags-ui.log"), log.ToString());
            Environment.ExitCode = fails == 0 ? 0 : 1;
            life.Shutdown(fails == 0 ? 0 : 1);
        }
    }
}
