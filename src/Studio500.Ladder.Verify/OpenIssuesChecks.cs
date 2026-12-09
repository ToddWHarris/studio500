// Copyright (c) Bartlow Enterprises. All rights reserved.
// Open issues list, 5 Dec 2026 (branch open-issues-20261205): tests for items that were "not tested" on 4 Dec.
// D04 sim version message, D07 SimStationFiles case de-dupe under Windows rules.
// Offline, temp folders only. No PLC, no emulator, no network.
using Studio500.Core.Studio;
using Studio500.Sim;

namespace Studio500.Ladder.Verify;

static class OpenIssuesChecks
{
    public static void Run(Action<string, bool, string?> C3, Action<string> Info)
    {
        void C(string l, bool c, string? d = "") => C3(l, c, d);
        var tmp = Path.Combine(Path.GetTempPath(), "s5-verify-oi-" + Environment.ProcessId);
        try
        {
            Directory.CreateDirectory(tmp);

            // D04 follow-up: a version written as text is named as such, not "version is required".
            var txt = SimJson.TryParse("{ \"schema\": \"studio500.sim\", \"version\": \"1\", \"devices\": [] }", out var e1);
            C("D04: a sim with version \"1\" (text) does not load and the message says version must be a whole number, naming the text",
                txt is null && e1.Count == 1 && e1[0].Contains("whole number", StringComparison.Ordinal) && e1[0].Contains("\"1\"", StringComparison.Ordinal), string.Join(";", e1));
            var miss = SimJson.TryParse("{ \"schema\": \"studio500.sim\", \"devices\": [] }", out var e2);
            C("D04: a sim with no version still says version is required", miss is null && e2.Contains("version is required"), string.Join(";", e2));
            var good = SimJson.TryParse("{ \"schema\": \"studio500.sim\", \"version\": 1, \"devices\": [] }", out var e3);
            C("D04: a sim with version 1 (number) still loads", good is not null && e3.Count == 0, string.Join(";", e3));

            // D07 case de-dupe: a program directly in <Machine>/sim (lower case) gives <Machine>/Sim and <Machine>/sim.
            var mach = Path.Combine(tmp, "Projects", "SampleCo", "Mach");
            var simLower = Path.Combine(mach, "sim");
            Directory.CreateDirectory(simLower); Directory.CreateDirectory(Path.Combine(mach, "Logic"));
            var prog = Path.Combine(simLower, "prog.SLC");
            File.WriteAllText(prog, "");
            var saved = SimStationFiles.WindowsPathRulesForTest;
            try
            {
                SimStationFiles.WindowsPathRulesForTest = true;
                var win = SimStationFiles.SimFolders(prog);
                SimStationFiles.WindowsPathRulesForTest = false;
                var lin = SimStationFiles.SimFolders(prog);
                C("D07: Windows rules: <Machine>/Sim and <Machine>/sim are one folder in the sim search list (no duplicate entries)",
                    win.Count == 1, string.Join(" | ", win));
                C("D07: Linux rules: Sim and sim stay two folders (Linux is case sensitive; behavior unchanged)",
                    lin.Count == 2, string.Join(" | ", lin));
                C("D07: PathComparerFor(true) ignores case, PathComparerFor(false) does not",
                    SimStationFiles.PathComparerFor(true).Equals(@"C:\P\Mach\Sim\A.s5s", @"C:\P\Mach\sim\a.S5S")
                    && !SimStationFiles.PathComparerFor(false).Equals("/p/Mach/Sim/a.s5s", "/p/Mach/sim/a.s5s"));
            }
            finally { SimStationFiles.WindowsPathRulesForTest = saved; }
            C("D07: the real OS rule is back after the test (null override)", SimStationFiles.WindowsPathRulesForTest is null);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }
}
