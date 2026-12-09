// Copyright (c) Bartlow Enterprises. All rights reserved.
// READ-ONLY libplctag access to one MicroLogix 1100 or 1400 (both use plc=micrologix).
//
// Connections: libplctag shares one EtherNet/IP session for every tag with the
// same gateway, path and PLC type in a process, so this class opens one session
// per PLC, not one per tag. The ML1400 allows 16 incoming EtherNet/IP
// connections (1766-UM001P p. 270), shared with RSLogix 500, the Maple HMI and
// anything else that connects.
//
// No writes in this class. The only write path is the separate, whitelisted
// MicroLogixWriter (bench write test, 2026-11-22). Do not add writes here.

using libplctag;
using Microsoft.Extensions.Logging;
using Studio500.Core.Config;

namespace Studio500.Core.Plc;

public sealed class MicroLogixReader : IPlcTagReader, IPlcWordReader
{
    // Native library in place before the first libplctag call, never rewritten in place (PlctagNative).
    static MicroLogixReader() { PlctagNative.Prepare(); }

    private readonly string _gateway;
    private readonly string? _path;
    private readonly TimeSpan _timeout;
    private readonly ILogger? _log;
    private readonly Dictionary<string, Tag> _tags = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public MicroLogixReader(string plcIp, int port, string? path, int timeoutMs, ILogger? log = null)
    {
        _gateway = port == 44818 ? plcIp : $"{plcIp}:{port}";
        _path = string.IsNullOrWhiteSpace(path) ? null : path;
        _timeout = TimeSpan.FromMilliseconds(timeoutMs);
        _log = log;
    }

    public static MicroLogixReader For(MachineConfig m, ILogger? log = null)
        => new(m.PlcIp, m.Port, m.Path, m.TimeoutMs, log);

    public string Gateway => _gateway;

    /// <summary>Version of the native libplctag core actually loaded, for example 2.7.2.</summary>
    public static string NativeVersion
    {
        get
        {
            PlctagNative.Prepare();
            try { return $"{LibPlcTag.VersionMajor}.{LibPlcTag.VersionMinor}.{LibPlcTag.VersionPatch}"; }
            catch (Exception ex) { return "unavailable (" + ex.Message + ")"; }
        }
    }

    /// <summary>Reads one tag map entry. Never throws for PLC errors; returns Ok=false with the status text.</summary>
    /// <summary>Exclude List refusal for this reader's host, or null (checked before every read, so no socket opens).</summary>
    public string? Refused => PlcContactGuard.Refusal(PlcContactGuard.HostOfGateway(_gateway));

    public async Task<TagReadResult> ReadAsync(TagConfig tag, CancellationToken ct)
    {
        if (Refused is string refusedRead) return new TagReadResult(false, null, "Excluded: " + refusedRead, DateTime.UtcNow, 0);
        if (!PcccAddress.TryParse(tag.Address, out PcccAddress? addr, out string? err))
        {
            return new TagReadResult(false, null, "BadAddress: " + err, DateTime.UtcNow, 0);
        }
        int count = tag.DataType == TagDataType.INT16_ARRAY ? tag.Count : 1;
        // Word-file bits (B3:0/1) are read as their whole word and masked here,
        // so several bits in one word share a single cached libplctag tag.
        // Timer and counter sub-elements (T4:0.PRE, C5:0.DN) read the whole
        // element (T4:0, 3 words) and take one word or control bit from it,
        // because libplctag 2.7.2 rejects T4:0.PRE style names (PcccAddress.cs).
        string name = addr!.LibPlcTagName;
        string key = name + "#" + count;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (!_tags.TryGetValue(key, out Tag? t))
            {
                t = new Tag
                {
                    Name = name,
                    Gateway = _gateway,
                    Path = _path,
                    PlcType = PlcType.MicroLogix,
                    Protocol = Protocol.ab_eip,
                    ElementCount = count,
                    Timeout = _timeout,
                };
                _tags[key] = t;
            }
            if (!t.IsInitialized)
            {
                await t.InitializeAsync(ct).ConfigureAwait(false);
            }
            await t.ReadAsync(ct).ConfigureAwait(false);
            object value = tag.DataType switch
            {
                TagDataType.INT16 when addr.HasSubElement => t.GetInt16(addr.SubElementByteOffset),
                TagDataType.INT16 => t.GetInt16(0),
                TagDataType.FLOAT32 => t.GetFloat32(0),
                TagDataType.BOOL when addr.HasSubElement => ((t.GetInt16(0) >> addr.SubElementBit) & 1) == 1,
                TagDataType.BOOL => ((t.GetInt16(0) >> addr.Bit!.Value) & 1) == 1,
                TagDataType.INT16_ARRAY => ReadArray(t, count),
                _ => throw new NotSupportedException(tag.DataType.ToString()),
            };
            return new TagReadResult(true, value, "Good", DateTime.UtcNow, sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Drop the tag so it is recreated (and the session re-opened) next time.
            if (_tags.Remove(key, out Tag? bad))
            {
                SafeDispose(bad);
            }
            string status = ex is LibPlcTagException lpe ? lpe.Message : ex.GetType().Name + ": " + ex.Message;
            _log?.LogDebug("Read {Address} on {Gateway} failed: {Status}", tag.Address, _gateway, status);
            return new TagReadResult(false, null, status, DateTime.UtcNow, sw.Elapsed.TotalMilliseconds);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static short[] ReadArray(Tag t, int count)
    {
        var values = new short[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = t.GetInt16(i * 2);
        }
        return values;
    }

    /// <summary>
    /// Read Count 16-bit words starting at a libplctag word/element name (PCCC 0xA2 only).
    /// Never writes. Count must not exceed the file length on the PLC (a short N7 file
    /// rejects a 10-word block with ErrorRemoteErr).
    /// </summary>
    public async Task<(bool Ok, short[]? Words, string Status, double Ms)> ReadWordsAsync(string libPlcTagName, int count, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(libPlcTagName) || count < 1)
            return (false, null, "BadAddress: need a name and a count of 1 or more", 0);
        if (Refused is string refusedWords) return (false, null, "Excluded: " + refusedWords, 0);
        string key = libPlcTagName + "#" + count;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (!_tags.TryGetValue(key, out Tag? t))
            {
                t = new Tag
                {
                    Name = libPlcTagName,
                    Gateway = _gateway,
                    Path = _path,
                    PlcType = PlcType.MicroLogix,
                    Protocol = Protocol.ab_eip,
                    ElementCount = count,
                    Timeout = _timeout,
                };
                _tags[key] = t;
            }
            if (!t.IsInitialized)
                await t.InitializeAsync(ct).ConfigureAwait(false);
            await t.ReadAsync(ct).ConfigureAwait(false);
            return (true, ReadArray(t, count), "Good", sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_tags.Remove(key, out Tag? bad)) SafeDispose(bad);
            string status = ex is LibPlcTagException lpe ? lpe.Message : ex.GetType().Name + ": " + ex.Message;
            _log?.LogDebug("Read {Name} x{Count} on {Gateway} failed: {Status}", libPlcTagName, count, _gateway, status);
            return (false, null, status, sw.Elapsed.TotalMilliseconds);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Read one structured element (timer, counter, control, float) as 16-bit words (PCCC 0xA2 only).
    /// ElementCount is 1 so T4:0 is one 3-word timer, not three timers (which would miss T4:2 on BENCH_R0).
    /// Never writes.
    /// </summary>
    public async Task<(bool Ok, short[]? Words, string Status, double Ms)> ReadRecordWordsAsync(string libPlcTagName, int words, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(libPlcTagName) || words < 1)
            return (false, null, "BadAddress: need a name and a word count of 1 or more", 0);
        if (Refused is string refusedRec) return (false, null, "Excluded: " + refusedRec, 0);
        string key = libPlcTagName + "#rec" + words;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (!_tags.TryGetValue(key, out Tag? t))
            {
                t = new Tag
                {
                    Name = libPlcTagName,
                    Gateway = _gateway,
                    Path = _path,
                    PlcType = PlcType.MicroLogix,
                    Protocol = Protocol.ab_eip,
                    ElementCount = 1,
                    Timeout = _timeout,
                };
                _tags[key] = t;
            }
            if (!t.IsInitialized)
                await t.InitializeAsync(ct).ConfigureAwait(false);
            await t.ReadAsync(ct).ConfigureAwait(false);
            return (true, ReadArray(t, words), "Good", sw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_tags.Remove(key, out Tag? bad)) SafeDispose(bad);
            string status = ex is LibPlcTagException lpe ? lpe.Message : ex.GetType().Name + ": " + ex.Message;
            _log?.LogDebug("Read record {Name} x{Words} on {Gateway} failed: {Status}", libPlcTagName, words, _gateway, status);
            return (false, null, status, sw.Elapsed.TotalMilliseconds);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Closes all libplctag handles, which closes the PLC session.</summary>
    public void Reset()
    {
        _gate.Wait();
        try
        {
            foreach (Tag t in _tags.Values)
            {
                SafeDispose(t);
            }
            _tags.Clear();
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void SafeDispose(Tag t)
    {
        try { t.Dispose(); } catch { /* best effort on shutdown */ }
    }

    public void Dispose()
    {
        Reset();
        _gate.Dispose();
    }
}
