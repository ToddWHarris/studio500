using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace Studio500.View.Comms;

public enum Quality { Unknown, Good, Bad }

/// <summary>Cyclic reader. Groups tags into block reads per data file (0xA2), then slices words and bits.</summary>
public sealed class Poller : IDisposable
{
    readonly PcccClient _client;
    readonly IoLayout _io;
    readonly ConcurrentDictionary<string, object> _values = new(StringComparer.OrdinalIgnoreCase);
    volatile string[] _subscribed = [];
    CancellationTokenSource? _cts;
    public int PollMs { get; set; }
    public Quality Quality { get; private set; } = Quality.Unknown;
    public DateTime LastGoodUtc { get; private set; }
    public double LastCycleMs { get; private set; }
    public event Action? Updated;
    /// <summary>Good poll cycles since start (::Local:HMIDevice.Controller[0].ActivityCounter).</summary>
    public long GoodCycles => Interlocked.Read(ref _goodCycles);
    long _goodCycles;
    /// <summary>Addresses in the current poll list (Controller[0].ActiveDataItems).</summary>
    public int ActiveItems => _subscribed.Length;

    public Poller(PcccClient client, IoLayout io, int pollMs) { _client = client; _io = io; PollMs = pollMs; }
    public PcccClient Client => _client;

    public void Subscribe(IEnumerable<string> addresses) =>
        _subscribed = addresses.Select(a => SlcAddress.Parse(a, _io).Canonical).Distinct().ToArray();

    public bool TryGet(string address, out object? value)
    {
        value = null;
        try { return _values.TryGetValue(SlcAddress.Parse(address, _io).Canonical, out value); } catch { return false; }
    }

    /// <summary>0.3.12.1: Start() ran and the poller was not stopped (running-status indicator).</summary>
    public bool IsPolling => _cts is { IsCancellationRequested: false };

    public void Start()
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        new Thread(() =>
        {
            while (!token.IsCancellationRequested)
            {
                var t0 = DateTime.UtcNow;
                try { PollOnce(); Quality = Quality.Good; LastGoodUtc = DateTime.UtcNow; Interlocked.Increment(ref _goodCycles); }
                catch (Exception) { Quality = Quality.Bad; }
                LastCycleMs = (DateTime.UtcNow - t0).TotalMilliseconds;
                try { Updated?.Invoke(); } catch { }
                var wait = PollMs - (int)LastCycleMs;
                token.WaitHandle.WaitOne(Math.Max(wait, 20));
            }
        }) { IsBackground = true, Name = "studio500-view-poll" }.Start();
    }

    /// <summary>Render-test hook (Studio500.View --render-test). Fills the read cache and quality of a poller that was never
    /// started. It reads and writes nothing on the wire, and it is refused once Start() has run.</summary>
    public void SeedForTest(IEnumerable<KeyValuePair<string, object>> values, Quality quality)
    {
        if (_cts is not null) throw new InvalidOperationException("SeedForTest is only for a poller that was never started");
        _values.Clear();
        foreach (var kv in values) _values[SlcAddress.Parse(kv.Key, _io).Canonical] = kv.Value;
        Quality = quality;
    }

    // ---------------------------------------------------------------- #19 (0.3.10): addresses not in the PLC program
    readonly ConcurrentDictionary<string, DateTime> _missing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How often a NotInPlc address is tried again (the program may have been downloaded again). Default 60 s.</summary>
    public TimeSpan MissingRetry { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Test hook: replaces PcccClient.ReadRaw (file, type, element, sub, bytes). Self tests only; a fake PLC that
    /// answers a PCCC status error for some elements. Never set in Run or Test Run.</summary>
    public Func<int, byte, int, int, int, byte[]>? TestReader { get; set; }
    /// <summary>Test hook: the clock used for the retry interval.</summary>
    public Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Addresses the PLC answered with a PCCC status error even when read alone (NotInPlc), canonical form.</summary>
    public IReadOnlyCollection<string> Missing => _missing.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
    public int MissingCount => _missing.Count;
    public bool IsMissing(string address)
    {
        try { return _missing.ContainsKey(SlcAddress.Parse(address, _io).Canonical); } catch { return false; }
    }

    byte[] Read(int file, byte type, int elem, int sub, int n) =>
        TestReader is { } r ? r(file, type, elem, sub, n) : _client.ReadRaw(file, type, elem, sub, n);

    /// <summary>One poll. A transport error (CommsException other than a PCCC status) aborts the poll, so comms go Bad as
    /// before. A PCCC status error on a block read splits the block: each element is read alone, and the ones that still get
    /// a status error are marked NotInPlc, left out of the next polls and tried again every MissingRetry. Every other address
    /// keeps its value and the poll stays Good.</summary>
    public void PollOnce()
    {
        var now = UtcNow();
        bool Due(SlcAddress a) => !_missing.TryGetValue(a.Canonical, out var last) || now - last >= MissingRetry;
        var parsed = _subscribed.Select(a => SlcAddress.Parse(a, _io)).ToList();
        var addrs = parsed.Where(Due).ToList();
        // Elements still waiting for their retry: a block read must not run across them, or it fails every poll.
        var skip = parsed.Where(a => !a.IsIo && !Due(a)).Select(a => (a.File, a.FileType, a.Element)).ToHashSet();
        var words = new Dictionary<(int File, byte Type, int Elem, int Sub), byte[]>();
        var bad = new HashSet<(int File, byte Type, int Elem)>();
        // I/O: one read per slot word.
        foreach (var g in addrs.Where(a => a.IsIo).GroupBy(a => (a.File, a.FileType, a.Element, a.Sub)))
        {
            try { words[g.Key] = Read(g.Key.File, g.Key.FileType, g.Key.Element, g.Key.Sub, 2); }
            catch (PcccStatusException) { bad.Add((g.Key.File, g.Key.FileType, g.Key.Element * 1000 + g.Key.Sub)); }
        }
        // Data files: contiguous element ranges.
        foreach (var g in addrs.Where(a => !a.IsIo).GroupBy(a => (a.File, a.FileType)))
        {
            bool record = g.Key.FileType is 0x86 or 0x87 or 0x88;
            int eb = g.Key.FileType == 0x8A ? 4 : record ? 6 : 2;
            var elems = g.Select(a => a.Element).Distinct().OrderBy(e => e).ToList();
            void Store(int e, byte[] seg)
            {
                if (record) for (int s = 0; s < 3; s++) words[(g.Key.File, g.Key.FileType, e, s)] = seg.AsSpan(s * 2, 2).ToArray();
                else words[(g.Key.File, g.Key.FileType, e, 0)] = seg;
            }
            int i = 0;
            while (i < elems.Count)
            {
                int start = elems[i], end = start;
                while (i + 1 < elems.Count && elems[i + 1] - end <= 6 && (elems[i + 1] - start + 1) * eb <= 192
                       && !Enumerable.Range(end + 1, elems[i + 1] - end - 1).Any(x => skip.Contains((g.Key.File, g.Key.FileType, x)))) end = elems[++i];
                i++;
                try
                {
                    var raw = Read(g.Key.File, g.Key.FileType, start, 0, (end - start + 1) * eb);
                    for (int e = start; e <= end; e++) Store(e, raw.AsSpan((e - start) * eb, eb).ToArray());
                }
                catch (PcccStatusException)
                {
                    // Split: read each wanted element of the block alone.
                    foreach (var e in elems.Where(x => x >= start && x <= end))
                    {
                        try { Store(e, Read(g.Key.File, g.Key.FileType, e, 0, eb)); }
                        catch (PcccStatusException) { bad.Add((g.Key.File, g.Key.FileType, e)); }
                    }
                }
            }
        }
        foreach (var a in addrs)
        {
            var bk = a.IsIo ? (a.File, a.FileType, a.Element * 1000 + a.Sub) : (a.File, a.FileType, a.Element);
            if (bad.Contains(bk))
            {
                _missing[a.Canonical] = now;
                _values.TryRemove(a.Canonical, out _);
                continue;
            }
            var key = (a.File, a.FileType, a.Element, a.IsIo ? a.Sub : (a.FileType is 0x86 or 0x87 or 0x88 ? a.Sub : 0));
            if (!words.TryGetValue(key, out var b)) continue;
            object v = a.IsFloat ? BinaryPrimitives.ReadSingleLittleEndian(b)
                : a.IsBit ? ((BinaryPrimitives.ReadInt16LittleEndian(b) >> a.Bit) & 1) == 1
                : BinaryPrimitives.ReadInt16LittleEndian(b);
            _values[a.Canonical] = v;
            _missing.TryRemove(a.Canonical, out _);
        }
    }

    /// <summary>Render-test hook: mark addresses NotInPlc on a poller that was never started (no wire).</summary>
    public void SeedMissingForTest(IEnumerable<string> addresses)
    {
        if (_cts is not null) throw new InvalidOperationException("SeedMissingForTest is only for a poller that was never started");
        _missing.Clear();
        foreach (var a in addresses) { var c = SlcAddress.Parse(a, _io).Canonical; _missing[c] = DateTime.UtcNow; _values.TryRemove(c, out _); }
    }

    public void Dispose() { _cts?.Cancel(); }
}
