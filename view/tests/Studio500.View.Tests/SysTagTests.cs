using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>systags: Phase 3 system tags (catalog, values, writes, screen numbers, station settings) and Project Events
/// (file, validate, runner, rename, undo). No PLC. Usage: Studio500.View.Tests systags [projectFolder]</summary>
static class SysTagTests
{
    const string S = "::Local:HMIDevice.";

    static string CopyProject(string projectFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "studio500-view-systags-" + Guid.NewGuid().ToString("N")[..8]);
        var src = Path.GetFullPath(projectFolder);
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(root, Path.GetFileName(src), Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
        if (File.Exists(src + ".hmi.json")) File.Copy(src + ".hmi.json", Path.Combine(root, Path.GetFileName(src) + ".hmi.json"));
        return Path.Combine(root, Path.GetFileName(src));
    }

    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        Catalog(Check);
        var folder = CopyProject(projectFolder);
        try
        {
            Values(Check, folder);
            Numbers(Check, folder);
            Events(Check, folder);
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(folder)!, true); } catch { } }
    }

    static void Catalog(Action<bool, string> Check)
    {
        foreach (var n in new[] { "DateTime.CurrentValue", "DateTime.DateConfig", "DateTime.TimeConfig", "Display.CurrentScreenName", "Display.BlinkFast", "Security.CurrentUserName", "Alarms.InAlarmUnackCount", "Controller[0].Present", "Device.AutoLogoffDelay" })
            Check(StationProject.SystemTagNames.Contains(n) && SystemTagCatalog.Find(n)!.Provided, "provided VD system tag " + n);
        Check(SystemTagCatalog.Find("Display.BacklightIntensity") is { Provided: false } && !StationProject.SystemTagNames.Contains("Display.BacklightIntensity"), "Display.BacklightIntensity is listed but not provided (greyed in the browser)");
        Check(SystemTagCatalog.Find("display.currentscreenname")?.Name == "Display.CurrentScreenName", "names match without regard to case");
        var st = new StationFile();
        Check(!SystemTagCatalog.IsWritable("Display.CurrentScreenName", st), "Display.CurrentScreenName is read-only (as in View Designer)");
        Check(SystemTagCatalog.IsWritable("Display.CurrentScreenId", st) && SystemTagCatalog.IsWritable("Display.CurrentScreenNumber", st), "default 2: CurrentScreenId and CurrentScreenNumber are R/W");
        Check(SystemTagCatalog.Find("Display.CurrentScreenId")!.Extension && SystemTagCatalog.Find("Display.CurrentScreenNumber")!.Extension, "the writable screen tags are marked View extensions");
        st.ScreenTagsWritable = false;
        Check(!SystemTagCatalog.IsWritable("Display.CurrentScreenId", st) && SystemTagCatalog.WriteRefusal("Display.CurrentScreenNumber", st)!.Contains("station setting"), "screenTagsWritable false makes them read-only");
        st.ScreenTagsWritable = null;
        foreach (var n in new[] { "DateTime.DateConfig", "DateTime.TimeConfig" })
            Check(SystemTagCatalog.IsWritable(n, st) && SystemTagCatalog.WriteRefusal(n, st) is null, $"0.3.11 (#15 A): {n} is writable (sets the HMI clock offset, not the Linux clock)");
        Check(!SystemTagCatalog.IsWritable("DateTime.TimeZoneConfig", st) && SystemTagCatalog.WriteRefusal("DateTime.TimeZoneConfig", st)!.Contains("time zone on the PC"), "DateTime.TimeZoneConfig stays read-only (set the time zone on the PC)");
        st.ClockSource = "plc";
        Check(!SystemTagCatalog.IsWritable("DateTime.TimeConfig", st) && SystemTagCatalog.WriteRefusal("DateTime.DateConfig", st)!.Contains("time comes from the PLC"), "clock source PLC: DateConfig and TimeConfig are read-only (time comes from the PLC)");
        st.ClockSource = null;
        Check(SystemTagCatalog.WriteRefusal("DateTime.CurrentValue", st)!.Contains("read-only"), "DateTime.CurrentValue is read-only");
        Check(SystemTagCatalog.WriteRefusal("Controller[0].Mode", st)!.Contains("Not on this HMI"), "a name we do not provide is refused with the reason");
        Check(Binding.Analyze(S + "Controller[0].Present").Kind == BindingKind.Sys, "Controller[0].Present parses as a system tag reference");
    }

    static void Values(Action<bool, string> Check, string folder)
    {
        var p = StationProject.Open(folder);
        var navs = new List<string>();
        var now = new DateTime(2026, 11, 25, 16, 30, 5, DateTimeKind.Local);
        string screen = "overview";
        long ms = 0;
        string? user = null;
        var sys = new SystemTagValues(p)
        {
            Now = () => now, Ms = () => ms, ScreenIdNow = () => screen,
            Navigate = id => { navs.Add(id); screen = id; return null; },
            UserName = () => user, RoleName = () => user is null ? "View" : "Engineer",
            AlarmCounts = () => (2, 1), CommsGood = () => true, Path = () => "127.0.0.1:44838", ActivityCounter = () => 42, ActiveItems = () => 17,
            UtcNow = () => new DateTime(2026, 11, 25, 21, 30, 0, DateTimeKind.Utc), LastActivityUtc = () => new DateTime(2026, 11, 25, 21, 29, 0, DateTimeKind.Utc),
            ControllerName = "Sample-Station",
        };
        sys.InitAutoLogoff();
        var ctx = new BindingContext(p) { Sys = sys };
        object? R(string n) => ctx.Read(S + n);
        Check(R("DateTime.CurrentValue") is long us && SystemTagValues.FromMicros(us) == now, "DateTime.CurrentValue is microseconds since 1970 UTC and reads back as the local time");
        Check((string?)R("DateTime.DateConfig") == "2026-11-25" && (string?)R("DateTime.TimeConfig") == "16:30:05", "DateConfig 2026-11-25, TimeConfig 16:30:05");
        Check((string?)R("Display.CurrentScreenName") == p.Screens["overview"].Title && (string?)R("Display.CurrentScreenId") == "overview", $"CurrentScreenName is the title ({p.Screens["overview"].Title}); CurrentScreenId overview");
        Check(Equals(R("Display.CurrentScreenNumber"), 1), "overview is 1 (0.3.12.4: numbered on load with the lowest number that is not an N7:10 value)");
        screen = "rr";
        Check(Equals(R("Display.CurrentScreenNumber"), 16), "rr is 16 (its lowest value in the N7:10 table)");
        Check(Equals(R("Display.ResolutionHorizontal"), 1280) && Equals(R("Display.ResolutionVertical"), 800), "resolution 1280 x 800");
        // 0.4.13: View Designer timing (Help 11.01 System tags: Display): set for 1 / 2 / 3 s, clear for 0.5 / 1 / 1.5 s.
        foreach (var (n, set, clear) in new[] { ("BlinkFast", 1000, 500), ("BlinkMedium", 2000, 1000), ("BlinkSlow", 3000, 1500) })
        {
            ms = 0; var on0 = R("Display." + n); ms = set - 1; var on1 = R("Display." + n); ms = set; var off = R("Display." + n); ms = set + clear - 1; var off2 = R("Display." + n); ms = set + clear; var on2 = R("Display." + n);
            Check(on0 is true && on1 is true && off is false && off2 is false && on2 is true, $"Display.{n}: set for {set} ms, clear for {clear} ms (View Designer)");
        }
        Check((string?)R("Security.CurrentUserName") == "" && (string?)R("Security.CurrentUserRole") == "View", "nobody logged on: user empty, role View");
        user = "Operator1";
        Check((string?)R("Security.CurrentUserName") == "Operator1" && (string?)R("Security.CurrentUserRole") == "Engineer", "logged on: user and role");
        Check(Equals(R("Device.AutoLogoffDelay"), 10) && R("Device.AutoLogoffEnable") is true && Equals(R("Device.AutoLogoffRemainingTime"), 540), "auto log off 10 min, 540 s left after 1 min idle");
        Check(Equals(R("Alarms.InAlarmUnackCount"), 2) && Equals(R("Alarms.InAlarmAckCount"), 1) && Equals(R("Alarms.FaultedCount"), 0), "alarm counts");
        Check(R("Controller[0].Present") is true && (string?)R("Controller[0].Path") == "127.0.0.1:44838" && Equals(R("Controller[0].ActivityCounter"), 42) && Equals(R("Controller[0].ActiveDataItems"), 17) && Equals(R("Controller[0].FailedDataItems"), 0), "controller tags");
        Check((string?)R("Controller[0].ReferenceName") == "PLC" && (string?)R("Controller[0].ControllerName") == "Sample-Station", "controller reference and name");
        Check(ctx.Read("iif(" + S + "Display.CurrentScreenNumber == 16, \"RR\", \"other\")") as string == "RR", "system tags work inside expressions");
        Check(R("Display.BacklightIntensity") is null && !sys.Has("Display.BacklightIntensity"), "a name we do not provide has no value");

        // writes
        var policy = new WritePolicy(p);
        string? W(string n, object v, int role = 0) { var t = ctx.ResolveWrite(S + n); return ctx.CheckWrite(t, role, policy) ?? sys.Write(t.SysPath!, v, role); }
        screen = "overview"; navs.Clear();
        Check(W("Display.CurrentScreenId", "jobs") is null && navs.SequenceEqual(["jobs"]), "write CurrentScreenId jobs navigates");
        Check(W("Display.CurrentScreenNumber", 16) is null && navs.Last() == "rr", "write CurrentScreenNumber 16 navigates to rr (N7:10 table)");
        Check(W("Display.CurrentScreenNumber", 99) is string e99 && e99.Contains("no screen has number 99"), "an unknown number is refused");
        Check(W("Display.CurrentScreenNumber", 2.5) is not null && W("Display.CurrentScreenNumber", 0) is not null, "a fraction or 0 is refused");
        Check(W("Display.CurrentScreenId", "confirm") is string ep && ep.Contains("no screen"), "a popup id is refused (screens only)");
        Check(W("Display.CurrentScreenId", "nope") is not null, "an unknown id is refused");
        int before = navs.Count;
        Check(W("Display.CurrentScreenName", "jobs") is string rn && rn.Contains("read-only") && navs.Count == before, "writing CurrentScreenName is refused (read-only, as in VD)");
        Check(W("DateTime.TimeConfig", "12:00:00", 3) is string tc && tc.Contains("no HMI clock"), "writing TimeConfig with no HMI clock in the run is refused");
        Check(W("Device.AutoLogoffDelay", 5, 2) is string al && al.Contains("Engineer") && sys.AutoLogoffMinutes == 10, "AutoLogoffDelay needs Engineer");
        Check(W("Device.AutoLogoffDelay", 5, 3) is null && sys.AutoLogoffMinutes == 5, "an Engineer sets AutoLogoffDelay 5 for this run");
        Check(W("Device.AutoLogoffDelay", 500, 3) is not null && sys.AutoLogoffMinutes == 5, "AutoLogoffDelay outside 1-240 is refused");
        Check(p.Station.AutoLogoutMinutes == 10, "the station file setting is not changed");
        p.Station.ScreenTagsWritable = false;
        before = navs.Count;
        Check(W("Display.CurrentScreenId", "jobs") is string ro && ro.Contains("read-only") && navs.Count == before, "with screenTagsWritable false a write does not navigate");
        p.Station.ScreenTagsWritable = null;
        // design time
        var dctx = new BindingContext(p) { Sys = new CatalogSystemTags(p.Station) };
        Check(dctx.CheckWrite(dctx.ResolveWrite(S + "Display.CurrentScreenId"), 0, policy) is null && dctx.CheckWrite(dctx.ResolveWrite(S + "Display.CurrentScreenName"), 3, policy) is string d1 && d1.Contains("read-only"), "design time: CurrentScreenId writable, CurrentScreenName read-only");
    }

    static void Numbers(Action<bool, string> Check, string folder)
    {
        var ep = EditableProject.Load(folder);
        var v0 = ep.Validate();
        Check(!v0.HasErrors && ProjectFormat.For(ep) == "jachmi-project/2", "Sample-Station copy validates; numbered screens make it format 2 (0.3.12.4)");
        var auto = ep.Screens.Where(s => !s.IsPopup).ToDictionary(s => s.Def.Id, s => s.Def.Number);
        Check(auto["overview"] == 1 && auto["alarms"] == 2 && auto["diag"] == 3 && auto["maint"] == 4 && auto["login"] == 5 && auto["production"] == 10 && auto["io"] == 11 && auto["jobs"] == 15 && auto["rr"] == 16,
            "load numbers Sample-Station: table screens keep their lowest N7:10 value (production 10, io 11, jobs 15, rr 16), the rest 1 to 5 (" + string.Join(", ", auto.Select(kv => kv.Key + " " + kv.Value)) + ")");
        Check(ep.Station.PlcScreenSelect!.Map.All(kv => SystemTagCatalog.ScreenForNumber(ep.Screens.Select(s => s.Def), ep.Station.PlcScreenSelect, int.Parse(kv.Key)) == kv.Value), "every one of the 20 N7:10 rows still selects its screen (lossless)");
        var ov = ep.Screens.First(s => s.Def.Id == "overview").Def;
        var jobs = ep.Screens.First(s => s.Def.Id == "jobs").Def;
        ov.Number = 1;
        var nums = SystemTagCatalog.ScreenNumbers(ep.Screens.Select(s => s.Def), ep.Station.PlcScreenSelect);
        Check(nums["overview"] == 1 && nums["rr"] == 16 && nums["jobs"] == 15, "own number for overview, table numbers for the rest");
        Check(SystemTagCatalog.ScreenForNumber(ep.Screens.Select(s => s.Def), ep.Station.PlcScreenSelect, 1) == "overview", "number 1 selects overview");
        Check(ProjectFormat.For(ep) == "jachmi-project/2", "a screen number makes the project format 2");
        jobs.Number = 1;
        Check(ep.Validate().Errors.Any(e => e.Contains("screen number 1 is used by")), "two screens with number 1: error");
        jobs.Number = 16;
        Check(ep.Validate().Warnings.Any(w => w.Contains("number 16 is rr in the PLC screen select table")), "a number that the N7:10 table gives another screen: warning");
        Check(SystemTagCatalog.ScreenForNumber(ep.Screens.Select(s => s.Def), ep.Station.PlcScreenSelect, 16) == "jobs", "a screen's own number wins over the table");
        jobs.Number = 0;
        Check(ep.Validate().Errors.Any(e => e.Contains("must be 1 to 32767")), "number 0: error");
        jobs.Number = null; ov.Number = null;
        ep.Screens.First(s => s.IsPopup).Def.Number = 3;
        Check(ep.Validate().Errors.Any(e => e.Contains("a popup has no screen number")), "a popup with a number: error");
        ep.Screens.First(s => s.IsPopup).Def.Number = null;

        // report the screen number (default 3: off)
        Check(ep.Station.ReportScreenNumberTo is null, "default 3: screen number report is off");
        foreach (var (a, why) in new[] { ("B3:0/5", "N word"), ("I:0.0", "N word"), ("N7:10", "refused"), ("T4:0.ACC", "N word"), ("T4:3.PRE", "N word"), ("F8:0", "N word"), ("Q9:0", "") })
        {
            ep.Station.ReportScreenNumberTo = a;
            Check(ep.Validate().Errors.Any(e => e.Contains("report screen number to " + a) && e.Contains(why)), $"report to {a}: error ({ep.Validate().Errors.FirstOrDefault(e => e.Contains("report screen number"))})");
        }
        var row = new TagDef { Address = "N7:99", Name = "SCREEN_NO", Writable = true, MinRole = 0, Source = "test", Type = "INT16" };
        ep.Tags.Add(row);
        ep.Station.ReportScreenNumberTo = "N7:99";
        var vr = ep.Validate();
        Check(!vr.Errors.Any(e => e.Contains("report screen number")), "report to a writable N word (N7:99, test row): no error");
        row.MinRole = 1;
        Check(ep.Validate().Warnings.Any(w => w.Contains("report screen number to N7:99") && w.Contains("Min role")), "a Min role above View: warning (refused while nobody is logged on)");
        ep.Tags.Remove(row); ep.Station.ReportScreenNumberTo = null;
        Check(!ep.Validate().HasErrors, "back to clean");

        // undo snapshot carries the Phase 3 settings
        var snap = new ProjectSnapshot(ep);
        ov.Number = 7; ep.Station.ScreenTagsWritable = false; ep.Station.ReportScreenNumberTo = "N7:99"; ep.Station.PlcScreenSelect!.Map["40"] = "overview"; ep.Station.PlcScreenSelect.Follow = false;
        snap.Restore();
        Check(ov.Number is null && ep.Station.ScreenTagsWritable is null && ep.Station.ReportScreenNumberTo is null && !ep.Station.PlcScreenSelect.Map.ContainsKey("40") && ep.Station.PlcScreenSelect.Follow, "Undo restores screen numbers, the screen tag settings and the screen select table");

        // save: settings round trip; 0.3.x station.json unchanged when nothing is set
        var stBefore = File.ReadAllText(Path.Combine(folder, "station.json"));
        ProjectWriter.Save(ep, folder, backupPrev: false);
        var stAfter = File.ReadAllText(Path.Combine(folder, "station.json"));
        Check(!stAfter.Contains("screenTagsWritable") && !stAfter.Contains("reportScreenNumberTo"), "station.json gets no new keys while the defaults are kept");
        var scr = File.ReadAllText(Path.Combine(folder, "screens", ep.Screens.First(s => s.Def.Id == "overview").FileName));
        Check(!scr.Contains("\"number\""), "screen files get no number key unless one is set");
        ov.Number = 1; ep.Station.ScreenTagsWritable = false;
        ProjectWriter.Save(ep, folder, backupPrev: false);
        var re = EditableProject.Load(folder);
        Check(re.Screens.First(s => s.Def.Id == "overview").Def.Number == 1 && re.Station.ScreenTagsWritable == false, "screen number and screenTagsWritable save and reload");
        ov.Number = null; ep.Station.ScreenTagsWritable = null;
        ProjectWriter.Save(ep, folder, backupPrev: false);
    }

    static void Events(Action<bool, string> Check, string folder)
    {
        var ep = EditableProject.Load(folder);
        Check(ep.Events is null && !File.Exists(Path.Combine(folder, ProjectEventFile.FileName)), "Sample-Station has no project events (no projectevents.json)");
        ep.TagDb = new TagDatabase
        {
            Tags =
            [
                new() { Name = "GO_RR", DataType = "BOOL", Access = "ReadWrite", InitialValue = JsonValue.Create(false) },
                new() { Name = "COUNT", DataType = "INT", Access = "ReadWrite", InitialValue = JsonValue.Create(0) },
                new() { Name = "SAFE5", PlcAddress = "B3:0/5", DataType = "BOOL", Access = "ReadOnly" },
            ],
        };
        ep.Events = new ProjectEventFile
        {
            Events =
            [
                new() { Name = "RemoteRR", ExecuteWhen = "::PLC.N7:10 == 16", Commands = [new() { Type = "screenNavigate", Screen = "rr" }] },
                new() { Name = "Count", ExecuteWhen = "::Tags.GO_RR", Enabled = "::Tags.COUNT < 2", Commands = [new() { Type = "increment", Target = "::Tags.COUNT", By = 1 }, new() { Type = "write", Target = "::Tags.GO_RR", Value = "0" }] },
            ],
        };
        var v = ep.Validate();
        foreach (var e in v.Errors) Console.WriteLine("  err: " + e);
        Check(!v.HasErrors, "two good project events validate");
        Check(ProjectFormat.For(ep) == "jachmi-project/2", "project events make the project format 2");
        ProjectWriter.Save(ep, folder, backupPrev: false);
        var re = EditableProject.Load(folder);
        Check(re.Events?.Events.Count == 2 && re.Events.Events[1].Commands[0].By == 1 && re.Events.Events[1].Enabled == "::Tags.COUNT < 2", "projectevents.json saves and reloads");

        // validate refusals
        void Bad(ProjectEventDef e, string want)
        {
            ep.Events!.Events.Add(e);
            var errs = ep.Validate().Errors;
            Check(errs.Any(x => x.Contains("project event " + e.Name) && x.Contains(want)), $"event {e.Name}: error with \"{want}\" ({errs.FirstOrDefault(x => x.Contains("project event " + e.Name))})");
            ep.Events.Events.Remove(e);
        }
        Bad(new() { Name = "Syntax", ExecuteWhen = "::PLC.N7:10 ==", Commands = [new() { Type = "logoff" }] }, "Execute when");
        Bad(new() { Name = "NoScreen", ExecuteWhen = "1", Commands = [new() { Type = "screenNavigate", Screen = "nope" }] }, "no screen nope");
        Bad(new() { Name = "Popup", ExecuteWhen = "1", Commands = [new() { Type = "screenNavigate", Screen = "confirm" }] }, "no screen confirm");
        Bad(new() { Name = "Guard5", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = "::PLC.B3:0/5", Value = "1" }] }, "refused");
        Bad(new() { Name = "Guard5Tag", ExecuteWhen = "1", Commands = [new() { Type = "toggle", Target = "::Tags.SAFE5" }] }, "refused");
        Bad(new() { Name = "Guard11", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = "::PLC.B3:0/11", Value = "1" }] }, "refused");
        Bad(new() { Name = "Input", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = "::PLC.I:0.0/1", Value = "1" }] }, "refused");
        Bad(new() { Name = "Timer", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = "::PLC.T4:0.PRE", Value = "1" }] }, "refused");
        Bad(new() { Name = "NotListed", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = "::PLC.N7:10", Value = "1" }] }, "refused");
        Bad(new() { Name = "RoName", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = S + "Display.CurrentScreenName", Value = "\"x\"" }] }, "read-only");
        Bad(new() { Name = "Expr", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = "::Tags.COUNT + 1", Value = "1" }] }, "refused");
        Bad(new() { Name = "NoValue", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = "::Tags.COUNT" }] }, "no value");
        Bad(new() { Name = "Count", ExecuteWhen = "1", Commands = [new() { Type = "logoff" }] }, "used twice");
        Bad(new() { Name = "Empty", ExecuteWhen = "", Commands = [new() { Type = "logoff" }] }, "Execute when is empty");
        Bad(new() { Name = "Odd", ExecuteWhen = "1", Commands = [new() { Type = "explode" }] }, "unknown command");
        ep.Events!.Events.Add(new() { Name = "Sys", ExecuteWhen = "1", Commands = [new() { Type = "write", Target = S + "Display.CurrentScreenNumber", Value = "16" }] });
        Check(!ep.Validate().Errors.Any(x => x.Contains("project event Sys")), "a write to CurrentScreenNumber validates (R/W extension)");
        ep.Events.Events.RemoveAt(ep.Events.Events.Count - 1);

        // rename, references, uses, undo
        Check(TagRefactor.CountTagUses(ep, "GO_RR") == 2 && TagRefactor.CountTagUses(ep, "COUNT") == 2, "tag uses count the project events");
        Check(TagDbOps.FindReferences(ep, "COUNT").Count(r => r.StartsWith("project event Count")) == 2, "Find references lists the project event places");
        Check(TagDbOps.Delete(ep, "COUNT") is string inUse && inUse.Contains("used"), "a tag used only by a project event cannot be deleted");
        var snap = new ProjectSnapshot(ep);
        int n = TagDbOps.Rename(ep, "COUNT", "SHIFT_COUNT");
        var cev = ep.Events.Events.First(e => e.Name == "Count");
        Check(n == 2 && cev.Enabled == "::Tags.SHIFT_COUNT < 2" && cev.Commands[0].Target == "::Tags.SHIFT_COUNT", "Rename rewrites project event Enabled and targets");
        snap.Restore();
        cev = ep.Events!.Events.First(e => e.Name == "Count");
        Check(cev.Enabled == "::Tags.COUNT < 2" && cev.Commands[0].Target == "::Tags.COUNT" && ep.TagDb!.Find("COUNT") is not null, "Undo restores the project events");

        // runner
        var sp = ep.ToStationProject();
        object? n710 = (short)0;
        var hmi = new HmiTagStore(sp.TagDb);
        var ctx = new BindingContext(sp, hmi) { PlcValue = a => a == "N7:10" ? n710 : null, PlcQuality = () => Quality.Good };
        var ran = new List<string>();
        var run = new ProjectEventRunner(sp.Events, ctx)
        {
            Execute = (e, c) =>
            {
                ran.Add(e.Name + ":" + c.Type);
                if (c.Type == "increment") return hmi.Set("COUNT", Expr.Num(ctx.Read("::Tags.COUNT")!) + (c.By ?? 1));
                if (c.Type == "write") return hmi.Set("GO_RR", Expr.Truth(ctx.Read(c.Value)!));
                return null;
            },
        };
        run.Evaluate();
        Check(ran.Count == 0, "first evaluation only sets the starting point");
        n710 = (short)16; run.Evaluate();
        Check(ran.SequenceEqual(["RemoteRR:screenNavigate"]), "N7:10 0 -> 16 runs Screen Navigate");
        run.Evaluate();
        Check(ran.Count == 1, "staying true does not run again");
        n710 = null; run.Evaluate(); n710 = (short)16; run.Evaluate();
        Check(ran.Count == 1, "no data in between keeps the last value (a comms drop does not re-run)");
        n710 = (short)3; run.Evaluate(); n710 = (short)16; run.Evaluate();
        Check(ran.Count == 2, "false then true again runs again");
        hmi.Set("GO_RR", true); run.Evaluate();
        Check(ran.Skip(2).SequenceEqual(["Count:increment", "Count:write"]) && Expr.Num(ctx.Read("::Tags.COUNT")!) == 1, "HMI tag event runs its commands in order (COUNT 1, GO_RR back to 0)");
        Check(ctx.Read("::Tags.GO_RR") is false, "the write command reset GO_RR");
        run.Evaluate(); hmi.Set("GO_RR", true); run.Evaluate();
        Check(Expr.Num(ctx.Read("::Tags.COUNT")!) == 2, "second rising edge: COUNT 2");
        run.Evaluate(); hmi.Set("GO_RR", false); run.Evaluate(); hmi.Set("GO_RR", true); int before = ran.Count; run.Evaluate();
        Check(ran.Count == before && Expr.Num(ctx.Read("::Tags.COUNT")!) == 2 && run.Log.Last().Contains("Enabled is false"), "Enabled false (COUNT < 2 is false): the edge runs nothing");
        var re2 = new ProjectEventRunner(sp.Events, ctx);
        int depth = 0;
        re2.Execute = (e, c) => { depth++; re2.Evaluate(); return null; };
        n710 = (short)0; re2.Evaluate(); n710 = (short)16; re2.Evaluate();
        Check(depth == 1, "the runner is not re-entrant (a navigate that refreshes does not run events twice)");
        ep.Events = null; ep.TagDb = null;
        ProjectWriter.Save(ep, folder, backupPrev: false);
        Check(!File.Exists(Path.Combine(folder, ProjectEventFile.FileName)), "removing every event deletes projectevents.json");
    }
}
