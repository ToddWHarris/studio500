using System.Net;
using System.Net.Http;
using System.Text;
using Studio500Emulator;

namespace Studio500Emulator.Tests;

/// <summary>
/// Emulator 1.1.2: S:37 to S:42 and S:53 follow the same clock as RTC:0 (RtcNow), and the faceplate names the
/// loaded model. EMULATOR-ONLY: 1766-RM001J Appendix B pp. 397-399 says these S words "cannot be accessed via
/// communications"; the emulator answers them over PCCC anyway. Nothing here is real-1400 verified.
/// </summary>
public static partial class Program
{
    static string FindUp(string rel)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            for (var d = new DirectoryInfo(start); d is not null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, rel))) return Path.Combine(d.FullName, rel);
        throw new FileNotFoundException(rel);
    }

    private static void RunRtcStatusWordTests()
    {
        Run("1.1.2 S:37-S:42, S:53 over PCCC match RTC:0 words from the same clock (emulator-only)", TestRtcStatusWordsPccc);
        Run("1.1.2 S:37-S:42, S:53 refresh in Program mode too (before each PCCC request)", TestRtcStatusWordsProgramMode);
        Run("1.1.2 1100 model leaves S:37-S:42, S:53 as loaded (matches the real 1100 bench after-clear read)", TestRtcStatusWords1100Untouched);
        Run("1.1.2 faceplate and Contents name the loaded model (1100 bench, 1400 for a sample program)", TestFaceplateModelName);
    }

    static int[] ReadRtcStatus(LoopbackClient c)
    {
        var b = c.ReadA2(2, 0x84, 37, 0, 12);
        var s53 = c.ReadA2(2, 0x84, 53, 0, 2);
        var v = new int[7];
        for (int i = 0; i < 6; i++) v[i] = BitConverter.ToInt16(b, 2 * i);
        v[6] = BitConverter.ToInt16(s53, 0);
        return v;
    }

    private static void TestRtcStatusWordsPccc()
    {
        if (!File.Exists(Sample1400Slc)) { Console.WriteLine("        (skipped: sample program not present)"); return; }
        using var host = LoadSample1400().Host;
        Assert(host.Engine.FeedRtcStatusWords, "1400 model feeds S:37-S:42, S:53");
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        Assert(host.Enip!.Port != 44819 && host.Admin!.Port != 17632, "forbidden ports");
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + host.Admin!.Port + "/") };
        // 25 Nov 2026 is a Wednesday (DOW 3, Sunday = 0).
        http.PostAsync("clock/set", new StringContent("{\"start\":\"2026-11-25T06:14:50\"}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        using var c = LoopbackClient.Connect("127.0.0.1", host.Enip.Port);
        var v = ReadRtcStatus(c);
        Assert(v[0] == 2026 && v[1] == 11 && v[2] == 25 && v[3] == 6 && v[4] == 14, "S:37-S:41 = 2026 11 25 06 14, got " + string.Join(" ", v));
        Assert(v[5] is >= 50 and <= 52, "S:42 seconds 50-52, got " + v[5]);
        Assert(v[6] == 3, "S:53 DOW Wednesday = 3, got " + v[6]);
        var now = host.Engine.RtcNow!();
        foreach (var (w, m) in ScanEngine.RtcStatusWords)
        {
            int rtc = ScanEngine.RtcWordValue(now, m);
            int idx = w == 53 ? 6 : w - 37;
            if (m == "SEC") Assert(Math.Abs(rtc - v[idx]) <= 1, "S:42 vs RTC:0.SEC");
            else Assert(rtc == v[idx], $"S:{w} = RTC:0.{m} ({v[idx]} vs {rtc})");
        }
        // Ranges per 1766-RM001J pp. 397-399 / 1763-RM001D pp. 485-487.
        Assert(v[0] is >= 1998 and <= 2097 && v[1] is >= 1 and <= 12 && v[2] is >= 1 and <= 31 && v[3] is >= 0 and <= 23 && v[4] is >= 0 and <= 59 && v[5] is >= 0 and <= 59 && v[6] is >= 0 and <= 6, "documented ranges");
        http.PostAsync("clock/clear", new StringContent("{}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        var host2 = DateTime.Now;
        var v2 = ReadRtcStatus(c);
        Assert(v2[0] == host2.Year && v2[1] == host2.Month && v2[6] == (int)host2.DayOfWeek, "cleared: host clock local time");
    }

    private static void TestRtcStatusWordsProgramMode()
    {
        if (!File.Exists(Sample1400Slc)) { Console.WriteLine("        (skipped: sample program not present)"); return; }
        using var host = LoadSample1400().Host;
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        host.Engine.RtcNow = () => new DateTime(2030, 1, 6, 23, 59, 58); // Sunday
        using var c = LoopbackClient.Connect("127.0.0.1", host.Enip!.Port);
        var v = ReadRtcStatus(c);
        Assert(v[0] == 2030 && v[1] == 1 && v[2] == 6 && v[3] == 23 && v[4] == 59 && v[5] == 58 && v[6] == 0, "no scan running: " + string.Join(" ", v));
    }

    private static void TestRtcStatusWords1100Untouched()
    {
        using var host = NewHostPaused();
        Assert(!host.Engine.FeedRtcStatusWords, "1100 model does not feed");
        var before = new ushort[7];
        int i = 0;
        foreach (var (w, _) in ScanEngine.RtcStatusWords) before[i++] = host.Data.GetWord(2, 0x84, w, 0);
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        host.Engine.RtcNow = () => new DateTime(2030, 1, 6, 23, 59, 58);
        using var c = LoopbackClient.Connect("127.0.0.1", host.Enip!.Port);
        var v = ReadRtcStatus(c);
        for (i = 0; i < 7; i++) Assert((ushort)v[i] == before[i], "1100 S word " + i + " unchanged");
    }

    private static void TestFaceplateModelName()
    {
        using var h1100 = NewHostPaused();
        Assert(h1100.ModelName == "MicroLogix 1100" && EmulatorRevision.FaceplateLabel(h1100.ModelName) == "MicroLogix 1100  ·  faceplate", "1100 label");
        Assert(new Version(EmulatorRevision.Version) >= new Version("1.2.0"), "version 1.2.0 or later (1.1.2 feature, still present)");
        Assert(EmulatorRevision.Contents("MicroLogix 1400").Contains("soft MicroLogix 1400 (UNVERIFIED model, not real-1400 verified)"), "Contents 1400");
        Assert(!EmulatorRevision.Contents("MicroLogix 1400").Contains("—"), "no em dash");
        if (!File.Exists(Sample1400Slc)) { Console.WriteLine("        (sample part skipped: sample program not present)"); return; }
        using var h = LoadSample1400().Host;
        Assert(h.ModelName == "MicroLogix 1400" && EmulatorRevision.FaceplateLabel(h.ModelName) == "MicroLogix 1400  ·  faceplate", "the sample program shows MicroLogix 1400");
        var src = File.ReadAllText(FindUp(Path.Combine("src", "Studio500Emulator.Ui", "StatusWindow.cs")));
        Assert(!src.Contains("\"MicroLogix 1100  ·  faceplate\""), "no hard-coded 1100 faceplate text");
    }
}
