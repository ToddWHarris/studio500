// Copyright (c) Bartlow Enterprises. All rights reserved.
// Read-only online monitor for the Avalonia editor. Polls the PLC with PCCC 0xA2
// only (libplctag Read). Never constructs MicroLogixWriter, never sends 0xAA or 0xAB,
// never changes mode, never downloads, never binds 0.0.0.0.
using Avalonia.Threading;
using Studio500.Core.Plc;
using Studio500.Core.Plc.OpcDa;
using Studio500.Ladder;
using Microsoft.Extensions.Logging.Abstractions;

namespace Studio500.Desktop;

public sealed class OnlineMonitor : IDisposable
{
    public const int DefaultPollMs = 400;
    public const int DefaultTimeoutMs = 2000;
    public const string DefaultIp = "127.0.0.1"; // loopback emulator when no station is selected
    public const int DefaultPort = 44818;
    public const string WriteGate = DataTableEdit.OnlineWriteGate;

    readonly LiveTable _live = new();
    CancellationTokenSource? _cts;
    Task? _loop;
    MicroLogixReader? _reader;
    RsLinxOpcReader? _rsl;
    /// <summary>The comms path of the current or last session (our own stack by default).</summary>
    public CommsRoute Route { get; private set; } = CommsRoute.Native;
    /// <summary>True while online through RSLinx Classic. Studio 500 sends no writes on that path (monitor only).</summary>
    public bool ViaRsLinx => Route.IsRsLinx;
    public const string RsLinxWriteRefusal = "Online through RSLinx Classic (OPC DA): this build is monitor only. Online edits, writes, forces, mode changes, downloads, upload and Trend are not sent through RSLinx. Go online with the Studio 500 OPC Server (ours) path to send them.";
    List<OnlinePollPlan.Item> _plan = new();
    int _pollMs = DefaultPollMs;
    public int PollMs => _pollMs;

    public LiveTable Live => _live;
    /// <summary>Identity of the current target (List Identity, or loopback + emulator /health), read once on Go Online.</summary>
    public PlcIdentityInfo? Identity { get; private set; }
    /// <summary>The last identity read, kept after Go Offline so Controller Properties can still compare it offline.</summary>
    public PlcIdentityInfo? LastIdentity { get; private set; }
    /// <summary>True when the most recent poll got at least one good reply (drives the comms icon animation).</summary>
    public bool LastPollOk { get; private set; }
    /// <summary>UTC time of the last good reply. Logic drops offline when this is older than CommsLossTimeout.</summary>
    public DateTime LastGoodUtc => _live.Utc;
    public static readonly TimeSpan CommsLossTimeout = TimeSpan.FromSeconds(10);
    public bool IsOnline => _live.Online;
    public event Action? Updated;

    /// <summary>True while StartAsync is still waiting for the first reply (retest #41/#42: no second Go Online meanwhile).</summary>
    public bool IsConnecting { get; private set; }
    public string ConnectingTo { get; private set; } = "";
    /// <summary>TCP connect check before the first poll, so a closed port fails in about 2 s instead of one timeout per poll item.</summary>
    public const int ConnectCheckMs = 2000;

    public async Task<string?> StartAsync(string ip, int port, LadderProgram program, int pollMs = DefaultPollMs, int timeoutMs = DefaultTimeoutMs, CommsRoute? route = null)
    {
        if (route is { IsRsLinx: true })
        {
            // RSLinx path: the PLC IP comes from the RSLinx topic itself, checked against the Exclude List before anything is sent.
            if (RsLinxOpcReader.PreflightRefusal(PlcReaders.Connector, RsLinxConfig.Current, route.Topic ?? "") is string no) return "Go Online refused: " + no;
            ip = RsLinxConfig.Current.FindTopic(route.Topic)!.Ip!;
            port = DefaultPort;
        }
        if (string.IsNullOrWhiteSpace(ip) || ip is "0.0.0.0" or "::" or "[::]")
            return "PLC address must be a specific host, not 0.0.0.0.";
        if (PlcContactGuard.Refusal(ip) is string refused) return "Go Online refused: " + refused;
        if (IsConnecting) return "Go Online is still connecting to " + ConnectingTo + ".";
        IsConnecting = true;
        _stopDuringConnect = false;
        ConnectingTo = ip + ":" + port;
        try { return await StartCoreAsync(ip, port, program, pollMs, timeoutMs, route ?? CommsRoute.Native).ConfigureAwait(true); }
        catch (OperationCanceledException)
        {
            // Stop() (Go Offline, Close, or File > Exit) during the first poll. Not an error and never fatal (retest #41).
            Stop();
            return "Go Online to " + ip + ":" + port + " was cancelled before the first reply.";
        }
        catch (Exception ex)
        {
            bool stopped = _stopDuringConnect;
            Stop();
            // Stop() disposes the reader under a pending read, which can surface as ObjectDisposedException.
            if (stopped) return "Go Online to " + ip + ":" + port + " was cancelled before the first reply.";
            return "Could not read the PLC at " + ip + ":" + port + " (" + ex.GetType().Name + ": " + ex.Message + ").";
        }
        finally { IsConnecting = false; }
    }

    /// <summary>Plain TCP connect to host:port with a short timeout. Null when something accepts, otherwise the reason.</summary>
    public static async Task<string?> ConnectCheckAsync(string ip, int port, int ms = ConnectCheckMs)
    {
        using var cts = new CancellationTokenSource(ms);
        using var tcp = new System.Net.Sockets.TcpClient();
        try { await tcp.ConnectAsync(ip, port, cts.Token).ConfigureAwait(false); return null; }
        catch (OperationCanceledException) { return "no answer within " + (ms / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s"; }
        catch (System.Net.Sockets.SocketException se) when (se.SocketErrorCode == System.Net.Sockets.SocketError.ConnectionRefused) { return "connection refused: nothing is listening on that port"; }
        catch (Exception ex) { return ex.Message; }
    }

    public static string NothingAnsweringText(string ip, int port, string why)
        => "Nothing is answering at " + ip + ":" + port + " (" + why + "). "
           + (PlcWriteSwitch.IsLoopback(ip)
               ? "For the emulator: start it from the Emulator tile and check the IP:port line in the Studio 500 Emulator window."
               : "Check the PLC is powered, on the network, and that the IP and Port are right.");

    async Task<string?> StartCoreAsync(string ip, int port, LadderProgram program, int pollMs, int timeoutMs, CommsRoute route)
    {
        Stop();
        _stopDuringConnect = false;
        Route = route;
        if (route.IsRsLinx) return await StartRsLinxAsync(ip, program, pollMs, timeoutMs, route).ConfigureAwait(true);
        if (await ConnectCheckAsync(ip, port).ConfigureAwait(true) is string noTcp)
            return NothingAnsweringText(ip, port, noTcp);
        if (_stopDuringConnect) throw new OperationCanceledException();
        _pollMs = Math.Clamp(pollMs, 250, 500);
        _plan = OnlinePollPlan.For(program);
        _live.ClearFiles();
        _live.PollMs = _pollMs;
        _live.Polls = 0;
        _reader = new MicroLogixReader(ip, port, "", timeoutMs, NullLogger<MicroLogixReader>.Instance);
        _cts = new CancellationTokenSource();
        _live.PlcIp = ip;
        _live.Port = port;
        _live.DriverText = "EtherNet/IP " + ip + ":" + port + " (read-only)";
        _live.Error = null;
        bool ok = await PollOnce(_cts.Token).ConfigureAwait(true);
        if (_stopDuringConnect) throw new OperationCanceledException();
        if (!ok)
        {
            string err = _live.Error ?? "first poll failed";
            Stop();
            return "Could not read the PLC at " + ip + ":" + port + " (" + err + ").";
        }
        LastPollOk = true;
        try { Identity = LastIdentity = await PlcIdentityProbe.ProbeAsync(ip, port).ConfigureAwait(true); }
        catch (Exception ex) { Identity = LastIdentity = PlcIdentityProbe.Classify(ip, port, null, ex.Message, null); }
        _live.Online = true;
        _live.RefreshStatusFields();
        Raise();
        var ct = _cts.Token;
        _loop = Task.Run(() => Loop(ct));
        return null;
    }

    async Task<string?> StartRsLinxAsync(string ip, LadderProgram program, int pollMs, int timeoutMs, CommsRoute route)
    {
        // Ask RSLinx first, with a plain reason (Lite, not registered, not licensed, not running). This starts RSLinx Classic if needed.
        var avail = await Task.Run(() => RsLinxAvailability.CheckLive(PlcReaders.Connector, RsLinxConfig.Current)).ConfigureAwait(true);
        if (_stopDuringConnect) throw new OperationCanceledException();
        if (!avail.Ok) { Route = CommsRoute.Native; return "RSLinx Classic (OPC DA) is not available: " + avail.Text; }
        _pollMs = Math.Clamp(pollMs, 250, 500);
        _plan = OnlinePollPlan.For(program);
        _live.ClearFiles();
        _live.PollMs = _pollMs;
        _live.Polls = 0;
        _rsl = new RsLinxOpcReader(route.Topic ?? "", PlcReaders.Connector, RsLinxConfig.Current, timeoutMs);
        _cts = new CancellationTokenSource();
        _live.PlcIp = ip;
        _live.Port = DefaultPort;
        _live.DriverLabel = "RSLinx Classic OPC DA [" + route.Topic + "] " + ip;
        _live.DriverText = _live.DriverLabel + " (read-only)";
        _live.Error = null;
        bool ok = await PollOnce(_cts.Token).ConfigureAwait(true);
        if (_stopDuringConnect) throw new OperationCanceledException();
        if (!ok)
        {
            string err = _live.Error ?? "first poll failed";
            Stop();
            return "Could not read through RSLinx topic [" + route.Topic + "] (" + err + ").";
        }
        LastPollOk = true;
        // No direct List Identity: that would contact the PLC outside RSLinx.
        Identity = LastIdentity = PlcIdentityProbe.Classify(ip, DefaultPort, null, "identity not read: the comms path is RSLinx Classic, Studio 500 does not contact the PLC itself", null);
        _live.Online = true;
        _live.RefreshStatusFields();
        Raise();
        var ct = _cts.Token;
        _loop = Task.Run(() => Loop(ct));
        return null;
    }

    volatile bool _stopDuringConnect;

    public void Stop()
    {
        if (IsConnecting) _stopDuringConnect = true;
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); } catch { /* ignore */ }
        _loop = null;
        // Stop can run while the first poll is still reading (Close or Go Offline during Go Online): never throw from here.
        var reader = _reader; _reader = null;
        try { reader?.Dispose(); } catch { /* reader already torn down under a pending read */ }
        var rsl = _rsl; _rsl = null;
        try { rsl?.Dispose(); } catch { /* RSLinx session already gone */ }
        var cts = _cts; _cts = null;
        try { cts?.Dispose(); } catch { /* ignore */ }
        _live.Online = false;
        _live.Error = null;
        _live.ClearFiles();
        Identity = null;
        LastPollOk = false;
        _live.ModeText = "OFFLINE";
        _live.ModeCode = null; _live.Node = null;
        _live.FaultText = "";
        _live.DriverLabel = null;
        _live.DriverText = "Driver: none (offline)";
        _live.NodeText = "Node: -";
        Raise();
    }

    public void Dispose() => Stop();

    async Task Loop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_pollMs, ct).ConfigureAwait(false);
                LastPollOk = await PollOnce(ct).ConfigureAwait(false);
                _live.RefreshStatusFields();
                await Dispatcher.UIThread.InvokeAsync(Raise);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LastPollOk = false;
                _live.Error = ex.GetType().Name + ": " + ex.Message;
                try { await Dispatcher.UIThread.InvokeAsync(Raise); } catch { /* shutting down */ }
            }
        }
    }

    async Task<bool> PollRsLinx(RsLinxOpcReader rsl, CancellationToken ct)
    {
        var results = await rsl.ReadBatchAsync(_plan.Select(i => new WordRequest(i.LibName, i.Count, i.Record)).ToList(), ct).ConfigureAwait(false);
        int good = 0, fail = 0;
        string? lastFail = null;
        for (int k = 0; k < _plan.Count; k++)
        {
            var item = _plan[k]; var r = results[k];
            if (r.Ok && r.Words is not null) { good++; _live.SetWords(item.Key, item.DestIndex, r.Words); }
            else { fail++; lastFail = item.LibName + ": " + r.Status; }
        }
        if (good == 0) { _live.Error = lastFail ?? "no reads succeeded"; return false; }
        _live.Error = fail == 0 ? null : fail + " of " + _plan.Count + " reads failed; last: " + lastFail;
        _live.Utc = DateTime.UtcNow;
        _live.Polls++;
        return true;
    }

    async Task<bool> PollOnce(CancellationToken ct)
    {
        if (_rsl is { } rsl) return await PollRsLinx(rsl, ct).ConfigureAwait(false);
        var reader = _reader;
        if (reader is null) return false;
        int good = 0, fail = 0, linkDown = 0;
        string? lastFail = null;
        foreach (var item in _plan)
        {
            ct.ThrowIfCancellationRequested();
            var r = item.Record
                ? await reader.ReadRecordWordsAsync(item.LibName, item.Count, ct).ConfigureAwait(false)
                : await reader.ReadWordsAsync(item.LibName, item.Count, ct).ConfigureAwait(false);
            if (r.Ok && r.Words is not null)
            {
                good++;
                _live.SetWords(item.Key, item.DestIndex, r.Words);
            }
            else
            {
                fail++;
                lastFail = item.LibName + ": " + r.Status;
                // Nothing has answered yet this poll: the link is likely down. Stop here instead of waiting
                // one timeout per plan item, so the comms icon freezes and the 10 s loss timer starts promptly.
                // First poll too (retest #42): two link-down failures with nothing answered ends the poll, so Go Online
                // fails in seconds instead of waiting one timeout for every T, C and R element.
                if (good == 0 && LinkDown(r.Status) && (_live.Utc != default || ++linkDown >= 2)) break;
                if (!item.Record && item.Count > 1 && item.Key == "S2")
                {
                    // The PLC refused the whole S2 block. Read it in 16-word chunks so the
                    // S2 STATUS window still has live words, then make sure the status words
                    // the chrome needs (S:1, S:6, S:15) are covered one by one.
                    var got = new HashSet<int>();
                    for (int start = item.DestIndex; start < item.DestIndex + item.Count; start += 16)
                    {
                        int n = Math.Min(16, item.DestIndex + item.Count - start);
                        var chunk = await reader.ReadWordsAsync("S2:" + start, n, ct).ConfigureAwait(false);
                        if (chunk.Ok && chunk.Words is not null)
                        {
                            good++;
                            _live.SetWords("S2", start, chunk.Words);
                            for (int k = 0; k < chunk.Words.Length; k++) got.Add(start + k);
                        }
                    }
                    foreach (int w in new[] { 1, 6, 15 })
                    {
                        if (got.Contains(w)) continue;
                        var one = await reader.ReadWordsAsync("S2:" + w, 1, ct).ConfigureAwait(false);
                        if (one.Ok && one.Words is not null)
                        {
                            good++;
                            _live.SetWords("S2", w, one.Words);
                        }
                    }
                }
            }
        }
        if (good == 0)
        {
            _live.Error = lastFail ?? "no reads succeeded";
            return false;
        }
        _live.Error = fail == 0 ? null : fail + " of " + _plan.Count + " reads failed; last: " + lastFail;
        _live.Utc = DateTime.UtcNow;
        _live.Polls++;
        return true;
    }

    /// <summary>libplctag statuses that mean no reply at all (timeout, connection), not a PLC refusal of one item.</summary>
    internal static bool LinkDown(string? status)
        => status is not null && (status.Contains("Timeout", StringComparison.OrdinalIgnoreCase)
            || status.Contains("Connect", StringComparison.OrdinalIgnoreCase)
            || status.Contains("Socket", StringComparison.OrdinalIgnoreCase));

    void Raise() => Updated?.Invoke();
}
