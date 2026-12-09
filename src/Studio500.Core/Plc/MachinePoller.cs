// Copyright (c) Bartlow Enterprises. All rights reserved.
// Polls one machine's tag map on its interval. Read-only. The server's write
// path borrows Reader for its permissive, before and after reads, so all PLC
// traffic of one machine shares one libplctag session (one EtherNet/IP connection).

using Microsoft.Extensions.Logging;
using Studio500.Core.Config;

namespace Studio500.Core.Plc;

/// <summary>Receives poll results. Implemented by the OPC UA node manager.</summary>
public interface IPollSink
{
    void OnTagResult(MachineConfig machine, TagConfig tag, TagReadResult result);
    void OnMachineStatus(MachineConfig machine, MachineStatus status);
}

public sealed class MachinePoller : IAsyncDisposable
{
    private readonly MachineConfig _machine;
    private readonly IPollSink _sink;
    private readonly ILogger _log;
    private readonly IPlcTagReader _reader;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public MachinePoller(MachineConfig machine, IPollSink sink, ILogger log)
    {
        _machine = machine;
        _sink = sink;
        _log = log;
        _reader = PlcReaders.For(machine, log);
    }

    /// <summary>The machine's reader. Shared with the OPC UA write path; never disposed by callers.</summary>
    public IPlcTagReader Reader => _reader;

    public MachineConfig Machine => _machine;

    public void Start() => _loop = Task.Run(() => RunAsync(_cts.Token));

    private async Task RunAsync(CancellationToken ct)
    {
        int failures = 0;
        DateTime? lastGood = null;
        string lastError = "";
        bool wasConnected = false;
        _sink.OnMachineStatus(_machine, new MachineStatus(MachineState.Starting, "", null, 0, 0));
        _log.LogInformation("Polling {Machine} at {Gateway} every {Interval} ms ({Count} tags)",
            _machine.Name, _reader.Gateway, _machine.PollIntervalMs, _machine.Tags.Count);

        while (!ct.IsCancellationRequested)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int ok = 0;
            string firstError = "";
            var results = new List<(TagConfig Tag, TagReadResult Result)>(_machine.Tags.Count);
            foreach (TagConfig tag in _machine.Tags)
            {
                TagReadResult r = await _reader.ReadAsync(tag, ct).ConfigureAwait(false);
                if (r.Ok)
                {
                    ok++;
                }
                else if (firstError.Length == 0)
                {
                    firstError = $"{tag.Address}: {r.Status}";
                }
                results.Add((tag, r));
            }
            double pollMs = sw.Elapsed.TotalMilliseconds;

            // A comms failure is "no tag read at all". One bad address among good
            // ones leaves the machine Connected with that tag Bad.
            bool commsDown = _machine.Tags.Count > 0 && ok == 0;
            if (!commsDown)
            {
                // When comms are down the machine status marks every tag
                // BadNoCommunication in one step, so per-tag errors are not
                // published separately (avoids status flicker for clients).
                foreach ((TagConfig tag, TagReadResult r) in results)
                {
                    _sink.OnTagResult(_machine, tag, r);
                }
            }
            TimeSpan delay;
            if (commsDown)
            {
                failures++;
                lastError = firstError;
                if (wasConnected || failures == 1)
                {
                    _log.LogWarning("{Machine}: no reads succeeded ({Error}). Retrying with backoff.", _machine.Name, firstError);
                }
                wasConnected = false;
                _reader.Reset();
                // Backoff: poll interval doubled per failure, capped at MaxBackoffMs.
                double ms = Math.Min(_machine.MaxBackoffMs, _machine.PollIntervalMs * Math.Pow(2, Math.Min(failures, 10)));
                delay = TimeSpan.FromMilliseconds(ms);
                _sink.OnMachineStatus(_machine, new MachineStatus(MachineState.Disconnected, lastError, lastGood, pollMs, failures));
            }
            else
            {
                if (!wasConnected)
                {
                    _log.LogInformation("{Machine}: connected, {Ok}/{Count} tags Good.", _machine.Name, ok, _machine.Tags.Count);
                }
                wasConnected = true;
                failures = 0;
                lastGood = DateTime.UtcNow;
                lastError = firstError;
                delay = TimeSpan.FromMilliseconds(Math.Max(0, _machine.PollIntervalMs - pollMs));
                _sink.OnMachineStatus(_machine, new MachineStatus(MachineState.Connected, lastError, lastGood, pollMs, 0));
            }

            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loop != null)
        {
            try { await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        _reader.Dispose();
        _cts.Dispose();
    }
}
