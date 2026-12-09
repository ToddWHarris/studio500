// Copyright (c) Bartlow Enterprises. All rights reserved.
// Plan section 7 read-only connection test, using libplctag directly (no OPC UA).
// Steps: ping, TCP connect to the EtherNet/IP port, read one N element, one F
// element, one B bit, a 10-element N block, then time 100 reads. No writes.

using System.Net.NetworkInformation;
using System.Net.Sockets;
using Studio500.Core.Config;

namespace Studio500.Core.Plc;

public sealed class ProbeOptions
{
    public string PlcIp { get; set; } = "";
    public int Port { get; set; } = 44818;
    public string? Path { get; set; }
    public int TimeoutMs { get; set; } = 2000;
    // Example placeholder addresses. Replace with addresses from the actual PLC program.
    // Addresses must come from the caller (CLI args or the machine's tag map).
    // A null address skips that step. No defaults, so nothing is read by accident.
    public string? IntAddress { get; set; }
    public string? FloatAddress { get; set; }
    public string? BitAddress { get; set; }
    public string? BlockAddress { get; set; }
    public int BlockCount { get; set; } = 10;
    /// <summary>When set, the probe reads exactly these tag map entries instead of the four fixed steps.</summary>
    public List<TagConfig>? Tags { get; set; }
    public int TimedReads { get; set; } = 100;
}

public static class PlcProbe
{
    /// <summary>Runs the probe and writes each line through output. Returns true when every read step passed.</summary>
    public static async Task<bool> RunAsync(ProbeOptions o, Action<string> output, CancellationToken ct)
    {
        bool allOk = true;
        output($"libplctag core {MicroLogixReader.NativeVersion}");
        output($"PLC probe (read-only) target {o.PlcIp}:{o.Port} path '{o.Path ?? ""}' timeout {o.TimeoutMs} ms");

        if (PlcContactGuard.Refusal(o.PlcIp) is string refused)
        {
            output("[excluded] " + refused);
            return false;
        }

        // 1. ICMP ping. Some networks block ICMP, so failure here is a warning only.
        try
        {
            using var ping = new Ping();
            PingReply reply = await ping.SendPingAsync(o.PlcIp, o.TimeoutMs).ConfigureAwait(false);
            output($"[ping] {reply.Status} {(reply.Status == IPStatus.Success ? reply.RoundtripTime + " ms" : "")}");
        }
        catch (Exception ex)
        {
            output($"[ping] error: {ex.Message}");
        }

        // 2. TCP connect to the EtherNet/IP port (opens and closes a socket, sends no data).
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(o.TimeoutMs);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await tcp.ConnectAsync(o.PlcIp, o.Port, cts.Token).ConfigureAwait(false);
            output($"[tcp {o.Port}] open in {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            output($"[tcp {o.Port}] FAILED: {ex.Message}. Check cable, IP, subnet, and that 'Disable EtherNet/IP Incoming Connections' is not checked.");
            return false;
        }

        using var reader = new MicroLogixReader(o.PlcIp, o.Port, o.Path, o.TimeoutMs);

        async Task Step(string label, string? address, TagDataType type, int count = 1)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                output($"[{label}] skipped: no {type} address given.");
                return;
            }
            var tag = new TagConfig { BrowseName = "probe", Address = address, DataType = type, Count = count };
            TagReadResult r = await reader.ReadAsync(tag, ct).ConfigureAwait(false);
            string v = r.Value is short[] arr ? "[" + string.Join(", ", arr) + "]" : r.Value?.ToString() ?? "";
            output($"[{label}] {tag.Address} {tag.DataType}{(tag.DataType == TagDataType.INT16_ARRAY ? " x" + tag.Count : "")}: {(r.Ok ? "OK" : "FAILED")} value={v} status={r.Status} {r.ElapsedMs:F1} ms");
            allOk &= r.Ok;
        }

        if (o.Tags is { Count: > 0 })
        {
            foreach (TagConfig t in o.Tags)
            {
                await Step("read " + t.BrowseName, t.Address, t.DataType, t.DataType == TagDataType.INT16_ARRAY ? t.Count : 1).ConfigureAwait(false);
            }
        }
        else
        {
            await Step("read N", o.IntAddress, TagDataType.INT16).ConfigureAwait(false);
            await Step("read F", o.FloatAddress, TagDataType.FLOAT32).ConfigureAwait(false);
            await Step("read B bit", o.BitAddress, TagDataType.BOOL).ConfigureAwait(false);
            await Step("read block", o.BlockAddress, TagDataType.INT16_ARRAY, o.BlockCount).ConfigureAwait(false);
        }

        // Timed reads of the single N element.
        if (o.TimedReads > 0 && !string.IsNullOrWhiteSpace(o.IntAddress))
        {
            var intTag = new TagConfig { BrowseName = "probe_int", Address = o.IntAddress, DataType = TagDataType.INT16 };
            int good = 0;
            double min = double.MaxValue, max = 0, total = 0;
            var wall = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < o.TimedReads; i++)
            {
                TagReadResult r = await reader.ReadAsync(intTag, ct).ConfigureAwait(false);
                if (r.Ok) good++;
                min = Math.Min(min, r.ElapsedMs);
                max = Math.Max(max, r.ElapsedMs);
                total += r.ElapsedMs;
            }
            output($"[timed] {o.TimedReads} reads of {o.IntAddress}: {good} Good, total {wall.ElapsedMilliseconds} ms, avg {total / o.TimedReads:F2} ms, min {min:F2} ms, max {max:F2} ms");
            allOk &= good == o.TimedReads;
        }

        output(allOk ? "RESULT: all read steps passed." : "RESULT: one or more read steps failed. See lines above.");
        output("Disconnecting.");
        return allOk;
    }
}
