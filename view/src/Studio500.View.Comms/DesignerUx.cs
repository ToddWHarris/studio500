// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// 0.3.12.2 Designer UX streamlining. Pure, display-free logic so the offline suite can
// test it: auto-link of <Machine>/Logic/*.s5l, diagnostic click-to-jump targets, the status pill, the one-click
// Compile destination and the Test Run local endpoint probe (127.0.0.1 only).
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

// ------------------------------------------------------------------ 2. auto-link <Machine>/Logic/*.s5l

public enum AutoLinkKind { NotApplicable, AlreadyLinked, NoLogicFiles, Linked, Multiple, Unreadable }

public sealed record AutoLinkResult(AutoLinkKind Kind, string? LogicFolder, IReadOnlyList<string> Files, string? Relative = null, string? Error = null)
{
    /// <summary>Quiet status note for the Designer status bar, or null.</summary>
    public string? Note => Kind switch
    {
        AutoLinkKind.Linked => "Auto-linked PLC project: " + Relative,
        AutoLinkKind.Multiple => $"Found {Files.Count} PLC projects in Logic/",
        AutoLinkKind.Unreadable => "Logic/" + Path.GetFileName(Files[0]) + " could not be read, not linked: " + Error,
        _ => null,
    };
}

public static class PlcAutoLink
{
    /// <summary>The sibling &lt;Machine&gt;/Logic/ folder of a project that lives in &lt;Machine&gt;/View/ (or a legacy
    /// &lt;Machine&gt;/work/), or null.</summary>
    public static string? LogicFolder(EditableProject p)
    {
        if (ViewFile.MachineFolder(p) is not string m) return null;
        var logic = Path.Combine(m, "Logic");
        return Directory.Exists(logic) ? logic : null;
    }

    /// <summary>True when the project has no .s5l link, or its link points at a file that is not on disk.</summary>
    public static bool NeedsLink(EditableProject p) => PlcLink.ResolvePath(p) is not string f || !File.Exists(f);

    /// <summary>The .s5l files in Logic/ (sorted, .s5l only: a .RSS or any other file is never picked).</summary>
    public static List<string> Candidates(string logicFolder) =>
        Directory.EnumerateFiles(logicFolder)
            .Where(f => Path.GetExtension(f).Equals(".s5l", StringComparison.OrdinalIgnoreCase) && PlcProjectDb.RefusePath(f) is null)
            .OrderBy(f => f, StringComparer.Ordinal).ToList();

    /// <summary>Project opened or created: when it has no usable link and Logic/ holds exactly one .s5l, link it as
    /// ../Logic/NAME.s5l (relative to the View/ folder). Several: Multiple (the Designer shows a Link banner). The .s5l is
    /// only read (PlcLink.Load) to check it parses; it is never written.</summary>
    public static AutoLinkResult Apply(EditableProject p)
    {
        var logic = LogicFolder(p);
        if (logic is null) return new(AutoLinkKind.NotApplicable, null, []);
        if (!NeedsLink(p)) return new(AutoLinkKind.AlreadyLinked, logic, []);
        var files = Candidates(logic);
        if (files.Count == 0) return new(AutoLinkKind.NoLogicFiles, logic, files);
        if (files.Count > 1) return new(AutoLinkKind.Multiple, logic, files);
        try { PlcLink.Load(files[0]); }
        catch (Exception ex) { return new(AutoLinkKind.Unreadable, logic, files, Error: ex.Message); }
        var baseDir = p.LinkBase ?? Path.GetDirectoryName(Path.GetFullPath(p.S5vPath ?? p.ManifestPath ?? logic))!;
        var rel = Path.GetRelativePath(Path.GetFullPath(baseDir), files[0]).Replace('\\', '/');
        p.Station.PlcProjectFile = rel;
        p.Dirty = true;
        return new(AutoLinkKind.Linked, logic, files, rel);
    }
}

// ------------------------------------------------------------------ 3. status pill and click-to-jump

public enum PillKind { Clean, Warnings, Errors }

public readonly record struct ValidationPill(PillKind Kind, string Text, Rgba Color)
{
    public static readonly Rgba Green = new(255, 0x1F, 0x8A, 0x4C);
    public static readonly Rgba Amber = new(255, 0xB3, 0x6B, 0x00);
    public static readonly Rgba Red = new(255, 0xC6, 0x28, 0x28);

    /// <summary>"0 errors" green; "N warning(s)" amber (only shown on an explicit Validate); "N error(s)" red.</summary>
    public static ValidationPill From(int errors, int warnings, bool showWarnings)
    {
        if (errors > 0) return new(PillKind.Errors, errors == 1 ? "1 error" : $"{errors} errors", Red);
        if (showWarnings && warnings > 0) return new(PillKind.Warnings, warnings == 1 ? "0 errors, 1 warning" : $"0 errors, {warnings} warnings", Amber);
        return new(PillKind.Clean, "0 errors", Green);
    }

    /// <summary>Open the Errors list automatically (errors, or warnings on an explicit Validate).</summary>
    public bool OpensErrors => Kind != PillKind.Clean;
}

/// <summary>Where a diagnostic row jumps: Page is a Designer page (screen, tags, tagdb, alarms, station, users, help,
/// events, screenselect) or null when the row has no place; Screen and Object for screen diagnostics.</summary>
public sealed record DiagnosticTarget(string? Page, string? Screen = null, string? Object = null)
{
    static readonly Regex ScreenRx = new(@"^screen (?<s>[^\s:]+):?(?: object (?<o>[^\s:]+))?", RegexOptions.Compiled);

    public static string Strip(string row)
    {
        foreach (var pre in new[] { "ERROR  ", "WARNING  ", "NOTE  " })
            if (row.StartsWith(pre, StringComparison.Ordinal)) return row[pre.Length..];
        return row;
    }

    public static DiagnosticTarget Parse(string row, IEnumerable<string> screenIds)
    {
        var m = Strip(row);
        var ids = new HashSet<string>(screenIds, StringComparer.OrdinalIgnoreCase);
        var sm = ScreenRx.Match(m);
        if (sm.Success && ids.Contains(sm.Groups["s"].Value))
        {
            var s = ids.First(i => i.Equals(sm.Groups["s"].Value, StringComparison.OrdinalIgnoreCase));
            if (m.EndsWith(": no help text", StringComparison.Ordinal)) return new("screen", s);
            return new("screen", s, sm.Groups["o"].Success ? sm.Groups["o"].Value : null);
        }
        if (m.StartsWith("screen number ", StringComparison.Ordinal)) return new("screenselect");
        if (m.StartsWith("Tag Database ", StringComparison.Ordinal)) return new("tagdb");
        if (m.StartsWith("tag ", StringComparison.Ordinal)) return new("tags");
        if (m.StartsWith("alarm ", StringComparison.Ordinal) || m.Contains("alarms still use example text")) return new("alarms");
        if (m.StartsWith("project event ", StringComparison.Ordinal)) return new("events");
        if (m.StartsWith("station", StringComparison.Ordinal)) return new("station");
        if (m.StartsWith("example users", StringComparison.Ordinal)) return new("users");
        return new DiagnosticTarget(Page: null);
    }
}

// ------------------------------------------------------------------ 1. one-click Compile

public static class OneClickCompile
{
    /// <summary>The toolbar Compile destination: &lt;Machine&gt;/Runtime/NAME.s5r (ViewFile.DefaultRuntimePath).</summary>
    public static string Destination(string s5v) => ViewFile.DefaultRuntimePath(s5v);

    /// <summary>What the toolbar Compile does first: Save when there are unsaved edits, Save As when the project has no .s5v yet.</summary>
    public static string SaveStep(bool dirty, string? s5vPath) => s5vPath is null ? "saveas" : dirty ? "save" : "none";

    public static string Banner(ViewFile.CompileResult r) =>
        "Compiled " + r.Path + (r.Warnings.Count > 0 ? $" ({r.Warnings.Count} warning(s))" : "");
}

// ------------------------------------------------------------------ 4. Test Run local endpoint

public sealed record EndpointChoice(string? Endpoint, string Reason, IReadOnlyList<int> Probed);

public static class LocalEndpointProbe
{
    /// <summary>the team's ports: never probed, never used.</summary>
    public static readonly int[] ForbiddenPorts = [44819, 17632];
    /// <summary>The standard local Studio 500 Emulator / Sim EtherNet/IP ports, after the project's own loopback ports.</summary>
    public static readonly int[] StandardPorts = [44838, 44858, 44878, 44828, 44818];
    public const int ProbeTimeoutMs = 150;

    static bool IsLoopback(string host) => IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);

    /// <summary>Probe order: the project's loopback endpoint ports (active first), then the standard ports; forbidden
    /// ports and anything not on 127.0.0.1 are dropped.</summary>
    public static List<int> Candidates(StationFile st)
    {
        var ports = new List<int>();
        void Add(PlcEndpoint e) { if (IsLoopback(e.Host) && !ports.Contains(e.Port)) ports.Add(e.Port); }
        if (st.Endpoints.TryGetValue(st.ActiveEndpoint, out var a)) Add(a);
        foreach (var e in st.Endpoints.Values) Add(e);
        foreach (var p in StandardPorts) if (!ports.Contains(p)) ports.Add(p);
        return ports.Where(p => p is > 0 and < 65536 && !ForbiddenPorts.Contains(p)).ToList();
    }

    /// <summary>A short TCP connect to 127.0.0.1:port (nothing is sent). Refuses a forbidden port without connecting.</summary>
    public static async Task<bool> Listening(int port, int timeoutMs = ProbeTimeoutMs)
    {
        if (ForbiddenPorts.Contains(port)) throw new InvalidOperationException($"port {port} is never probed");
        using var c = new TcpClient(AddressFamily.InterNetwork);
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await c.ConnectAsync(IPAddress.Loopback, port, cts.Token); return c.Connected; }
        catch { return false; }
    }

    /// <summary>The Test Run endpoint. An explicit override (CLI --endpoint / STUDIO500_HMI_ENDPOINT) wins. A project whose
    /// active device is not on loopback (a confirmed bench device set on the Station page) keeps it. Otherwise all
    /// candidates are probed in parallel on 127.0.0.1 and the first listening one in candidate order is used: the station
    /// key whose loopback port matches (keeps its name and ReadOnly), else "127.0.0.1:PORT". None listening: the active
    /// endpoint, as before. A device blocked in plc-access.json is never chosen by the probe; 44819 / 17632 are never probed.</summary>
    public static async Task<EndpointChoice> Choose(StationFile st, string? explicitOverride, Func<int, Task<bool>>? probe = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitOverride)) return new(explicitOverride, "explicit endpoint override " + explicitOverride, []);
        if (st.Endpoints.TryGetValue(st.ActiveEndpoint, out var a) && !IsLoopback(a.Host) && !PcccClient.ProtectedHosts.Contains(a.Host))
            return new(st.ActiveEndpoint, $"project device {st.ActiveEndpoint} ({a.Host}:{a.Port}) set on the Station page", []);
        var ports = Candidates(st);
        probe ??= p => Listening(p);
        var results = await Task.WhenAll(ports.Select(async p => (p, ok: await probe(p))));
        foreach (var (p, ok) in results)
        {
            if (!ok) continue;
            if (a is not null && IsLoopback(a.Host) && a.Port == p) return new(st.ActiveEndpoint, $"local emulator listening on 127.0.0.1:{p} ({st.ActiveEndpoint})", ports);
            var key = st.Endpoints.FirstOrDefault(kv => IsLoopback(kv.Value.Host) && kv.Value.Port == p).Key;
            return new(key ?? $"127.0.0.1:{p}", $"local emulator listening on 127.0.0.1:{p}" + (key is null ? "" : $" ({key})"), ports);
        }
        // Nothing listening: the active endpoint as before, unless it is a blocked real-PLC placeholder
        // (then the first loopback station endpoint, else the default emulator 127.0.0.1:44838; it simply gets no comms).
        if (a is not null && PcccClient.ProtectedHosts.Contains(a.Host))
        {
            var lk = st.Endpoints.FirstOrDefault(kv => IsLoopback(kv.Value.Host)).Key;
            return new(lk ?? "127.0.0.1:" + StationDefaults.Port, "no local emulator answered; the active device is the blocked " + a.Host + ", so Test Run uses " + (lk ?? "127.0.0.1:" + StationDefaults.Port), ports);
        }
        return new(st.ActiveEndpoint, "no local emulator answered on 127.0.0.1; using " + st.ActiveEndpoint, ports);
    }
}

/// <summary>0.3.12.3: the OK popup after an explicit Validate or Compile. Save stays quiet.</summary>
public static class ExplicitFeedback
{
    static string N(int n, string one) => n == 1 ? "1 " + one : n + " " + one + "s";
    static string Found(int errors, int warnings) =>
        $"found {errors} error(s)" + (warnings > 0 ? $" (and {warnings} warning(s))" : "");

    public static string ValidateTitle(int errors) => errors > 0 ? "Validation found errors" : "Validation passed";

    /// <summary>0.3.12.4: the OK popup lists tag, screen, alarm, error and warning counts.</summary>
    public static string Validate(int errors, int warnings, int tags = 0, int screens = 0, int alarms = 0)
    {
        var counts = $"{N(tags, "tag")}, {N(screens, "screen")}, {N(alarms, "alarm")}, {N(errors, "error")}, {N(warnings, "warning")}.";
        if (errors > 0)
            return "Validation " + Found(errors, warnings) + ". " + counts + " See the Errors list below to jump to each issue.";
        return "Validation passed: " + counts + (warnings > 0 ? " See the Errors list below for the warnings." : "");
    }

    /// <summary>The .s5r path shown short: relative to the machine folder (Runtime/NAME.s5r) when it is beside View/.</summary>
    public static string ShortRuntimePath(string s5rPath, string? s5vPath)
    {
        if (s5vPath is not null)
        {
            var viewDir = Path.GetDirectoryName(Path.GetFullPath(s5vPath));
            var machine = viewDir is not null && string.Equals(Path.GetFileName(viewDir), "View", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(viewDir) : viewDir;
            if (machine is not null)
            {
                var rel = Path.GetRelativePath(machine, Path.GetFullPath(s5rPath));
                if (!rel.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(rel)) return rel.Replace('\\', '/');
            }
        }
        return s5rPath;
    }

    public static string Compiled(string s5rPath, string? s5vPath, int warnings) =>
        "Compiled " + ShortRuntimePath(s5rPath, s5vPath) + " (0 errors" + (warnings > 0 ? ", " + N(warnings, "warning") : "") + ").\n\nFull path: " + s5rPath;

    public static string CompileBlocked(int errors, int warnings) =>
        "Compile stopped: validation " + Found(errors, warnings) + ". Nothing was written. See the Errors list below to jump to each issue.";
}
