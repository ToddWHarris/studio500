// Copyright (c) Bartlow Enterprises. All rights reserved.
// Reads the pens of a trend at the sample rate. READ-ONLY: the only comms calls are MicroLogixReader.ReadWordsAsync and
// ReadRecordWordsAsync (PCCC 0xA2 protected typed logical read). This class never constructs MicroLogixWriter, never sends
// 0xAA / 0xAB, never changes mode and never downloads. The reader refuses Exclude List hosts before any socket opens.
using Studio500.Core.Plc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Studio500.Ladder;

/// <summary>One read request to the comms layer (an interface so the checks can run without a PLC).</summary>
public interface ITrendReader : IDisposable
{
    Task<(bool Ok, short[]? Words, string Status)> ReadAsync(string libName, int words, bool record, CancellationToken ct);
}

public sealed class MicroLogixTrendReader : ITrendReader
{
    readonly MicroLogixReader _r;
    public MicroLogixTrendReader(string ip, int port, int timeoutMs = 2000)
        => _r = new MicroLogixReader(ip, port, "", timeoutMs, NullLogger<MicroLogixReader>.Instance);
    public async Task<(bool Ok, short[]? Words, string Status)> ReadAsync(string libName, int words, bool record, CancellationToken ct)
    {
        var r = record ? await _r.ReadRecordWordsAsync(libName, words, ct).ConfigureAwait(false)
                       : await _r.ReadWordsAsync(libName, words, ct).ConfigureAwait(false);
        return (r.Ok, r.Words, r.Status);
    }
    public void Dispose() => _r.Dispose();
}

public sealed class TrendSampler : IDisposable
{
    readonly TrendDefinition _def;
    readonly List<TrendAddressInfo> _infos;
    readonly ITrendReader _reader;
    readonly TrendData _data;
    readonly Action<TrendSample>? _onSample;
    CancellationTokenSource? _cts;
    Task? _loop;

    public TrendData Data => _data;
    public IReadOnlyList<TrendAddressInfo> Infos => _infos;
    public string? LastError { get; private set; }
    public long Ticks { get; private set; }
    public long FailedTicks { get; private set; }
    public bool Running => _loop is { IsCompleted: false };
    /// <summary>Wall time of the last tick's reads, ms (shows when the PLC cannot keep up with the sample rate).</summary>
    public double LastTickMs { get; private set; }
    public long Overruns { get; private set; }

    /// <param name="def">The definition (copied; later edits do not change a running sampler).</param>
    public TrendSampler(TrendDefinition def, LadderProgram? program, ITrendReader reader, TrendData? data = null, Action<TrendSample>? onSample = null)
    {
        _def = def.Clone();
        var problems = _def.Problems(program);
        if (problems.Count > 0) throw new ArgumentException(string.Join(" ", problems));
        _infos = _def.Pens.Select(p => TrendAddress.Resolve(p.Address, program)).ToList();
        _reader = reader;
        _data = data ?? new TrendData(_def.Pens.Count);
        _onSample = onSample;
    }

    public void Start()
    {
        if (Running) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _loop = Task.Run(() => Loop(ct));
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _loop?.Wait(TimeSpan.FromSeconds(3)); } catch { /* cancelled */ }
        _loop = null;
        try { _cts?.Dispose(); } catch { /* ignore */ }
        _cts = null;
    }

    public void Dispose() { Stop(); try { _reader.Dispose(); } catch { /* ignore */ } }

    /// <summary>One sample now (also what each tick does). Returns the sample, or null when every read failed.</summary>
    public async Task<TrendSample?> SampleOnceAsync(CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var vals = new double?[_infos.Count];
        var cache = new Dictionary<string, short[]?>();
        int good = 0; string? err = null;
        for (int i = 0; i < _infos.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var info = _infos[i];
            if (!cache.TryGetValue(info.ReadKey, out var words))
            {
                var r = await _reader.ReadAsync(info.LibName, info.Words, info.Record, ct).ConfigureAwait(false);
                words = r.Ok ? r.Words : null;
                if (!r.Ok) err = info.LibName + ": " + r.Status;
                cache[info.ReadKey] = words;
            }
            if (words is not null && TrendAddress.Value(info, words) is double v) { vals[i] = v; good++; }
        }
        LastTickMs = sw.Elapsed.TotalMilliseconds;
        Ticks++;
        if (good == 0) { FailedTicks++; LastError = err ?? "no reads succeeded"; }
        else LastError = err;   // a partial failure is shown, the tick still counts
        var s = new TrendSample(DateTime.UtcNow, vals);
        _data.Add(s);
        _onSample?.Invoke(s);
        return good == 0 ? null : s;
    }

    async Task Loop(CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long next = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SampleOnceAsync(ct).ConfigureAwait(false);
                next += _def.SampleMs;
                long wait = next - clock.ElapsedMilliseconds;
                if (wait < 0) { Overruns++; next = clock.ElapsedMilliseconds; wait = 0; }   // never burst to catch up
                if (wait > 0) await Task.Delay((int)wait, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                FailedTicks++;
                try { await Task.Delay(Math.Max(250, _def.SampleMs), ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }
    }
}
