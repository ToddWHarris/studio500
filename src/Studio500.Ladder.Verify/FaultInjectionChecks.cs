// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.12.3 / Verify 1.2.15 (station A example only): a station-presence.sim.json.
// One maintained Operator Station toggle per presence input grouped Station 3, Station 2, Station 1; 500 ms cylinder feedback
// rules; a part missing override (stuckOff fault, id miss-...) per input that beats both the toggle and a rule; one owner per address.
// No emulator, no network. Sample files come from the repo when a root is given, otherwise from
// samples/ or sim-samples/ next to Verify (a flat suite install). Version checks read the source
// files when the repo is present, and the loaded assemblies when it is not.
using System.Security.Cryptography;
using Studio500.Core.Studio;
using Studio500.Desktop;
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Ladder.Verify;

static class FaultInjectionChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info, string? repoRoot)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d ?? "");
        var root = repoRoot ?? "";
        string Src(string rel) { var p = Path.Combine(root, "src", rel); return File.Exists(p) ? File.ReadAllText(p) : ""; }
        string? Smp(string f) => FindSample101Sample(root, f);

        Info("presence sim, address ownership, 500 ms cylinder feedback, part missing overrides");
        var logicSrc = Src("Studio500.Desktop/LogicRevision.cs");
        if (logicSrc.Length > 0)
            C("LogicRevision.Version is 1.12.3 or later", PunchListChecks.VersionAtLeast(logicSrc, "1.12.3"));
        else
            C("LogicRevision.Version is 1.12.3 or later", PunchListChecks.VersionNumberAtLeast(LogicRevision.Version, "1.12.3"), "assembly " + LogicRevision.Version + " (no repo source)");
        var verifySrc = Src("Studio500.Ladder.Verify/VerifyRevision.cs");
        if (verifySrc.Length > 0)
            C("VerifyRevision.Version is 1.2.15 or later", PunchListChecks.VersionAtLeast(verifySrc, "1.2.15"));
        else
            C("VerifyRevision.Version is 1.2.15 or later", PunchListChecks.VersionNumberAtLeast(VerifyRevision.Version, "1.2.15"), "assembly " + VerifyRevision.Version + " (no repo source)");

        var presencePath = Smp("SAMPLE-101-presence.sim.json");
        if (presencePath is null)
        {
            Info("- SKIP: sample SAMPLE-101-presence.sim.json exists not in the repo samples/SAMPLE-101 or next to Verify (samples/ or sim-samples/)");
            return;
        }
        C("sample SAMPLE-101-presence.sim.json exists", true, presencePath);

        string Hash(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
        var origPath = Smp("SAMPLE-101.sim.json");
        if (origPath is null)
        {
            Info("- SKIP: original SAMPLE-101.sim.json is untouched (sha256 c4a84930...) sibling sample not next to the presence file or in samples/sim-samples");
            return;
        }
        C("original SAMPLE-101.sim.json is untouched (sha256 c4a84930...)", Hash(origPath) == "c4a849309329807489533f9569c377f87e84022a14bf5b3d29dd85918430693d", Hash(origPath));

        var doc = SimJson.Load(presencePath, out var perr);
        C("presence sim loads", doc is not null, string.Join("; ", perr));
        if (doc is null) return;
        var ioPath = Smp("SAMPLE-101-io-config.json");
        if (ioPath is null)
        {
            Info("- SKIP: io-config parses sibling sample SAMPLE-101-io-config.json not next to the presence file or in samples/sim-samples");
            return;
        }
        C("io-config parses", SimIoLayout.TryFromJson(File.ReadAllText(ioPath), out var lay, out var lerr) && lay is not null, lerr);
        if (lay is null) return;
        var r = new SimChecks.Rig(lay.Catalog, lay.Expansion);
        r.T.Add(3, SimFileTypes.B, 128); r.T.Add(4, SimFileTypes.T, 100); r.T.Add(5, SimFileTypes.C, 20); r.T.Add(7, SimFileTypes.N, 20); // the station A program data table sizes (B3 up to element 98)
        var issues = SimValidator.Validate(doc, r.L, r.T);
        C("validator: no errors on the presence sim", !SimValidator.HasErrors(issues), string.Join("; ", issues.Where(i => i.Severity == SimSeverity.Error).Select(i => i.Message)));
        C("validator: no 'reads like a machine sensor' warning for the grouped toggles", !issues.Any(i => i.Message.Contains("machine sensor", StringComparison.OrdinalIgnoreCase)),
            string.Join("; ", issues.Where(i => i.Message.Contains("machine sensor", StringComparison.OrdinalIgnoreCase)).Select(i => i.Message)));

        // ---- spec lists (station A I/O list, the station A spec) ----
        var st1 = new[] { "I:1.0/0", "I:1.0/1", "I:1.0/2", "I:1.0/5" };
        var st2 = new[] { "I:0.0/4", "I:0.0/6", "I:0.0/7", "I:0.0/8", "I:0.0/11", "I:0.0/12", "I:0.0/13", "I:0.0/14" };
        var st3 = new[] { "I:1.0/8", "I:1.0/12", "I:1.0/11" };
        var all = st1.Concat(st2).Concat(st3).ToArray();
        (int, int) Key(string a) => SimAddress.TryResolve(a, r.L, r.T, out var x) ? (x.FlatWord, x.Bit) : (-1, -1);

        // ---- one owner ----
        var devOwners = new Dictionary<(int, int), List<string>>();
        foreach (var d in doc.Devices) foreach (var a in SimOperator.Inputs(d)) { var k = Key(a); if (k.Item1 >= 0) { if (!devOwners.TryGetValue(k, out var l)) devOwners[k] = l = new(); l.Add(d.Id); } }
        var ruleOwners = new Dictionary<(int, int), List<string>>();
        foreach (var ru in doc.Rules) foreach (var t in ru.Then) { var k = Key(t.Address); if (k.Item1 >= 0) { if (!ruleOwners.TryGetValue(k, out var l)) ruleOwners[k] = l = new(); l.Add(ru.Id); } }
        var bad = new List<string>();
        foreach (var a in all)
        {
            var k = Key(a);
            int nd = devOwners.TryGetValue(k, out var dl) ? dl.Count : 0, nr = ruleOwners.TryGetValue(k, out var rl) ? rl.Count : 0;
            if (nd != 1 || nr != 0) bad.Add($"{a}: devices {nd} rules {nr}");
        }
        C("each of the 15 presence addresses has exactly one owner, a maintained toggle device, and no rule drives it", bad.Count == 0, string.Join("; ", bad));
        C("the 15 presence devices are maintained pushbuttons", all.All(a => doc.Devices.OfType<PushbuttonDevice>().Count(d => d.Kind == "maintained" && SimOperator.Inputs(d).Any(x => Key(x) == Key(a))) == 1));
        var multi = devOwners.Where(x => x.Value.Count > 1).Select(x => x.Key + ":" + string.Join(",", x.Value)).ToList();
        C("no input bit has two devices", multi.Count == 0, string.Join("; ", multi));
        var rb = ruleOwners.Where(x => devOwners.ContainsKey(x.Key)).Select(x => x.Key + ":" + string.Join(",", x.Value)).ToList();
        C("no rule action drives a bit that a device also drives (single owner for every address)", rb.Count == 0, string.Join("; ", rb));
        C("I:0.1/2 rule ownership untouched", ruleOwners.ContainsKey(Key("I:0.1/2")) && !devOwners.ContainsKey(Key("I:0.1/2")));
        C("I:0.0/5 stays rule owned (no toggle: not in the spec list)", ruleOwners.ContainsKey(Key("I:0.0/5")) && !devOwners.ContainsKey(Key("I:0.0/5")));

        // ---- operator station layout ----
        var cards = SimOperator.Cards(doc, r.L, r.T);
        var groups = SimOperator.GroupCards(cards);
        C("group sizes ungrouped 4 (E-STOP, START, FIXTURE SELECT, KEY_RESET), ST3 3, ST2 8, ST1 4", string.Join(",", groups.Select(g => g.Cards.Count)) == "4,3,8,4", string.Join(",", groups.Select(g => g.Cards.Count)));
        var ungrouped = groups[0].Cards.SelectMany(c => c.Addresses).ToList();
        C("ungrouped controls keep E-STOP I:0/0, START I:0/1, FIXTURE I:0/15 + I:0.1/0, KEY_RESET I:0.1/1",
            new[] { "I:0/0", "I:0/1", "I:0/15", "I:0.1/0", "I:0.1/1" }.All(a => ungrouped.Any(u => u.Replace(".0/", "/") == a || u == a)), string.Join(",", ungrouped));
        C("grouped cards are all maintained toggles", groups.Skip(1).All(g => g.Cards.All(c => c.Kind == SimOperator.Maintained)));
        C("each group has the spec addresses", Eq(groups[3].Cards, st1) && Eq(groups[2].Cards, st2) && Eq(groups[1].Cards, st3), string.Join(" / ", groups.Skip(1).Select(g => string.Join(",", g.Cards.SelectMany(c => c.Addresses)))));
        bool Eq(List<SimOperatorCard> cs, string[] want) => cs.SelectMany(c => c.Addresses).Select(Key).OrderBy(x => x).SequenceEqual(want.Select(Key).OrderBy(x => x));
        C("window fit: 175% scale on a 1080 px work area (617 dip) caps a 900 high window and leaves a small one", SimOperator.FitHeight(900, 1080 / 1.75) < 617 && SimOperator.FitHeight(500, 1080 / 1.75) == 500 && SimOperator.FitHeight(900, 0) == 900);

        // ---- part missing list ----
        var pm = SimOperator.PartMissing(doc);
        C("part missing list has 23 entries: 15 presence + I:1.0/3, I:1.0/9 cylinder + I:0.0/3 light curtain + I:0.0/5, I:1.0/4, I:0.0/9, I:0.0/10, I:1.0/10", pm.Count == 23, pm.Count.ToString());
        C("every override is stuckOff and off in the file", doc.Faults.Where(SimOperator.IsPartMissing).All(f => !f.Enabled) && doc.Faults.Count(SimOperator.IsPartMissing) == 23);
        C("every fault target resolves to an input bit (the master has none)", doc.Faults.Where(f => f.Mode != "master").All(f => Key(f.Target).Item1 >= 0));
        C("Group round trips through Serialize and TryParse", SimJson.TryParse(SimJson.Serialize(doc), out _) is { } rt && rt.OperatorStation!.Items.Any(i => i.Group == "Station 3") && rt.Faults.Any(f => f.Group == "Machine"));
        var orig = SimJson.Load(origPath, out _);
        C("original file still loads and has no groups (older readers and files unchanged)", orig is not null && orig.OperatorStation!.Items.All(i => i.Group is null) && SimOperator.PartMissing(orig).Count == 0);
        var stj = SimOperator.ParseStatus("{\"state\":\"running\",\"devices\":[],\"faults\":[{\"id\":\"miss-i1-8\",\"name\":\"x\",\"active\":true},{\"id\":\"miss-i1-0\",\"name\":\"y\",\"active\":false}]}");
        C("/sim/status faults parse: active and inactive", stj is not null && stj.Faults["miss-i1-8"] && !stj.Faults["miss-i1-0"]);
        C("fault request body", SimOperator.FaultBody(true) == "{\"enabled\":true}" && SimOperator.FaultBody(false) == "{\"enabled\":false}");

        // ---- behaviour on the model ----
        C("rig loads the presence sim", r.Load(doc), string.Join("; ", r.Issues.Select(i => i.Message)));
        if (r.M is null) return;
        bool In(string a) { var k = Key(a); return r.F.Bit(k.Item1, k.Item2); }
        void Out(string a, bool on) { SimAddress.TryResolve(a, r.L, r.T, out var x); r.O.Set(x.FlatWord, x.Bit, on); }
        r.Tick(2, 10);
        C("light curtain I:0.0/3 reads clear (1) with nothing pressed, E-stop I:0.0/0 reads 1", In("I:0.0/3") && In("I:0.0/0"));
        C("all 15 presence inputs start OFF", all.All(a => !In(a)));
        foreach (var a in all) { var d = doc.Devices.OfType<PushbuttonDevice>().First(x => SimOperator.Inputs(x).Any(i => Key(i) == Key(a))); r.M.SetPressed(d.Id, true); }
        r.Tick(2, 10);
        C("toggles ON: all 15 presence inputs read ON", all.All(In), string.Join(",", all.Where(a => !In(a))));
        r.M.SetFaultEnabled("miss-i0-4", true); r.M.SetFaultEnabled("miss-i1-11", true); r.Tick(2, 10);
        C("part missing override wins over the toggle: I:0.0/4 and I:1.0/11 read OFF while their toggles are ON, the other 13 stay ON", !In("I:0.0/4") && !In("I:1.0/11") && all.Where(a => a is not "I:0.0/4" and not "I:1.0/11").All(In));
        r.M.SetFaultEnabled("miss-i0-4", false); r.M.SetFaultEnabled("miss-i1-11", false); r.Tick(2, 10);
        C("clearing the overrides gives control back to the toggles", all.All(In));
        foreach (var d in doc.Devices.OfType<PushbuttonDevice>().Where(x => all.Any(a => SimOperator.Inputs(x).Any(i => Key(i) == Key(a))))) r.M.SetPressed(d.Id, false);
        r.Tick(2, 10);
        C("toggles OFF: the inputs read OFF again", all.All(a => !In(a)));

        // cylinder feedback, 500 ms travel
        foreach (var (adv, ret, ext) in new[] { ("O:2.0/0", "O:2.0/1", "I:1.0/3"), ("O:2.0/8", "O:2.0/9", "I:1.0/9") })
        {
            void Ms(int ms) => r.Tick(2, ms / 2);
            Out(ret, false); Out(adv, true); Ms(200);
            bool at200 = In(ext); Ms(280); bool at480 = In(ext); Ms(40); bool at520 = In(ext); Ms(1000);
            C($"{adv} ADV: {ext} still OFF at 200 ms and 480 ms, ON by 520 ms, stays ON", !at200 && !at480 && at520 && In(ext), $"200ms {at200} 480ms {at480} 520ms {at520}");
            Out(adv, false); Out(ret, true); Ms(200);
            bool r200 = In(ext); Ms(200); bool r400 = In(ext); Ms(200); bool r600 = In(ext);
            C($"{ret} RET: {ext} still ON at 200 ms and 400 ms, OFF by 600 ms", r200 && r400 && !r600, $"200ms {r200} 400ms {r400} 600ms {r600}");
            Out(ret, false);
        }
        Out("O:2.0/0", true); r.Tick(2, 400);
        r.M.SetFaultEnabled("miss-i1-3", true); r.Tick(2, 10);
        C("override on I:1.0/3 makes the PLC see 'cylinder not extended' although the rule has extended it", !In("I:1.0/3"));
        r.M.SetFaultEnabled("miss-i1-3", false); r.Tick(2, 10);
        C("clearing it, the rule drives I:1.0/3 again", In("I:1.0/3")); Out("O:2.0/0", false);
        r.M.SetFaultEnabled("miss-i0-3", true); r.Tick(2, 10);
        C("override on I:0.0/3 reads the light curtain blocked (0)", !In("I:0.0/3"));
        r.M.SetFaultEnabled("miss-i0-3", false); r.Tick(2, 10);
        C("and clear again", In("I:0.0/3"));

        // ---- Fault injection: stuck ON, stuck OFF, master fault enable ----
        var rows = SimOperator.FaultRows(doc);
        C("fault window rows: 23 inputs, each with a stuck ON and a stuck OFF fault", rows.Count == 23 && rows.All(x => x.OffId is not null && x.OnId is not null), rows.Count.ToString());
        C("fault window rows include the SENSOR STATUS lamps I:0.0/4, 5, 6 (JOB-B)", new[] { "I:0.0/4", "I:0.0/5", "I:0.0/6" }.All(a => rows.Any(x => x.Label.StartsWith(a + " "))));
        C("file has exactly one master fault 'fault-enable', on in the file; the stuck faults are all off in the file", SimOperator.FaultMasterId(doc) == "fault-enable" && doc.Faults.Single(f => f.Mode == "master").Enabled && doc.Faults.Where(f => f.Mode != "master").All(f => !f.Enabled));
        C("stuckOn ids start with on-, 23 of them, all stuckOn", doc.Faults.Count(f => f.Id.StartsWith("on-")) == 23 && doc.Faults.Where(f => f.Id.StartsWith("on-")).All(f => f.Mode == "stuckOn"));
        C("older sim with a stuck fault and no master: no master id, no rows (older files unchanged)", orig is not null && SimOperator.FaultMasterId(orig) is null && SimOperator.FaultRows(orig).Count == 0);
        var mst = SimOperator.ParseStatus("{\"state\":\"running\",\"devices\":[],\"faults\":[{\"id\":\"fault-enable\",\"name\":\"m\",\"active\":true}]}");
        C("/sim/status lists the master like any fault", mst is not null && mst.Faults["fault-enable"]);
        C("master armed at load; ActiveFaultCount does not count the master", r.M.FaultsArmed && r.M.HasFaultMaster && r.M.ActiveFaultCount == 0 && r.M.FaultStates().Any(f => f.Id == "fault-enable" && f.Active));
        // stuck ON: the PLC sees the input ON with its toggle OFF and no rule driving it
        C("I:0.0/7 starts OFF (toggle off)", !In("I:0.0/7"));
        r.M.SetFaultEnabled("on-i0-7", true); r.Tick(2, 10);
        C("stuck ON: I:0.0/7 reads ON with the toggle OFF", In("I:0.0/7"));
        var tg = doc.Devices.OfType<PushbuttonDevice>().First(x => SimOperator.Inputs(x).Any(i => Key(i) == Key("I:0.0/7")));
        r.M.SetPressed(tg.Id, true); r.Tick(2, 10);
        C("stuck ON stays ON with the toggle ON", In("I:0.0/7"));
        r.M.SetFaultEnabled("miss-i0-7", true); r.Tick(2, 10);
        C("stuck OFF and stuck ON on the same input: OFF wins", !In("I:0.0/7"));
        r.M.SetFaultEnabled("miss-i0-7", false); r.Tick(2, 10);
        C("clearing stuck OFF leaves stuck ON in charge", In("I:0.0/7"));
        r.M.SetFaultEnabled("on-i0-7", false); r.M.SetPressed(tg.Id, false); r.Tick(2, 10);
        C("everything cleared: I:0.0/7 OFF again", !In("I:0.0/7"));
        // faults after rules: stuck ON on a rule driven input (cylinder extended input with the output off), stuck OFF on a rule driven ON one
        Out("O:2.0/1", true); r.Tick(2, 400); Out("O:2.0/1", false); r.Tick(2, 10); // retract: the earlier cylinder test left I:1.0/3 latched ON
        C("I:1.0/3 is OFF before the stuck ON test", !In("I:1.0/3"));
        r.M.SetFaultEnabled("on-i1-3", true); r.Tick(2, 10);
        C("stuck ON beats a rule: I:1.0/3 reads ON with O:2.0/0 off", In("I:1.0/3"));
        r.M.SetFaultEnabled("on-i1-3", false); r.Tick(2, 10);
        C("and goes back to the rule (OFF)", !In("I:1.0/3"));
        // master
        r.M.SetFaultEnabled("on-i0-7", true); r.M.SetFaultEnabled("miss-i0-4", true); r.M.SetFaultEnabled("on-i1-3", true); r.Tick(2, 10);
        C("three faults on: ActiveFaultCount 3", r.M.ActiveFaultCount == 3 && In("I:0.0/7") && !In("I:0.0/4") && In("I:1.0/3"), r.M.ActiveFaultCount.ToString());
        r.M.SetFaultEnabled("fault-enable", false); r.Tick(2, 10);
        C("master OFF: every fault ignored and cleared at once (I:0.0/7 OFF, I:1.0/3 OFF), none left active", !In("I:0.0/7") && !In("I:1.0/3") && r.M.ActiveFaultCount == 0 && !r.M.FaultsArmed && r.M.FaultStates().All(f => !f.Active));
        C("master OFF: arming a fault is refused", !r.M.SetFaultEnabled("on-i0-7", true) && !r.M.FaultStates().First(f => f.Id == "on-i0-7").Active);
        r.M.SetFaultEnabled("fault-enable", true); r.Tick(2, 10);
        C("master back ON: nothing comes back, all boxes stay cleared", r.M.FaultsArmed && r.M.ActiveFaultCount == 0 && !In("I:0.0/7") && !In("I:1.0/3") && In("I:0.0/3"));
        r.M.SetFaultEnabled("on-i0-7", true); r.Tick(2, 10);
        C("faults work again after re-arming", In("I:0.0/7")); r.M.SetFaultEnabled("on-i0-7", false); r.Tick(2, 10);
        // a master off in the file: faults ignored from the start
        var cp = SimJson.TryParse(SimJson.Serialize(doc), out _);
        if (cp is not null)
        {
            cp.Faults.Single(f => f.Mode == "master").Enabled = false; cp.Faults.First(f => f.Id == "on-i0-7").Enabled = true;
            var r2 = new SimChecks.Rig(lay.Catalog, lay.Expansion);
            r2.T.Add(3, SimFileTypes.B, 128); r2.T.Add(4, SimFileTypes.T, 100); r2.T.Add(5, SimFileTypes.C, 20); r2.T.Add(7, SimFileTypes.N, 20);
            bool ok2 = r2.Load(cp);
            if (ok2) r2.Tick(2, 10);
            var k7 = Key("I:0.0/7");
            C("master off in the file: a fault that is on in the file is ignored", ok2 && !r2.F.Bit(k7.Item1, k7.Item2) && r2.M!.ActiveFaultCount == 1 && !r2.M.FaultsArmed);
        }
        // I:1.0/10 etc untouched by this change
        C("I:1.0/4 (vacuum feedback) is still rule driven and not toggled", ruleOwners.ContainsKey(Key("I:1.0/4")) && !devOwners.ContainsKey(Key("I:1.0/4")));

        // ---- Atlas OK pulse: Atlas OK pulse variant (separate file; the presence sim is unchanged) ----
        C("presence sim sha256 is still the earlier presence file", Hash(presencePath) == "787ea13c9b84bc2eb9a815858bd555bfa03d973076c7197473b01a698ee9c713");
        var pulsePath = Smp("SAMPLE-101-presence-atlaspulse.sim.json");
        if (pulsePath is null)
        {
            Info("- SKIP: atlas-pulse sim loads sibling sample SAMPLE-101-presence-atlaspulse.sim.json not next to the presence file or in samples/sim-samples");
            return;
        }
        var pulse = SimJson.Load(pulsePath, out var pulErr);
        C("atlas-pulse sim loads", pulse is not null, string.Join("; ", pulErr ?? new List<string>()));
        if (pulse is null) return;
        var rp = new SimChecks.Rig(lay.Catalog, lay.Expansion);
        rp.T.Add(3, SimFileTypes.B, 128); rp.T.Add(4, SimFileTypes.T, 100); rp.T.Add(5, SimFileTypes.C, 20); rp.T.Add(7, SimFileTypes.N, 20);
        var pissues = SimValidator.Validate(pulse, rp.L, rp.T);
        C("validator: no errors on the atlas-pulse sim", !SimValidator.HasErrors(pissues), string.Join("; ", pissues.Where(i => i.Severity == SimSeverity.Error).Select(i => i.Message)));
        string[] pulseIds = pulse.Rules.Select(x => x.Id).ToArray();
        C("atlas-pulse replaced r-o08-atlas-ok with pulse-on and pulse-off; cleanup and r-o09 kept",
            pulseIds.Contains("r-o08-atlas-ok-pulse-on") && pulseIds.Contains("r-o08-atlas-ok-pulse-off")
            && pulseIds.Contains("r-o08-atlas-ok-off") && pulseIds.Contains("r-o09-atlas-ok")
            && !pulseIds.Contains("r-o08-atlas-ok"));
        C("presence sim still has the one-shot latch and no pulse rules",
            doc.Rules.Any(x => x.Id == "r-o08-atlas-ok") && doc.Rules.All(x => !x.Id.StartsWith("r-o08-atlas-ok-pulse")));
        C("rig loads the atlas-pulse sim", rp.Load(pulse), string.Join("; ", rp.Issues.Select(i => i.Message)));
        if (rp.M is null) return;
        bool Pin(string a) { var k = Key(a); return rp.F.Bit(k.Item1, k.Item2); }
        void Pout(string a, bool on) { SimAddress.TryResolve(a, rp.L, rp.T, out var x); rp.O.Set(x.FlatWord, x.Bit, on); }
        rp.Tick(2, 10);
        C("atlas-pulse: I:0.1/2 starts OFF", !Pin("I:0.1/2"));
        Pout("O:0/8", true);
        var edges = new List<(int Ms, bool On)>();
        bool last = Pin("I:0.1/2");
        int elapsed = 0;
        for (int i = 0; i < 400; i++)
        {
            rp.Tick(1, 10); elapsed += 10;
            bool now = Pin("I:0.1/2");
            if (now != last) { edges.Add((elapsed, now)); last = now; }
        }
        string eg = string.Join(", ", edges.Select(e => (e.On ? "rise" : "fall") + "@" + e.Ms));
        C("while O:0/8 is on, I:0.1/2 rises and falls at least four times (two full pulses, enough for C5:1 preset 2 and C5:0 preset 4)", edges.Count >= 8, eg);
        bool timing = edges.Count >= 4
            && Math.Abs(edges[0].Ms - 500) <= 30 && edges[0].On
            && Math.Abs((edges[1].Ms - edges[0].Ms) - 500) <= 30 && !edges[1].On
            && Math.Abs((edges[2].Ms - edges[1].Ms) - 500) <= 30 && edges[2].On
            && Math.Abs((edges[3].Ms - edges[2].Ms) - 500) <= 30 && !edges[3].On;
        C("pulse timing is about 500 ms on and 500 ms off (first rise ~500 ms after O:0/8 on, then 500/500; tolerance 30 ms)", timing, eg);
        // stop the oscillator: drop O:0/8 while I:0.1/2 is ON (after a rise)
        Pout("O:0/8", false);
        // run until I:0.1/2 is ON so cleanup has something to drop, or start from a known ON
        if (!Pin("I:0.1/2")) { Pout("O:0/8", true); for (int i = 0; i < 80 && !Pin("I:0.1/2"); i++) rp.Tick(1, 10); Pout("O:0/8", false); }
        C("I:0.1/2 is ON when O:0/8 is dropped, so cleanup can unlatch it", Pin("I:0.1/2"));
        int offMs = 0; bool still = true;
        for (int i = 0; i < 40; i++) { rp.Tick(1, 10); offMs += 10; if (!Pin("I:0.1/2")) { still = false; break; } }
        C("r-o08-atlas-ok-off still drops I:0.1/2 about 200 ms after O:0/8 goes off (O:0/9 off)", !still && offMs >= 200 && offMs <= 250, "unlatch at " + offMs + " ms");
        Pout("O:0/9", true);
        int on9 = 0; bool got = false;
        for (int i = 0; i < 60; i++) { rp.Tick(1, 10); on9 += 10; if (Pin("I:0.1/2")) { got = true; break; } }
        C("r-o09-atlas-ok still latches I:0.1/2 after about 400 ms with O:0/9 on and O:0/8 off (second tighten, C5:2 preset 1)", got && on9 >= 400 && on9 <= 450, "latch at " + on9 + " ms");
    }

    /// <summary>
    /// Locates a a station sample: the repo samples/a station folder when a repo root is given,
    /// otherwise samples/ or sim-samples/ next to Verify (a flat suite install).
    /// </summary>
    public static string? FindSample101Sample(string? repoRoot, string fileName, string? baseDir = null)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(repoRoot))
            names.Add(Path.Combine(repoRoot, "samples", "SAMPLE-101", fileName));
        var dir = baseDir ?? AppContext.BaseDirectory;
        foreach (var rel in new[]
        {
            Path.Combine("samples", "SAMPLE-101", fileName),
            Path.Combine("samples", fileName),
            Path.Combine("sim-samples", "SAMPLE-101", fileName),
            Path.Combine("sim-samples", fileName),
        })
            names.Add(Path.Combine(dir, rel));
        return names.FirstOrDefault(File.Exists);
    }
}
