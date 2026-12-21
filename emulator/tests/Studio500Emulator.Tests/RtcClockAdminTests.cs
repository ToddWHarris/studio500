using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

/// <summary>
/// Free-running RTC admin clock (POST /clock/set, POST /clock/clear, GET /clock).
/// Default off.
/// Emulator results only; nothing here is verified on a real PLC.
/// </summary>
public static partial class Program
{
    private static void RunRtcClockAdminTests()
    {
        Run("Admin RTC clock: default off, set ticks, clear returns to Clock.GetLocalNow()", TestRtcClockAdminApi);
        Run("Admin RTC clock: bad /clock/set body is 400 and leaves the offset off", TestRtcClockAdminBadBody);
    }

    private static void TestRtcClockAdminApi()
    {
        using var host = NewHostPaused();
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        Assert(IPAddress.IsLoopback(host.Admin!.BindAddress), "admin is loopback");
        Assert(host.Admin.Port != 17632 && host.Enip!.Port != 44819, "forbidden ports");
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + host.Admin.Port + "/") };

        using (var doc = JsonDocument.Parse(http.GetStringAsync("clock").GetAwaiter().GetResult()))
        {
            Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "GET /clock ok");
            Assert(!doc.RootElement.GetProperty("enabled").GetBoolean(), "default off");
            Assert(doc.RootElement.GetProperty("start").ValueKind == JsonValueKind.Null, "no start when off");
            Assert(host.Engine.RtcNow is null, "RtcNow unset when off");
        }

        var set = PostJson(http, "clock/set", "{\"start\":\"2026-11-25T06:14:50\"}");
        using (var doc = JsonDocument.Parse(set))
        {
            Assert(doc.RootElement.GetProperty("ok").GetBoolean() && doc.RootElement.GetProperty("enabled").GetBoolean(), "set enables");
            Assert(doc.RootElement.GetProperty("start").GetString()!.StartsWith("2026-11-25T06:14:50", StringComparison.Ordinal), "start echoed");
        }
        Assert(host.Engine.RtcNow is not null, "RtcNow hooked");
        DateTime t0 = host.Engine.RtcNow!();
        Thread.Sleep(200);
        DateTime t1 = host.Engine.RtcNow!();
        Assert(t1 > t0, "clock ticks (not pinned): " + t0.ToString("O") + " then " + t1.ToString("O"));
        Assert((t1 - t0).TotalMilliseconds >= 150, "elapsed is real time, dt=" + (t1 - t0).TotalMilliseconds + " ms");
        Assert(t0.Year == 2026 && t0.Month == 11 && t0.Day == 25 && t0.Hour == 6 && t0.Minute == 14, "wall components from start");

        var cleared = PostJson(http, "clock/clear", "{}");
        using (var doc = JsonDocument.Parse(cleared))
        {
            Assert(doc.RootElement.GetProperty("ok").GetBoolean(), "clear ok");
            Assert(!doc.RootElement.GetProperty("enabled").GetBoolean(), "cleared is off");
            Assert(doc.RootElement.GetProperty("start").ValueKind == JsonValueKind.Null, "start null after clear");
        }
        Assert(host.Engine.RtcNow is null, "RtcNow null after clear");
    }

    private static void TestRtcClockAdminBadBody()
    {
        using var host = NewHostPaused();
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + host.Admin!.Port + "/") };
        var resp = http.PostAsync("clock/set", new StringContent("{\"start\":\"not-a-date\"}", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        Assert((int)resp.StatusCode == 400, "bad start is 400, got " + (int)resp.StatusCode);
        Assert(host.Engine.RtcNow is null, "failed set leaves default off");
        var empty = http.PostAsync("clock/set", new StringContent("", Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        Assert((int)empty.StatusCode == 400, "empty body is 400");
    }



    private static void ForceFixturesOn(HttpClient http)
    {
        // I:0.0/15 and I:0.1/0 on so the 2:32 both-off branch is false.
        PostJson(http, "force/input", "{\"word\":0,\"value\":32768,\"mask\":32768}");
        PostJson(http, "force/input", "{\"word\":1,\"value\":1,\"mask\":1}");
    }

    private static bool Bit(EmulatorHost host, int element, int bit)
    {
        lock (host.Gate) return host.Data.GetBit(3, BenchFiles.TypeB, element, bit);
    }

    private static DateTime RtcNow(EmulatorHost host)
    {
        lock (host.Gate)
        {
            return host.Engine.RtcNow?.Invoke() ?? host.Clock.GetLocalNow().DateTime;
        }
    }

    private static DateTime WaitForBit(EmulatorHost host, int element, int bit, bool expected, TimeSpan limit, string what)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < limit)
        {
            if (Bit(host, element, bit) == expected)
                return RtcNow(host);
            Thread.Sleep(10);
        }
        throw new InvalidOperationException("timeout waiting for " + what + " rtc=" + Fmt(RtcNow(host)) + " B3:" + element + "/" + bit + "=" + Bit(host, element, bit));
    }

    private static void WaitMs(int ms) => Thread.Sleep(ms);

    private static bool PortFree(int port)
    {
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static string Sha256Hex(string path)
    {
        using var s = File.OpenRead(path);
        byte[] hash = SHA256.HashData(s);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string PostJson(HttpClient http, string path, string json)
    {
        var resp = http.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException(path + " HTTP " + (int)resp.StatusCode + " " + body);
        return body;
    }

    private static string Fmt(DateTime dt) => dt.ToString("yyyy-MM-ddTHH:mm:ss.fffffff");
}
