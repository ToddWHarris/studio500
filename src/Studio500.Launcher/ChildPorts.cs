// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Launcher 1.2.2: when the Launcher itself runs with --automation-port N (or
// STUDIO500_AUTOMATION_PORT=N), every app it starts from a tile gets its own automation port, so a scripted recording can
// drive the apps after a visual launch. Numbering: N+1 Logic, N+2 Emulator, N+3 Server status window, N+4 Machine Sim,
// N+5 View (Designer or HMI runtime, one at a time), N+6 Admin Settings, N+7 I/O Sim Panel (Setup retired Dec 2026). The headless Server has no automation port and gets none.
// Without the Launcher port nothing changes: no flag is added and the children start exactly as before.
// Same rules as each child binds 127.0.0.1 only, off unless passed, and never answers prompts.
// A child port that is already in use is not passed (the child starts without a port), the reason is kept for GET /children
// and printed to stderr, and no other process is stopped. The Launcher's own STUDIO500_AUTOMATION_PORT is never inherited
// by a child (SuiteLaunch removes it from the child environment), so a child never tries the Launcher's port.
// No Avalonia here: Studio500.Ladder.Verify links this file for its unit checks.
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Studio500.Launcher;

public static class ChildPorts
{
    public const string Logic = "logic", Emulator = "emulator", Server = "server", MachineSim = "machinesim", View = "view", Admin = "admin", IoSim = "iosim";

    public sealed record Slot(string Key, string Name, int Offset);

    /// <summary>Only apps that accept --automation-port (View since View 0.4.5). The headless Server is not here.</summary>
    public static readonly IReadOnlyList<Slot> Slots = new[]
    {
        new Slot(Logic, "Studio 500 Logic", 1),
        new Slot(Emulator, "Studio 500 Emulator", 2),
        new Slot(Server, "Studio 500 Server status window", 3),
        new Slot(MachineSim, "Studio 500 Machine Sim", 4),
        new Slot(View, "Studio 500 View", 5),
        new Slot(Admin, "Studio 500 Admin Settings", 6),
        new Slot(IoSim, "Studio 500 Emulator I/O Sim Panel", 7),
    };

    public sealed class Entry
    {
        public int? Port { get; set; }
        public int? Pid { get; set; }
        public string Status { get; set; } = "not started";
        public string Message { get; set; } = "";
        public DateTime? WhenLocal { get; set; }
    }

    static readonly object Gate = new();
    static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Launcher's own automation port, or null when it is off (the default; then nothing here does anything).</summary>
    public static int? BasePort { get; private set; }

    /// <summary>Is the port free on 127.0.0.1? Replaceable for the unit checks.</summary>
    public static Func<int, bool> IsFree { get; set; } = DefaultIsFree;

    /// <summary>Is the process still running? Replaceable for the unit checks.</summary>
    public static Func<int, bool> IsAlive { get; set; } = DefaultIsAlive;

    public static void Enable(int launcherPort) { lock (Gate) { BasePort = launcherPort; Entries.Clear(); } }

    /// <summary>For the unit checks: back to the default (off, nothing recorded).</summary>
    public static void Reset() { lock (Gate) { BasePort = null; Entries.Clear(); IsFree = DefaultIsFree; IsAlive = DefaultIsAlive; } }

    public static Slot? Find(string key) => Slots.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The port a child gets, or null when the Launcher port is off, the app takes no port, or N+offset is past 65535.</summary>
    public static int? PortFor(string key)
    {
        if (BasePort is not int b || Find(key) is not Slot s) return null;
        int p = b + s.Offset;
        return p is > 1024 and < 65536 ? p : null;
    }

    /// <summary>
    /// The child's arguments: unchanged when the Launcher port is off. Otherwise the same arguments plus
    /// --automation-port P when P is free; when P is in use the child starts without it and the reason is recorded.
    /// </summary>
    public static string[] ArgsFor(string key, string[] args)
    {
        if (PortFor(key) is not int port) return args;
        var slot = Find(key)!;
        lock (Gate)
        {
            if (!IsFree(port))
            {
                var prev = Entries.TryGetValue(key, out var e) ? e : null;
                string who = prev?.Pid is int pp && IsAlive(pp)
                    ? "the earlier " + slot.Name + " (pid " + pp + ") still holds it"
                    : "another program holds it";
                var msg = "Automation port " + port + " for " + slot.Name + " is in use (" + who + "). " + slot.Name
                    + " was started without an automation port. Nothing was stopped; close the program that holds " + port + " and start it again.";
                Entries[key] = new Entry { Port = port, Status = "port in use", Message = msg, WhenLocal = DateTime.Now };
                try { Console.Error.WriteLine(msg); } catch { }
                return args;
            }
            Entries[key] = new Entry { Port = port, Status = "starting", WhenLocal = DateTime.Now };
        }
        return args.Concat(new[] { Studio500.Core.Automation.AutomationServer.Flag, port.ToString(System.Globalization.CultureInfo.InvariantCulture) }).ToArray();
    }

    /// <summary>After the child started (pid when known).</summary>
    public static void Started(string key, int? pid)
    {
        if (BasePort is null || Find(key) is null) return;
        lock (Gate)
        {
            if (!Entries.TryGetValue(key, out var e)) return;
            e.Pid = pid;
            if (e.Status == "starting") e.Status = "started";
        }
    }

    /// <summary>The tile found the app already running and started nothing. Its port is kept only when it is the same
    /// process this Launcher started; otherwise the port is unknown (the app was started outside this Launcher run).</summary>
    public static void AlreadyRunning(string key, int? pid)
    {
        if (BasePort is null || Find(key) is not Slot slot) return;
        lock (Gate)
        {
            if (Entries.TryGetValue(key, out var e) && e.Pid is int p && pid == p) { e.Message = "already running; tile pressed again, nothing new started"; return; }
            Entries[key] = new Entry
            {
                Pid = pid, Status = "already running",
                Message = slot.Name + " was already running (not started by this Launcher run), so it has no Launcher-assigned port.",
                WhenLocal = DateTime.Now
            };
        }
    }

    /// <summary>The app cannot take a port (for example an older View); it starts without one and the reason is kept.</summary>
    public static void NotSupported(string key, string message)
    {
        if (BasePort is null || Find(key) is null) return;
        lock (Gate) Entries[key] = new Entry { Port = null, Status = "no port (not supported)", Message = message, WhenLocal = DateTime.Now };
    }

    /// <summary>View accepts --automation-port since 0.4.5. Reads "0.4.6+8d1bbde" or "0.4.6".</summary>
    public static bool ViewTakesPort(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;
        var core = version.Trim().Split('+', ' ')[0];
        return Version.TryParse(core, out var v) && v >= new Version(0, 4, 5);
    }

    /// <summary>GET /children: every app that can get a port, its port, pid, whether the process still runs and whether
    /// something listens on the port now.</summary>
    public static JsonObject ToJson()
    {
        var list = new JsonArray();
        lock (Gate)
        {
            foreach (var s in Slots)
            {
                Entries.TryGetValue(s.Key, out var e);
                int? port = PortFor(s.Key);
                bool? alive = e?.Pid is int pid ? IsAlive(pid) : null;
                string status = e?.Status ?? "not started";
                if (alive == false && status is "started" or "already running") status = "exited";
                var o = new JsonObject
                {
                    ["app"] = s.Key,
                    ["name"] = s.Name,
                    ["port"] = port,
                    ["status"] = status,
                    ["pid"] = e?.Pid,
                    ["running"] = alive,
                    ["listening"] = port is int p2 ? !IsFree(p2) : null,
                };
                if (!string.IsNullOrEmpty(e?.Message)) o["message"] = e!.Message;
                if (e?.WhenLocal is DateTime t) o["when"] = t.ToString("yyyy-MM-dd HH:mm:ss");
                list.Add(o);
            }
        }
        return new JsonObject
        {
            ["launcherPort"] = BasePort,
            ["numbering"] = "Launcher N; Logic N+1, Emulator N+2, Server status window N+3, Machine Sim N+4, View N+5, Admin Settings N+6, I/O Sim Panel N+7 (127.0.0.1 only). The headless Server takes no port.",
            ["children"] = list,
        };
    }

    static bool DefaultIsFree(int port)
    {
        try
        {
            var l = new TcpListener(IPAddress.Loopback, port);
            l.Start();
            l.Stop();
            return true;
        }
        catch (SocketException) { return false; }
    }

    static bool DefaultIsAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }
}
