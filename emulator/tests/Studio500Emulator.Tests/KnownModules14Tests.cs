using Studio500.Sim;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

// 11/24 11:09 pass: the 14 added 1762 cards in KnownModules.
public static partial class Program
{
    private static void RunKnownModules14Tests()
    {
        Run("KnownModules: each of the 14 added cards has its expected layout", TestKnownModules14Layouts);
        Run("KnownModules: a 4-slot config mixing the new cards builds (layout, slot data, field image)", TestKnownModules14FourSlot);
        Run("KnownModules: inWords/outWords match Studio500.Sim SimModuleCatalog for all 18 cards", TestKnownModulesMatchSuiteSim);
    }

    // kind letters: D = discrete (with mask), A = analog range unknown, R = reserved
    private static readonly (string Cat, string In, string Out)[] Expected14 =
    {
        ("1762-IA8", "D00FF", ""), ("1762-IQ8", "D00FF", ""), ("1762-IQ32T", "DFFFF DFFFF", ""),
        ("1762-OA8", "", "D00FF"), ("1762-OB8", "", "D00FF"), ("1762-OW8", "", "D00FF"), ("1762-OW16", "", "DFFFF"),
        ("1762-OB32T", "", "DFFFF DFFFF"), ("1762-OV32T", "", "DFFFF DFFFF"), ("1762-OX6I", "", "D003F"),
        ("1762-IQ8OW6", "D00FF", "D003F"),
        ("1762-IF4", "A A A A R R R", ""), ("1762-IF2OF2", "A A R R R R", "A A"), ("1762-IR4", "A A A A R R", ""),
    };

    private static string Sig(IEnumerable<IoWord> ws) => string.Join(" ", ws.Select(w => w.Kind switch
    {
        IoWordKind.Discrete => "D" + w.PointMask.ToString("X4"),
        IoWordKind.Analog => w.RangeKnown ? $"K{w.RawMin}..{w.RawMax}" : "A",
        _ => "R",
    }));

    private static string Sig(IEnumerable<SimIoWord> ws) => string.Join(" ", ws.Select(w => w.Kind switch
    {
        SimWordKind.Discrete => "D" + w.PointMask.ToString("X4"),
        SimWordKind.Analog => w.RawMin != w.RawMax ? $"K{w.RawMin}..{w.RawMax}" : "A",
        _ => "R",
    }));

    private static void TestKnownModules14Layouts()
    {
        Assert(KnownModules.Catalogs.Count == 18, $"18 catalogs, got {KnownModules.Catalogs.Count}");
        foreach (var (cat, ein, eout) in Expected14)
        {
            var m = ExpansionModule.Known(2, cat);
            Assert(Sig(m.Inputs) == ein, $"{cat} inputs '{Sig(m.Inputs)}' expected '{ein}'");
            Assert(Sig(m.Outputs) == eout, $"{cat} outputs '{Sig(m.Outputs)}' expected '{eout}'");
            var d = KnownModules.Get(cat)!;
            Assert(d.InWords == m.Inputs.Count && d.OutWords == m.Outputs.Count, $"{cat} Def counts agree with the word lists");
            Assert(m.Inputs.All(w => w.Label.StartsWith("I:2.")) && m.Outputs.All(w => w.Label.StartsWith("O:2.")), $"{cat} labels carry the slot");
            // From JSON with words omitted: the defaults apply.
            var l = IoLayout.FromJson($$"""{"catalog":"1763-L16BWA","modules":[{"slot":1,"catalog":"{{cat}}"}]}""");
            Assert(l.Inputs.Length == 6 + d.InWords && l.Outputs.Length == 4 + d.OutWords, $"{cat} FromJson counts");
        }
    }

    private static void TestKnownModules14FourSlot()
    {
        var layout = IoLayout.FromJson("""
            {"catalog":"1763-L16BWA","modules":[
              {"slot":1,"catalog":"1762-IQ8OW6"},{"slot":2,"catalog":"1762-IF2OF2"},
              {"slot":3,"catalog":"1762-OB32T"},{"slot":4,"catalog":"1762-IR4"}]}
            """);
        Assert(layout.Inputs.Length == 6 + 1 + 6 + 0 + 6 && layout.Outputs.Length == 4 + 1 + 2 + 2 + 0, $"counts {layout.Inputs.Length}/{layout.Outputs.Length}");
        Assert(layout.InputMap[6] == (1, 0) && layout.InputMap[7] == (2, 0) && layout.InputMap[13] == (4, 0), "input map skips OB32T");
        Assert(layout.OutputMap[4] == (1, 0) && layout.OutputMap[5] == (2, 0) && layout.OutputMap[7] == (3, 0) && layout.OutputMap[8] == (3, 1), "output map skips IR4");
        using var host = EmulatorHost.FromSlc(SlcPath(), new ManualClock(), layout);
        var d = host.Data;
        Assert(d.IoSlotWords(BenchFiles.TypeI, 1) == 1 && d.IoSlotWords(BenchFiles.TypeO, 1) == 1, "IQ8OW6 I:1 and O:1");
        Assert(d.IoSlotWords(BenchFiles.TypeI, 2) == 6 && d.IoSlotWords(BenchFiles.TypeO, 2) == 2, "IF2OF2 I:2 6, O:2 2");
        Assert(d.IoSlotWords(BenchFiles.TypeI, 3) == 0 && d.IoSlotWords(BenchFiles.TypeO, 3) == 2, "OB32T no I:3, O:3 2");
        Assert(d.IoSlotWords(BenchFiles.TypeI, 4) == 6 && d.IoSlotWords(BenchFiles.TypeO, 4) == 0, "IR4 I:4 6, no O:4");
        host.Io.FieldActive = true;
        host.Io.Field.SetWord(6, 0x00A5, 0xFFFF);
        lock (host.Gate) host.Io.ApplyInputScan(d);
        Assert(d.GetWord(1, BenchFiles.TypeI, 1, 0) == 0x00A5, "IQ8OW6 input reaches I:1.0");
        lock (host.Gate) { d.SetWord(2, BenchFiles.TypeS, 1, 0, BenchFiles.RemoteRunS21); d.SetWord(0, BenchFiles.TypeO, 3, 1, 0x8001); }
        Assert(host.Sim.Outputs.Get(layout.OutputIndex(3, 1)) == 0x8001, "OB32T O:3.1 terminals in Run");
        var json = System.Text.Json.JsonDocument.Parse(host.Sim.OutputsJson()).RootElement.GetProperty("slots");
        Assert(json.GetArrayLength() == 5 && json[3].GetProperty("catalog").GetString() == "1762-OB32T" && json[4].GetProperty("words").GetArrayLength() == 0, "/sim/outputs lists the mixed slots");
        Throws<InvalidDataException>(() => host.ForceInput($"{{\"word\":{layout.InputIndex(2, 0)},\"value\":1,\"mask\":1}}"), "IF2OF2 analog word not forceable");
    }

    private static void TestKnownModulesMatchSuiteSim()
    {
        var problems = new List<string>();
        var kinds = new List<string>();
        foreach (var cat in KnownModules.Catalogs.OrderBy(c => c))
        {
            var m = ExpansionModule.Known(1, cat);
            if (!SimModuleCatalog.TryGet(cat, out var spec)) { problems.Add($"{cat}: not in SimModuleCatalog"); continue; }
            if (spec.Inputs.Length != m.Inputs.Count || spec.Outputs.Length != m.Outputs.Count)
                problems.Add($"{cat}: words emulator {m.Inputs.Count}/{m.Outputs.Count}, Sim {spec.Inputs.Length}/{spec.Outputs.Length}");
            string ei = Sig(m.Inputs), eo = Sig(m.Outputs), si = Sig(spec.Inputs), so = Sig(spec.Outputs);
            if (ei != si || eo != so) kinds.Add($"{cat}: emulator in '{ei}' out '{eo}' / Sim in '{si}' out '{so}'");
        }
        foreach (var cat in SimModuleCatalog.Modules.Keys)
            if (KnownModules.Get(cat) is null) problems.Add($"{cat}: in SimModuleCatalog, not in KnownModules");
        Console.WriteLine("        word-kind diff vs Studio500.Sim: " + (kinds.Count == 0 ? "none" : string.Join(" | ", kinds)));
        Assert(problems.Count == 0, string.Join(" | ", problems));
        Assert(kinds.Count == 0, "word kinds differ: " + string.Join(" | ", kinds));
    }
}
