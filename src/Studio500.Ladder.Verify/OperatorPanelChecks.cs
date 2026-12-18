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
        List<SimIssue> V(Action<SimDocument> f) { var d = D(); f(d); return SimValidator.Validate(d, S, null); }
        static bool Ok(List<SimIssue> i) => !SimValidator.HasErrors(i);
        static bool Err(List<SimIssue> i, string s) => i.Any(x => x.Severity == SimSeverity.Error && x.Message.Contains(s, StringComparison.OrdinalIgnoreCase));

        C("Panel kinds: existing kinds unchanged and cosmetic added",
            SimOperator.Kinds.SequenceEqual(new[] { "momentary", "maintained", "estop", "selector2", "selector3", "selector", "pilot", "cosmetic" }));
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
            Err(V(d => d.OperatorStation!.Items.Add(new SimOperatorItem { Kind = "twohand", Device = "pb1" })), "or cosmetic"));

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

        // Runtime panel source: cosmetic cards never send; OptoTouch uses the momentary hold path.
        string? root = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "src", "Studio500.sln"))) { root = dir.FullName; break; }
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
        var all = string.Join("\n", new[] { "Studio500.Desktop/OperatorStationWindow.cs", "Studio500.Sim/SimOperator.cs", "Studio500.Sim/SimDocument.cs", "Studio500.Sim/SimValidator.cs" }.Select(f => File.ReadAllText(Path.Combine(root, "src", f))));
        C("Panel panel: no em dashes in the changed sources", !all.Contains('\u2014'));
    }
}
