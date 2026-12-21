using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Studio500.Ladder;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

/// <summary>
/// (Emulator 1.3.0): online edits on the emulator (admin API, EmulatorHost.OnlineEdits.cs) on the 1763 model
/// (BENCH_R0). Behavior under test is RSLogix 500 help 199373 / 199378 / 199381 and 1766-UM001P ch. 7 (see
/// Studio500.Ladder/OnlineEditZones.cs). Loopback only; fixture files are never opened for writing.
/// </summary>
public static partial class Program
{
    private static void RunOnlineEditZoneTests()
    {
        Run("1100 regression: BENCH_R0 on the 1763 model, insert/Test/Untest/Cancel/modify/Assemble", TestOe1100Regression);
    }


    private static JsonElement Oe(EmulatorHost h, string action, object? body = null, bool expectOk = true)
    {
        var (ok, json) = h.OnlineEditCommand(action, body is null ? "{\"client\":\"test\"}" : JsonSerializer.Serialize(body));
        var el = JsonDocument.Parse(json).RootElement.Clone();
        if (ok != expectOk) throw new Exception($"{action}: ok={ok}, expected {expectOk}: {json}");
        return el;
    }

    private static object Acc(string kind, int file, int rung, string? text = null, string client = "test")
        => new { client, kind, file, rung, text };

    private static void Scan(EmulatorHost h, int n = 3) { for (int i = 0; i < n; i++) h.ScanNow(); }
    private static short N7(EmulatorHost h, int e) => h.Data.GetInt(7, BenchFiles.TypeN, e, 0);
    private static void SetN7(EmulatorHost h, int e, short v) => h.Data.SetWord(7, BenchFiles.TypeN, e, 0, unchecked((ushort)v));
    private static string Zones(EmulatorHost h, int file) => h.Edits.ZoneLetters()[file];










    private static void TestOe1100Regression()
    {
        using var h = EmulatorHost.FromSlc(SlcPath());
        Assert(!h.Is1400Model, "1763 model");
        h.SetProcessorMode(EmulatorHost.FaceplateMode.RemoteRun);
        // BENCH_R0 uses B3:0/0-3 and B3:1/0 only; B3:1/9 is free (B3 has 2 words).
        bool Bit() => (h.Data.GetWord(3, BenchFiles.TypeB, 1, 0) & (1 << 9)) != 0;
        void Clear() => h.Data.SetWord(3, BenchFiles.TypeB, 1, 0, (ushort)(h.Data.GetWord(3, BenchFiles.TypeB, 1, 0) & ~(1 << 9)));
        int n = h.Program.File(2).Rungs.Count;
        Oe(h, "accept", Acc("insert", 2, n, "SOR OTL B3:1/9 EOR"));
        Scan(h); Assert(!Bit(), "1100: I not executed");
        Oe(h, "test"); Scan(h); Assert(Bit(), "1100: Test runs I");
        Oe(h, "untest"); Clear(); Scan(h); Assert(!Bit(), "1100: Untest");
        Oe(h, "cancel");
        Assert(h.Program.File(2).Rungs.Count == n && !h.Edits.HasEdits, "1100: Cancel removed the I rung");
        Oe(h, "accept", Acc("insert", 2, n, "SOR OTL B3:1/9 EOR")); Oe(h, "assemble");
        Scan(h); Assert(Bit(), "1100: assembled insert runs");
        Oe(h, "accept", Acc("modify", 2, n, "SOR OTU B3:1/9 EOR")); Scan(h); Assert(Bit(), "1100: R still runs");
        Oe(h, "test"); Scan(h); Assert(!Bit(), "1100: tested I (OTU) runs");
        Oe(h, "assemble");
        Assert(h.Program.File(2).Rungs.Count == n + 1 && !h.Edits.HasEdits, "1100: modify assembled");
        Assert(Oe(h, "accept", Acc("insert", 2, 0, "SOR MOV 1 N7:5 EOR"), expectOk: false).GetProperty("error").GetString()!.Contains("N7 has 1 elements"), "1100: N7:5 beyond the 1-word N7 refused");
    }
}
