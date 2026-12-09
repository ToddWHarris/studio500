// Copyright (c) Bartlow Enterprises. All rights reserved.
// Studio500.Trend.Check --emulator HOST:PORT --admin PORT --slc <station A .SLC> [--out DIR]
// Studio500.Trend.Check --bench HOST:PORT [--out DIR]     (reads only; HOST must be the bench PLC)
// Exit 0 when every check passes.
using Studio500.Ladder.Verify;

string? Arg(string n) { var a = Environment.GetCommandLineArgs(); int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
var lines = new List<string>(); bool ok = true;
void C(string l, bool c, string? d) { ok &= c; var s = $"- {(c ? "PASS" : "FAIL")}: {l}{(string.IsNullOrEmpty(d) ? "" : " " + d)}"; lines.Add(s); Console.WriteLine(s); }
void Info(string s) { lines.Add(s); Console.WriteLine(s); }
var emu = Arg("--emulator"); var bench = Arg("--bench"); var offline = Arg("--offline");
if (offline is not null) TrendChecks.RunOffline(C, Info, offline, Arg("--slc"));
if (emu is null && bench is null && offline is null) { Console.Error.WriteLine("need --offline REPOROOT [--slc FILE], --emulator HOST:PORT --admin PORT --slc FILE, or --bench HOST:PORT"); return 2; }
if (emu is not null) TrendChecks.RunLiveEmulator(C, Info, emu, int.Parse(Arg("--admin") ?? "0"), Arg("--slc") ?? "");
if (bench is not null) TrendChecks.RunLiveBench(C, Info, bench);
var outDir = Arg("--out");
if (outDir is not null) { Directory.CreateDirectory(outDir); File.WriteAllLines(Path.Combine(outDir, "trend-live-" + (emu is not null ? "emulator" : bench is not null ? "bench" : "offline") + ".md"), lines); }
Console.WriteLine(ok ? "ALL PASS" : "FAILED");
return ok ? 0 : 1;
