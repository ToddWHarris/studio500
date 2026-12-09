// Copyright (c) Bartlow Enterprises. All rights reserved.
// "compare": read-only bench-vs-emulator comparison (emulator plan phase 3,
// the owner 2026-11-23 7:42 AM ET). Reads the same tag map from two machines with
// libplctag and logs differences to CSV. It never writes; it only creates
// MicroLogixReader objects, which have no write path.
//
// Safety: a machine whose plcIp is not loopback (127.x, ::1, localhost) may be a
// real PLC, so it is read only when --confirm-read is given. Do not point a run
// at the bench except in a the owner-present compare session.

using Studio500.Core.Compare;
using Studio500.Core.Config;
using Studio500.Core.Plc;

static class CompareCommand
{
    public static async Task<int> RunAsync(string[] a, CancellationToken ct)
    {
        string config = Opt(a, "--config") ?? throw new ArgumentException("--config is required.");
        string leftName = Opt(a, "--left") ?? throw new ArgumentException("--left <machine> is required.");
        string rightName = Opt(a, "--right") ?? throw new ArgumentException("--right <machine> is required.");
        string rightConfig = Opt(a, "--right-config") ?? config;
        double durationS = double.Parse(Opt(a, "--duration-s") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        int settleMs = int.Parse(Opt(a, "--settle-ms") ?? "500", System.Globalization.CultureInfo.InvariantCulture);
        bool logAll = a.Contains("--log-all"), confirm = a.Contains("--confirm-read"), noDefault = a.Contains("--no-default-ignore");
        var ignore = new List<string>();
        for (int i = 0; i < a.Length - 1; i++)
            if (a[i] == "--ignore") ignore.AddRange(a[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (durationS < 0 || settleMs < 0) throw new ArgumentException("--duration-s and --settle-ms must not be negative.");

        MachineConfig left = LoadMachine(config, leftName);
        MachineConfig right = LoadMachine(rightConfig, rightName);
        int intervalMs = int.Parse(Opt(a, "--interval-ms") ?? Math.Max(left.PollIntervalMs, right.PollIntervalMs).ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
        if (intervalMs < 100) throw new ArgumentException("--interval-ms must be at least 100.");
        if (!string.IsNullOrEmpty(left.PlcIp) && string.Equals(left.PlcIp, right.PlcIp, StringComparison.OrdinalIgnoreCase) && left.Port == right.Port)
            throw new ArgumentException($"--left and --right both point at {left.PlcIp}:{left.Port}. Compare needs two different PLCs.");
        foreach (MachineConfig m in new[] { left, right })
        {
            if (!MachineCompare.IsLoopback(m.PlcIp) && !confirm)
                throw new ArgumentException($"Machine {m.Name} is at {(CommsPath.IsRsLinx(m.Comms) ? "RSLinx topic [" + m.RsLinxTopic + "]" : m.PlcIp + ":" + m.Port)}, not loopback, so it may be a real PLC. Compare only reads, but contacting a real PLC needs --confirm-read (bench compares are -present sessions only).");
        }

        (List<ComparePair> pairs, List<TagConfig> rightOnly) = MachineCompare.Pair(left, right);
        string outPath = Opt(a, "--out") ?? $"compare-{MachineCompare.NowEt():yyyyMMdd-HHmmss}.csv";
        Console.WriteLine($"compare (read-only) left {left.Name} {left.PlcIp}:{left.Port}  right {right.Name} {right.PlcIp}:{right.Port}");
        Console.WriteLine($"  {pairs.Count} tags, interval {intervalMs} ms, settle {settleMs} ms, duration {(durationS > 0 ? durationS + " s" : "one pass")}, log {Path.GetFullPath(outPath)}");
        Console.WriteLine(noDefault ? "  Default ignore list is off." : "  Ignored by default: " + MachineCompare.DefaultIgnoreText + ". Use --no-default-ignore to compare them.");
        if (ignore.Count > 0) Console.WriteLine("  Also ignored: " + string.Join(", ", ignore));
        foreach (TagConfig t in rightOnly) Console.WriteLine($"  Note: {right.Name} tag {t.BrowseName} ({t.Address}) has no match in {left.Name} and is not compared.");

        using var lr = PlcReaders.For(left);
        using var rr = PlcReaders.For(right);
        var pass = new ComparePass(left.Name, lr.ReadAsync, right.Name, rr.ReadAsync, ignore, !noDefault, TimeSpan.FromMilliseconds(settleMs));
        int failures = 0, passes = 0;
        var failedTags = new SortedSet<string>(StringComparer.Ordinal);
        bool exists = File.Exists(outPath) && new FileInfo(outPath).Length > 0;
        await using (var w = new StreamWriter(outPath, append: true, new System.Text.UTF8Encoding(false)))
        {
            if (!exists) await w.WriteLineAsync(MachineCompare.CsvHeader);
            DateTime end = DateTime.UtcNow.AddSeconds(durationS);
            do
            {
                DateTime started = DateTime.UtcNow;
                List<CompareRow> rows;
                try { rows = await pass.RunAsync(pairs, ct); }
                catch (OperationCanceledException) { break; }
                passes++;
                foreach (CompareRow r in rows)
                {
                    bool fail = MachineCompare.IsFailure(r.Outcome);
                    if (fail) { failures++; failedTags.Add(r.Pair.Name); }
                    if (fail || r.Outcome == CompareOutcome.Settled || logAll) await w.WriteLineAsync(MachineCompare.Csv(r));
                    if (fail) Console.WriteLine($"  {MachineCompare.OutcomeText(r.Outcome).ToUpperInvariant()} {r.Pair.Name} ({r.Pair.Address}): {left.Name}={r.LeftValue} {right.Name}={r.RightValue}");
                }
                await w.FlushAsync(ct);
                if (DateTime.UtcNow >= end) break;
                TimeSpan wait = TimeSpan.FromMilliseconds(intervalMs) - (DateTime.UtcNow - started);
                if (wait > TimeSpan.Zero)
                {
                    try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { break; }
                }
            } while (DateTime.UtcNow < end && !ct.IsCancellationRequested);
        }
        Console.WriteLine(failures == 0
            ? $"RESULT: {passes} pass(es), every compared tag matched (after settle)."
            : $"RESULT: {passes} pass(es), {failures} failure row(s) on {failedTags.Count} tag(s): {string.Join(", ", failedTags)}. See {outPath}.");
        return failures == 0 ? 0 : 2;
    }

    private static MachineConfig LoadMachine(string path, string name)
    {
        ProjectConfig cfg = ConfigStore.Load(path);
        List<string> errors = ConfigStore.Validate(cfg);
        if (errors.Count > 0) throw new ArgumentException(path + ":" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        MachineConfig m = cfg.Machines.SingleOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Machine '{name}' is not in {path}. Machines: {string.Join(", ", cfg.Machines.Select(x => x.Name))}.");
        if (!m.Enabled) Console.WriteLine($"  Note: machine {m.Name} is disabled in {Path.GetFileName(path)} (the server does not poll it); compare reads it anyway.");
        return m;
    }

    private static string? Opt(string[] a, string name)
    {
        int i = Array.IndexOf(a, name);
        return i < 0 ? null : i + 1 < a.Length ? a[i + 1] : throw new ArgumentException("Missing value after " + name);
    }
}
