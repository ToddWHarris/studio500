// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// the Launcher passes each app it starts its own automation port when the Launcher itself runs
// with --automation-port N. Unit checks on Studio500.Launcher/ChildPorts.cs (linked into Verify) plus source needles.
using System.Net;
using System.Net.Sockets;
using Studio500.Launcher;

namespace Studio500.Ladder.Verify;

static class ChildPortChecks
{
    static string Short(string j) => j.Length > 160 ? j[..160] + "..." : j;

    public static void Run(Action<string, bool, string?> C, Action<string> Info, Func<string, string> Src)
    {
        Info("Launcher passes per-app automation ports ");
        C("Launcher version is 1.2.2 or later", PunchListChecks.VersionAtLeast(Src("Studio500.Launcher/LauncherRevision.cs"), "1.2.2"), "");
        const string F = Studio500.Core.Automation.AutomationServer.Flag;
        try
        {
            ChildPorts.Reset();
            var a = new[] { "--ladder", "x.s5l" };
            C("off by default: a child's arguments are unchanged", ReferenceEquals(ChildPorts.ArgsFor(ChildPorts.Logic, a), a) && ChildPorts.PortFor(ChildPorts.Logic) is null, "");
            C("off by default: /children shows no Launcher port", ChildPorts.ToJson()["launcherPort"] is null, "");

            ChildPorts.Enable(18750);
            var alive = new HashSet<int>();
            var busy = new HashSet<int>();
            ChildPorts.IsFree = p => !busy.Contains(p);
            ChildPorts.IsAlive = pid => alive.Contains(pid);
            C("numbering N+1 Logic, N+2 Emulator, N+3 Server status, N+4 Machine Sim, N+5 View, N+6 Admin Settings, N+7 I/O Sim Panel",
                ChildPorts.PortFor(ChildPorts.Logic) == 18751 && ChildPorts.PortFor(ChildPorts.Emulator) == 18752 && ChildPorts.PortFor(ChildPorts.Server) == 18753
                && ChildPorts.PortFor(ChildPorts.MachineSim) == 18754 && ChildPorts.PortFor(ChildPorts.View) == 18755 && ChildPorts.PortFor(ChildPorts.Admin) == 18756 && ChildPorts.PortFor(ChildPorts.IoSim) == 18757, "");
            var la = ChildPorts.ArgsFor(ChildPorts.Logic, a);
            C("Logic gets --automation-port 18751 after its own arguments", la.SequenceEqual(new[] { "--ladder", "x.s5l", F, "18751" }), string.Join(" ", la));
            var hs = new[] { "--no-tray" };
            C("an app with no port (headless Server) gets nothing", ReferenceEquals(ChildPorts.ArgsFor("headless-server", hs), hs) && ChildPorts.PortFor("headless-server") is null, "");
            ChildPorts.Started(ChildPorts.Logic, 4242); alive.Add(4242); busy.Add(18751);
            var j = ChildPorts.ToJson().ToJsonString();
            C("/children lists Logic with its port and pid", j.Contains("\"app\":\"logic\"") && j.Contains("\"port\":18751") && j.Contains("\"pid\":4242") && j.Contains("\"status\":\"started\""), Short(j));

            // Relaunch while the earlier Logic still holds 18751: no second port, the reason names that pid, nothing stopped.
            var again = ChildPorts.ArgsFor(ChildPorts.Logic, a);
            j = ChildPorts.ToJson().ToJsonString();
            C("port in use: the child starts without a port", ReferenceEquals(again, a), string.Join(" ", again));
            C("port in use: the message names the earlier pid and says nothing was stopped",
                j.Contains("port in use") && j.Contains("pid 4242") && j.Contains("Nothing was stopped"), Short(j));

            // The earlier Logic exited and freed the port: the next start gets the same port again (no stale holder).
            alive.Remove(4242); busy.Remove(18751);
            var fresh = ChildPorts.ArgsFor(ChildPorts.Logic, a);
            ChildPorts.Started(ChildPorts.Logic, 4343); alive.Add(4343);
            j = ChildPorts.ToJson().ToJsonString();
            C("relaunch after exit gets the same port and the new pid", fresh.Contains("18751") && j.Contains("\"pid\":4343") && !j.Contains("pid 4242"), Short(j));

            busy.Add(18752);
            ChildPorts.ArgsFor(ChildPorts.Emulator, Array.Empty<string>());
            j = ChildPorts.ToJson().ToJsonString();
            C("port held by another program: clear message, not passed", j.Contains("another program holds it"), Short(j));

            ChildPorts.Started(ChildPorts.Admin, 5555);
            ChildPorts.ArgsFor(ChildPorts.Admin, new[] { "--admin" }); ChildPorts.Started(ChildPorts.Admin, 5555);
            j = ChildPorts.ToJson().ToJsonString();
            C("a child that exited shows as exited", j.Contains("\"app\":\"admin\"") && j.Contains("\"status\":\"exited\""), Short(j));

            ChildPorts.AlreadyRunning(ChildPorts.Server, 6198); alive.Add(6198);
            j = ChildPorts.ToJson().ToJsonString();
            C("an app already running outside this Launcher run gets no claimed port", j.Contains("already running") && j.Contains("not started by this Launcher run"), Short(j));

            C("View takes a port only from 0.4.5", ChildPorts.ViewTakesPort("0.4.6+8d1bbde") && ChildPorts.ViewTakesPort("0.4.5") && !ChildPorts.ViewTakesPort("0.4.4+9abbaed") && !ChildPorts.ViewTakesPort(null), "");

            ChildPorts.Enable(65534);
            C("ports past 65535 are not passed", ChildPorts.PortFor(ChildPorts.Logic) == 65535 && ChildPorts.PortFor(ChildPorts.Emulator) is null, "");

            ChildPorts.Reset();
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
            int held = ((IPEndPoint)l.LocalEndpoint).Port;
            bool seenBusy = !ChildPorts.IsFree(held);
            l.Stop();
            C("the real port probe sees a port in use on 127.0.0.1 and free after", seenBusy && ChildPorts.IsFree(held), "port " + held);
        }
        catch (Exception ex) { C("ChildPorts unit checks ran", false, ex.Message); }
        finally { ChildPorts.Reset(); }

        var sl = Src("Studio500.Launcher/SuiteLaunch.cs");
        foreach (var k in new[] { "Logic", "Emulator", "Server", "Admin", "IoSim", "MachineSim", "View" })
            C("SuiteLaunch passes a port to " + k, sl.Contains("ChildPorts." + k + ",", StringComparison.Ordinal) || sl.Contains("ChildPorts." + k + ")", StringComparison.Ordinal), "");
        C("the headless Server start is unchanged (no port)", sl.Contains("StartApp(app, true, \"studio500-server\", ServerTraySupport.NoTrayFlag)", StringComparison.Ordinal), "");
        C("children never inherit the Launcher's STUDIO500_AUTOMATION_PORT", System.Text.RegularExpressions.Regex.Matches(sl, @"NoInheritedPort\((psi|wrapped)\);").Count >= 3, "");
        C("Launcher port has GET /children", Src("Studio500.Launcher/App.cs").Contains("s.Add(\"children\"", StringComparison.Ordinal) && Src("Studio500.Launcher/App.cs").Contains("ChildPorts.Enable(autoPort)", StringComparison.Ordinal), "");
    }
}
