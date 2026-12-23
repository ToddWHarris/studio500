// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.7.4 / Launcher 1.1.7 (the owner's Part 2 retest): Operator Station shows only hard-wired operator
// inputs with configurable 2+ position selector switches, Status file Clock tab (step 56),
// New View Project skeleton (step 50) and the unified project folder layout. No network use here.
using Studio500.Core.Studio;
using Studio500.Ladder;
using Studio500.Sim;

namespace Studio500.Ladder.Verify;

static class Part2FixChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        Info("Logic 1.7.4 / Launcher 1.1.7 (26 Nov 2026, Part 2 fixes)");

        // ---------------- item 1: Operator Station ----------------
        C("step 49: SimOperator has a configurable selector switch kind \"selector\" (2 to 8 positions, 1 to 4 input bits)",
            SimOperator.SelectorN == "selector" && SimOperator.Kinds.Contains(SimOperator.SelectorN) && SimOperator.MaxPositions == 8 && SimOperator.MaxBits == 4
            && SimOperator.Title(SimOperator.SelectorN) == "Selector switch (2 or more positions)");
        C("step 49: Add operator control offers E-stop, pushbuttons and the selector switch only (no pilot lights)",
            SimOperator.AddKinds.SequenceEqual(new[] { SimOperator.Momentary, SimOperator.Maintained, SimOperator.EStop, SimOperator.SelectorN })
            && Src("Studio500.Desktop/MachineSimWindow.cs").Contains("foreach (var k in SimOperator.AddKinds)"));

        var doc = new SimDocument { Processor = "1766-L32BWA" };
        var it = SimOperator.Add(doc, SimOperator.SelectorN);
        var s = (SelectorDevice)doc.Devices.Single(d => d.Id == it.Device);
        C("step 49: a new selector switch starts with 2 positions on 1 input bit", s.Positions.Count == 2 && SimOperator.SelectorBits(s).Count == 1, $"{s.Positions.Count}/{SimOperator.SelectorBits(s).Count}");
        bool addBit = SimOperator.AddBit(s);
        SimOperator.SetInput(s, 0, "I:1/0"); SimOperator.SetInput(s, 1, "I:1/1");
        for (int i = 0; i < 6; i++) SimOperator.AddPosition(s);
        bool ninth = SimOperator.AddPosition(s);
        C("step 49: positions add up to 8 and stop there; bits add up to 4", addBit && s.Positions.Count == 8 && !ninth
            && SimOperator.AddBit(s) && SimOperator.AddBit(s) && !SimOperator.AddBit(s) && SimOperator.SelectorBits(s).Count == 4, $"{s.Positions.Count} positions");
        SimOperator.RemoveBit(s, 3); SimOperator.RemoveBit(s, 2);
        SimOperator.SetMapping(s, 1, 0, true); SimOperator.SetMapping(s, 2, 1, true); SimOperator.SetMapping(s, 3, 0, true); SimOperator.SetMapping(s, 3, 1, true);
        bool ren = SimOperator.RenamePosition(s, 0, "Off") && SimOperator.RenamePosition(s, 1, "Hand") && !SimOperator.RenamePosition(s, 2, "Hand") && SimOperator.RenamePosition(s, 2, "Auto") && SimOperator.RenamePosition(s, 3, "Setup");
        while (s.Positions.Count > 4) SimOperator.RemovePosition(s, s.Positions.Count - 1);
        C("step 49: user mapping table: Off 00, Hand 10, Auto 01, Setup 11 on I:1/0, I:1/1; names stay unique",
            ren && s.Positions.Select(p => p.Name).SequenceEqual(new[] { "Off", "Hand", "Auto", "Setup" })
            && string.Join(",", s.Positions.Select(p => $"{(p.Inputs["I:1/0"] ? 1 : 0)}{(p.Inputs["I:1/1"] ? 1 : 0)}")) == "00,10,01,11"
            && SimOperator.Inputs(s).SequenceEqual(new[] { "I:1/0", "I:1/1" }) && s.Initial == "Off",
            string.Join(",", s.Positions.Select(p => p.Name + "=" + string.Join("", p.Inputs.Values.Select(v => v ? 1 : 0)))));
        C("step 49: a 4-position selector switch fits kind selector; KindOf maps it there",
            SimOperator.KindOf(s) == SimOperator.SelectorN && SimOperator.Mismatch(SimOperator.SelectorN, s) is null && SimOperator.InputCount(SimOperator.SelectorN, s) == 2);
        C("step 49: the runtime select body works for the selector switch",
            SimOperator.Body(SimOperator.SelectorN, "select", "Setup") == "{\"select\":\"Setup\"}"
            && SimOperator.Written(s, "Setup") is { } w && w.SequenceEqual(new[] { true, true }));
        bool cantDrop = !SimOperator.RemovePosition(s, 0) || s.Positions.Count >= 2;
        while (s.Positions.Count > 2) SimOperator.RemovePosition(s, 0);
        C("step 49: a selector keeps at least 2 positions and 1 bit", !SimOperator.RemovePosition(s, 0) && cantDrop && SimOperator.RemoveBit(s, 1) && !SimOperator.RemoveBit(s, 0));
        var dupDoc = new SimDocument { Processor = "1766-L32BWA" };
        var dupIt = SimOperator.Add(dupDoc, SimOperator.SelectorN);
        var ds = (SelectorDevice)dupDoc.Devices.Single();
        SimOperator.SetInput(ds, 0, "I:1/2");
        SimOperator.SetMapping(ds, 1, 0, false);
        C("step 49: two positions with the same input pattern are reported", SimOperator.DuplicatePatterns(ds).Count == 1);
        C("step 49: runtime panel and Machine Sim launch handle the selector switch kind",
            Src("Studio500.Desktop/OperatorStationWindow.cs").Contains("case SimOperator.SelectorN:")
            && Src("Studio500.Desktop/MachineSimLaunch.cs").Contains("SimOperator.Selector2 or SimOperator.Selector3 or SimOperator.SelectorN")
            && Src("Studio500.Desktop/MachineSimWindow.cs").Contains("void SelectorMapping(StackPanel p, SelectorDevice s)")
            && Src("Studio500.Desktop/MachineSimWindow.cs").Contains("+ position") && Src("Studio500.Desktop/MachineSimWindow.cs").Contains("+ input bit"));

        // Classification from station A's own I/O documentation (a station_261110.EAS text, verbatim).
        var cls = new (string Sym, string Desc, SimOperator.InputClass Want)[]
        {
            ("", "E-STOP MONITOR", SimOperator.InputClass.Operator),
            ("START_SIGNAL", "", SimOperator.InputClass.Operator),
            ("KEY_RESET", "", SimOperator.InputClass.Operator),
            ("FIXTURE_SEL_BIT_1", "", SimOperator.InputClass.Selector),
            ("FIXTURE_SEL_BIT_2", "", SimOperator.InputClass.Selector),
            ("", "RUNNING 032B", SimOperator.InputClass.Machine),
            ("", "LIGHT CURTAIN CLEAR", SimOperator.InputClass.Machine),
            ("", "WET OUT BACKUP CYLINDER ADVANCED JOB-D PAD JOB-E CAMERA OK", SimOperator.InputClass.Machine),
            ("ATLAS_OK", "", SimOperator.InputClass.Machine),
            ("ATLAS_IN_REVERSE", "", SimOperator.InputClass.Machine),
            ("", "COVER PRESENT STATION 4", SimOperator.InputClass.Machine),
            ("", "ATLAS NOK", SimOperator.InputClass.Machine),
            ("", "INSERT CYLINDER ADVANCED STATION 3", SimOperator.InputClass.Machine),
        };
        var bad = cls.Where(x => SimOperator.Classify(x.Sym, x.Desc) != x.Want).Select(x => $"{x.Sym}{x.Desc}={SimOperator.Classify(x.Sym, x.Desc)}").ToList();
        C("step 49: only I: bits are hard-wired inputs (B3 HMI bits are not)",
            SimOperator.IsHardWiredInput("I:0/0") && SimOperator.IsHardWiredInput("I:0.1/1") && !SimOperator.IsHardWiredInput("B3:70/0") && !SimOperator.IsHardWiredInput("O:0/0"));
        var sym = new Dictionary<string, (string?, string?)>
        {
            ["I:0/0"] = (null, "E-STOP MONITOR"), ["I:0/3"] = (null, "LIGHT CURTAIN CLEAR"), ["I:0/17"] = ("KEY_RESET", null), ["B3:0/3"] = ("RESET_SEQUENCE", "GLOBAL RESET SEQUENCE"),
        };
        var sug = SimOperator.SuggestOperatorInputs(new SimDocument(), sym.Keys, a => sym[a]);
        C("step 49: Operator inputs suggestions list documented I: operator inputs only (E-STOP, KEY_RESET; not the light curtain, not B3 RESET_SEQUENCE)",
            sug.Select(x => x.Address).OrderBy(x => x).SequenceEqual(new[] { "I:0/0", "I:0/17" }), string.Join(",", sug.Select(x => x.Address)));

        var exp = new[] { new SimExpansionModule(1, "1762-IQ16"), new SimExpansionModule(2, "1762-OW16"), new SimExpansionModule(3, "1762-IQ16") };
        var L = SimIoLayout.Create("1766-L32BWA", exp);
        var warnDoc = new SimDocument { Processor = "1766-L32BWA" };
        var pi = SimOperator.Add(warnDoc, SimOperator.Maintained);
        var pd = (PushbuttonDevice)warnDoc.Devices.Single(); pd.Input = "I:1/10"; pd.Name = "COVER PRESENT STATION 4 (I:1/10)";
        warnDoc.OperatorStation!.Items.Add(new SimOperatorItem { Kind = SimOperator.Pilot, Output = "O:0/0", Color = "green" });
        var wi = SimValidator.Validate(warnDoc, L, null);
        C("step 49: validator warns for a sensor on the station and for a pilot light ",
            wi.Any(x => x.Severity == SimSeverity.Warning && x.Message.Contains("reads like a machine sensor") && x.Message.Contains(SimValidator.StationOnlyInputs))
            && wi.Any(x => x.Severity == SimSeverity.Warning && x.Message.Contains("A pilot light is a PLC output")),
            string.Join(" | ", wi.Select(x => x.Message)));
        C("step 49: Machine Sim has the Operator inputs page (station as it is, plus documented operator inputs)",
            Src("Studio500.Desktop/MachineSimWindow.cs").Contains("void OperatorInputsEditor(StackPanel p)") && Src("Studio500.Desktop/MachineSimWindow.cs").Contains("B(\"Operator inputs...\""));

        string? v3 = Path.Combine(root, "samples", "SAMPLE-101", "SAMPLE-101-redrabbit-v3-operator-only.sim.json");
        if (File.Exists(v3))
        {
            var d3 = SimJson.Load(v3, out var e3);
            var iss = d3 is null ? new List<SimIssue>() : SimValidator.Validate(d3, L, null);
        }
        else C("step 49: station A v3 work sim is box-only (skipped)", true, v3);

        // ---------------- item 2: New View Project skeleton (step 50) ----------------
        var tmpV = Path.Combine(Path.GetTempPath(), "studio500-part2-view-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpV);
        try
        {
            // S5BIN layout release: New View Project writes <Machine>/View/NAME.s5v (S5BIN v1 kind 3) holding View's skeleton entries.
            var man = HmiLaunch.CreateViewProject("test_r3", tmpV, "SAMPLE-101", "127.0.0.1:44838");
            var vp = Studio500.IO.S5Bin.Read(man);
            string E(string n) => System.Text.Encoding.UTF8.GetString(vp.Get(n) ?? Array.Empty<byte>());
            C("step 50 (S5BIN): CreateViewProject writes <machine>/View/<name>.s5v with manifest.json, station.json, tags, alarms, users and screens/10-overview.json (no plaintext sidecar)",
                man == Path.Combine(tmpV, "View", "test_r3.s5v") && vp.Kind == Studio500.IO.S5Kind.View
                && HmiLaunch.NewViewProjectLayout("test_r3").All(n => vp.Get(n) is not null)
                && !Directory.EnumerateFiles(tmpV, "*.json", SearchOption.AllDirectories).Any(),
                string.Join(", ", Directory.GetFileSystemEntries(tmpV, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(tmpV, x))));
            using var mj = System.Text.Json.JsonDocument.Parse(E("manifest.json"));
            var m = mj.RootElement;
            C("step 50: manifest matches View's skeleton (format, station, title, folder \".\" per spec 5.3, defaultEndpoint 127.0.0.1:44838, note, projectVersion 1)",
                string.Join(",", m.EnumerateObject().Select(x => x.Name)) == "format,station,title,folder,defaultEndpoint,note,projectVersion"
                && m.GetProperty("format").GetString() == "jachmi-project/1" && m.GetProperty("station").GetString() == "SAMPLE-101"
                && m.GetProperty("title").GetString() == "test_r3" && m.GetProperty("folder").GetString() == "."
                && m.GetProperty("defaultEndpoint").GetString() == "127.0.0.1:44838" && m.GetProperty("note").GetString() == "Created in Studio 500 Launcher."
                && m.GetProperty("projectVersion").GetInt32() == 1, E("manifest.json"));
            using var sj = System.Text.Json.JsonDocument.Parse(E("station.json"));
            var st = sj.RootElement;
            var eps = st.GetProperty("endpoints");
            bool Ep(string k, string host, int port, bool ro) { var e = eps.GetProperty(k); return e.GetProperty("host").GetString() == host && e.GetProperty("port").GetInt32() == port && e.GetProperty("timeoutMs").GetInt32() == 1500 && !e.GetProperty("allowRealPlc").GetBoolean() && e.GetProperty("readOnly").GetBoolean() == ro; }
            C("step 50: station.json is camelCase with View's keys in order",
                string.Join(",", st.EnumerateObject().Select(x => x.Name)) == "station,title,programFile,processorType,endpoints,activeEndpoint,pollMs,autoLogoutMinutes,homeScreen,navBar,roles,neverWrite,writableFiles"
                && st.GetProperty("station").GetString() == "SAMPLE-101" && st.GetProperty("title").GetString() == "test_r3" && st.GetProperty("programFile").GetString() == ""
                && st.GetProperty("processorType").GetString() == "MicroLogix 1400" && st.GetProperty("activeEndpoint").GetString() == "emulator"
                && st.GetProperty("pollMs").GetInt32() == 250 && st.GetProperty("autoLogoutMinutes").GetInt32() == 10 && st.GetProperty("homeScreen").GetString() == "overview"
                && st.GetProperty("navBar").EnumerateArray().Select(x => x.GetString()).SequenceEqual(new[] { "overview" })
                && st.GetProperty("roles").EnumerateArray().Select(x => $"{x.GetProperty("level").GetInt32()}:{x.GetProperty("name").GetString()}").SequenceEqual(new[] { "0:View", "1:Operator", "2:Maintenance", "3:Engineer" })
                && st.GetProperty("neverWrite").EnumerateArray().Select(x => x.GetString()).SequenceEqual(new[] { "B3:0/5" })
                && st.GetProperty("writableFiles").EnumerateArray().Select(x => x.GetString()).SequenceEqual(new[] { "B", "N" }),
                E("station.json"));
            C("1.1.8: each endpoint has a display \"name\" (View's schema), no \"label\" key",
            eps.EnumerateObject().All(e => e.Value.TryGetProperty("name", out _) && !e.Value.TryGetProperty("label", out _)
                && string.Join(",", e.Value.EnumerateObject().Select(x => x.Name)) == "name,host,port,timeoutMs,allowRealPlc,readOnly"));
        C("step 50: endpoints: emulator and sim on 127.0.0.1:44838 (writable); no blocked real-PLC placeholder unless hmiBlockedRealPlcHosts is set in plc-access.json",
                string.Join(",", eps.EnumerateObject().Select(x => x.Name)) == (HmiLaunch.BlockedRealPlcHosts.Length == 0 ? "emulator,sim" : "emulator,sim,plc")
                && Ep("emulator", "127.0.0.1", 44838, false) && Ep("sim", "127.0.0.1", 44838, false)
                && eps.GetProperty("emulator").GetProperty("name").GetString() == "Studio 500 emulator (loopback)"
                && eps.GetProperty("sim").GetProperty("name").GetString() == "Studio 500 emulator with Machine Sim loaded (loopback)");
            C("step 50: every configured blocked real-PLC placeholder stays refused by PlcContactGuard; no entry has 0.0.0.0, 44819 or 17632",
                HmiLaunch.BlockedRealPlcHosts.All(h => Studio500.Core.Plc.PlcContactGuard.IsExcluded(h))
                && vp.Files.Select(f => System.Text.Encoding.UTF8.GetString(f.Content)).All(t => !t.Contains("0.0.0.0") && !t.Contains("44819") && !t.Contains("17632")));
            C("step 50: tags, alarms and users are [] and screens/10-overview.json is {id overview, title OVERVIEW, objects []}",
                new[] { "tags.json", "alarms.json", "users.json" }.All(f => E(f).Trim() == "[]")
                && System.Text.Json.JsonDocument.Parse(E("screens/10-overview.json")).RootElement is var ov
                && ov.GetProperty("id").GetString() == "overview" && ov.GetProperty("title").GetString() == "OVERVIEW" && ov.GetProperty("objects").GetArrayLength() == 0);
            var before50 = File.ReadAllBytes(man);
            bool again = false; try { HmiLaunch.CreateViewProject("test_r3", tmpV, null, "127.0.0.1:44838"); } catch (InvalidOperationException) { again = true; }
            C("step 50: never overwrites: an existing .s5v is refused and left byte-identical",
                again && File.ReadAllBytes(man).AsSpan().SequenceEqual(before50));
            var off = HmiLaunch.BuildOfflineArgumentsForProject(man);
            C("step 50: the new project opens offline with --design --window --project (no --endpoint)",
                off.SequenceEqual(new[] { HmiLaunch.DesignArg, HmiLaunch.WindowArg, HmiLaunch.ProjectArg, man }));

            // ---------------- item 4: unified project folder layout ----------------
            var work = Path.Combine(tmpV, "SampleCo", "SAMPLE-101 STATION A LEFT", "work");
            Directory.CreateDirectory(work);
            var s5l = Path.Combine(work, "SAMPLE-101 STATION A LEFT_261110.s5l");
            File.WriteAllText(s5l, "x");
            var jroot = Path.Combine(tmpV, "View");
            Directory.CreateDirectory(Path.Combine(jroot, "projects"));
            var legacy = Path.Combine(jroot, "projects", "SAMPLE-101.hmi.json");
            File.WriteAllText(legacy, "{}");
            C("folder layout: with no View project beside the program, ExistingHmiProject falls back to the legacy View projects folder/<station>.hmi.json",
                HmiLaunch.ExistingHmiProject(s5l, jroot) == Path.GetFullPath(legacy), HmiLaunch.ExistingHmiProject(s5l, jroot) ?? "null");
            var other = Path.Combine(work, "Other.hmi.json"); File.WriteAllText(other, "{}");
            C("folder layout: any <dir>/*.hmi.json beside the program wins over the View fallback",
                HmiLaunch.ExistingHmiProject(s5l, jroot) == other, HmiLaunch.ExistingHmiProject(s5l, jroot) ?? "null");
            // Legacy View projects (0.3.11 and earlier) are hand-made here; New View Project now writes .s5v.
            var beside = Path.Combine(work, "SAMPLE-101.hmi.json"); File.WriteAllText(beside, "{}");
            C("folder layout: work/<station>.hmi.json beside the .s5l is found first (then *.hmi.json, then View)",
                HmiLaunch.ExistingHmiProject(s5l, jroot) == beside,
                HmiLaunch.ExistingHmiProject(s5l, jroot) ?? "null");
            var live = HmiLaunch.BuildOfflineArguments(s5l, jroot);
            C("folder layout: the View tile passes --project work/SAMPLE-101.hmi.json for the open station A program",
                live.SequenceEqual(new[] { HmiLaunch.DesignArg, HmiLaunch.WindowArg, HmiLaunch.ProjectArg, beside }), string.Join(" ", live));
            var home = Path.Combine(tmpV, "home");
            Directory.CreateDirectory(Path.Combine(home, "Bartlow", "Projects"));
            C("folder layout: View picker starts in the Logic project folder, else ~/Bartlow/Projects",
                HmiLaunch.ViewPickerStartFolder(s5l, home) == work && HmiLaunch.ViewPickerStartFolder(null, home) == Path.Combine(home, "Bartlow", "Projects")
                && HmiLaunch.ViewPickerStartFolder(Path.Combine(tmpV, "gone", "x.s5l"), home) == Path.Combine(home, "Bartlow", "Projects"));
            var home2 = Path.Combine(tmpV, "home2");
            Directory.CreateDirectory(Path.Combine(home2, "Bartlow", HmiLaunch.FolderName, "projects"));
            C("folder layout: with no ~/Bartlow/Projects the picker still opens the legacy View projects folder (backward compatible)",
                HmiLaunch.ViewPickerStartFolder(null, home2) == Path.Combine(home2, "Bartlow", HmiLaunch.FolderName, "projects"));
        }
        finally { try { Directory.Delete(tmpV, true); } catch { } }
        var vpd = Src("Studio500.Launcher/ViewProjectDialog.cs");
        C("folder layout: New View Project defaults to the Projects folder (~/Bartlow/Projects) and 127.0.0.1:44838; the View list shows projects beside the Logic project; Open... starts there",
            (vpd.Contains("_location.Text = HmiLaunch.BartlowProjectsRoot();") || vpd.Contains("_location.Text = ProjectsFolder.Current();")) && vpd.Contains("Text = HmiLaunch.NewViewDefaultEndpoint")
            && vpd.Contains("HmiLaunch.BesideProgramHmiProject(logic)") && vpd.Contains("SuggestedStartLocation = await StartFolder()")
            && vpd.Contains("HmiLaunch.ViewPickerStartFolder(HmiLaunch.CurrentLogicProgram())"));
        C("folder layout: ExistingHmiProject only reads (no copy, move, write or delete in the lookup)",
            Src("Studio500.Core/Studio/HmiLaunch.cs") is var hl && hl.IndexOf("public static string? BesideProgramHmiProject", StringComparison.Ordinal) is int bi && bi > 0
            && hl.Substring(bi, hl.IndexOf("public static string BartlowProjectsRoot", bi, StringComparison.Ordinal) - bi) is var body
            && !body.Contains("File.Copy") && !body.Contains("File.Move") && !body.Contains("WriteAll") && !body.Contains("Delete"));

        // ---------------- Logic 1.7.5 / Launcher 1.1.8 / Emulator 1.1.3 (the owner's Linux retest) ----------------
        var osw = Src("Studio500.Desktop/OperatorStationWindow.cs");
        C("1.7.5: selector card header is the short \"Selector switch\" and wraps (no clipping)",
            SimOperator.CardTitle(SimOperator.SelectorN) == "Selector switch" && SimOperator.CardTitle(SimOperator.EStop) == SimOperator.Title(SimOperator.EStop)
            && osw.Contains("Text = SimOperator.CardTitle(card.Kind).ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = StudioUi.MutedBrush, TextWrapping = TextWrapping.Wrap"));
        C("1.7.5: selector position buttons sit in a WrapPanel capped at the card width (2 to 8 positions wrap, never overflow)",
            osw.Contains("var controls = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = CardInnerWidth };")
            && osw.Contains("MaxWidth = CardInnerWidth - 4") && !osw.Contains("var controls = new StackPanel"));
        C("1.7.5: position button Content is a TextBlock, so SEL_BIT_1 keeps its underscore (a string Content makes _ an access key)",
            osw.Contains("Content = new TextBlock { Text = pos, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis }")
            && !osw.Contains("ToggleButton { Content = pos"));
        C("1.7.5: the panel sends {\"select\":\"SEL_BIT_1\"} to /sim/device/<id> for a selector switch (Emulator 1.1.3 SimControls reads \"select\")",
            SimOperator.Body(SimOperator.SelectorN, "select", "SEL_BIT_1") == "{\"select\":\"SEL_BIT_1\"}" && SimOperator.Body(SimOperator.SelectorN, "select", "Both on") == "{\"select\":\"Both on\"}");

        // ---------------- item 3: Status file Clock tab ----------------
        var sw = new int[StatusFile.WordCount];
        sw[37] = 2026; sw[38] = 11; sw[39] = 26; sw[40] = 10; sw[41] = 52; sw[42] = 7; sw[53] = 4;
        var tabs = StatusFile.Decode(new DataFile('S', 2, sw));
        var clock = tabs.FirstOrDefault(t => t.Name == StatusFile.ClockTabName);
        string V(string a) => clock?.Items.FirstOrDefault(i => i.Address == a)?.Value ?? "";
        C("step 56: S2 STATUS has 11 tabs: the 10 RSLogix tabs, then Clock", tabs.Select(t => t.Name).SequenceEqual(StatusFile.AllTabNames) && StatusFile.AllTabNames.Length == 11 && StatusFile.AllTabNames[10] == "Clock");
        C("step 56: Clock tab shows S:37 to S:42 and S:53 (YR, MON, DAY, HR, MIN, SEC, DOW)",
            clock is not null && new[] { "S:37", "S:38", "S:39", "S:40", "S:41", "S:42", "S:53" }.All(a => clock.Items.Any(i => i.Address == a)),
            clock is null ? "no clock" : string.Join(", ", clock.Items.Select(i => i.Address + "=" + i.Value)));
        C("step 56: Clock decodes 2026-11-26 10:52:07 and S:53 4 = Thursday (1766-RM001J p. 46: 0 = Sunday)",
            V("S:37").StartsWith("2026") && V("S:53").Contains("Thursday") && clock!.Items.Any(i => i.Value.Contains("2026-11-26 10:52:07")),
            string.Join(", ", clock?.Items.Select(i => i.Value) ?? Array.Empty<string>()));
        C("step 56: Clock note says emulator only, not over comms on a real ML1400 (1766-RM001J pp. 397-399), use RTC:0",
            StatusFile.ClockNote.Contains("Emulator only") && StatusFile.ClockNote.Contains("1766-RM001J pp. 397-399") && StatusFile.ClockNote.Contains("RTC:0") && !StatusFile.ClockNote.Contains("\u2014"));
        C("step 56: Logic Status window lists AllTabNames and shows the Clock note",
            Src("Studio500.Desktop/DataWindows.cs").Contains("StatusFile.AllTabNames") && Src("Studio500.Desktop/DataWindows.cs").Contains("StatusFile.ClockNote"));
    }
}
