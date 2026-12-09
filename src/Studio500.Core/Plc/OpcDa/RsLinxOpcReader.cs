// Copyright (c) Bartlow Enterprises. All rights reserved.
// Reads PLC data through RSLinx Classic's OPC DA server. Items use RSLinx topic syntax: [Topic]N7:0, [Topic]B3:0/1,
// [Topic]T4:0.PRE, and [Topic]N7:0,L10 for 10 elements. The topic must exist in the RSLinx configuration (RsLinxConfig);
// it is never invented or created. The PLC IP behind the topic is checked against the Exclude List before every read.
//
// Reads never write. WriteAsync is the only write entry; it applies PlcWriteSwitch (target, login, writable set: T and C .PRE only, never I, O, S or F) before anything is sent,
// the same gate Logic's own online writes use, and Studio 500 screens do not call it yet.
//
// What is verified: see docs/rslinx-comms-20261205.md. Anything not read from a live RSLinx is marked "not verified" there.
using System.Globalization;
using Studio500.Core.Config;
using Microsoft.Extensions.Logging;

namespace Studio500.Core.Plc.OpcDa;

/// <summary>One raw word read wanted by the Logic online monitor (same shape as OnlinePollPlan.Item).</summary>
public sealed record WordRequest(string LibName, int Count, bool Record);

public sealed record WordResult(bool Ok, short[]? Words, string Status, double Ms);

public sealed class RsLinxOpcReader : IPlcTagReader, IPlcWordReader
{
    readonly string _topic;
    readonly IOpcDaConnector _connector;
    readonly RsLinxConfig _config;
    readonly string _progId;
    readonly int _timeoutMs;
    readonly ILogger? _log;
    readonly SemaphoreSlim _gate = new(1, 1);
    IOpcDaSession? _session;

    public RsLinxOpcReader(string topic, IOpcDaConnector connector, RsLinxConfig config, int timeoutMs = 2000, ILogger? log = null, string progId = RsLinxConfig.DefaultProgId)
    {
        _topic = (topic ?? "").Trim();
        _connector = connector;
        _config = config;
        _timeoutMs = timeoutMs;
        _log = log;
        _progId = progId;
    }

    public string Topic => _topic;
    public string Gateway => "RSLinx [" + _topic + "]";
    public OpcDaSource Source { get; set; } = OpcDaSource.Device;

    /// <summary>Plain reason this reader may not be used (not Windows, topic unknown, topic IP excluded), or null. No server is started.</summary>
    public string? Refused => PreflightRefusal(_connector, _config, _topic);

    public static string? PreflightRefusal(IOpcDaConnector connector, RsLinxConfig config, string topic)
    {
        if (connector.PlatformRefusal is string p) return p;
        if (string.IsNullOrWhiteSpace(topic)) return "No RSLinx topic is set. Pick one of the topics configured in RSLinx Classic.";
        if (config.Unavailable is string u) return u;
        var t = config.FindTopic(topic);
        if (t is null) return "RSLinx has no topic named '" + topic.Trim() + "'. Studio 500 only uses topics that already exist in RSLinx Classic (RSLinx > DDE/OPC > Topic Configuration).";
        if (t.Ip is null) return "RSLinx topic '" + t.Name + "' does not point at an Ethernet IP address Studio 500 can read from the RSLinx configuration, so the Exclude List cannot be checked. Not contacted.";
        if (PlcContactGuard.Refusal(t.Ip) is string ex) return "RSLinx topic '" + t.Name + "': " + ex;
        return null;
    }

    /// <summary>The PLC IP behind the topic (for write rules and display), or null.</summary>
    public string? TopicIp => _config.FindTopic(_topic)?.Ip;

    string Item(string address) => "[" + _topic + "]" + address;

    async Task<IOpcDaSession> SessionAsync()
    {
        if (_session is not null) return _session;
        var s = await Task.Run(() => _connector.Connect(_progId)).ConfigureAwait(false);
        _session = s;
        return s;
    }

    void DropSession()
    {
        var s = _session; _session = null;
        try { s?.Dispose(); } catch { /* server already gone */ }
    }

    // ---------------- item mapping ----------------

    /// <summary>OPC item ids for one word request, and how to turn the values into 16-bit words. Null plan = unsupported (reason in Status).</summary>
    internal sealed record Plan(string[] Ids, Func<IReadOnlyList<OpcDaItemValue>, WordResult> Build);

    internal Plan? PlanFor(WordRequest r, out string? why)
    {
        why = null;
        string a = r.LibName;
        int colon = a.IndexOf(':');
        if (colon < 1) { why = "unrecognized address " + a; return null; }
        string file = a[..colon];
        string fileLetters = new string(file.TakeWhile(char.IsLetter).ToArray());
        if (!r.Record)
        {
            string id = Item(r.Count > 1 ? a + ",L" + r.Count.ToString(CultureInfo.InvariantCulture) : a);
            int n = r.Count;
            return new Plan([id], v => ToWords(v[0], n));
        }
        switch (fileLetters)
        {
            case "T":
            case "C":
            {
                // Control word rebuilt from the status bits; PRE and ACC are words. Whole-element read names are not verified.
                string[] bits = fileLetters == "T" ? ["EN", "TT", "DN"] : ["CU", "CD", "DN", "OV", "UN"];
                int[] pos = fileLetters == "T" ? [15, 14, 13] : [15, 14, 13, 12, 11];
                var ids = new List<string>();
                foreach (var b in bits) ids.Add(Item(a + "." + b));
                ids.Add(Item(a + ".PRE")); ids.Add(Item(a + ".ACC"));
                return new Plan(ids.ToArray(), v =>
                {
                    var bad = v.FirstOrDefault(x => !x.Ok || !x.QualityGood);
                    if (bad is not null) return new WordResult(false, null, Describe(bad), 0);
                    int ctl = 0;
                    for (int i = 0; i < bits.Length; i++) if (ToBool(v[i].Value)) ctl |= 1 << pos[i];
                    return new WordResult(true, [(short)ctl, ToShort(v[bits.Length].Value), ToShort(v[bits.Length + 1].Value)], "Good", 0);
                });
            }
            case "R":
            {
                string[] bits = ["EN", "EU", "DN", "EM", "ER", "UL", "IN", "FD"];
                int[] pos = [15, 14, 13, 12, 11, 10, 9, 8];
                var ids = new List<string>();
                foreach (var b in bits) ids.Add(Item(a + "." + b));
                ids.Add(Item(a + ".LEN")); ids.Add(Item(a + ".POS"));
                return new Plan(ids.ToArray(), v =>
                {
                    var bad = v.FirstOrDefault(x => !x.Ok || !x.QualityGood);
                    if (bad is not null) return new WordResult(false, null, Describe(bad), 0);
                    int ctl = 0;
                    for (int i = 0; i < bits.Length; i++) if (ToBool(v[i].Value)) ctl |= 1 << pos[i];
                    return new WordResult(true, [(short)ctl, ToShort(v[bits.Length].Value), ToShort(v[bits.Length + 1].Value)], "Good", 0);
                });
            }
            case "F":
                return new Plan([Item(a)], v =>
                {
                    if (!v[0].Ok || !v[0].QualityGood) return new WordResult(false, null, Describe(v[0]), 0);
                    byte[] b = BitConverter.GetBytes(Convert.ToSingle(v[0].Value, CultureInfo.InvariantCulture));
                    return new WordResult(true, [BitConverter.ToInt16(b, 0), BitConverter.ToInt16(b, 2)], "Good", 0);
                });
            case "L":
                return new Plan([Item(a)], v =>
                {
                    if (!v[0].Ok || !v[0].QualityGood) return new WordResult(false, null, Describe(v[0]), 0);
                    int l = Convert.ToInt32(v[0].Value, CultureInfo.InvariantCulture);
                    return new WordResult(true, [(short)(l & 0xFFFF), (short)(l >> 16)], "Good", 0);
                });
            default:
                why = fileLetters + " files are not read through RSLinx yet (not verified)";
                return null;
        }
    }

    static string Describe(OpcDaItemValue v)
        => !v.Ok ? v.ItemId + ": " + v.Status : v.ItemId + ": quality 0x" + (v.Quality & 0xFF).ToString("X2") + " (not Good)";

    static bool ToBool(object? o) => o switch { bool b => b, null => false, _ => Convert.ToInt64(o, CultureInfo.InvariantCulture) != 0 };

    static short ToShort(object? o) => o switch
    {
        short s => s,
        ushort us => unchecked((short)us),
        bool b => (short)(b ? 1 : 0),
        null => 0,
        _ => unchecked((short)Convert.ToInt32(o, CultureInfo.InvariantCulture)),
    };

    static WordResult ToWords(OpcDaItemValue v, int count)
    {
        if (!v.Ok) return new WordResult(false, null, Describe(v), 0);
        if (!v.QualityGood) return new WordResult(false, null, Describe(v), 0);
        if (v.Value is Array arr)
        {
            var w = new short[arr.Length];
            int i = 0;
            foreach (var o in arr) w[i++] = ToShort(o);
            if (w.Length != count) return new WordResult(false, null, v.ItemId + ": got " + w.Length + " word(s), wanted " + count, 0);
            return new WordResult(true, w, "Good", 0);
        }
        if (count != 1) return new WordResult(false, null, v.ItemId + ": got a single value, wanted " + count + " words", 0);
        return new WordResult(true, [ToShort(v.Value)], "Good", 0);
    }

    // ---------------- batch word reads (online monitor) ----------------

    /// <summary>Reads many word requests in one OPC Read. One result per request, never throws for PLC or server errors.</summary>
    public async Task<IReadOnlyList<WordResult>> ReadBatchAsync(IReadOnlyList<WordRequest> requests, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var results = new WordResult[requests.Count];
        if (Refused is string refused)
        {
            for (int i = 0; i < results.Length; i++) results[i] = new WordResult(false, null, "Excluded: " + refused, 0);
            return results;
        }
        var plans = new Plan?[requests.Count];
        var allIds = new List<string>();
        var offsets = new int[requests.Count];
        for (int i = 0; i < requests.Count; i++)
        {
            plans[i] = PlanFor(requests[i], out string? why);
            if (plans[i] is null) { results[i] = new WordResult(false, null, why ?? "unsupported", 0); continue; }
            offsets[i] = allIds.Count;
            allIds.AddRange(plans[i]!.Ids);
        }
        if (allIds.Count == 0) return results;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            IReadOnlyList<OpcDaItemValue> values;
            try
            {
                var session = await SessionAsync().ConfigureAwait(false);
                values = await Task.Run(() => session.Read(allIds, Source), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                DropSession();
                string st = ex is OpcDaUnavailableException ? ex.Message : "OPC read failed: " + ex.Message;
                _log?.LogDebug("RSLinx read on {Topic} failed: {Status}", _topic, st);
                for (int i = 0; i < results.Length; i++) if (plans[i] is not null) results[i] = new WordResult(false, null, st, sw.Elapsed.TotalMilliseconds);
                return results;
            }
            double ms = sw.Elapsed.TotalMilliseconds;
            for (int i = 0; i < requests.Count; i++)
            {
                if (plans[i] is not { } p) continue;
                var slice = values.Skip(offsets[i]).Take(p.Ids.Length).ToList();
                var r = p.Build(slice);
                results[i] = r with { Ms = ms };
            }
            return results;
        }
        finally { _gate.Release(); }
    }

    // IPlcWordReader (one request at a time; the monitor uses ReadBatchAsync)
    public async Task<(bool Ok, short[]? Words, string Status, double Ms)> ReadWordsAsync(string libPlcTagName, int count, CancellationToken ct)
    {
        var r = (await ReadBatchAsync([new WordRequest(libPlcTagName, count, false)], ct).ConfigureAwait(false))[0];
        return (r.Ok, r.Words, r.Status, r.Ms);
    }

    public async Task<(bool Ok, short[]? Words, string Status, double Ms)> ReadRecordWordsAsync(string libPlcTagName, int words, CancellationToken ct)
    {
        var r = (await ReadBatchAsync([new WordRequest(libPlcTagName, words, true)], ct).ConfigureAwait(false))[0];
        return (r.Ok, r.Words, r.Status, r.Ms);
    }

    // ---------------- tag reads (server tag map, compare) ----------------

    public async Task<TagReadResult> ReadAsync(TagConfig tag, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (Refused is string refused) return new TagReadResult(false, null, "Excluded: " + refused, DateTime.UtcNow, 0);
        if (!PcccAddress.TryParse(tag.Address, out PcccAddress? addr, out string? err))
            return new TagReadResult(false, null, "BadAddress: " + err, DateTime.UtcNow, 0);
        string id = Item(tag.DataType == TagDataType.INT16_ARRAY && tag.Count > 1 ? tag.Address + ",L" + tag.Count.ToString(CultureInfo.InvariantCulture) : tag.Address);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            OpcDaItemValue v;
            try
            {
                var session = await SessionAsync().ConfigureAwait(false);
                v = (await Task.Run(() => session.Read([id], Source), ct).ConfigureAwait(false))[0];
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                DropSession();
                return new TagReadResult(false, null, ex is OpcDaUnavailableException ? ex.Message : "OPC read failed: " + ex.Message, DateTime.UtcNow, sw.Elapsed.TotalMilliseconds);
            }
            if (!v.Ok || !v.QualityGood)
                return new TagReadResult(false, null, Describe(v), DateTime.UtcNow, sw.Elapsed.TotalMilliseconds);
            object? value;
            switch (tag.DataType)
            {
                case TagDataType.INT16: value = ToShort(v.Value); break;
                case TagDataType.FLOAT32: value = Convert.ToSingle(v.Value, CultureInfo.InvariantCulture); break;
                case TagDataType.BOOL: value = ToBool(v.Value); break;
                case TagDataType.INT16_ARRAY:
                {
                    var w = ToWords(v, Math.Max(1, tag.Count));
                    if (!w.Ok) return new TagReadResult(false, null, w.Status, DateTime.UtcNow, sw.Elapsed.TotalMilliseconds);
                    value = w.Words; break;
                }
                default: return new TagReadResult(false, null, "NotSupported: " + tag.DataType, DateTime.UtcNow, sw.Elapsed.TotalMilliseconds);
            }
            return new TagReadResult(true, value, "Good", v.TimestampUtc == default ? DateTime.UtcNow : v.TimestampUtc, sw.Elapsed.TotalMilliseconds);
        }
        finally { _gate.Release(); }
    }

    // ---------------- write (policy first; not called by any Studio 500 screen yet) ----------------

    /// <summary>Plain refusal text, or null when this write is allowed by PlcWriteSwitch and the file-type rules. Sends nothing.</summary>
    public string? WriteRefusal(TagConfig tag, IEnumerable<string>? roles)
    {
        if (Refused is string r) return r;
        string? ip = TopicIp;
        if (!PlcWriteSwitch.CanSend(ip, PlcWriteKind.DataWrite, roles, tag.Address, out string why)) return "Write refused (RSLinx topic '" + _topic + "', " + ip + "): " + why;
        return null;
    }

    public async Task<(bool Ok, string Status)> WriteAsync(TagConfig tag, object value, IEnumerable<string>? roles, CancellationToken ct)
    {
        if (WriteRefusal(tag, roles) is string refusal) return (false, refusal);
        string id = Item(tag.Address);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            object v = tag.DataType switch
            {
                TagDataType.BOOL => Convert.ToBoolean(value, CultureInfo.InvariantCulture),
                TagDataType.INT16 => Convert.ToInt16(value, CultureInfo.InvariantCulture),
                TagDataType.FLOAT32 => Convert.ToSingle(value, CultureInfo.InvariantCulture),
                _ => throw new NotSupportedException("Only BOOL, INT16 and FLOAT32 single values can be written."),
            };
            try
            {
                var session = await SessionAsync().ConfigureAwait(false);
                var hr = await Task.Run(() => session.Write([id], [v]), ct).ConfigureAwait(false);
                return hr[0] >= 0 ? (true, "Written through RSLinx.") : (false, "RSLinx write failed: " + OpcDaText.HResult(hr[0]));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                DropSession();
                return (false, "RSLinx write failed: " + ex.Message);
            }
        }
        finally { _gate.Release(); }
    }

    public void Reset()
    {
        _gate.Wait();
        try { DropSession(); } finally { _gate.Release(); }
    }

    public void Dispose()
    {
        DropSession();
        _gate.Dispose();
    }
}
