// Copyright (c) Bartlow Enterprises. All rights reserved.
// MicroLogix 1400 model, the suite side (11/24/2026): 1766 catalogs in Studio500.Sim, embedded analog per 1766-RM001J,
// the host identity guard (mocked identities, no emulator), and the Logic catalog number plus NAME.controller.json.
// the team's 1766 processor model is not needed for any of these. Files only under the Verify out folder.
using Studio500.Sim;
using Studio500.Sim.Contracts;

namespace Studio500.Ladder.Verify;

public static class Ml1400Checks
{
    static string? Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "Studio500.Sim"))) d = d.Parent;
        return d?.FullName;
    }

    public static void Run(Action<string, bool, string> check, Action<string> info, string outDir)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        var tbl = new SimChecks.Rig().T;

        // ---------- catalogs and embedded I/O ----------
        var all1400 = SimIoLayout.Catalogs1400.Concat(SimIoLayout.Catalogs1400Analog).ToArray();
        C("1400 Sim: all six 1766-L32 catalogs build; slot 0 is 8 input and 6 output words (ML1400 Series B exports SCAN_IN 8 SCAN_OUT 6; from RSLogix exports, not real-PLC verified)",
            all1400.All(c => SimIoLayout.TryCreate(c, null, out var l, out _) && l!.Inputs.Length == 8 && l.Outputs.Length == 6 && l.Family == "1766" && l.MaxSlot == 7),
            string.Join(", ", all1400));
        var L = SimIoLayout.Create("1766-L32BWA");
        var LA = SimIoLayout.Create("1766-L32BWAA");
        string? E(SimIoLayout l, string a) => SimAddress.TryResolve(a, l, tbl, out _, out var e) ? null : e;
        C("1400 Sim: 20 DI resolve, I:0/0 to I:0/15 and I:0.1/0 to I:0.1/3 (1766-UM001P lines 512-514; 1766-RM001J lines 1358-1362)",
            Enumerable.Range(0, 16).All(b => E(L, $"I:0/{b}") is null) && Enumerable.Range(0, 4).All(b => E(L, $"I:0.1/{b}") is null));
        C("1400 Sim: I:0.1/4 and O:0/12 are refused (no terminal)", E(L, "I:0.1/4") is not null && E(L, "O:0/12") is not null, E(L, "I:0.1/4") ?? "");
        C("1400 Sim: 12 DO resolve, O:0/0 to O:0/11 (1766-UM001P lines 560-580)", Enumerable.Range(0, 12).All(b => E(L, $"O:0/{b}") is null));
        C("1400 Sim: I:0/17 is folded to I:0.1/1 (bit above 15 runs into word 1)",
            SimAddress.TryResolve("I:0/17", L, null, out var a17) && a17.Text == "I:0.1/1" && a17.FlatWord == 1 && a17.Bit == 1, a17.Text ?? "");
        C("1400 Sim: reserved I:0.2, I:0.3, O:0.1, O:0.2, O:0.3 are refused on every 1766 catalog",
            new[] { L, LA }.All(l => new[] { "I:0.2", "I:0.3/0", "O:0.1/0", "O:0.2", "O:0.3" }.All(a => E(l, a) is not null)));
        string eNoAi = E(L, "I:0.4") ?? "", eNoAo = E(L, "O:0.4") ?? "";
        C("1400 Sim: on 1766-L32BWA (no embedded analog) I:0.4 and O:0.4 are refused with a clear message",
            eNoAi.Contains("no embedded analog inputs on 1766-L32BWA") && eNoAo.Contains("no embedded analog outputs on 1766-L32BWA") && !eNoAi.Contains("not described"), eNoAi + " | " + eNoAo);
        C("1400 Sim: on 1766-L32BWAA I:0.4 to I:0.7 are analog input words 0 to 4095 (1766-RM001J lines 1450-1451; 1766-UM001P lines 6568-6570)",
            Enumerable.Range(4, 4).All(w => SimAddress.TryResolve($"I:0.{w}", LA, null, out var a) && a.Kind == SimAddrKind.InputWord && a.FlatWord == w
                && LA.Inputs[w].Kind == SimWordKind.Analog && LA.Inputs[w].RawMin == 0 && LA.Inputs[w].RawMax == 4095 && LA.Inputs[w].RangeKnown));
        C("1400 Sim: on 1766-L32BWAA O:0.4 and O:0.5 are analog output words 0 to 4095 (1766-RM001J lines 1518-1520; 1766-UM001P lines 6592-6596)",
            Enumerable.Range(4, 2).All(w => SimAddress.TryResolve($"O:0.{w}", LA, null, out var a) && a.Kind == SimAddrKind.OutputWord && a.FlatWord == w
                && LA.Outputs[w].RawMax == 4095) && E(LA, "O:0.6") is not null && E(LA, "I:0.8") is not null && E(LA, "I:0.4/0") is not null);
        int Count(SimIoLayout l, SimPickKind k, SimPickList li) => SimPicker.Options(l, k, li, default, null, null, null).Count;
        C("1400 address dropdown: 1766-L32BWAA offers 20 DI, 12 DO, 4 AI words and 2 AO words; 1766-L32BWA offers 20, 12, 0, 0",
            Count(LA, SimPickKind.InputBit, SimPickList.Inputs) == 20 && Count(LA, SimPickKind.OutputBit, SimPickList.Outputs) == 12
            && Count(LA, SimPickKind.InputWord, SimPickList.Inputs) == 4 && Count(LA, SimPickKind.OutputWord, SimPickList.Outputs) == 2
            && Count(L, SimPickKind.InputBit, SimPickList.Inputs) == 20 && Count(L, SimPickKind.OutputBit, SimPickList.Outputs) == 12
            && Count(L, SimPickKind.InputWord, SimPickList.Inputs) == 0 && Count(L, SimPickKind.OutputWord, SimPickList.Outputs) == 0);
        var groups = SimPicker.Options(LA, SimPickKind.InputBit, SimPickList.Inputs, default, null, null, null);
        C("1400 address dropdown: slot 0 heading names the 1400 catalog",
            groups.All(o => o.Group == "Slot 0 embedded (1766-L32BWAA)"), groups.FirstOrDefault()?.Group ?? "");

        // ---------- expansion ----------
        var iq16 = new SimExpansionModule(1, "1762-IQ16");
        var seven = Enumerable.Range(1, 7).Select(s => iq16 with { Slot = s }).ToArray();
        C("1400 Sim: 7 expansion modules accepted; I:7/15 resolves (1766-UM001P line 616; 1766-RM001J line 900)",
            SimIoLayout.TryCreate("1766-L32BXB", seven, out var L7, out var e7) && E(L7!, "I:7/15") is null, e7 ?? "");
        C("1400 Sim: an eighth module is refused with the 7 module limit",
            !SimIoLayout.TryCreate("1766-L32BXB", Enumerable.Range(1, 8).Select(s => iq16 with { Slot = s }).ToArray(), out _, out var e8) && e8!.Contains("at most 7") && e8.Contains("1766-UM001P line 616"), e8 ?? "");
        string e9 = E(L7 ?? L, "I:8/0") ?? "";
        C("1400 Sim: slot 8 address is refused with the 1400 slot range", e9.Contains("slots 1 to 7") && e9.Contains("1766-RM001J"), e9);
        C("1100 Sim: slot 5 address still names the 1100 range (slots 1 to 4)",
            (E(SimIoLayout.Create("1763-L16BWA"), "I:5/0") ?? "").Contains("slots 1 to 4"));
        if (Studio500.Expansion.ExpansionCatalog.TryLoad(out var xcat, out _) && xcat is not null)
        {
            var only1100 = xcat.Modules.FirstOrDefault(m => m.SupportedOn.Count > 0 && !m.SupportedOn.Contains("1766"));
            if (only1100 is null) info("- INFO: every expansion catalog module lists bulletin 1766, so the not-listed refusal has no live case");
            else C($"1400 Sim: {only1100.Catalog} (not listed for 1766) is refused on a 1766 layout",
                !SimIoLayout.TryCreate("1766-L32BWA", new[] { new SimExpansionModule(1, only1100.Catalog) }, out _, out var eo) && eo!.Contains("not listed for bulletin 1766"), eo ?? "");
            var refused = xcat.CardsAvailable("1766").Where(m => !SimIoLayout.TryCreate("1766-L32BWAA", new[] { new SimExpansionModule(1, m.Catalog) }, out _, out _)).Select(m => m.Catalog).ToList();
            C("1400 Sim: every card Current Cards Available offers for 1766 is accepted in slot 1", refused.Count == 0, string.Join(", ", refused));
        }

        // ---------- analog devices on the embedded channels ----------
        {
            static SimDocument D(string proc, params SimDevice[] devs) { var d = new SimDocument { Processor = proc }; d.Devices.AddRange(devs); return d; }
            var r = new SimChecks.Rig("1766-L32BWAA");
            var doc = D("1766-L32BWAA",
                new AnalogDevice { Id = "fb", Input = "I:0.4", Mode = "follow", Source = "O:0.4", Scale = 1, Offset = 0, LagMs = 0 },
                new AnalogDevice { Id = "lvl", Input = "I:0.7", Mode = "sensor", EuMin = 0, EuMax = 100, Eu = 50, Units = "%" },
                new AnalogDevice { Id = "k", Input = "I:0.5", Mode = "constant", Value = 5000 },
                new CylinderDevice { Id = "cyl", Solenoid = "single", ExtendOutput = "O:0/11", ExtendedSensor = "I:0/19", RetractedSensor = "I:0/0", ExtendMs = 20, RetractMs = 20 });
            var issues = SimValidator.Validate(doc, r.L, r.T);
            C("1400 Sim: a 1766-L32BWAA sim (follow O:0.4, sensor I:0.7, cylinder O:0/11 with I:0/19 = I:0.1/3) validates clean",
                !SimValidator.HasErrors(issues) && r.Load(doc), string.Join(" | ", issues.Concat(r.Issues)));
            if (r.M is not null)
            {
                r.O.O[4] = 3000; r.Tick();
                C("1400 Sim follow: analog input I:0.4 follows embedded analog output O:0.4 (3000)", r.F.W[4] == 3000, $"({r.F.W[4]})");
                r.O.O[4] = 5000; r.Tick();
                C("1400 Sim follow: clamps to the 12-bit raw max 4095", r.F.W[4] == 4095, $"({r.F.W[4]})");
                C("1400 Sim sensor: 50 of 0 to 100 percent on I:0.7 is half of 4095 (2047 or 2048)", r.F.W[7] is 2047 or 2048, $"({r.F.W[7]})");
                C("1400 Sim constant: 5000 on I:0.5 clamps to 4095", r.F.W[5] == 4095, $"({r.F.W[5]})");
                r.O.Set(0, 11, true); r.Tick(2, 15);
                C("1400 Sim cylinder: O:0/11 extends and sets I:0.1/3 (input word 1, bit 3)", r.F.Bit(1, 3), $"(word1={r.F.W[1]})");
                r.O.Mode = SimProcessorMode.Program; r.Tick();
                C("1400 Sim follow: analog outputs are 0 in Program, so I:0.4 follows to 0", r.F.W[4] == 0, $"({r.F.W[4]})");
            }
            var bad = SimValidator.Validate(D("1766-L32BWA", new AnalogDevice { Id = "a", Input = "I:0.4", Mode = "constant", Value = 1 },
                new AnalogDevice { Id = "b", Input = "I:0.6", Mode = "follow", Source = "O:0.5" }), L, r.T);
            C("1400 Sim validator: analog devices on 1766-L32BWA are refused (no embedded analog)",
                bad.Count(i => i.Severity == SimSeverity.Error && i.Message.Contains("no embedded analog inputs on 1766-L32BWA")) >= 2 && (E(L, "O:0.5") ?? "").Contains("no embedded analog outputs on 1766-L32BWA"), string.Join(" | ", bad));
            var cross = SimValidator.Validate(D("1763-L16BWA"), LA, r.T);
            C("1400 Sim validator: a 1763 sim file against a 1766 project controller is refused", cross.Any(i => i.Message.Contains("project controller")), string.Join(" | ", cross));
            var rt = SimJson.TryParse(SimJson.Serialize(doc), out var rte);
            C("1400 Sim JSON: a 1766 sim round-trips with its processor and analog devices", rt is { Processor: "1766-L32BWAA" } && rt.Devices.Count == 4, string.Join(" | ", rte));
        }
        C("1400 templates: the analog follow template names the embedded O:0.4 and O:0.5 and fills no address",
            SimTemplates.All.First(t => t.Key == "analog-follow") is { } tf && tf.Description.Contains("O:0.4") && tf.Make() is AnalogDevice ad && string.IsNullOrEmpty(ad.Input) && string.IsNullOrEmpty(ad.Source));

        // ---------- identity guard (mocked identities; the team's 1766 model does not exist yet) ----------
        string? g1 = SimHostIdentity.Check("1766-L32BWAA", "1763-L16BWA B/9.00");
        C("Identity guard: a 1766 sim against an emulator reporting 1100 identity (ENIP name 1763-L16BWA B/9.00) is refused",
            g1 is not null && g1.Contains("MicroLogix 1100 identity") && g1.Contains("1766"), g1 ?? "");
        C("Identity guard: the same against the /sim/status catalog 1763-L16BWA is refused",
            SimHostIdentity.Check("1766-L32BXB", "1763-L16BWA") is not null);
        C("Identity guard: capability flag off skips the check",
            SimHostIdentity.Check("1766-L32BWAA", "1763-L16BWA B/9.00", guard: false) is null);
        bool saved = SimCapabilities.IdentityGuard;
        SimCapabilities.IdentityGuard = false; bool offGlobal = SimHostIdentity.Check("1766-L32BWAA", "1763-L16BWA") is null; SimCapabilities.IdentityGuard = saved;
        C("Identity guard: the global SimCapabilities.IdentityGuard flag defaults on and can be turned off", saved && offGlobal);
        C("Identity guard: matching families and unknown identity pass (1763 on 1763; mock 1766 identity Bul.1766; no identity)",
            SimHostIdentity.Check("1763-L16BWA", "1763-L16BWA B/9.00") is null && SimHostIdentity.Check("1766-L32BWAA", "Bul.1766") is null
            && SimHostIdentity.Check("1766-L32BWAA", null) is null && SimHostIdentity.Check("1766-L32BWAA", "") is null);
        C("Identity guard: a 1763 sim against a mock 1766 identity is refused too", SimHostIdentity.Check("1763-L16BWA", "1766-L32BWA") is not null);
        var st = SimOperator.ParseStatus("{\"state\":\"unloaded\",\"catalog\":\"1763-L16BWA\",\"inputWords\":6,\"outputWords\":4}");
        C("Identity guard: Operator Station reads catalog from /sim/status and would refuse to load a 1766 sim",
            st is { Catalog: "1763-L16BWA" } && SimHostIdentity.Check("1766-L32BWAA", st.Catalog) is not null);

        // ---------- Logic: catalog numbers, file sizes, sidecar ----------
        var cats = ControllerCatalog.All;
        C("Logic catalog: 4 MicroLogix 1100 and 6 MicroLogix 1400 catalog numbers",
            ControllerCatalog.ForFamily("ML1100").Count == 4 && ControllerCatalog.ForFamily("ML1400").Count == 6 && cats.Count == 10);
        C("Logic catalog: 1766 entries are 20 DI / 12 DO, the A catalogs add 4 AI / 2 AO 0 to 4095, I:0 8 / O:0 6 words, 7 modules",
            ControllerCatalog.ForFamily("ML1400").All(c => c.DigitalIn == 20 && c.DigitalOut == 12 && c.EmbeddedInWords == 8 && c.EmbeddedOutWords == 6 && c.MaxExpansion == 7
                && (c.Catalog.EndsWith("A") && c.Catalog.Length == 12 ? c.AnalogIn == 4 && c.AnalogOut == 2 && c.AnalogRange == "0 to 4095" : c.AnalogIn == 0 && c.AnalogOut == 0)));
        var mismatch = cats.Where(c => SimIoLayout.TryCreate(c.Catalog, null, out var sl, out _) is var ok && (!ok
            || Count(sl!, SimPickKind.InputBit, SimPickList.Inputs) != c.DigitalIn || Count(sl!, SimPickKind.OutputBit, SimPickList.Outputs) != c.DigitalOut
            || Count(sl!, SimPickKind.InputWord, SimPickList.Inputs) != c.AnalogIn || Count(sl!, SimPickKind.OutputWord, SimPickList.Outputs) != c.AnalogOut)).Select(c => c.Catalog).ToList();
        C("Logic catalog and the Sim agree on DI, DO, AI and AO for all 10 catalogs", mismatch.Count == 0, string.Join(", ", mismatch));
        C("Logic catalog: every entry cites its manual lines; the file differences list cites both reference manuals",
            cats.All(c => c.Source.Contains("UM001")) && ControllerCatalog.FileDifferences.Count >= 5
            && ControllerCatalog.FileDifferences.Take(5).All(d => d.Contains("1766-RM001J") && d.Contains("1763-RM001D")));
        var blank = BlankProgram.Create("ML1400", "NEW1400", "1766-L32BWAA");
        var cfg = IoConfiguration.FromProgram(blank);
        C("Logic New Project API: ML1400 with 1766-L32BWAA keeps the RSLogix header (Bul.1766 Series B, SCAN_IN 8 SCAN_OUT 6), I1 8 / O0 6 words, 7 slots",
            blank.ControllerCatalog == "1766-L32BWAA" && (blank.SlcHeaderText ?? "").Contains("Bul.1766     MicroLogix 1400 Series B") && (blank.SlcHeaderText ?? "").Contains("SCAN_IN 8 SCAN_OUT 6")
            && blank.Data["I1"].Words.Count == 8 && blank.Data["O0"].Words.Count == 6 && cfg.MaxModules == 7 && cfg.Slot0 is { InWords: 8, OutWords: 6 });
        bool threw = false; try { BlankProgram.Create("ML1100", "X", "1766-L32BWA"); } catch (ArgumentException) { threw = true; }
        C("Logic New Project API: a 1766 catalog on an ML1100 program is refused", threw);
        C("Logic: CheckFits refuses an unknown catalog and a family mismatch",
            ControllerCatalog.CheckFits(blank, "1766-L99XYZ") is not null && ControllerCatalog.CheckFits(blank, "1763-L16BWA") is not null && ControllerCatalog.CheckFits(blank, "1766-L32BXB") is null);

        var work = Path.Combine(outDir, "ml1400-controller");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        var slc = Path.Combine(work, "NEW1400.SLC");
        BlankProgram.WriteFile(slc, "ML1400", "NEW1400", "1766-L32BWAA");
        var side = ControllerSidecar.PathFor(slc);
        var loaded = LadderApi.Load(slc);
        C("Logic sidecar: New Project writes NEW1400.controller.json and Load reads the catalog back",
            File.Exists(side) && side.EndsWith("NEW1400.controller.json") && loaded.ControllerCatalog == "1766-L32BWAA" && loaded.Clone().ControllerCatalog == "1766-L32BWAA",
            loaded.ControllerCatalog ?? "(null)");
        var docu = new LadderDocument(loaded.Clone());
        var saveAs = Path.Combine(work, "SAVED1400.SLC");
        docu.SaveAsSlc(saveAs);
        docu.Edit("Controller catalog 1766-L32BXBA", q => q.ControllerCatalog = "1766-L32BXBA");
        docu.Save();
        C("Logic sidecar: Save As writes SAVED1400.controller.json and Save rewrites it after a catalog change",
            ControllerSidecar.TryRead(saveAs) == "1766-L32BXBA" && LadderApi.Load(saveAs).ControllerCatalog == "1766-L32BXBA");
        {
            // Emulator 1.4.1: the serial is PLC specific, lives in the sidecar, and a Logic Save must not wipe it.
            var sSlc = Path.Combine(work, "SERIAL1400.SLC");
            File.WriteAllText(ControllerSidecar.PathFor(sSlc), ControllerSidecar.Text("1766-L32BXBA", "454D0001"));
            C("Logic sidecar: the optional serial is read back, and an old sidecar without one reads as none",
                ControllerSidecar.TryReadSerial(sSlc) == "454D0001" && ControllerSidecar.TryReadSerial(saveAs) is null);
            ControllerSidecar.Write(sSlc, "1766-L32BXBA", createNew: false);
            C("Logic sidecar: rewriting the sidecar (Logic Save) keeps the serial", ControllerSidecar.TryReadSerial(sSlc) == "454D0001" && ControllerSidecar.TryRead(sSlc) == "1766-L32BXBA");
        }
        File.WriteAllText(side, ControllerSidecar.Text("1763-L16BWA"));
        C("Logic sidecar: a sidecar naming the wrong family is ignored on load (no 1763 catalog on a 1400 program)", LadderApi.Load(slc).ControllerCatalog is null);
        var slc1100 = Path.Combine(work, "NEW1100.SLC");
        BlankProgram.WriteFile(slc1100, "ML1100", "NEW1100");
        C("Logic sidecar: a program without a catalog writes no sidecar and loads with none",
            !File.Exists(ControllerSidecar.PathFor(slc1100)) && LadderApi.Load(slc1100).ControllerCatalog is null);

        // ---------- citations present in the References text (read only) ----------
        var rm = Directory.Exists(VerifyPaths.References + "/micrologix-1400/txt")
            ? Directory.GetFiles(VerifyPaths.References + "/micrologix-1400/txt", "1766-RM001J*.txt").FirstOrDefault() : null;
        if (rm is null) info("- SKIP: 1766-RM001J text not on this machine (citation line check runs on the box)");
        else
        {
            var lines = File.ReadAllLines(rm);
            C("Citations: 1766-RM001J line 1450 says input words 4 to 7 are the analog inputs, line 1518 output words 4 and 5 the analog outputs",
                lines.Length > 1520 && lines[1449].Contains("Input words 4") && lines[1450].Contains("analog input channel 1") && lines[1517].Contains("Output words 4 and 5"));
            C("Citations: 1766-RM001J lines 1358-1362 (word delimiter above bit 15; bit 0 to 15) and line 900 (slots 1 to 7)",
                lines[1358].Contains("above 15") && lines[1361].Contains("0...15") && lines[899].Contains("slots 1"));
        }

        // ---------- provenance: 1400 sizes and C1 are from RSLogix exports, not real-PLC verified ----------
        const string Lbl = "from RSLogix exports, not real-PLC verified";
        C("Provenance: Sim and Logic share the label \"" + Lbl + "\" and the same Appendix A conflict text",
            SimIoLayout.Unverified1400 == Lbl && ControllerCatalog.Unverified1400 == Lbl && SimIoLayout.AppendixAAnalogConflict1400 == ControllerCatalog.AppendixAAnalogConflict
            && ControllerCatalog.AppendixAAnalogConflict.Contains("1766-L32AWA/A") && ControllerCatalog.AppendixAAnalogConflict.Contains("6567-6619"));
        C("Provenance: every 1766 Sim layout shows the label on I:0.1 (C1) and a slot 0 note with the sizes, C1 and the Appendix A conflict; the 1100 has none",
            all1400.All(c => SimIoLayout.Create(c) is var l && l.Inputs[1].Label.Contains(Lbl) && l.Slot0Note is { } n
                && n.Contains("I:0 8 words and O:0 6 words: " + Lbl) && n.Contains("I:0.1/0 to I:0.1/3") && n.Contains("1766-L32AWA/A"))
            && SimIoLayout.Create("1763-L16BWA").Slot0Note is null && !SimIoLayout.Create("1763-L16BWA").Inputs.Any(w => w.Label.Contains("RSLogix exports")));
        C("Provenance: every 1400 Logic catalog entry labels its sizes and C1 line and carries the Appendix A conflict; 1100 entries do not",
            ControllerCatalog.ForFamily("ML1400").All(c => c.SizesProvenance == Lbl && c.AnalogConflictNote is not null && c.Source.Contains(Lbl)
                && c.EmbeddedAddressLines().Any(x => x.Contains("I:0.1/0 to I:0.1/3") && x.Contains(Lbl)))
            && ControllerCatalog.ForFamily("ML1100").All(c => c.AnalogConflictNote is null && c.SizesProvenance != Lbl));
        C("Launcher New Project: the catalog picker text covers all 10 catalogs, defaults to 1763-L16BWA, and names the family",
            cats.Select(ControllerCatalog.PickerText).Distinct().Count() == 10 && ControllerCatalog.Find(ControllerCatalog.NewProjectDefault) is not null
            && ControllerCatalog.PickerText(ControllerCatalog.Find("1766-L32BWAA")!) == "1766-L32BWAA (MicroLogix 1400: 20 DI, 12 DO, 4 AI, 2 AO)"
            && ControllerCatalog.PickerText(ControllerCatalog.Find("1763-L16BWA")!) == "1763-L16BWA (MicroLogix 1100: 10 DI, 6 DO, 2 AI)"
            && cats.All(c => Studio500.Core.Studio.ProcessorCatalog.Find(c.Family) is { OfferedInNewProject: true }));
        var npRoot = Path.Combine(work, "np");
        Directory.CreateDirectory(npRoot);
        var npBad = new List<string>();
        foreach (var c in cats)
        {
            var proc = Studio500.Core.Studio.ProcessorCatalog.Find(c.Family)!;
            var nm = "NP_" + c.Catalog.Replace("-", "_");
            var paths = Studio500.Core.Studio.StudioProject.CreateFolder(npRoot, nm, proc);
            BlankProgram.WriteFile(paths.LogicPath, proc.Id, nm, c.Catalog);
            if (ControllerSidecar.TryRead(paths.LogicPath) != c.Catalog || LadderApi.Load(paths.LogicPath).ControllerCatalog != c.Catalog
                || !Path.GetFileName(ControllerSidecar.PathFor(paths.LogicPath)).Equals(Path.GetFileNameWithoutExtension(paths.LogicPath) + ".controller.json"))
                npBad.Add(c.Catalog);
        }
        C("Launcher New Project path (StudioProject.CreateFolder + BlankProgram.WriteFile with the catalog) writes NAME.controller.json for all 10 catalogs",
            npBad.Count == 0, string.Join(", ", npBad));

        // ---------- no typographic dashes in the new UI and catalog text ----------
        var root = Root();
        if (root is null) info("- SKIP: repo root not found for the dash check");
        else
        {
            var files = new[] { "src/Studio500.Sim/SimIoLayout.cs", "src/Studio500.Sim/SimHostIdentity.cs", "src/Studio500.Sim/SimTemplates.cs", "src/Studio500.Ladder/ControllerCatalog.cs",
                "src/Studio500.Desktop/ControllerPropertiesWindow.cs", "docs/ml1400-model-sim-side.md" }.Select(f => Path.Combine(root, f)).ToList();
            var bad = files.Where(f => File.Exists(f) && (File.ReadAllText(f).Contains('\u2014') || File.ReadAllText(f).Contains('\u2013'))).ToList();
            C("No em or en dashes in the 1400 sources, UI text and docs/ml1400-model-sim-side.md", bad.Count == 0 && files.All(File.Exists), string.Join(", ", bad.Concat(files.Where(f => !File.Exists(f)))));
            var np = Path.Combine(root, "src", "Studio500.Launcher", "NewProjectDialog.cs");
            var npText = File.Exists(np) ? File.ReadAllText(np) : "";
            C("Launcher 1.1.1 NewProjectDialog lists ControllerCatalog.All and passes entry.Catalog (1.1.9: LogicProject.CreateInMachine writes the .s5l)",
                npText.Contains("foreach (var c in ControllerCatalog.All)") && (npText.Contains("BlankProgram.WriteFile(paths.LogicPath, proc.Id, name, entry.Catalog,") || npText.Contains("LogicProject.CreateInMachine(machine, name, proc.Id, entry.Catalog,"))
                && npText.Contains("ControllerCatalog.NewProjectDefault") && !npText.Contains('\u2014') && !npText.Contains('\u2013'), np);
            var claimFiles = files.Concat(new[] { np, Path.Combine(root, "src", "Studio500.Desktop", "MachineSimWindow.cs"), Path.Combine(root, "docs", "studio500-release-notes.md") })
                .Concat(new[] { "brief.md", "docs/brief.md" }.Select(f => Path.Combine(root, f)).Where(File.Exists)).ToList();
            var claims = claimFiles.Where(File.Exists).Where(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"(?<!not )real-PLC verified").Count > 0).ToList();
            C("No 1400 label claims a real-PLC check: every \"real-PLC verified\" in the 1400 sources, UI and docs reads \"not real-PLC verified\"",
                claims.Count == 0, string.Join(", ", claims));
            var doc = Path.Combine(root, "docs", "ml1400-model-sim-side.md");
            var docText = File.Exists(doc) ? File.ReadAllText(doc) : "";
            C("docs/ml1400-model-sim-side.md labels the 8/6 sizes and C1 \"" + Lbl + "\" and flags the Appendix A 1766-L32AWA/A analog heading",
                docText.Contains(Lbl) && docText.Contains("1766-L32AWA/A") && docText.Contains("C6 "));
        }
    }
}
