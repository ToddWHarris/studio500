using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

/// <summary>
/// Emulator 1.1.3 (the owner's Linux retest): the Operator Station "selector" kind (configurable
/// selector switch, 2 to 8 positions on 1 to 4 input bits, Studio500.Sim SimOperator.SelectorN) loads, is validated,
/// and one /sim/device select writes every configured input bit. Runs on the made-up sample 1400 program. Loopback only.
/// </summary>
public static partial class Program
{

    private static void RunSelectorSwitchTests()
    {
        Run("Selector 1.1.3: a 1766 sim with an Operator Station kind \"selector\" (4 positions, 2 bits) loads", TestSelectorKindLoads);
        Run("Selector 1.1.3: kind selector with 9 positions or 5 input bits is refused with an operator error", TestSelectorKindRefused);
        Run("Selector 1.1.3: /sim/device select writes every bit (00, 10, 01, 11) and /sim/status reports the position", TestSelectorBitWrites);
    }

    private const string Sel1766 = """
    {"schema":"studio500.sim","version":1,"processor":"1766-L32BWA",
     "devices":[
       {"type":"selector","id":"sel-fx","name":"MODE SELECT","initial":"Both off","positions":[
         {"name":"Both off","inputs":{"I:0/15":false,"I:0.1/0":false}},
         {"name":"SEL_BIT_1","inputs":{"I:0/15":true,"I:0.1/0":false}},
         {"name":"SEL_BIT_2","inputs":{"I:0/15":false,"I:0.1/0":true}},
         {"name":"Both on","inputs":{"I:0/15":true,"I:0.1/0":true}}]}],
     "operatorStation":{"title":"t","items":[{"kind":"selector","device":"sel-fx"}]}}
    """;

    private static string SelPositions(int n, int bits)
    {
        var keys = new[] { "I:0/8", "I:0/9", "I:0/10", "I:0/11", "I:0/12" }.Take(bits).ToArray();
        var pos = Enumerable.Range(0, n).Select(i => "{\"name\":\"P" + i + "\",\"inputs\":{" + string.Join(",", keys.Select((k, j) => $"\"{k}\":{(((i >> j) & 1) == 1 ? "true" : "false")}")) + "}}");
        return "{\"schema\":\"studio500.sim\",\"version\":1,\"processor\":\"1766-L32BWA\",\"devices\":[{\"type\":\"selector\",\"id\":\"s\",\"name\":\"S\",\"initial\":\"P0\",\"positions\":["
            + string.Join(",", pos) + "]}],\"operatorStation\":{\"title\":\"t\",\"items\":[{\"kind\":\"selector\",\"device\":\"s\"}]}}";
    }

    private static void TestSelectorKindLoads()
    {
        if (!File.Exists(Sample1400Slc)) { Console.WriteLine("        (skipped: sample program not present)"); return; }
        string root = Path.Combine(Path.GetTempPath(), "studio500-sel-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            using var h = LoadSample1400(new ManualClock()).Host;
            h.Sim.PathPolicy = new SimPathPolicy(root, null);
            File.WriteAllText(Path.Combine(root, "sel.sim.json"), Sel1766);
            h.Sim.Load("sel.sim.json");
            Assert(h.Sim.State == SimState.Loaded, "selector kind loads: " + string.Join(" | ", h.Sim.Errors));
            File.WriteAllText(Path.Combine(root, "sel8.sim.json"), SelPositions(8, 4));
            h.Sim.Load("sel8.sim.json");
            Assert(h.Sim.State == SimState.Loaded, "8 positions on 4 bits load: " + string.Join(" | ", h.Sim.Errors));
            h.Sim.Unload();
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestSelectorKindRefused()
    {
        if (!File.Exists(Sample1400Slc)) { Console.WriteLine("        (skipped: sample program not present)"); return; }
        string root = Path.Combine(Path.GetTempPath(), "studio500-selbad-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            using var h = LoadSample1400(new ManualClock()).Host;
            h.Sim.PathPolicy = new SimPathPolicy(root, null);
            File.WriteAllText(Path.Combine(root, "p9.sim.json"), SelPositions(9, 4));
            h.Sim.Load("p9.sim.json");
            Assert(h.Sim.State == SimState.Unloaded && h.Sim.Errors.Any(e => e.Contains("operator control 1", StringComparison.Ordinal) && e.Contains("2 to 8 positions", StringComparison.Ordinal)), "9 positions refused: " + string.Join(" | ", h.Sim.Errors));
            File.WriteAllText(Path.Combine(root, "b5.sim.json"), SelPositions(8, 5));
            h.Sim.Load("b5.sim.json");
            Assert(h.Sim.State == SimState.Unloaded && h.Sim.Errors.Any(e => e.Contains("1 to 4 input bits", StringComparison.Ordinal)), "5 bits refused: " + string.Join(" | ", h.Sim.Errors));
            File.WriteAllText(Path.Combine(root, "k.sim.json"), Sel1766.Replace("\"kind\":\"selector\"", "\"kind\":\"selector9\""));
            h.Sim.Load("k.sim.json");
            Assert(h.Sim.State == SimState.Unloaded && h.Sim.Errors.Any(e => e.Contains("selector, pilot, cosmetic or readout", StringComparison.Ordinal)), "unknown kind still refused: " + string.Join(" | ", h.Sim.Errors));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestSelectorBitWrites()
    {
        if (!File.Exists(Sample1400Slc)) { Console.WriteLine("        (skipped: sample program not present)"); return; }
        string root = Path.Combine(Path.GetTempPath(), "studio500-selw-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            var clock = new ManualClock();
            using var h = LoadSample1400(clock).Host;
            h.Sim.PathPolicy = new SimPathPolicy(root, null);
            File.WriteAllText(Path.Combine(root, "sel.sim.json"), Sel1766);
            h.Start(IPAddress.Loopback, 0, 0, startScanner: false);
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{h.Admin!.Port}/") };
            (int code, string text) Post(string path, string body)
            {
                var r = http.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
                return ((int)r.StatusCode, r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            }
            var ld = Post("sim/load", "{\"path\":\"sel.sim.json\"}");
            Assert(ld.code == 200, "load 200: " + ld.text);
            Assert(Post("sim/run", "{}").code == 200, "run");
            var f = h.Io.Field;
            string Bits() => $"{(f.Get(0) >> 15) & 1}{f.Get(1) & 1}";
            SimScan(h, clock, 2);
            Assert(Bits() == "00", "initial Both off 00, got " + Bits());
            foreach (var (pos, want) in new[] { ("SEL_BIT_1", "10"), ("SEL_BIT_2", "01"), ("Both on", "11"), ("Both off", "00") })
            {
                var r = Post("sim/device/sel-fx", JsonSerializer.Serialize(new { select = pos }));
                Assert(r.code == 200, $"select {pos}: {r.text}");
                SimScan(h, clock, 2);
                Assert(Bits() == want, $"{pos}: I:0/15 I:0.1/0 = {want}, got {Bits()}");
                var st = JsonDocument.Parse(http.GetStringAsync("sim/status").GetAwaiter().GetResult()).RootElement;
                Assert(st.GetProperty("devices").EnumerateArray().Any(d => d.GetProperty("id").GetString() == "sel-fx" && d.GetProperty("state").GetString() == pos), "/sim/status state " + pos);
            }
            Assert(Post("sim/device/sel-fx", "{\"select\":\"SELBIT_1\"}").code == 400, "unknown position 400");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

}
