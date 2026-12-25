// Copyright (c) Bartlow Enterprises. All rights reserved.
// Operator panel checks (17 Dec 2026): single Banner OptoTouch START style on a momentary control,
// cosmetic panel items with no PLC I/O, and backward compatibility of existing operator kinds. Headless, no emulator.
using Studio500.Sim;

namespace Studio500.Ladder.Verify;

public static class OperatorPanelChecks
{
    public static void Run(Action<string, bool, string> check)
    {
        void C(string l, bool ok, string d = "") => check(l, ok, d);
        var S = SimChecks.SlotsLayout();
        SimDocument D()
        {
            var d = new SimDocument { Processor = "1763-L16BWA" };
            d.Devices.Add(new PushbuttonDevice { Id = "pb1", Input = "I:0/0", Kind = "momentary", PulseMs = 200 });
            d.Devices.Add(new PushbuttonDevice { Id = "pb2", Input = "I:0/1", Kind = "maintained" });
            d.Devices.Add(new PushbuttonDevice { Id = "es1", Input = "I:0/2", Kind = "maintained", NormallyClosed = true });
            d.OperatorStation = new SimOperatorStation();
            return d;
        }
        SimAddr Res(string a) { SimAddress.TryResolve(a, S, null, out var r); return r; }
        List<SimIssue> V(Action<SimDocument> f) { var d = D(); f(d); return SimValidator.Validate(d, S, null); }
        static bool Ok(List<SimIssue> i) => !SimValidator.HasErrors(i);
        static bool Err(List<SimIssue> i, string s) => i.Any(x => x.Severity == SimSeverity.Error && x.Message.Contains(s, StringComparison.OrdinalIgnoreCase));

        C("Panel kinds: existing kinds unchanged and cosmetic and readout added",
            SimOperator.Kinds.SequenceEqual(new[] { "momentary", "maintained", "estop", "selector2", "selector3", "selector", "pilot", "cosmetic", "readout" }));
        C("Panel kinds: Add operator control list unchanged (no cosmetic, no pilot)",
            SimOperator.AddKinds.SequenceEqual(new[] { "momentary", "maintained", "estop", "selector" }));

        // JSON: style round trip and older files without style.
        var d1 = D();
        d1.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "momentary", Device = "pb1", Label = "START", Style = "optotouch", HoldTimeMs = 250 });
        d1.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Label = "CONTROL POWER ON", Style = "control_power" });
        d1.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Label = "RESET", Style = "label" });
        d1.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Label = "Schneider", Style = "safety_module" });
        d1.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "estop", Device = "es1" });
        var json = SimJson.Serialize(d1);
        var back = SimJson.TryParse(json, out var perr);
        C("Panel JSON: optotouch and cosmetic items serialize and parse back with their style",
            back?.OperatorStation?.Items.Select(i => i.Kind + ":" + i.Style).SequenceEqual(new[] { "momentary:optotouch", "cosmetic:control_power", "cosmetic:label", "cosmetic:safety_module", "estop:" }) == true,
            string.Join("; ", perr));
        C("Panel JSON: style is written only when set (older items stay as before)", !SimJson.Serialize(D()).Contains("\"style\""));
        var old = SimJson.TryParse("""
            { "schema": "studio500.sim", "version": 1, "processor": "1763-L16BWA",
              "devices": [ { "type": "pushbutton", "id": "pb1", "name": "START", "input": "I:0/0", "kind": "momentary" } ],
              "operatorStation": { "title": "old", "items": [ { "kind": "momentary", "device": "pb1" } ] } }
            """, out var oerr);
        C("Panel JSON: an older sim without style still loads, style null", old?.OperatorStation?.Items.Single().Style is null, string.Join("; ", oerr));

        // Validation.
        C("Panel validate: optotouch momentary plus the three cosmetic items validate with 0 errors", Ok(SimValidator.Validate(d1, S, null)),
            string.Join("; ", SimValidator.Validate(d1, S, null).Where(i => i.Severity == SimSeverity.Error).Select(i => i.Message)));
        C("Panel validate: a cosmetic item with a device is refused (no PLC I/O)",
            Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Device = "pb1", Style = "label" })), "no device"));
        C("Panel validate: a cosmetic item with an output is refused (no PLC I/O)",
            Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Output = "O:0/4", Style = "label" })), "no output"));
        C("Panel validate: an unknown cosmetic style is refused",
            Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Style = "lamp" })), "cosmetic style is"));
        C("Panel validate: an unknown kind is still refused",
            Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "twohand", Device = "pb1" })), "pilot, cosmetic or readout"));

        // Panel model.
        var cards = SimOperator.Cards(d1, S, null);
        C("Panel cards: one card per item, no problems", cards.Count == 5 && cards.All(c => c.Problem is null), string.Join("; ", cards.Select(c => c.Problem)));
        C("Panel cards: the OptoTouch card is a momentary control on its device and address, style optotouch",
            cards[0] is { Kind: "momentary", Style: "optotouch", DeviceId: "pb1" } && cards[0].Addresses.SequenceEqual(new[] { "I:0/0" }) && SimOperator.IsOptoTouch(cards[0].Kind, cards[0].Style));
        C("Panel cards: cosmetic cards have no device and no address",
            cards.Skip(1).Take(3).All(c => c.Kind == "cosmetic" && c.DeviceId is null && c.Addresses.Count == 0));
        C("Panel cards: a plain momentary is not drawn as OptoTouch", !SimOperator.IsOptoTouch("momentary", null) && !SimOperator.IsOptoTouch("maintained", "optotouch"));
        var bad = D(); bad.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Device = "pb2", Style = "label" });
        C("Panel cards: a cosmetic item that names a device shows a problem and still has no device to drive",
            SimOperator.Cards(bad, S, null).Single() is { DeviceId: null, Problem: not null });

        // Read-only indicators: B: pilot lights and N: numeric readouts.
        C("Indicators: a pilot accepts an O: bit or a B: bit, not an I: bit or an N: word",
            SimOperator.IsPilotAddress(Res("O:0/3")) && SimOperator.IsPilotAddress(Res("B3:0/2")) && SimOperator.IsPilotAddress(Res("B3:24/0"))
            && !SimOperator.IsPilotAddress(Res("I:0/3")) && !SimOperator.IsPilotAddress(Res("N7:11")));
        C("Indicators: a readout accepts an N: word only",
            SimOperator.IsReadoutAddress(Res("N7:11")) && SimOperator.IsReadoutAddress(Res("N12:1")) && !SimOperator.IsReadoutAddress(Res("B3:0")) && !SimOperator.IsReadoutAddress(Res("O:0")));
        C("Indicators validate: a B: pilot and an N: readout have no errors",
            Ok(V(d => { d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "pilot", Output = "B3:0/2", Color = "red" }); d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "readout", Output = "N7:11", Label = "Step" }); })));
        C("Indicators validate: an O: pilot still has no errors", Ok(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "pilot", Output = "O:0/3" }))));
        C("Indicators validate: a pilot on an I: bit is refused",
            Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "pilot", Output = "I:0/3" })), "must be an O: bit or a B: bit"));
        C("Indicators validate: a readout on a B: word or an N: bit is refused",
            Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "readout", Output = "B3:0" })), "must be an N: word")
            && Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "readout", Output = "N7:11/2" })), "must be an N: word"));
        C("Indicators validate: a readout with no address, or with a device, is refused",
            Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "readout" })), "needs an N: word")
            && Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "readout", Output = "N7:11", Device = "pb1" })), "has no device"));
        var ind = D();
        ind.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "pilot", Output = "O:0/3" });
        ind.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "pilot", Output = "B3:24/0", Label = "Bypass" });
        ind.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "readout", Output = "N12:1", Label = "Code" });
        var ic = SimOperator.Cards(ind, S, null);
        C("Indicators cards: B: pilot and readout cards bind their address, have no device and no problem",
            ic.Count == 3 && ic.All(c => c.Problem is null && c.DeviceId is null) && ic[1].Addresses.SequenceEqual(new[] { "B3:24/0" }) && ic[2].Addresses.SequenceEqual(new[] { "N12:1" }) && ic[2].Caption == "Code",
            string.Join("; ", ic.Select(c => c.Problem)));
        C("Indicators cards: the data read asks only for B: pilots and readouts",
            SimOperator.DataReadAddresses(ic).SequenceEqual(new[] { "B3:24/0", "N12:1" }));
        var parsed = SimOperator.ParseDataRead("{\"ok\":true,\"readOnly\":true,\"values\":[{\"address\":\"B3:24/0\",\"ok\":true,\"value\":1},{\"address\":\"N12:1\",\"ok\":true,\"value\":-10},{\"address\":\"N7:99\",\"ok\":false,\"error\":\"x\"}]}");
        C("Indicators read: /data/read reply parses bit and signed word values, skips failed addresses",
            parsed is not null && SimOperator.DataValue(parsed, "b3:24/0") == 1 && SimOperator.DataValue(parsed, "N12:1") == -10 && SimOperator.DataValue(parsed, "N7:99") is null
            && SimOperator.ParseDataRead("{\"ok\":false}") is null);

        // Runtime panel source: cosmetic cards never send; OptoTouch uses the momentary hold path.
        string? root = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "src", "Studio500.sln"))) { root = dir.FullName; break; }
        string root0() { for (var d0 = new DirectoryInfo(AppContext.BaseDirectory); d0 is not null; d0 = d0.Parent) if (File.Exists(Path.Combine(d0.FullName, "src", "Studio500.sln"))) return d0.FullName; return "."; }
        if (root is null) { C("Panel panel: source root found", false, AppContext.BaseDirectory); return; }
        var src = File.ReadAllText(Path.Combine(root, "src", "Studio500.Desktop", "OperatorStationWindow.cs"));
        int cs0 = src.IndexOf("Control CosmeticCard(", StringComparison.Ordinal), cs1 = src.IndexOf("Control OptoTouchCard(", StringComparison.Ordinal);
        var cosm = cs0 >= 0 && cs1 > cs0 ? src[cs0..cs1] : "";
        C("Panel panel: CosmeticCard exists and never calls Send(, Device( or any pointer press handler",
            cosm.Length > 0 && !cosm.Contains("Send(") && !cosm.Contains(".Device(") && !cosm.Contains("PointerPressed") && !cosm.Contains("PointerReleased") && !cosm.Contains("Click +="));
        C("Panel panel: cosmetic cards show the no PLC I/O badge", cosm.Contains("NoPlcIoBadge()") && SimOperator.NoPlcIo == "no PLC I/O");
        int os0 = cs1, os1 = src.IndexOf("SimOperatorCard? _optoCard", StringComparison.Ordinal);
        var opto = os0 >= 0 && os1 > os0 ? src[os0..os1] : "";
        C("Panel panel: the OptoTouch pad is press and hold through the momentary Send down / up path",
            opto.Contains("await Send(card, \"down\")") && opto.Contains("PointerReleased") && src.Contains("await Send(card, \"up\")"));
        C("Panel panel: [Space] hold ignores key repeat and releases on key up",
            src.Contains("if (_optoKey) return;   // key repeat") && src.Contains("void OptoKeyUp("));
        C("Panel panel: no two-hand / anti-tie-down logic was added", !src.Contains("AntiTieDown") && !src.Contains("RIGHT START"));
        C("Panel panel: E-stop shows RELEASED (NC=1) and PRESSED / TRIPPED (NC=0) on the EMERGENCY STOP plate",
            src.Contains("RELEASED (NC=1)") && src.Contains("PRESSED / TRIPPED (NC=0)") && src.Contains("EMERGENCY\\nSTOP"));
        // Operator Console UI fixes: mouse wheel scrolling, independent minimize, balanced column masonry layout.
        C("Operator Console scroll: ScrollViewer, body, cards, groups and group borders are hit-testable with Transparent background, AllowAutoHide = false, and wheel fallback",
            src.Contains("Background = Brushes.Transparent", StringComparison.Ordinal)
            && src.Contains("AllowAutoHide = false", StringComparison.Ordinal)
            && src.Contains("AddHandler(PointerWheelChangedEvent, OnWindowPointerWheelChanged", StringComparison.Ordinal)
            && src.Contains("NumericUpDown or ComboBox", StringComparison.Ordinal));
        var msw = File.ReadAllText(Path.Combine(root, "src", "Studio500.Desktop", "MachineSimWindow.cs"));
        C("Operator Console independent minimize: OpenStation uses independent Show() (no Show(this) owner), activates if already open, and closes on MachineSimWindow.Closed",
            !msw.Contains("_station.Show(this)", StringComparison.Ordinal)
            && msw.Contains("st.Show();", StringComparison.Ordinal)
            && msw.Contains("_station.Activate();", StringComparison.Ordinal)
            && msw.Contains("try { _station?.Close(); } catch { } _station = null;", StringComparison.Ordinal));
        var (colsWide, wWide) = Studio500.Desktop.MasonryPanel.ComputeColumns(1004, 5, 290, 420, 12);
        var (colsMed, wMed) = Studio500.Desktop.MasonryPanel.ComputeColumns(660, 5, 290, 420, 12);
        var (colsNarrow, wNarrow) = Studio500.Desktop.MasonryPanel.ComputeColumns(500, 5, 290, 420, 12);
        var (colsFew, wFew) = Studio500.Desktop.MasonryPanel.ComputeColumns(1004, 1, 290, 420, 12);
        C("Operator Console masonry columns: adapts to width (3 cols at 1004px, 2 at 660px, 1 at 500px) and caps single-group width at MaxColumnWidth",
            colsWide == 3 && wWide > 320 && wWide < 330 && colsMed == 2 && wMed > 320 && colsNarrow == 1 && colsFew == 1 && Math.Abs(wFew - 420) < 0.01,
            $"wide={colsWide}x{wWide:F1}, med={colsMed}x{wMed:F1}, narrow={colsNarrow}x{wNarrow:F1}, few={colsFew}x{wFew:F1}");
        var (colH, placements, totalH) = Studio500.Desktop.MasonryPanel.PackColumns(new double[] { 100, 240, 680, 310, 310 }, 3, 12);
        C("Operator Console masonry packing: 5 uneven groups pack into 3 balanced columns (4th under 1st, 5th under 2nd, total height = tallest group 680)",
            placements[0].Column == 0 && placements[1].Column == 1 && placements[2].Column == 2
            && placements[3].Column == 0 && Math.Abs(placements[3].Y - 112) < 0.01
            && placements[4].Column == 1 && Math.Abs(placements[4].Y - 252) < 0.01
            && Math.Abs(totalH - 680) < 0.01 && Math.Abs(colH[0] - 422) < 0.01 && Math.Abs(colH[1] - 562) < 0.01,
            $"total={totalH:F1}, colH=[{string.Join(",", colH.Select(x => x.ToString("F0")))}]");
        // Row groups (25 Dec 2026): operatorStation.groupLayouts { "<group>": "row" } draws that group full width below the columns.
        var rowDoc = SimJson.TryParse("""
            {"schema":"studio500.sim","version":1,"processor":"1766-L32BWA","devices":[],
             "operatorStation":{"title":"t","groupLayouts":{"Status":"row","Other":"column"},
              "items":[{"kind":"pilot","output":"B3:24/0","label":"A","group":"Status"},{"kind":"readout","output":"N7:11","label":"B","group":"status"}]}}
            """, out var rowErr);
        C("Row groups: groupLayouts parses and round-trips through the sim JSON",
            rowDoc?.OperatorStation?.GroupLayouts is { Count: 2 } gl && gl["Status"] == "row"
            && SimJson.TryParse(SimJson.Serialize(rowDoc), out _)?.OperatorStation?.GroupLayouts is { Count: 2 } gl2 && gl2["Status"] == "row",
            string.Join("; ", rowErr));
        C("Row groups: \"row\" matches the group name case-insensitively; \"column\", unknown groups and a missing map stay columns",
            rowDoc is not null && SimOperator.IsRowGroup(rowDoc, "Status") && SimOperator.IsRowGroup(rowDoc, "STATUS")
            && !SimOperator.IsRowGroup(rowDoc, "Other") && !SimOperator.IsRowGroup(rowDoc, "Nope")
            && !SimOperator.IsRowGroup(new SimDocument(), "Status"));
        var plainDoc = SimJson.TryParse("""{"schema":"studio500.sim","version":1,"processor":"1766-L32BWA","devices":[],"operatorStation":{"title":"t","items":[]}}""", out _);
        C("Row groups: a station without groupLayouts writes no groupLayouts key (older files unchanged)",
            plainDoc is not null && !SimJson.Serialize(plainDoc).Contains("groupLayouts", StringComparison.Ordinal));
        var osrc = File.ReadAllText(Path.Combine(root0(), "src", "Studio500.Desktop", "OperatorStationWindow.cs"));
        C("Row groups: row groups go to the full-width _rows panel under the masonry columns, read-only indicators use the compact row card, and the body keeps one ScrollViewer",
            osrc.Contains("if (SimOperator.IsRowGroup(_doc, group))", StringComparison.Ordinal)
            && osrc.Contains("_rows.Children.Add(new Border", StringComparison.Ordinal)
            && osrc.Contains("new EqualRowWrapPanel", StringComparison.Ordinal)
            && osrc.Contains("body.Children.Add(_groups); body.Children.Add(_rows); body.Children.Add(_io);", StringComparison.Ordinal)
            && osrc.Contains("RowIndicator(card)", StringComparison.Ordinal));
        int ri0 = osrc.IndexOf("Control RowIndicator(", StringComparison.Ordinal), ri1 = osrc.IndexOf("Control Card(SimOperatorCard card)", StringComparison.Ordinal);
        var ri = ri0 >= 0 && ri1 > ri0 ? osrc[ri0..ri1] : "";
        C("Row groups: the compact row indicator never calls Send( or a pointer press handler",
            ri.Length > 0 && !ri.Contains("Send(") && !ri.Contains("PointerPressed") && !ri.Contains("PointerReleased"));
        // Freeform layout (25 Dec 2026): operatorStation.layout { mode, gridSize, items { key: { x, y } } }.
        var flDoc = SimJson.TryParse("""
            {"schema":"studio500.sim","version":1,"processor":"1766-L32BWA","devices":[],
             "operatorStation":{"title":"t","layout":{"mode":"freeform","gridSize":12,
               "items":{"ctrl:pb1":{"x":24,"y":36},"group:Status":{"x":600,"y":480}}},"items":[]}}
            """, out var flErr);
        var flBack = flDoc is null ? null : SimJson.TryParse(SimJson.Serialize(flDoc), out _);
        C("Freeform layout: operatorStation.layout (mode, gridSize, items x/y) parses and round-trips through the sim JSON",
            flBack?.OperatorStation?.Layout is { } fl && fl.Mode == "freeform" && fl.GridSize == 12 && fl.Items is { Count: 2 } fi
            && fi["ctrl:pb1"].X == 24 && fi["ctrl:pb1"].Y == 36 && fi["group:Status"].X == 600 && fi["group:Status"].Y == 480
            && SimFreeform.IsFreeform(fl) && SimFreeform.GridSize(fl) == 12,
            string.Join("; ", flErr));
        C("Freeform layout: a station without layout loads in auto mode, writes no layout key, and validates like before",
            plainDoc is not null && plainDoc.OperatorStation?.Layout is null && !SimFreeform.IsFreeform(plainDoc.OperatorStation?.Layout)
            && !SimJson.Serialize(plainDoc).Contains("\"layout\"", StringComparison.Ordinal)
            && SimFreeform.GridSize(null) == 12);
        C("Freeform layout: snap to grid rounds to the nearest grid line (12)",
            SimFreeform.SnapToGrid(0, 12) == 0 && SimFreeform.SnapToGrid(5, 12) == 0 && SimFreeform.SnapToGrid(6, 12) == 12
            && SimFreeform.SnapToGrid(17, 12) == 12 && SimFreeform.SnapToGrid(19, 12) == 24 && SimFreeform.SnapToGrid(250.4, 12) == 252);
        C("Freeform layout: snap to grid clamps negative, NaN and infinite values to 0",
            SimFreeform.SnapToGrid(-1, 12) == 0 && SimFreeform.SnapToGrid(-500.5, 12) == 0 && SimFreeform.SnapToGrid(double.NaN, 12) == 0
            && SimFreeform.SnapToGrid(double.NegativeInfinity, 12) == 0 && SimFreeform.SnapToGrid(-3, 0) == 0);
        var norm = SimFreeform.Normalize(new SimOperatorLayout { Mode = "FREEFORM", GridSize = 0, Items = new() { ["a"] = new SimLayoutPoint { X = -20, Y = 31 } } });
        C("Freeform layout: normalize fixes the mode, the grid size and off-grid or negative positions",
            norm is { Mode: "freeform", GridSize: 12 } && norm.Items!["a"].X == 0 && norm.Items["a"].Y == 36 && SimFreeform.Normalize(null) is null
            && SimFreeform.Normalize(new SimOperatorLayout { Mode = "weird" })!.Mode == "auto");
        var reset = SimFreeform.ResetToAuto(flDoc?.OperatorStation?.Layout);
        C("Freeform layout: reset to auto clears the saved positions and sets mode auto",
            reset.Mode == "auto" && reset.Items is null && !SimFreeform.IsFreeform(reset) && reset.GridSize == 12);
        var kd = D();
        kd.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "momentary", Device = "pb1", Label = "START" });
        kd.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Label = "POWER ON", Style = "label" });
        kd.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "cosmetic", Label = "POWER ON", Style = "label" });
        kd.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "pilot", Output = "B3:0/2", Label = "M", Group = "Status" });
        var kc = SimOperator.Cards(kd, S, null, null);
        var kk = SimFreeform.CardKeys(kc);
        C("Freeform layout: stable item keys are ctrl:<device>, ctrl:<kind>:<label> with #2 for a repeat, and group:<name>",
            kk.Count == 4 && kk[0] == "ctrl:pb1" && kk[1] == "ctrl:cosmetic:POWER_ON" && kk[2] == "ctrl:cosmetic:POWER_ON#2"
            && kk[3] == "ctrl:pilot:B3:0/2" && SimFreeform.GroupKey(" Status ") == "group:Status" && kk.Distinct().Count() == 4,
            string.Join(", ", kk));
        var pm0 = SimFreeform.PlaceMissing(Array.Empty<(double, double, double, double)>(), 12, 12, 12);
        var pm1 = SimFreeform.PlaceMissing(new[] { (12.0, 12.0, 200.0, 100.0), (300.0, 240.0, 200.0, 90.0) }, 12, 12, 12);
        C("Freeform layout: an item added later with no saved position goes below every placed item, not on top at (0, 0)",
            pm0 == (12, 12) && pm1.X == 12 && pm1.Y == 348, $"{pm0} {pm1}");
        var tmpDir = Path.Combine(Path.GetTempPath(), "s500-freeform-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var jp = Path.Combine(tmpDir, "m.sim.json");
            File.WriteAllText(jp, SimJson.Serialize(kd));
            var before = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(jp))!.AsObject();
            SimFreeform.SaveLayoutToFile(jp, new SimOperatorLayout { Mode = "freeform", GridSize = 12, Items = new() { ["ctrl:pb1"] = new SimLayoutPoint { X = 48, Y = 60 } } });
            var after = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(jp))!.AsObject();
            var reloaded = SimJson.Load(jp, out var rlErr);
            bool othersSame = before.Where(kv => kv.Key != "operatorStation").All(kv => System.Text.Json.Nodes.JsonNode.DeepEquals(kv.Value, after[kv.Key]))
                && before.Select(kv => kv.Key).SequenceEqual(after.Select(kv => kv.Key));
            C("Freeform layout: saving the layout into a .sim.json keeps every other field and reloads as freeform",
                othersSame && reloaded?.OperatorStation?.Layout?.Items is { } si && si["ctrl:pb1"].X == 48 && si["ctrl:pb1"].Y == 60
                && reloaded.OperatorStation!.Items.Count == 4 && reloaded.Devices.Count == kd.Devices.Count, string.Join("; ", rlErr));
            var sp = Path.Combine(tmpDir, "m.s5s");
            SimJson.Save(kd, sp);
            var entriesBefore = Studio500.IO.S5Bin.Read(sp, Studio500.IO.S5Kind.Sim).Files.Select(f => f.Name).ToList();
            SimFreeform.SaveLayoutToFile(sp, reloaded!.OperatorStation!.Layout);
            var s5 = SimJson.Load(sp, out var s5Err);
            var entriesAfter = Studio500.IO.S5Bin.Read(sp, Studio500.IO.S5Kind.Sim).Files.Select(f => f.Name).ToList();
            C("Freeform layout: saving the layout into an S5BIN .s5s keeps its entries and reloads as freeform",
                s5?.OperatorStation?.Layout?.Items is { } s5i && s5i["ctrl:pb1"].X == 48 && entriesBefore.SequenceEqual(entriesAfter)
                && SimFreeform.Companion(sp) == jp && SimFreeform.Companion(jp) == sp, string.Join("; ", s5Err));
            SimFreeform.SaveLayoutToFile(sp, SimFreeform.ResetToAuto(s5!.OperatorStation!.Layout));
            var s5r = SimJson.Load(sp, out _);
            C("Freeform layout: a saved reset reloads in auto mode with no positions",
                s5r?.OperatorStation?.Layout is { Mode: "auto", Items: null });
        }
        finally { try { Directory.Delete(tmpDir, true); } catch (IOException) { } }
        var lsrc = File.ReadAllText(Path.Combine(root0(), "src", "Studio500.Desktop", "OperatorStationWindow.Layout.cs"));
        C("Freeform layout: Edit Layout is a toggle, Save Layout and Reset Layout exist, and editing swallows pointer press, move and release in the tunnel",
            lsrc.Contains("Content = \"Edit Layout\"", StringComparison.Ordinal) && lsrc.Contains("Content = \"Save Layout\"", StringComparison.Ordinal)
            && lsrc.Contains("Content = \"Reset Layout\"", StringComparison.Ordinal)
            && lsrc.Contains("PointerPressedEvent, OnLayoutPointerPressed, RoutingStrategies.Tunnel", StringComparison.Ordinal)
            && lsrc.Contains("PointerReleasedEvent, OnLayoutPointerReleased, RoutingStrategies.Tunnel", StringComparison.Ordinal)
            && !lsrc.Contains("Send(", StringComparison.Ordinal) && !lsrc.Contains('\u2014'));

        C("Operator Console layout: _groups uses MasonryPanel",
            src.Contains("readonly MasonryPanel _groups", StringComparison.Ordinal));
        var all = string.Join("\n", new[] { "Studio500.Desktop/MasonryPanel.cs", "Studio500.Desktop/OperatorStationWindow.cs", "Studio500.Desktop/MachineSimWindow.cs", "Studio500.Sim/SimOperator.cs", "Studio500.Sim/SimDocument.cs", "Studio500.Sim/SimValidator.cs" }.Select(f => File.ReadAllText(Path.Combine(root, "src", f))));
        C("Panel panel: no em dashes in the changed sources", !all.Contains('\u2014'));
    }
}
