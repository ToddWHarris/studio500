// Copyright (c) Bartlow Enterprises. All rights reserved.
// Read-only comparison of two machines (for example the bench ML1100 and the team's
// soft emulator) that use the same tag map. Emulator plan phase 3, approved by
// the owner 2026-11-23 7:42 AM ET.
//
// NO WRITES. This class only takes read delegates. The console command
// (Studio500.Client compare) hands it MicroLogixReader.ReadAsync, which has no write
// path. Keep it that way: a compare run must never change either PLC.
//
// Mismatch log: CSV with the header
//   timestamp_et,tag,address,left_machine,left_value,right_machine,right_value,match
// timestamps in America/New_York with the UTC offset. The match column is one of
//   true        values equal (rows written only with --log-all)
//   false       values differed and still differed after the settle read
//   settled     values differed on the first read but matched on the settle read
//   ignored     tag is on the ignore list (rows written only with --log-all)
//   read_error  either side failed to read; the value column holds the status
//   missing     the tag (same address and type) is not in the other machine's map
// false, read_error and missing count as failures (non-zero exit code).
//
// Timer accumulators are not a fair compare until the timer time base is decoded
// (the team's Q1) or a tolerance is agreed, and the two scans are never in phase. So the
// default ignore list holds every timer ACC, TT and DN, and whole timer words.

using System.Globalization;
using System.Net;
using System.Text;
using Studio500.Core.Config;
using Studio500.Core.Plc;

namespace Studio500.Core.Compare;

public enum CompareOutcome { True, False, Settled, Ignored, ReadError, Missing }

/// <summary>One compared tag. Left and right are the tag map entries (right is null when missing).</summary>
public sealed record ComparePair(TagConfig Left, TagConfig? Right)
{
    public string Address => Left.Address;
    public string Name => Left.BrowseName;
}

public sealed record CompareRow(DateTimeOffset TimeEt, ComparePair Pair, string LeftMachine, string LeftValue,
    string RightMachine, string RightValue, CompareOutcome Outcome);

public static class MachineCompare
{
    public const string CsvHeader = "timestamp_et,tag,address,left_machine,left_value,right_machine,right_value,match";

    /// <summary>Default ignore rule: timer accumulators and timing status bits, plus whole timer words.</summary>
    public static bool IsDefaultIgnored(TagConfig tag)
    {
        if (!PcccAddress.TryParse(tag.Address, out PcccAddress? a, out _) || a!.FileType != "T") return false;
        return a.SubElement is null or "ACC" or "TT" or "DN";
    }

    public const string DefaultIgnoreText = "every timer .ACC, .TT and .DN, and whole timer words (for example T4:1.ACC, T4:0.DN, T4:0)";

    /// <summary>Pairs tags by address, data type and count. Right-only tags are returned separately.</summary>
    public static (List<ComparePair> Pairs, List<TagConfig> RightOnly) Pair(MachineConfig left, MachineConfig right)
    {
        var pairs = new List<ComparePair>();
        var used = new HashSet<TagConfig>();
        foreach (TagConfig l in left.Tags)
        {
            TagConfig? r = right.Tags.FirstOrDefault(t => !used.Contains(t) && SameTag(l, t));
            if (r != null) used.Add(r);
            pairs.Add(new ComparePair(l, r));
        }
        return (pairs, right.Tags.Where(t => !used.Contains(t)).ToList());
    }

    public static bool SameTag(TagConfig a, TagConfig b)
    {
        if (a.DataType != b.DataType) return false;
        if (a.DataType == TagDataType.INT16_ARRAY && a.Count != b.Count) return false;
        return PcccAddress.TryParse(a.Address, out PcccAddress? x, out _) && PcccAddress.TryParse(b.Address, out PcccAddress? y, out _) && x == y;
    }

    /// <summary>True when the ignore list names this tag by browse name or by address (case-insensitive).</summary>
    public static bool IsListed(TagConfig tag, IReadOnlyCollection<string> ignore)
    {
        if (ignore.Count == 0) return false;
        PcccAddress.TryParse(tag.Address, out PcccAddress? a, out _);
        foreach (string s in ignore)
        {
            if (string.Equals(s, tag.BrowseName, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, tag.Address, StringComparison.OrdinalIgnoreCase)) return true;
            if (a != null && PcccAddress.TryParse(s.ToUpperInvariant(), out PcccAddress? b, out _) && a == b) return true;
        }
        return false;
    }

    /// <summary>Text form used both for display and for equality.</summary>
    public static string FormatValue(object? v) => v switch
    {
        null => "",
        bool b => b ? "1" : "0",
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        short[] arr => string.Join(" ", arr.Select(x => x.ToString(CultureInfo.InvariantCulture))),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    /// <summary>True for 127.0.0.0/8, ::1 and "localhost". Anything else may be a real PLC.</summary>
    public static bool IsLoopback(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host, out IPAddress? ip) && IPAddress.IsLoopback(ip);
    }

    private static TimeZoneInfo? _et;

    /// <summary>America/New_York. Windows ID fallback because the app runs with invariant globalization.</summary>
    public static TimeZoneInfo Eastern
    {
        get
        {
            if (_et != null) return _et;
            foreach (string id in new[] { "America/New_York", "Eastern Standard Time" })
            {
                try { return _et = TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { } catch (InvalidTimeZoneException) { }
            }
            throw new InvalidOperationException("America/New_York time zone not found on this PC.");
        }
    }

    public static DateTimeOffset NowEt()
    {
        DateTime utc = DateTime.UtcNow;
        return new DateTimeOffset(utc).ToOffset(Eastern.GetUtcOffset(utc));
    }

    public static string Csv(CompareRow r) => string.Join(",",
        r.TimeEt.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
        Esc(r.Pair.Name), Esc(r.Pair.Address), Esc(r.LeftMachine), Esc(r.LeftValue), Esc(r.RightMachine), Esc(r.RightValue),
        OutcomeText(r.Outcome));

    public static string OutcomeText(CompareOutcome o) => o switch
    {
        CompareOutcome.True => "true",
        CompareOutcome.False => "false",
        CompareOutcome.Settled => "settled",
        CompareOutcome.Ignored => "ignored",
        CompareOutcome.ReadError => "read_error",
        CompareOutcome.Missing => "missing",
        _ => o.ToString(),
    };

    public static bool IsFailure(CompareOutcome o) => o is CompareOutcome.False or CompareOutcome.ReadError or CompareOutcome.Missing;

    private static string Esc(string s)
    {
        if (s.IndexOfAny([',', '"', '\r', '\n']) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}

/// <summary>
/// One compare pass: read both sides, and for any difference wait settleMs and read
/// both sides again before calling it a mismatch. Read-only by construction.
/// </summary>
public sealed class ComparePass
{
    public delegate Task<TagReadResult> ReadFn(TagConfig tag, CancellationToken ct);

    private readonly string _leftName, _rightName;
    private readonly ReadFn _left, _right;
    private readonly IReadOnlyCollection<string> _ignore;
    private readonly bool _defaultIgnore;
    private readonly TimeSpan _settle;
    private readonly Func<DateTimeOffset> _clock;

    public ComparePass(string leftName, ReadFn left, string rightName, ReadFn right,
        IReadOnlyCollection<string> ignore, bool defaultIgnore, TimeSpan settle, Func<DateTimeOffset>? clock = null)
    {
        _leftName = leftName; _left = left; _rightName = rightName; _right = right;
        _ignore = ignore; _defaultIgnore = defaultIgnore; _settle = settle; _clock = clock ?? MachineCompare.NowEt;
    }

    public bool IsIgnored(TagConfig t) => MachineCompare.IsListed(t, _ignore) || (_defaultIgnore && MachineCompare.IsDefaultIgnored(t));

    /// <summary>Returns one row per pair (every outcome). The caller decides which rows to log.</summary>
    public async Task<List<CompareRow>> RunAsync(IReadOnlyList<ComparePair> pairs, CancellationToken ct)
    {
        var rows = new CompareRow?[pairs.Count];
        var retry = new List<int>();
        for (int i = 0; i < pairs.Count; i++)
        {
            ComparePair p = pairs[i];
            if (p.Right is null)
            {
                rows[i] = new CompareRow(_clock(), p, _leftName, "", _rightName, "(not in tag map)", CompareOutcome.Missing);
                continue;
            }
            (TagReadResult l, TagReadResult r) = await ReadBoth(p, ct).ConfigureAwait(false);
            CompareRow row = Judge(p, l, r);
            if (row.Outcome == CompareOutcome.False) retry.Add(i);
            rows[i] = row;
        }
        if (retry.Count > 0)
        {
            await Task.Delay(_settle, ct).ConfigureAwait(false);
            foreach (int i in retry)
            {
                ComparePair p = pairs[i];
                (TagReadResult l, TagReadResult r) = await ReadBoth(p, ct).ConfigureAwait(false);
                CompareRow row = Judge(p, l, r);
                rows[i] = row.Outcome == CompareOutcome.True ? row with { Outcome = CompareOutcome.Settled } : row;
            }
        }
        return rows.Select(r => r!).ToList();
    }

    private async Task<(TagReadResult, TagReadResult)> ReadBoth(ComparePair p, CancellationToken ct)
    {
        TagReadResult l = await _left(p.Left, ct).ConfigureAwait(false);
        TagReadResult r = await _right(p.Right!, ct).ConfigureAwait(false);
        return (l, r);
    }

    private CompareRow Judge(ComparePair p, TagReadResult l, TagReadResult r)
    {
        string lv = l.Ok ? MachineCompare.FormatValue(l.Value) : "ERROR " + l.Status;
        string rv = r.Ok ? MachineCompare.FormatValue(r.Value) : "ERROR " + r.Status;
        CompareOutcome o = !l.Ok || !r.Ok ? CompareOutcome.ReadError
            : IsIgnored(p.Left) ? CompareOutcome.Ignored
            : lv == rv ? CompareOutcome.True : CompareOutcome.False;
        return new CompareRow(_clock(), p, _leftName, lv, _rightName, rv, o);
    }
}
