// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// plc-connections.json lives in the per-user config folder, with a one-time, non-destructive migration from the old
// locations (config next to the working directory or the program). Temp folders only. Offline, no sockets.
using Studio500.Core.Plc;

namespace Studio500.Ladder.Verify;

public static class PlcConnectionsLocationChecks
{
    public static void Run(Action<string, bool, string> check, Action<string> info)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        if (OperatingSystem.IsWindows()) { info("- SKIP: plc-connections location checks move XDG_CONFIG_HOME; they run on Linux (Windows reads the real %APPDATA%). Not passed."); return; }
        string root = Path.Combine(Path.GetTempPath(), "s500-conn-loc-" + Guid.NewGuid().ToString("N")[..8]);
        string xdg = Path.Combine(root, "xdg"), cwd = Path.Combine(root, "cwd");
        Directory.CreateDirectory(Path.Combine(cwd, "config")); Directory.CreateDirectory(xdg);
        string[] envNames = ["XDG_CONFIG_HOME", "STUDIO500_CONNECTIONS_FILE", "STUDIO500_CONFIG", "STUDIO500_SETTINGS"];
        var saved = envNames.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        string oldCwd = Directory.GetCurrentDirectory();
        try
        {
            foreach (var n in envNames) Environment.SetEnvironmentVariable(n, null);
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", xdg);
            Directory.SetCurrentDirectory(cwd);
            string user = Path.Combine(xdg, "studio500", "plc-connections.json");
            C("connections: the default location is plc-connections.json in the per-user config folder", PlcConnectionStore.UserPath() == user, PlcConnectionStore.UserPath());

            // 1. nothing anywhere: the per-user path, and resolving creates nothing
            C("connections: no old file and no new file resolves to the per-user path and creates nothing",
                PlcConnectionStore.ResolvePath() == user && !File.Exists(user) && !Directory.Exists(Path.Combine(xdg, "studio500")));

            // 2. an old file in cwd/config is migrated once; the old file stays
            string oldFile = Path.Combine(cwd, "config", "plc-connections.json");
            const string oldText = "{ \"version\": 1, \"selectedId\": \"old-marker\", \"drivers\": [] }";
            File.WriteAllText(oldFile, oldText);
            string r = PlcConnectionStore.ResolvePath();
            C("connections: an old config/plc-connections.json is copied to the per-user folder once and the per-user path is used",
                r == user && File.Exists(user) && File.ReadAllText(user) == oldText, r);
            C("connections: the old file is left in place unchanged", File.Exists(oldFile) && File.ReadAllText(oldFile) == oldText);
            C("connections: a marker records the one-time migration", File.Exists(Path.Combine(xdg, "studio500", PlcConnectionStore.MigratedMarker)));

            // 3. later edits to the old file are not read; the new file wins
            File.WriteAllText(oldFile, "{ \"version\": 1, \"selectedId\": \"changed-old\", \"drivers\": [] }");
            File.WriteAllText(user, "{ \"version\": 1, \"selectedId\": \"new-marker\", \"drivers\": [] }");
            C("connections: after the move the per-user file is the one read (the old file is no longer read)", PlcConnectionStore.ResolvePath() == user
                && File.ReadAllText(PlcConnectionStore.ResolvePath()).Contains("new-marker", StringComparison.Ordinal));

            // 4. one time only: delete the new file, the marker stops a second copy
            File.Delete(user);
            string r4 = PlcConnectionStore.ResolvePath();
            C("connections: the migration runs only once (marker present: an old file is not copied again)", r4 == user && !File.Exists(user), r4);

            // 5. LoadOrSeed writes a fresh seed to the per-user path, not next to the program or working directory
            File.Delete(oldFile);
            var seeded = PlcConnectionStore.LoadOrSeed();
            C("connections: with no list anywhere LoadOrSeed writes the seed into the per-user folder", File.Exists(user) && seeded.Drivers.Count > 0 && !File.Exists(oldFile));

            // 6. explicit overrides still win
            string envFile = Path.Combine(root, "elsewhere.json");
            Environment.SetEnvironmentVariable("STUDIO500_CONNECTIONS_FILE", envFile);
            C("connections: STUDIO500_CONNECTIONS_FILE still wins", PlcConnectionStore.ResolvePath() == envFile);
            Environment.SetEnvironmentVariable("STUDIO500_CONNECTIONS_FILE", null);
            string cd = Path.Combine(root, "given"); Directory.CreateDirectory(cd);
            C("connections: an explicit config folder still wins", PlcConnectionStore.ResolvePath(cd) == Path.Combine(cd, "plc-connections.json"));

            // 7. a read-only per-user folder falls back to the old file instead of failing
            string xdg2 = Path.Combine(root, "xdg2"); Directory.CreateDirectory(xdg2);
            string blocker = Path.Combine(xdg2, "studio500"); File.WriteAllText(blocker, "a file where the folder should be");
            Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", xdg2);
            File.WriteAllText(oldFile, oldText);
            C("connections: if the per-user folder cannot be written the old file is used (nothing lost)", PlcConnectionStore.ResolvePath() == oldFile);
        }
        finally
        {
            Directory.SetCurrentDirectory(oldCwd);
            foreach (var kv in saved) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
