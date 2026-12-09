// Copyright (c) Bartlow Enterprises. All rights reserved.
// Input behavior wizard (Dec 2026): a person picks an input from the program's real I/O (embedded and expansion slots) and says what drives it.
// These checks build each kind through SimBehaviors.Apply on the station A layout (1766-L32BWA + slots 1, 2, 3), run the generated devices and rules
// in the sim engine with deterministic time, and check the plain-language errors. No emulator, no network, no PLC.
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Ladder.Verify;

static class BehaviorChecks
{
    public static void Run(Action<string, bool, string> check, Action<string> Info)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        Info("Input behavior wizard: build, run, edit, remove and plain-language errors on the station A layout");
        SimIoLayout.TryFromJson("{\"catalog\": \"1766-L32BWA\", \"modules\": [{\"slot\": 1, \"catalog\": \"1762-IQ16\"}, {\"slot\": 2, \"catalog\": \"1762-OW16\"}, {\"slot\": 3, \"catalog\": \"1762-IQ16\"}]}", out var lay1a, out _);
        var exp = lay1a!.Expansion;
        SimDocument NewDoc() => new() { Processor = "1766-L32BWA" };
        SimChecks.Rig NewRig() { var r = new SimChecks.Rig("1766-L32BWA", exp); r.T.Add(7, SimFileTypes.N, 20); return r; }
        var rig0 = NewRig();
        SimBehaviorResult Apply(SimDocument d, SimBehavior b) => SimBehaviors.Apply(d, b, rig0.L, rig0.T);
        bool Err(SimBehaviorResult r, string part) => !r.Ok && r.Errors.Any(e => e.Contains(part, StringComparison.OrdinalIgnoreCase));
        // I:1/3 is slot 1 bit 3 (expansion), O:2/4 is slot 2 bit 4 (expansion output module), O:0/6 embedded

        // ---- kinds list ----
        C("behaviors: five kinds are offered (manual, follow, blink, pulse, step) with plain titles",
            SimBehaviors.Kinds.Select(k => k.Key).SequenceEqual(new[] { "manual", "follow", "blink", "pulse", "step" }) && SimBehaviors.Kinds.All(k => k.Title.Length > 10 && k.Help.Length > 30));

        // ---- manual ----
        {
            var d = NewDoc();
            var r = Apply(d, new SimBehavior { Kind = "manual", Input = "I:1/3", Label = "PART CYL EXT", OnStation = true });
            var pb = d.Devices.OfType<PushbuttonDevice>().FirstOrDefault();
            C("behaviors: manual switch on an expansion input (I:1/3, slot 1) makes one maintained pushbutton and an Operator Station control",
                r.Ok && pb is { Kind: "maintained", Input: "I:1/3" } && d.OperatorStation?.Items.Count == 1 && d.OperatorStation.Items[0].Device == pb.Id, string.Join("; ", r.Errors));
            var rg = NewRig(); rg.Load(d);
            C("behaviors: manual switch loads in the sim engine with no validator errors", rg.M is not null && !SimValidator.HasErrors(rg.Issues), string.Join("; ", rg.Issues.Select(i => i.ToString())));
            var d2 = NewDoc();
            var r2 = Apply(d2, new SimBehavior { Kind = "manual", Input = "I:0/9", Momentary = true, PulseMs = 300 });
            C("behaviors: momentary pushbutton keeps its hold time", r2.Ok && d2.Devices.OfType<PushbuttonDevice>().Single() is { Kind: "momentary", PulseMs: 300 });
        }

        // ---- follow with delays ----
        {
            var d = NewDoc();
            var r = Apply(d, new SimBehavior { Kind = "follow", Input = "I:1/3", Source = "O:2/4", DelayOnMs = 100, DelayOffMs = 200 });
            var rg = NewRig();
            bool loaded = r.Ok && rg.Load(d);
            C("behaviors: follow with an on delay and an off delay loads and validates", loaded && !SimValidator.HasErrors(rg.Issues), string.Join("; ", r.Errors.Concat(rg.Issues.Select(i => i.ToString()))));
            if (loaded)
            {
                int w = rg.L.InputIndex(1, 0), ow = rg.L.OutputIndex(2, 0);
                rg.Tick(2, 20);
                bool offAtStart = !rg.F.Bit(w, 3);
                rg.O.Set(ow, 4, true);
                rg.Tick(2, 25); bool stillOff = !rg.F.Bit(w, 3);       // 50 ms in
                rg.Tick(2, 40); bool nowOn = rg.F.Bit(w, 3);            // 130 ms in
                rg.O.Set(ow, 4, false);
                rg.Tick(2, 50); bool holdsOn = rg.F.Bit(w, 3);          // 100 ms after drop
                rg.Tick(2, 80); bool nowOff = !rg.F.Bit(w, 3);          // 260 ms after drop
                C("behaviors: follow turns on 100 ms after the output and off 200 ms after it drops", offAtStart && stillOff && nowOn && holdsOn && nowOff, $"{offAtStart} {stillOff} {nowOn} {holdsOn} {nowOff}");
            }
            var d2 = NewDoc();
            var r2 = Apply(d2, new SimBehavior { Kind = "follow", Input = "I:0/5", Source = "O:0/2", DelayOnMs = 0, DelayOffMs = 0, Invert = true });
            var rg2 = NewRig(); rg2.Load(d2);
            C("behaviors: follow with no delays is one rule; Invert follows the OFF state", r2.Ok && d2.Rules.Count == 1 && rg2.M is not null);
            if (rg2.M is not null)
            {
                int w = rg2.L.InputIndex(0, 0), ow = rg2.L.OutputIndex(0, 0);
                rg2.Tick(2, 5); bool on0 = rg2.F.Bit(w, 5);
                rg2.O.Set(ow, 2, true); rg2.Tick(2, 5); bool off1 = !rg2.F.Bit(w, 5);
                C("behaviors: inverted follow is on while the output is off and off while it is on", on0 && off1);
            }
        }

        // ---- blink ----
        {
            var d = NewDoc();
            var r = Apply(d, new SimBehavior { Kind = "blink", Input = "I:0/10", Source = "O:0/6", OnMs = 200, OffMs = 300 });
            var rg = NewRig(); bool ok = r.Ok && rg.Load(d);
            C("behaviors: blink only while an output is on builds three rules and validates", ok && d.Rules.Count == 3 && !SimValidator.HasErrors(rg.Issues), string.Join("; ", r.Errors.Concat(rg.Issues.Select(i => i.ToString()))));
            if (ok)
            {
                int w = rg.L.InputIndex(0, 0), ow = rg.L.OutputIndex(0, 0);
                rg.Tick(2, 100); bool idle = !rg.F.Bit(w, 10);
                rg.O.Set(ow, 6, true);
                var seen = new List<(int ms, bool on)>(); bool last = false;
                for (int t = 2; t <= 2400; t += 2) { rg.Tick(); bool v = rg.F.Bit(w, 10); if (v != last) { seen.Add((t, v)); last = v; } }
                int risings = seen.Count(s => s.on);
                // first on after ~300 ms, on ~200 ms, off ~300 ms, repeating
                bool timing = seen.Count >= 6 && Math.Abs(seen[0].ms - 300) <= 20 && Math.Abs(seen[1].ms - seen[0].ms - 200) <= 20 && Math.Abs(seen[2].ms - seen[1].ms - 300) <= 20;
                C("behaviors: blink is idle until the output comes on, then about 300 ms off, 200 ms on, repeating", idle && timing && risings >= 4, string.Join(",", seen.Take(6).Select(s => s.ms + (s.on ? "+" : "-"))));
                rg.Tick(2, 40);
                if (rg.F.Bit(w, 10)) rg.Tick(2, 120);
                rg.O.Set(ow, 6, false); rg.Tick(2, 150);
                C("behaviors: blink stops and the input is left off when the output drops", !rg.F.Bit(w, 10));
            }
            var d2 = NewDoc();
            var r2 = Apply(d2, new SimBehavior { Kind = "blink", Input = "I:0/11", OnMs = 100, OffMs = 100 });
            var rg2 = NewRig(); bool ok2 = r2.Ok && rg2.Load(d2);
            if (ok2)
            {
                int w = rg2.L.InputIndex(0, 0); int flips = 0; bool last = false;
                for (int t = 0; t < 1000; t += 2) { rg2.Tick(); bool v = rg2.F.Bit(w, 11); if (v != last) { flips++; last = v; } }
                C("behaviors: free-running blink (no trigger) keeps toggling", flips >= 8, flips.ToString());
            }
            else C("behaviors: free-running blink loads", false, string.Join("; ", r2.Errors));
        }

        // ---- pulse ----
        {
            var d = NewDoc();
            var r = Apply(d, new SimBehavior { Kind = "pulse", Input = "I:3/7", Source = "O:0/6", DelayOnMs = 100, PulseMs = 200 });
            var rg = NewRig(); bool ok = r.Ok && rg.Load(d);
            C("behaviors: pulse on a slot 3 input loads and validates", ok && !SimValidator.HasErrors(rg.Issues), string.Join("; ", r.Errors.Concat(rg.Issues.Select(i => i.ToString()))));
            if (ok)
            {
                int w = rg.L.InputIndex(3, 0), ow = rg.L.OutputIndex(0, 0);
                rg.Tick(2, 50); bool idle = !rg.F.Bit(w, 7);
                rg.O.Set(ow, 6, true);
                rg.Tick(2, 40); bool waiting = !rg.F.Bit(w, 7);           // 80 ms
                rg.Tick(2, 30); bool pulsing = rg.F.Bit(w, 7);            // 140 ms
                rg.Tick(2, 150); bool done = !rg.F.Bit(w, 7);             // 440 ms, trigger still on
                rg.Tick(2, 500); bool once = !rg.F.Bit(w, 7);
                rg.O.Set(ow, 6, false); rg.Tick(2, 50); rg.O.Set(ow, 6, true); rg.Tick(2, 90); bool again = rg.F.Bit(w, 7);
                C("behaviors: pulse waits 100 ms, stays on 200 ms, fires once per trigger and again on the next trigger", idle && waiting && pulsing && done && once && again, $"{idle} {waiting} {pulsing} {done} {once} {again}");
            }
        }

        // ---- step ----
        {
            var d = NewDoc();
            var r = Apply(d, new SimBehavior { Kind = "step", Input = "I:1/6", StepWord = "N7:3", StepValue = 5 });
            var rg = NewRig(); bool ok = r.Ok && rg.Load(d);
            C("behaviors: step (input on while N7:3 equals 5) loads and validates", ok && !SimValidator.HasErrors(rg.Issues), string.Join("; ", r.Errors.Concat(rg.Issues.Select(i => i.ToString()))));
            if (ok)
            {
                int w = rg.L.InputIndex(1, 0);
                rg.T.Files[(7, SimFileTypes.N)][3] = 4; rg.Tick(2, 5); bool no4 = !rg.F.Bit(w, 6);
                rg.T.Files[(7, SimFileTypes.N)][3] = 5; rg.Tick(2, 5); bool yes5 = rg.F.Bit(w, 6);
                rg.T.Files[(7, SimFileTypes.N)][3] = 6; rg.Tick(2, 5); bool no6 = !rg.F.Bit(w, 6);
                C("behaviors: step input is on only while the step number is exactly 5", no4 && yes5 && no6, $"{no4} {yes5} {no6}");
            }
        }

        // ---- edit, remove, save and load ----
        {
            var d = NewDoc();
            var r = Apply(d, new SimBehavior { Kind = "follow", Input = "I:1/3", Source = "O:2/4", DelayOnMs = 100 });
            string id = r.Behavior!.Id;
            var spec = d.Behaviors![0]; var edit = new SimBehavior { Id = id, Kind = "pulse", Input = "I:1/3", Source = "O:2/4", DelayOnMs = 50, PulseMs = 400 };
            var r2 = Apply(d, edit);
            C("behaviors: editing replaces the generated rules (follow becomes pulse) and keeps one behavior", r2.Ok && d.Behaviors!.Count == 1 && d.Behaviors[0].Kind == "pulse" && d.Rules.Count == 2 && d.Rules.All(x => x.Id.StartsWith(id + "-")));
            var json = SimJson.Serialize(d);
            var back = SimJson.TryParse(json, out var perr);
            C("behaviors: the behavior list survives save and load (JSON), with no hand editing", back?.Behaviors is { Count: 1 } && back.Behaviors[0].PulseMs == 400 && back.Behaviors[0].Items.Count == 2, string.Join("; ", perr));
            var rgb = NewRig(); C("behaviors: a reloaded sim runs", back is not null && rgb.Load(back) && !SimValidator.HasErrors(rgb.Issues));
            C("behaviors: Owner finds the behavior that made a rule", SimBehaviors.Owner(d, id + "-a")?.Id == id);
            bool removed = SimBehaviors.Remove(d, id);
            C("behaviors: Remove deletes the behavior and every rule and device it made", removed && d.Rules.Count == 0 && d.Devices.Count == 0 && d.Behaviors is null);
            var dm = NewDoc(); Apply(dm, new SimBehavior { Kind = "manual", Input = "I:0/9", OnStation = true });
            SimBehaviors.Remove(dm, dm.Behaviors![0].Id);
            C("behaviors: Remove also removes the Operator Station control of a manual switch", dm.Devices.Count == 0 && (dm.OperatorStation?.Items.Count ?? 0) == 0);
            var dn = NewDoc(); var a = Apply(dn, new SimBehavior { Kind = "manual", Input = "I:0/9" }); var b = Apply(dn, new SimBehavior { Kind = "manual", Input = "I:0/10" });
            C("behaviors: new behaviors get fresh ids (bh1, bh2)", a.Behavior?.Id == "bh1" && b.Behavior?.Id == "bh2");
        }

        // ---- plain-language errors ----
        {
            var d = NewDoc();
            Apply(d, new SimBehavior { Kind = "manual", Input = "I:0/9" });
            string before = SimJson.Serialize(d);
            var none = Apply(d, new SimBehavior { Kind = "manual", Input = "" });
            var outp = Apply(d, new SimBehavior { Kind = "manual", Input = "O:0/3" });
            var bad = Apply(d, new SimBehavior { Kind = "manual", Input = "I:9/3" });
            var dup = Apply(d, new SimBehavior { Kind = "follow", Input = "I:0/9", Source = "O:0/2" });
            var nosrc = Apply(d, new SimBehavior { Kind = "follow", Input = "I:0/10" });
            var self = Apply(d, new SimBehavior { Kind = "follow", Input = "I:0/10", Source = "I:0/10" });
            var big = Apply(d, new SimBehavior { Kind = "follow", Input = "I:0/10", Source = "O:0/2", DelayOnMs = 700000 });
            var fast = Apply(d, new SimBehavior { Kind = "blink", Input = "I:0/10", OnMs = 5, OffMs = 500 });
            var word = Apply(d, new SimBehavior { Kind = "step", Input = "I:0/10", StepWord = "B3:0/1", StepValue = 1 });
            var neg = Apply(d, new SimBehavior { Kind = "pulse", Input = "I:0/10", Source = "O:0/2", PulseMs = 0 });
            C("behaviors: no input picked says so in plain words", Err(none, "Pick the input"), string.Join("; ", none.Errors));
            C("behaviors: an output is refused as the driven input, saying the PLC drives it", Err(outp, "an output"), string.Join("; ", outp.Errors));
            C("behaviors: a slot the program does not have gives a plain message", Err(bad, "not an address this program has"), string.Join("; ", bad.Errors));
            C("behaviors: a second driver on one input names the first one", Err(dup, "already driven by") && Err(dup, "only one driver"), string.Join("; ", dup.Errors));
            C("behaviors: follow without a source asks for one", Err(nosrc, "Pick the PLC output or bit"), string.Join("; ", nosrc.Errors));
            C("behaviors: an input cannot follow itself", Err(self, "cannot follow itself"), string.Join("; ", self.Errors));
            C("behaviors: a delay over 10 minutes is refused with the limit", Err(big, "600000"), string.Join("; ", big.Errors));
            C("behaviors: blink times under 20 ms are refused", Err(fast, "at least 20 ms"), string.Join("; ", fast.Errors));
            C("behaviors: a step word that is a bit is refused", Err(word, "not a PLC data-table number"), string.Join("; ", word.Errors));
            C("behaviors: a pulse of 0 ms is refused", Err(neg, "more than 0 ms"), string.Join("; ", neg.Errors));
            C("behaviors: a refused behavior leaves the document exactly as it was", SimJson.Serialize(d) == before);
            C("behaviors: error text has no em dash and no JSON field paths",
                new[] { none, outp, bad, dup, nosrc, self, big, fast, word, neg }.SelectMany(x => x.Errors).All(e => !e.Contains('\u2014') && !e.Contains("when[") && !e.Contains("then[")));
        }

        // ---- descriptions and validator findings in plain language ----
        {
            var s = SimBehaviors.Describe(new SimBehavior { Kind = "follow", Input = "I:1/3", Source = "O:2/4", DelayOnMs = 500, DelayOffMs = 0 }, rig0.L);
            C("behaviors: description names the slot module and the delay in one sentence", s.Contains("slot 1 1762-IQ16") && s.Contains("after 500 ms") && s.Contains("slot 2 1762-OW16") && !s.Contains('\u2014'), s);
            var s2 = SimBehaviors.Describe(new SimBehavior { Kind = "blink", Input = "I:0/10", Source = "O:0/6", OnMs = 500, OffMs = 500 }, rig0.L);
            C("behaviors: blink description reads in plain English", s2.Contains("blinks only while O:0/6 is on") && s2.Contains("on for 500 ms, off for 500 ms"), s2);
            var doc = NewDoc(); doc.Rules.Add(new SimRule { Id = "r1", Name = "Rule 1", When = { new SimCondition { Address = "", Is = "on" } }, Then = { new SimAction { Address = "" } } });
            var issues = SimValidator.Validate(doc, rig0.L, rig0.T).Where(i => i.Severity == SimSeverity.Error).ToList();
            var plain = issues.Select(i => SimBehaviors.PlainIssue(i, doc)).ToList();
            C("behaviors: validator 'address is empty' becomes 'has no address picked yet' with the row", plain.Count >= 2 && plain.All(p => p.Contains("has no address picked yet") && !p.Contains("r1.when")) && plain.Any(p => p.Contains("WHEN row 1")) && plain.Any(p => p.Contains("THEN row 1")), string.Join(" | ", plain));
        }

        // ---- I/O module view (Machine Sim "I/O modules..." and the Operator Station panel) ----
        {
            var d = NewDoc();
            Apply(d, new SimBehavior { Kind = "manual", Input = "I:1/3", Label = "PART CYL EXT", OnStation = true });
            Apply(d, new SimBehavior { Kind = "follow", Input = "I:3/2", Source = "I:1/3", DelayOnMs = 100, DelayOffMs = 0 });
            var view = SimIoView.Build(d, rig0.L, rig0.T);
            C("io view: expansion input module has 16 input lamps, the output module 16 output lamps", view[1].Inputs.Count == 16 && view[1].Outputs.Count == 0 && view[2].Outputs.Count == 16 && view[2].Inputs.Count == 0);
            var l13 = view[1].Inputs.FirstOrDefault(x => x.Bit == 3);
            var l32 = view[3].Inputs.FirstOrDefault(x => x.Bit == 2);
            C("io view: an input lamp names its driver (switch device, or the rule that follows an output)", l13?.Driver == "PART CYL EXT" && l13.DriverDeviceId is not null && l32?.Driver is { } dr && dr.StartsWith("rule "), (l13?.Driver ?? "-") + " / " + (l32?.Driver ?? "-"));
            C("io view: an input nothing drives has no driver", view[1].Inputs.First(x => x.Bit == 5).Driver is null);
            var st = new Dictionary<string, string> { [l13!.DriverDeviceId!] = "Pressed" };
            C("io view: a switch driven input lamp is live from the device state; a rule driven input has no live value (no input image from the host)", SimIoView.InputValue(l13, st) == true && SimIoView.InputValue(l13, new Dictionary<string, string> { [l13.DriverDeviceId!] = "Released" }) == false && SimIoView.InputValue(l32!, st) is null);
            var outs = new SimHostOutputs("Run", true, new[] { new SimHostOutputSlot(2, "1762-OW16", new[] { new SimHostOutputWord(0, 6, "discrete", 16384) }) });
            var o14 = view[2].Outputs.First(x => x.Bit == 14); var o3 = view[2].Outputs.First(x => x.Bit == 3);
            C("io view: an output lamp reads the expansion word from /sim/outputs (O:2/14 on, O:2/3 off, missing word unknown)", SimIoView.OutputValue(o14, outs) == true && SimIoView.OutputValue(o3, outs) == false && SimIoView.OutputValue(view[0].Outputs.First(), outs) is null);
            C("io view: embedded I/O shows 20 inputs and the 1766 outputs as lamps, with the module title", view[0].Slot == 0 && view[0].Inputs.Count >= 16 && view[0].Title.Contains("1766-L32BWA"));
        }

        // ---- GET /io (Emulator 1.4.0) ----
        {
            const string json = "{\"ok\":true,\"catalog\":\"1766-L32BWA\",\"layoutSource\":\"SLC SLOT lines\",\"simLoaded\":true,\"slots\":[{\"Slot\":0,\"Catalog\":\"1766-L32BWA\",\"Embedded\":true,\"Inputs\":[{\"Dir\":\"I\",\"Address\":\"I:0.0\",\"Slot\":0,\"WordInSlot\":0,\"FlatWord\":0,\"Kind\":\"Discrete\",\"PointMask\":65535,\"Value\":5,\"ForceMask\":4,\"ForceValue\":4}],\"Outputs\":[{\"Dir\":\"O\",\"Address\":\"O:0.0\",\"Slot\":0,\"WordInSlot\":0,\"FlatWord\":0,\"Kind\":\"Discrete\",\"PointMask\":4095,\"Value\":2,\"ForceMask\":0,\"ForceValue\":0}]},{\"Slot\":1,\"Catalog\":\"1762-IQ16\",\"Embedded\":false,\"Inputs\":[{\"Dir\":\"I\",\"Address\":\"I:1.0\",\"Slot\":1,\"WordInSlot\":0,\"Kind\":\"Discrete\",\"Value\":8}],\"Outputs\":[]}]}";
            var io = SimOperator.ParseIo(json);
            var dv = SimIoView.Build(NewDoc(), rig0.L, rig0.T);
            var l = dv[1].Inputs.First(x => x.Bit == 3); var l0 = dv[0].Inputs.First(x => x.Bit == 2); var o1 = dv[0].Outputs.First(x => x.Bit == 1);
            C("GET /io: parsed into 3 words (PascalCase names, input and output, slot 0 and 1)", io is { SimLoaded: true } && io.Words.Count == 3, io?.Words.Count.ToString());
            C("GET /io: an expansion input lamp (I:1/3) reads the live I: word, an embedded one shows its force, an output reads O:", SimIoView.IoValue(l, io, out var f1) == true && !f1 && SimIoView.IoValue(l0, io, out var f0) == true && f0 && SimIoView.IoValue(o1, io, out _) == true);
            C("GET /io: a word the host does not list is unknown, and a body in another shape (an older emulator) gives null", SimIoView.IoValue(dv[2].Outputs.First(), io, out _) is null && SimOperator.ParseIo("{\"ok\":false,\"error\":\"not found\"}") is null && SimOperator.ParseIo("not json") is null);
        }
    }
}
