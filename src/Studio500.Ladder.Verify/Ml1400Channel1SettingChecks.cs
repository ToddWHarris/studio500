// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// ML1400 download write lock: the allowed Channel 1 address is a per-user setting (ml1400Channel1Ip in plc-access.json),
// never built in. Unset means blocked with a clear message. Synthetic images and a temp settings file only. Offline, no sockets.
using Studio500.Core.Plc;
using Studio500.Ladder;

namespace Studio500.Ladder.Verify;

public static class Ml1400Channel1SettingChecks
{
    // A minimal 1766-shaped image: SYS 0 type 0x03 first, a type 0x24, 0x47 file 0, 0x49 file 1 carrying Channel 1, 0x47 file 2.
    static List<(int File, int Type, string Name, byte[] Bytes)> Image(byte a, byte b, byte c, byte d)
    {
        var t49 = new byte[64];
        byte[] pat = [b, a, d, c];   // word-swapped, as DownloadPlan.Channel1ContainsIp reads it
        pat.CopyTo(t49, 20);
        return
        [
            (0, 0x03, "SYS0", new byte[0x60]),
            (0, 0x24, "T24", new byte[16]),
            (0, 0x47, "T47", new byte[32]),
            (1, 0x49, "T49", t49),
            (2, 0x47, "T47B", new byte[32]),
        ];
    }

    public static void Run(Action<string, bool, string> check, Action<string> info, string? repoRoot)
    {
        void C(string l, bool c, string d = "") => check(l, c, d);
        string dir = Path.Combine(Path.GetTempPath(), "s500-ml1400-ch1-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string? prev = PlcAccessSettings.PathOverride;
        try
        {
            string file = Path.Combine(dir, "plc-access.json");
            PlcAccessSettings.PathOverride = file;   // no file yet: shipped defaults
            C("ML1400 channel 1: default setting is unset", PlcAccessSettings.Ml1400Channel1Ip is null);
            string? msg = null;
            try { DownloadPlan.Build1766(Image(198, 51, 100, 7), Download1766Mode.Cap1Replay); } catch (InvalidDataException ex) { msg = ex.Message; }
            C("ML1400 channel 1: unset blocks the 1766 plan with a clear message naming ml1400Channel1Ip and the config file, nothing built",
                msg is not null && msg.Contains("blocked", StringComparison.Ordinal) && msg.Contains("ml1400Channel1Ip", StringComparison.Ordinal)
                && msg.Contains("plc-access.json", StringComparison.Ordinal) && msg.Contains("Nothing was sent", StringComparison.Ordinal), msg ?? "(no exception)");

            File.WriteAllText(file, "{ \"ml1400Channel1Ip\": \"198.51.100.7\" }");
            C("ML1400 channel 1: the per-user file value is read", PlcAccessSettings.Ml1400Channel1Ip == "198.51.100.7", PlcAccessSettings.Ml1400Channel1Ip ?? "null");
            List<DownloadStep>? plan = null; string? m2 = null;
            try { plan = DownloadPlan.Build1766(Image(198, 51, 100, 7), Download1766Mode.Cap1Replay); } catch (InvalidDataException ex) { m2 = ex.Message; }
            C("ML1400 channel 1: an image that keeps the set address builds a plan", plan is { Count: > 10 }, m2 ?? "");
            string? m3 = null;
            try { DownloadPlan.Build1766(Image(198, 51, 100, 8), Download1766Mode.Cap1Replay); } catch (InvalidDataException ex) { m3 = ex.Message; }
            C("ML1400 channel 1: an image with a different Channel 1 address is refused and the message names the set address",
                m3 is not null && m3.Contains("198.51.100.7", StringComparison.Ordinal), m3 ?? "(no exception)");
            string? m4 = null;
            try { DownloadPlan.Build1766(Image(198, 51, 100, 7), Download1766Mode.Cap1Replay, "198.51.100.9"); } catch (InvalidDataException ex) { m4 = ex.Message; }
            C("ML1400 channel 1: an explicit address passed by the caller wins over the file", m4 is not null && m4.Contains("198.51.100.9", StringComparison.Ordinal), m4 ?? "(no exception)");

            foreach (var bad in new[] { "", "   ", "not-an-ip", "198.51.100", "198.51.100.256", "198.51.100.7.1", "1e2.51.100.7", "-1.2.3.4" })
            {
                File.WriteAllText(file, "{ \"ml1400Channel1Ip\": \"" + bad + "\" }");
                PlcAccessSettings.PathOverride = null; PlcAccessSettings.PathOverride = file;   // drop the cache
                if (PlcAccessSettings.Ml1400Channel1Ip is not null) { C("ML1400 channel 1: bad value '" + bad + "' is treated as unset", false, PlcAccessSettings.Ml1400Channel1Ip); break; }
            }
            C("ML1400 channel 1: empty, malformed or out-of-range values are all treated as unset (blocked)", PlcAccessSettings.Ml1400Channel1Ip is null);

            if (repoRoot is not null)
            {
                string plan1766 = File.ReadAllText(Path.Combine(repoRoot, "src", "Studio500.Ladder", "DownloadPlan1766.cs"));
                C("ML1400 channel 1: no address is hardcoded in the 1766 plan source (no 192.0.2.251 allow rule)",
                    !plan1766.Contains("192, 0, 2, 251", StringComparison.Ordinal) && !plan1766.Contains("192.0.2.251", StringComparison.Ordinal));
            }
        }
        finally { PlcAccessSettings.PathOverride = prev; try { Directory.Delete(dir, true); } catch { } }
    }
}
