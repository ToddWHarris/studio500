using System.Net;
using System.Text.Json;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

/// <summary>
/// Emulator 1.4.1: each instance has its own CIP serial. The bench serial 404F03C6 is used only for a bench 1400 image
/// or an explicit --serial. Generated values are 454Dxxxx and persist under the Studio 500 state directory.
/// </summary>
public static partial class Program
{
    private static void RunEmulatorSerialTests()
    {
        Run("Serial: two instances (different ports / programs) get different generated serials, both 454Dxxxx, neither is the bench serial", TestSerialTwoInstancesDiffer);
        Run("Serial: a generated serial is kept across a restart of the same instance key", TestSerialPersistsAcrossRestart);
        Run("Serial: --serial (PendingSerialFlag) overrides the generated value", TestSerialFlagOverride);
        Run("Serial: a bench 1400 image presents 404F03C6; a sample program does not", TestSerialBenchImageOnly);
        Run("Serial: NAME.controller.json serial is used, and Set / POST /serial is visible in /health", TestSerialSidecarAndEdit);
        Run("Serial: two live instances cannot share one serial", TestSerialUniqueLive);
    }

    static string SerialTempSlc(string name)
    {
        var dir = Path.Combine(EmulatorSerial.DirectoryOverride!, name);
        Directory.CreateDirectory(dir);
        string src = Sample1400Slc;
        string dest = Path.Combine(dir, name + ".SLC");
        if (!File.Exists(dest)) File.Copy(src, dest, overwrite: false);
        return dest;
    }

    private static void TestSerialTwoInstancesDiffer()
    {
        using var a = ModelLoader.Load(SerialTempSlc("sta-a"), "1766-L32BWA", null, null).Host;
        using var b = ModelLoader.Load(SerialTempSlc("sta-b"), "1766-L32BWA", null, null).Host;
        a.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        b.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        uint sa = a.Serial1400!.Value, sb = b.Serial1400!.Value;
        Assert(sa != sb, $"two instances shared {sa:X8}");
        Assert(sa != Ml1400Bench.BenchSerial && sb != Ml1400Bench.BenchSerial, "neither may be the bench serial");
        Assert(EmulatorSerial.IsEmulatorPattern(sa) && EmulatorSerial.IsEmulatorPattern(sb), $"generated pattern, got {sa:X8} {sb:X8}");
        Assert(a.SerialGenerated && a.SerialSource == EmulatorSerial.SourceGenerated, "source generated: " + a.SerialSource);
    }

    private static void TestSerialPersistsAcrossRestart()
    {
        string slc = SerialTempSlc("persist");
        uint first;
        using (var h = ModelLoader.Load(slc, "1766-L32BWA", null, null).Host)
        {
            h.Start(IPAddress.Loopback, 18221, 18222, startScanner: false);
            first = h.Serial1400!.Value;
            Assert(h.SerialGenerated, "first run generated");
        }
        using (var h = ModelLoader.Load(slc, "1766-L32BWA", null, null).Host)
        {
            h.Start(IPAddress.Loopback, 18221, 18222, startScanner: false);
            Assert(h.Serial1400 == first, $"restart changed the serial from {first:X8} to {h.Serial1400:X8}");
            Assert(h.SerialSource == EmulatorSerial.SourceGenerated, "still marked generated: " + h.SerialSource);
        }
    }

    private static void TestSerialFlagOverride()
    {
        string slc = SerialTempSlc("flag");
        using var h = ModelLoader.Load(slc, "1766-L32BWA", null, null, serial: 0xA1B2C3D4).Host;
        h.Start(IPAddress.Loopback, 18231, 18232, startScanner: false);
        Assert(h.Serial1400 == 0xA1B2C3D4, "flag serial, got " + h.Serial1400?.ToString("X8"));
        Assert(h.SerialSource == EmulatorSerial.SourceFlag && !h.SerialGenerated, "source: " + h.SerialSource);
        // a restart without the flag keeps the last saved value (set (--serial)) for this key
        h.Dispose();
        using var h2 = ModelLoader.Load(slc, "1766-L32BWA", null, null).Host;
        h2.Start(IPAddress.Loopback, 18231, 18232, startScanner: false);
        Assert(h2.Serial1400 == 0xA1B2C3D4, "persisted flag value after restart without --serial, got " + h2.Serial1400?.ToString("X8"));
        Assert(h2.SerialSource == EmulatorSerial.SourceFlag, "source kept: " + h2.SerialSource);
    }

    private static void TestSerialBenchImageOnly()
    {
        using var bench = ModelLoader.Load(BenchLive(), "1766-L32BWA", null, null).Host;
        bench.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        Assert(bench.Serial1400 == Ml1400Bench.BenchSerial, "bench image serial " + bench.Serial1400?.ToString("X8"));
        Assert(bench.SerialSource == EmulatorSerial.SourceBench && !bench.SerialGenerated, "source: " + bench.SerialSource);
        Assert(EmulatorSerial.IsBenchImage(BenchLive()) && EmulatorSerial.IsBenchImage(BenchAsFound()), "fixture folders are bench images");
        Assert(!EmulatorSerial.IsBenchImage(Sample1400Slc), "the sample program is not a bench image");
        using var sta = ModelLoader.Load(SerialTempSlc("not-bench"), "1766-L32BWA", null, null).Host;
        sta.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        Assert(sta.Serial1400 != Ml1400Bench.BenchSerial, "a sample program load must not use 404F03C6, got " + sta.Serial1400?.ToString("X8"));
    }

    private static void TestSerialSidecarAndEdit()
    {
        string slc = SerialTempSlc("sidecar");
        File.WriteAllText(Studio500.Ladder.ControllerSidecar.PathFor(slc),
            "{\n  \"schema\": \"studio500.controller\",\n  \"version\": 1,\n  \"catalog\": \"1766-L32BWA\",\n  \"serial\": \"0A0B0C0D\"\n}\n");
        using var h = ModelLoader.Load(slc, "1766-L32BWA", null, null).Host;
        h.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        Assert(h.Serial1400 == 0x0A0B0C0D && h.SerialSource == EmulatorSerial.SourceSidecar, "sidecar serial, got " + h.Serial1400?.ToString("X8") + " " + h.SerialSource);
        var js = h.SetSerialJson("{\"serial\":\"11223344\"}");
        Assert(h.Serial1400 == 0x11223344 && h.SerialSource == EmulatorSerial.SourceSet, "edited: " + js);
        Assert(EmulatorSerial.TryReadSidecar(slc, out uint written) && written == 0x11223344, "sidecar updated");
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{h.Admin!.Port}/") };
        var health = JsonDocument.Parse(http.GetStringAsync("health").GetAwaiter().GetResult());
        var id = health.RootElement.GetProperty("model").GetProperty("identity");
        Assert(id.GetProperty("serial").GetString() == "11223344" && id.GetProperty("source").GetString() == EmulatorSerial.SourceSet && id.GetProperty("editable").GetBoolean(), "health identity");
        var resp = http.PostAsync("serial", new StringContent("{\"serial\":\"55667788\"}", System.Text.Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        Assert((int)resp.StatusCode == 200 && h.Serial1400 == 0x55667788, "POST /serial");
    }

    private static void TestSerialUniqueLive()
    {
        string a = SerialTempSlc("uniq-a"), b = SerialTempSlc("uniq-b");
        using var ha = ModelLoader.Load(a, "1766-L32BWA", null, null, serial: 0x01020304).Host;
        ha.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var hb = ModelLoader.Load(b, "1766-L32BWA", null, null).Host;
        hb.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        Expect<InvalidDataException>(() => hb.SetSerialJson("{\"serial\":\"01020304\"}"), "second instance cannot take the live serial");
        Assert(hb.Serial1400 != 0x01020304, "unchanged after the refused set");
    }
}
