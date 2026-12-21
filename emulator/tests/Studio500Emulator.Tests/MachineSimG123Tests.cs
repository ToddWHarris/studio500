using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using Studio500.Sim.Ml1100Host;
using Studio500Emulator;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator.Tests;

// 11/24 10:49 pass: G1 hold lease, G2 /sim/outputs, G3 single instance per port.
public static partial class Program
{
    private static void RunG123Tests()
    {
        Run("G1: pressed+holdMs lease holds while renewed, releases after holdMs with no renewal", TestLeaseBasic);
        Run("G1: holdMs clamp 100..10000, no holdMs = old behaviour, refused on other actions", TestLeaseClampAndCompat);
        Run("G1: lease counts wall-clock time while paused; release applies on step or resume", TestLeasePaused);
        Run("G1: unload, reset and load clear leases; active lease check allocates nothing", TestLeaseClearAndNoAlloc);
        Run("G1: a Gate stall (download, online edit) does not count against the lease", TestLeaseStall);
        Run("G2: /sim/outputs per slot (catalog, words), terminals off in Program, also in /sim/status", TestSimOutputs);
        Run("G3: lock + bind probe refuse a second instance, also an old-build ReuseAddress listener", TestInstanceLockInProcess);
        Run("G3: a second emulator process exits 3 'already running'; the first keeps serving; restart works", TestSecondInstanceProcess);
    }

    private static (EmulatorHost host, ManualClock clock, string root) LeaseHost()
    {
        string root = Path.Combine(Path.GetTempPath(), "studio500-lease-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        var clock = new ManualClock();
        var host = EmulatorHost.FromSlc(SlcPath(), clock);
        host.Sim.PathPolicy = new SimPathPolicy(root, null);
        File.WriteAllText(Path.Combine(root, "g.sim.json"), StudioGoodSim);
        host.Sim.Load("g.sim.json");
        Assert(host.Sim.State == SimState.Loaded, "load: " + string.Join(" | ", host.Sim.Errors));
        host.Sim.Run();
        return (host, clock, root);
    }

    private static bool I00(EmulatorHost h) => (h.Io.Field.Get(0) & 1) != 0;

    private static void TestLeaseBasic()
    {
        var (host, clock, root) = LeaseHost();
        try
        {
            var r = JsonDocument.Parse(host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":500}")).RootElement;
            Assert(r.GetProperty("holdMs").GetInt32() == 500 && !r.GetProperty("clamped").GetBoolean(), "reply holdMs 500");
            SimScan(host, clock, 2);
            Assert(I00(host) && host.Sim.LeaseCount == 1, "held");
            SimScan(host, clock, 200); // 400 ms
            Assert(I00(host), "still held at 400 ms");
            host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":500}"); // renew
            SimScan(host, clock, 200); // 400 ms after renew
            Assert(I00(host) && host.Sim.LeaseExpiries == 0, "renewal kept it");
            SimScan(host, clock, 60); // 520 ms after renew
            Assert(host.Sim.LeaseCount == 0 && host.Sim.LeaseExpiries == 1, "lease ran out");
            SimScan(host, clock, 2);
            Assert(!I00(host), "released: I:0/0 off");
            var st = JsonDocument.Parse(host.Sim.StatusJson()).RootElement;
            Assert(st.GetProperty("leaseExpiries").GetInt64() == 1 && st.GetProperty("leases").GetArrayLength() == 0, "status lease fields");
        }
        finally { host.Dispose(); try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestLeaseClampAndCompat()
    {
        var (host, clock, root) = LeaseHost();
        try
        {
            var lo = JsonDocument.Parse(host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":5}")).RootElement;
            Assert(lo.GetProperty("holdMs").GetInt32() == 100 && lo.GetProperty("clamped").GetBoolean(), "clamped up to 100");
            var hi = JsonDocument.Parse(host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":999999}")).RootElement;
            Assert(hi.GetProperty("holdMs").GetInt32() == 10000 && hi.GetProperty("clamped").GetBoolean(), "clamped down to 10000");
            var st = JsonDocument.Parse(host.Sim.StatusJson()).RootElement.GetProperty("leases");
            Assert(st.GetArrayLength() == 1 && st[0].GetProperty("id").GetString() == "pb1" && st[0].GetProperty("msLeft").GetDouble() == 10000, "status shows the lease");
            // pressed:true without holdMs: lease dropped, holds forever (old behaviour).
            var plain = JsonDocument.Parse(host.Sim.DeviceControl("pb1", "{\"pressed\":true}")).RootElement;
            Assert(!plain.TryGetProperty("holdMs", out _) && host.Sim.LeaseCount == 0, "no holdMs: no lease");
            SimScan(host, clock, 10000); // 20 s
            Assert(I00(host), "held 20 s without a lease");
            host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":300}");
            host.Sim.DeviceControl("pb1", "{\"pressed\":false,\"holdMs\":300}");
            Assert(host.Sim.LeaseCount == 0, "pressed:false drops the lease (holdMs ignored)");
            SimScan(host, clock, 2);
            Assert(!I00(host), "released by pressed:false");
            Throws<InvalidDataException>(() => host.Sim.DeviceControl("sel1", "{\"select\":\"Auto\",\"holdMs\":300}"), "holdMs with select refused");
            Throws<InvalidDataException>(() => host.Sim.DeviceControl("pb1", "{\"press\":true,\"holdMs\":300}"), "holdMs with press refused");
            Throws<InvalidDataException>(() => host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":\"x\"}"), "non-number holdMs refused");
            Throws<InvalidDataException>(() => host.Sim.DeviceControl("cyl1", "{\"pressed\":true,\"holdMs\":300}"), "lease on a non-button refused");
            Assert(host.Sim.LeaseCount == 0, "refused requests leave no lease");
        }
        finally { host.Dispose(); try { Directory.Delete(root, true); } catch { } }
    }

    private static void IdleScan(EmulatorHost h, ManualClock clock, int n)
    {
        // The scan loop while the sim is paused: ScanOnce plus AfterScanUnderGate (the hook is not called).
        for (int i = 0; i < n; i++) { clock.Advance(TimeSpan.FromMilliseconds(2)); lock (h.Gate) { h.Engine.ScanOnce(); h.Sim.AfterScanUnderGate(); } }
        h.Sim.Drain();
    }

    private static void TestLeasePaused()
    {
        var (host, clock, root) = LeaseHost();
        try
        {
            host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":300}");
            SimScan(host, clock, 2);
            Assert(I00(host), "held before pause");
            host.Sim.Pause();
            for (int k = 0; k < 5; k++) // a live panel renews every 200 ms through 1 s of pause
            {
                IdleScan(host, clock, 100);
                host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":300}");
            }
            Assert(I00(host) && host.Sim.LeaseCount == 1 && host.Sim.LeaseExpiries == 0, "pause does not drop a renewed hold");
            IdleScan(host, clock, 160); // panel died: 320 ms, wall clock, still paused
            Assert(host.Sim.LeaseCount == 0 && host.Sim.LeaseExpiries == 1, "lease runs out while paused");
            Assert(I00(host), "field frozen while paused (section 5): I:0/0 still on");
            host.Sim.Step("{\"scans\":1}");
            Assert(!I00(host), "release applied on the first step");
            // Same with resume instead of step.
            host.Sim.Run();
            host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":200}");
            SimScan(host, clock, 2);
            host.Sim.Pause();
            IdleScan(host, clock, 150);
            Assert(host.Sim.LeaseExpiries == 2 && I00(host), "second lease expired in pause");
            host.Sim.Run();
            SimScan(host, clock, 2);
            Assert(!I00(host), "release applied on resume");
        }
        finally { host.Dispose(); try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestLeaseClearAndNoAlloc()
    {
        var (host, clock, root) = LeaseHost();
        try
        {
            host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":10000}");
            SimScan(host, clock, 2);
            for (int i = 0; i < 50; i++) { clock.Advance(TimeSpan.FromMilliseconds(2)); lock (host.Gate) host.Sim.AfterScanUnderGate(); }
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++) { clock.Advance(TimeSpan.FromMilliseconds(2)); lock (host.Gate) host.Sim.AfterScanUnderGate(); while (host.Sim.Events.TryRead(out _)) { } }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
            Assert(bytes == 0, $"2000 ticks with an active lease allocate {bytes} bytes");
            host.Sim.Reset();
            Assert(host.Sim.LeaseCount == 0, "reset clears leases");
            host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":10000}");
            host.Sim.Load("g.sim.json");
            Assert(host.Sim.LeaseCount == 0, "load clears leases");
            host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":10000}");
            host.Sim.Unload();
            Assert(host.Sim.LeaseCount == 0, "unload clears leases");
        }
        finally { host.Dispose(); try { Directory.Delete(root, true); } catch { } }
    }

    private static void TestSimOutputs()
    {
        using var host = EmulatorHost.FromSlc(SlcPath(), new ManualClock(), SlotsLayout());
        var d = host.Data;
        lock (host.Gate)
        {
            d.SetWord(2, BenchFiles.TypeS, 1, 0, BenchFiles.RemoteRunS21);
            d.SetWord(0, BenchFiles.TypeO, 0, 0, 0x0018);
            d.SetWord(0, BenchFiles.TypeO, 2, 0, 0x0020);
            d.SetWord(0, BenchFiles.TypeO, 4, 1, 10000);
        }
        host.ForceOutput("{\"word\":0,\"bit\":0,\"value\":true}");
        var j = JsonDocument.Parse(host.Sim.OutputsJson()).RootElement;
        Assert(j.GetProperty("mode").GetString() == "Run" && j.GetProperty("terminalsLive").GetBoolean() && j.GetProperty("sim").GetString() == "unloaded", "run, live, no sim needed");
        var slots = j.GetProperty("slots");
        Assert(slots.GetArrayLength() == 5, "slots 0..4");
        Assert(slots[0].GetProperty("catalog").GetString() == "1763-L16BWA" && slots[0].GetProperty("words").GetArrayLength() == 4, "slot 0: 4 words");
        var w0 = slots[0].GetProperty("words")[0];
        Assert(w0.GetProperty("value").GetInt32() == 0x0019 && w0.GetProperty("kind").GetString() == "discrete" && w0.GetProperty("index").GetInt32() == 0, "O:0.0 terminals = data 0x18 plus forced bit 0");
        Assert(slots[0].GetProperty("words")[1].GetProperty("kind").GetString() == "reserved", "O:0.1 reserved");
        Assert(slots[1].GetProperty("catalog").GetString() == "1762-IQ16" && slots[1].GetProperty("words").GetArrayLength() == 0, "IQ16 slot listed, no output words");
        Assert(slots[2].GetProperty("words")[0].GetProperty("value").GetInt32() == 0x20 && slots[2].GetProperty("words")[0].GetProperty("index").GetInt32() == 4, "O:2.0");
        Assert(slots[4].GetProperty("catalog").GetString() == "1762-OF4" && slots[4].GetProperty("words")[1].GetProperty("value").GetInt32() == 10000, "O:4.1");
        lock (host.Gate) d.SetWord(2, BenchFiles.TypeS, 1, 0, 0x0021); // Remote Program
        j = JsonDocument.Parse(host.Sim.OutputsJson()).RootElement;
        Assert(!j.GetProperty("terminalsLive").GetBoolean() && j.GetProperty("mode").GetString() == "Program", "Program: not live");
        foreach (var s in j.GetProperty("slots").EnumerateArray())
            foreach (var w in s.GetProperty("words").EnumerateArray())
                Assert(w.GetProperty("value").GetInt32() == 0, "all terminals off in Program (forces too)");
        var st = JsonDocument.Parse(host.Sim.StatusJson()).RootElement;
        Assert(st.GetProperty("outputs").GetArrayLength() == 5, "/sim/status has outputs");
        host.Start(IPAddress.Loopback, 0, 0, startScanner: false);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Admin!.Port}/") };
        var r = http.GetAsync("sim/outputs").GetAwaiter().GetResult();
        Assert((int)r.StatusCode == 200 && r.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains("\"slots\""), "GET /sim/outputs 200");
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private static void TestInstanceLockInProcess()
    {
        string dir = Path.Combine(Path.GetTempPath(), "studio500-lock-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            int p1 = FreePort(), p2 = FreePort();
            using var a = EmulatorInstanceLock.TryAcquire(IPAddress.Loopback, new[] { p1, p2 }, out var m1, dir);
            Assert(a is not null && m1 is null, "first acquire: " + m1);
            Assert(File.Exists(Path.Combine(dir, $"studio500-ml1100-emulator-{p1}.lock")) && File.ReadAllText(Path.Combine(dir, $"studio500-ml1100-emulator-{p1}.pid")).StartsWith($"pid {Environment.ProcessId}\n"), "lock and pid files");
            var b = EmulatorInstanceLock.TryAcquire(IPAddress.Loopback, new[] { p1, p2 }, out var m2, dir);
            Assert(b is null && m2!.Contains("already running") && m2.Contains($"pid {Environment.ProcessId}") && m2.Contains($"ports {p1}, {p2}"), "second acquire refused: " + m2);
            a!.Dispose();
            using var c = EmulatorInstanceLock.TryAcquire(IPAddress.Loopback, new[] { p1, p2 }, out var m3, dir);
            Assert(c is not null, "after release the lock is free again: " + m3);
            c!.Dispose();
            // An emulator from an older build: no lock, listens with ReuseAddress (SO_REUSEADDR + SO_REUSEPORT on Linux).
            int p3 = FreePort();
            var old = new TcpListener(IPAddress.Loopback, p3);
            old.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            old.Start();
            try
            {
                var d = EmulatorInstanceLock.TryAcquire(IPAddress.Loopback, new[] { p3 }, out var m4, dir);
                Assert(d is null && m4!.Contains("already in use"), "old-build listener detected by the bind probe: " + m4);
            }
            finally { old.Stop(); }
            Assert(EmulatorInstanceLock.TryAcquire(IPAddress.Loopback, new[] { 0 }, out _, dir) is not null, "port 0 is not locked");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static string DotnetHost()
    {
        // .../dotnet/shared/Microsoft.NETCore.App/<ver>/System.Private.CoreLib.dll -> .../dotnet/dotnet
        string rt = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string root = Path.GetFullPath(Path.Combine(rt, "..", "..", ".."));
        string exe = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        return File.Exists(exe) ? exe : "dotnet";
    }

    private static Process StartEmulator(int enip, int admin, string runtimeDir)
    {
        var psi = new ProcessStartInfo(DotnetHost())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Studio500Emulator.dll"));
        foreach (var a in new[] { "--slc", SlcPath(), "--port", enip.ToString(), "--admin-port", admin.ToString() }) psi.ArgumentList.Add(a);
        psi.Environment["XDG_RUNTIME_DIR"] = runtimeDir;
        return Process.Start(psi)!;
    }

    private static bool Healthy(int admin)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            return http.GetStringAsync($"http://127.0.0.1:{admin}/health").GetAwaiter().GetResult().Contains("\"ok\":true");
        }
        catch { return false; }
    }

    private static bool WaitHealthy(int admin, int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { if (Healthy(admin)) return true; Thread.Sleep(100); }
        return false;
    }

    private static void TestSecondInstanceProcess()
    {
        string dir = Path.Combine(Path.GetTempPath(), "studio500-lockp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        int enip = FreePort(), admin = FreePort();
        Process? first = null, third = null;
        try
        {
            first = StartEmulator(enip, admin, dir);
            Assert(WaitHealthy(admin, 20000), "first instance healthy");
            // A few ENIP connections so the first instance has accepted sockets (TIME_WAIT on restart).
            for (int i = 0; i < 3; i++) { using var c = new TcpClient(); c.Connect(IPAddress.Loopback, enip); }
            using (var second = StartEmulator(enip, admin, dir))
            {
                Assert(second.WaitForExit(20000), "second instance exits");
                string err = second.StandardError.ReadToEnd();
                Assert(second.ExitCode == EmulatorInstanceLock.AlreadyRunningExitCode, $"second exit {second.ExitCode}: {err}");
                Assert(err.Contains("already running") && err.Contains($"pid {first.Id}") && err.Contains($"{enip}, {admin}"), "message names pid and ports: " + err);
                Assert(!second.StandardOutput.ReadToEnd().Contains("Admin API"), "second never reached the listeners");
            }
            int ok = 0;
            for (int i = 0; i < 20; i++) if (Healthy(admin)) ok++;
            Assert(ok == 20, $"first instance answers every request ({ok}/20)");
            using (var c = new TcpClient()) { c.Connect(IPAddress.Loopback, enip); Assert(c.Connected, "first instance ENIP still accepts"); }
            // Keep connections open while the first dies, so its side closes first and leaves TIME_WAIT on the ports.
            using var holdEnip = new TcpClient(); holdEnip.Connect(IPAddress.Loopback, enip);
            using var holdAdmin = new TcpClient(); holdAdmin.Connect(IPAddress.Loopback, admin);
            first.Kill(entireProcessTree: true);
            first.WaitForExit(10000);
            Thread.Sleep(200);
            third = StartEmulator(enip, admin, dir);
            bool up = WaitHealthy(admin, 20000);
            string thirdErr = up ? "" : (third.HasExited ? third.StandardError.ReadToEnd() : "(still running, not healthy)");
            Assert(up, "restart on the same ports right after the first stopped (TIME_WAIT is not a clash): " + thirdErr);
        }
        finally
        {
            foreach (var p in new[] { first, third })
                if (p is not null) { try { if (!p.HasExited) p.Kill(entireProcessTree: true); p.WaitForExit(10000); } catch { } p.Dispose(); }
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void TestLeaseStall()
    {
        var (host, clock, root) = LeaseHost();
        try
        {
            host.Sim.DeviceControl("pb1", "{\"pressed\":true,\"holdMs\":300}");
            SimScan(host, clock, 50); // 100 ms
            clock.Advance(TimeSpan.FromMilliseconds(1500)); // Gate held 1.5 s: no scans, no renewals possible
            SimScan(host, clock, 1);
            Assert(host.Sim.LeaseCount == 1 && I00(host), "stall not counted: lease still held");
            SimScan(host, clock, 90); // 180 ms more: 100 + 2 + 180 = 282 ms of counted time
            Assert(host.Sim.LeaseCount == 1, "still inside 300 ms of counted time");
            SimScan(host, clock, 15); // 312 ms
            Assert(host.Sim.LeaseCount == 0 && host.Sim.LeaseExpiries == 1, "expires on counted time");
        }
        finally { host.Dispose(); try { Directory.Delete(root, true); } catch { } }
    }
}
