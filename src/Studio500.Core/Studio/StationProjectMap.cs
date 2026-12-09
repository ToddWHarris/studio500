// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Resolves a real project JSON (tag map) for the OPC server. When a station has no TagMapFile
// (or the named file is missing), this looks for setup.json beside the connections list, a
// project JSON next to the station's .s5l / machine folder, or the shipped emulator-test.json
// / bench-mint.json. It never invents tags.
using Studio500.Core.Config;
using Studio500.Core.Plc;

namespace Studio500.Core.Studio;

public static class StationProjectMap
{
    /// <summary>Resolve a project JSON for this station. Throws a short, user-facing message when nothing real exists.</summary>
    public static string Resolve(PlcStation station, string connectionsPath)
    {
        if (TryResolve(station, connectionsPath, out var path, out var error) && path is not null)
            return path;
        throw new InvalidOperationException(error ?? ("Station '" + station.Name + "' has no tag map file. The OPC server needs a project JSON (for example bench-mint.json or a setup.json next to the station .s5l)."));
    }

    public static bool TryResolve(PlcStation station, string connectionsPath, out string? path, out string? error)
    {
        path = null;
        error = null;
        var hits = new List<(string Path, int Score, int Tags)>();

        string? logic = HmiLaunch.CurrentLogicProgram();
        string? machine = !string.IsNullOrWhiteSpace(logic) ? ProjectLayout.MachineDirForSource(logic) : null;
        var localRoots = LocalRoots(connectionsPath, machine, logic);

        if (!string.IsNullOrWhiteSpace(station.TagMapFile))
        {
            var named = ResolveNamed(station.TagMapFile.Trim(), connectionsPath);
            if (named is not null && ScoreMap(named, station, preferNamed: true, localRoots) is { } namedHit)
                hits.Add(namedHit);
        }

        foreach (var dir in SearchDirs(connectionsPath, machine, logic))
        {
            foreach (var candidate in MapsIn(dir))
            {
                if (ScoreMap(candidate, station, preferNamed: false, localRoots) is { } hit
                    && hits.All(h => !string.Equals(h.Path, hit.Path, StringComparison.OrdinalIgnoreCase)))
                    hits.Add(hit);
            }
        }

        var best = hits.OrderByDescending(h => h.Score).ThenByDescending(h => h.Tags).FirstOrDefault();
        if (best.Path is not null)
        {
            path = best.Path;
            return true;
        }

        error = "Station '" + station.Name + "' has no tag map file, and no existing project JSON could be resolved (setup.json beside the connections list, a project JSON next to the station .s5l, or shipped emulator-test.json / bench-mint.json). The server does not invent tags.";
        return false;
    }

    /// <summary>A project JSON for a machine folder (Start Station): existing setup/project JSON, else a shipped default map.</summary>
    public static string? FindForMachine(string? machineDir, string? logicPath)
    {
        var dummy = new PlcStation { Name = "Start Station", Ip = "127.0.0.1", Port = StartStation.EnipPort };
        var hits = new List<(string Path, int Score, int Tags)>();
        var localRoots = LocalRoots(null, machineDir, logicPath);
        foreach (var dir in SearchDirs(null, machineDir, logicPath))
        {
            foreach (var candidate in MapsIn(dir))
            {
                if (ScoreMap(candidate, dummy, preferNamed: false, localRoots) is { } hit
                    && hits.All(h => !string.Equals(h.Path, hit.Path, StringComparison.OrdinalIgnoreCase)))
                    hits.Add(hit);
            }
        }
        return hits.OrderByDescending(h => h.Score).ThenByDescending(h => h.Tags).FirstOrDefault().Path;
    }

    public static bool IsProjectMap(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var name = Path.GetFileName(path);
            if (name.Equals(PlcConnectionStore.FileName, StringComparison.OrdinalIgnoreCase)) return false;
            if (name.Equals("users.json", StringComparison.OrdinalIgnoreCase)) return false;
            if (name.EndsWith(StudioProjectManifest.FileExtension, StringComparison.OrdinalIgnoreCase)) return false;
            var cfg = ConfigStore.Load(path);
            return ConfigStore.Validate(cfg).Count == 0;
        }
        catch { return false; }
    }

    static string? ResolveNamed(string name, string connectionsPath)
    {
        try
        {
            var full = Path.IsPathRooted(name)
                ? name
                : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(connectionsPath)) ?? ".", name));
            return File.Exists(full) ? full : null;
        }
        catch { return null; }
    }

    static List<string> LocalRoots(string? connectionsPath, string? machineDir, string? logicPath)
    {
        var roots = new List<string>();
        void Add(string? d)
        {
            if (string.IsNullOrWhiteSpace(d)) return;
            try
            {
                var full = Path.GetFullPath(d);
                if (roots.All(r => !string.Equals(r, full, StringComparison.OrdinalIgnoreCase)))
                    roots.Add(full);
            }
            catch { }
        }
        Add(machineDir);
        if (!string.IsNullOrWhiteSpace(logicPath))
        {
            try { Add(Path.GetDirectoryName(Path.GetFullPath(logicPath))); } catch { }
        }
        if (!string.IsNullOrWhiteSpace(connectionsPath))
        {
            try { Add(Path.GetDirectoryName(Path.GetFullPath(connectionsPath))); } catch { }
        }
        return roots;
    }

    static bool IsUnder(string path, IReadOnlyList<string> roots)
    {
        string full;
        try { full = Path.GetFullPath(path); } catch { return false; }
        foreach (var r in roots)
        {
            var prefix = r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (full.Equals(r, StringComparison.OrdinalIgnoreCase)) return true;
            if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static (string Path, int Score, int Tags)? ScoreMap(string path, PlcStation station, bool preferNamed, IReadOnlyList<string> localRoots)
    {
        try
        {
            if (!IsProjectMap(path)) return null;
            var cfg = ConfigStore.Load(path);
            int tags = cfg.Machines.Sum(m => m.Tags.Count);
            int score = 0;
            if (preferNamed) score += 100;
            var file = Path.GetFileName(path);
            bool loopback = PlcWriteSwitch.IsLoopback(station.Ip);
            bool bench = PlcWriteSwitch.IsBench(station.Ip);
            if (loopback && file.Equals("emulator-test.json", StringComparison.OrdinalIgnoreCase)) score += 40;
            if (bench && file.Equals("bench-mint.json", StringComparison.OrdinalIgnoreCase)) score += 40;
            if (file.Equals("setup.json", StringComparison.OrdinalIgnoreCase)) score += 30;
            if (tags > 0) score += 20;
            else score -= 10;
            if (tags > 0 && IsUnder(path, localRoots)) score += 50;
            return (Path.GetFullPath(path), score, tags);
        }
        catch { return null; }
    }

    static IEnumerable<string> SearchDirs(string? connectionsPath, string? machineDir, string? logicPath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> Once(IEnumerable<string?> dirs)
        {
            foreach (var d in dirs)
            {
                if (string.IsNullOrWhiteSpace(d)) continue;
                string full;
                try { full = Path.GetFullPath(d); } catch { continue; }
                if (!seen.Add(full)) continue;
                yield return full;
            }
        }

        var first = new List<string?>();
        if (!string.IsNullOrWhiteSpace(machineDir))
        {
            first.Add(machineDir);
            first.Add(Path.Combine(machineDir, "Setup"));
            first.Add(Path.Combine(machineDir, ProjectLayout.LegacyWork));
            first.Add(Path.Combine(machineDir, ProjectLayout.Logic));
            first.Add(Path.Combine(machineDir, ProjectLayout.Exports));
        }
        if (!string.IsNullOrWhiteSpace(logicPath))
        {
            try { first.Add(Path.GetDirectoryName(Path.GetFullPath(logicPath))); } catch { }
        }
        if (!string.IsNullOrWhiteSpace(connectionsPath))
        {
            try { first.Add(Path.GetDirectoryName(Path.GetFullPath(connectionsPath))); } catch { }
        }
        foreach (var d in Once(first)) yield return d;

        var more = new List<string?>();
        foreach (var c in PlcConnectionStoreCandidateDirs()) more.Add(c);
        var starts = new List<string?> { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
        try
        {
            var loc = typeof(StationProjectMap).Assembly.Location;
            if (!string.IsNullOrWhiteSpace(loc)) starts.Add(Path.GetDirectoryName(loc));
        }
        catch { }
        if (ServerTraySupport.FindServerDll() is string dll)
            starts.Add(Path.GetDirectoryName(dll));
        foreach (var start in starts)
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            more.Add(start);
            more.Add(Path.Combine(start, "config"));
            more.Add(Path.Combine(start, "src", "config"));
            DirectoryInfo? cursor = null;
            try { cursor = new DirectoryInfo(start); } catch { }
            for (int i = 0; i < 10 && cursor is not null; i++, cursor = cursor.Parent)
            {
                more.Add(Path.Combine(cursor.FullName, "config"));
                more.Add(Path.Combine(cursor.FullName, "src", "config"));
            }
        }
        foreach (var d in Once(more)) yield return d;
    }

    static IEnumerable<string> PlcConnectionStoreCandidateDirs()
    {
        // The per-user config folder (where plc-connections.json lives now) and the old folders PlcConnectionStore migrates from,
        // so station maps next to that list are found.
        yield return Studio500.Core.Plc.PlcConnectionStore.UserConfigDir();
        foreach (var c in new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "config"),
            Directory.GetCurrentDirectory(),
            Path.Combine(AppContext.BaseDirectory, "config"),
            AppContext.BaseDirectory,
        })
            yield return c;
        string? up = null;
        try { up = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "config")); } catch { }
        if (up is not null) yield return up;
        var env = Studio500.Core.LegacyNames.GetEnv("STUDIO500_CONFIG");
        if (!string.IsNullOrWhiteSpace(env))
        {
            string? d = null;
            try { d = Path.GetDirectoryName(Path.GetFullPath(env)); } catch { }
            if (!string.IsNullOrWhiteSpace(d)) yield return d;
        }
    }

    static IEnumerable<string> MapsIn(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var name in new[] { "setup.json", "emulator-test.json", "bench-mint.json", "sample-server.json", Studio500.Core.LegacyNames.SampleServerConfig })
        {
            var p = Path.Combine(dir, name);
            if (File.Exists(p)) yield return p;
        }
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(dir, "*.json"); }
        catch { yield break; }
        foreach (var p in files)
        {
            var n = Path.GetFileName(p);
            if (n.Equals(PlcConnectionStore.FileName, StringComparison.OrdinalIgnoreCase)) continue;
            if (n.Equals("users.json", StringComparison.OrdinalIgnoreCase)) continue;
            if (n.EndsWith(StudioProjectManifest.FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                string? setup = null;
                try
                {
                    var m = StudioProject.LoadManifest(p);
                    setup = Path.GetFullPath(Path.Combine(dir, m.SetupFile));
                }
                catch { }
                if (setup is not null && File.Exists(setup)) yield return setup;
                continue;
            }
            yield return p;
        }
    }
}
