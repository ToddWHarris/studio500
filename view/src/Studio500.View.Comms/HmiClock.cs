using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>#15 (0.3.11): the one HMI clock. Now = the PC's UTC clock + an offset, shown in the PC's time zone. Every
/// stamp can say where its time came from: "pc" (no offset), "hmi-set" (set from the HMI, option A) or "plc" (taken from
/// the MicroLogix clock S:37-S:42, option B). The Linux clock is never changed (option C is not built). The offset is
/// saved per station in the View data folder (ViewDataDir: ~/.local/share/studio500/view, Windows %LOCALAPPDATA%\Studio500\View) as clock-STATION.json (written atomically, like the retentive file), so it
/// survives a restart and keeps working while NTP corrects the PC clock.</summary>
public sealed class HmiClock
{
    public const string SourcePc = "pc", SourceHmi = "hmi-set", SourcePlc = "plc";
    public const int DefaultSetRole = 3;
    public const int DefaultPlcSeconds = 10;
    static readonly TimeSpan FarAway = TimeSpan.FromDays(365);

    readonly object _gate = new();
    TimeSpan _offset;
    bool _plcGood;

    /// <summary>The PC clock (UTC). Test hook; the runtime uses the system clock.</summary>
    public Func<DateTime> SystemUtc { get; set; } = () => DateTime.UtcNow;
    /// <summary>"plc": time from the PLC (S:37-S:42), the HMI set is refused. Anything else: the PC clock plus the HMI offset.</summary>
    public bool PlcSource { get; }
    /// <summary>Lowest role that may set the HMI time (default 3, Engineer).</summary>
    public int SetRole { get; }
    public int PlcSeconds { get; }
    /// <summary>Offset file, or null (no file, for tests and Designer previews).</summary>
    public string? FilePath { get; }
    /// <summary>Each set, clear and PLC problem, newest last (also kept in the offset file, last 50).</summary>
    public List<string> Log { get; } = [];
    /// <summary>Why the last PLC clock read was ignored (out of range, no comms), or null.</summary>
    public string? PlcError { get; private set; }
    public DateTime? PlcLastGoodUtc { get; private set; }
    public List<string> LoadNotes { get; } = [];

    public HmiClock(string? filePath = null, bool plcSource = false, int setRole = DefaultSetRole, int plcSeconds = DefaultPlcSeconds)
    {
        FilePath = filePath; PlcSource = plcSource; SetRole = setRole; PlcSeconds = Math.Clamp(plcSeconds, 2, 3600);
        Load();
    }

    /// <summary>The clock for a station: its settings (clockSource, clockSetMinRole, clockPlcSeconds) and its offset file.</summary>
    public static HmiClock For(StationFile st, string? dir = null) =>
        new(PathFor(st.Station, dir), string.Equals(st.ClockSource, SourcePlc, StringComparison.OrdinalIgnoreCase),
            st.ClockSetMinRole ?? DefaultSetRole, st.ClockPlcSeconds ?? DefaultPlcSeconds);

    public static string PathFor(string station, string? dir = null)
    {
        var safe = new string((station is { Length: > 0 } ? station : "station").Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return Path.Combine(dir ?? RetentiveHmiTagStore.DefaultDir(), $"clock-{safe}.json");
    }

    public TimeSpan Offset { get { lock (_gate) return _offset; } }
    public DateTime UtcNow => SystemUtc() + Offset;
    /// <summary>HMI time in the PC's time zone (DateTimeKind.Local).</summary>
    public DateTime Now => UtcNow.ToLocalTime();
    public DateTime PcNow => SystemUtc().ToLocalTime();
    /// <summary>Where Now comes from: plc (a good PLC read), hmi-set (an HMI offset), else pc.</summary>
    public string Source
    {
        get
        {
            lock (_gate)
            {
                if (PlcSource) return _plcGood ? SourcePlc : SourcePc;
                return _offset == TimeSpan.Zero ? SourcePc : SourceHmi;
            }
        }
    }

    /// <summary>Why a set by this role is refused, or null. Checked by every path (keypad, DateConfig, TimeConfig).</summary>
    public string? SetRefusal(int role)
    {
        if (PlcSource) return "time comes from the PLC (station clock source: PLC)";
        if (role < SetRole) return $"setting the HMI date and time needs role {SetRole}";
        return null;
    }

    /// <summary>True when the new time is more than a year from the PC clock (the keypad asks twice).</summary>
    public bool IsFar(DateTime newLocal) => (DateTime.SpecifyKind(newLocal, DateTimeKind.Local).ToUniversalTime() - SystemUtc()).Duration() > FarAway;

    /// <summary>Set the HMI time (option A). The Linux clock is not changed: only the offset. More than a year from the PC
    /// clock needs farConfirmed (the keypad's second ask); a tag write cannot give it and is refused.</summary>
    public string? Set(DateTime newLocal, int role, string? user, bool farConfirmed = false)
    {
        if (SetRefusal(role) is string why) return why;
        if (newLocal.Year < 2000 || newLocal.Year > 2099) return "year must be 2000 to 2099";
        if (IsFar(newLocal) && !farConfirmed) return "more than 1 year from the PC clock: confirm it a second time on the Set date and time keypad";
        var old = Now;
        lock (_gate) _offset = DateTime.SpecifyKind(newLocal, DateTimeKind.Local).ToUniversalTime() - SystemUtc();
        Add($"set by {user ?? "-"}: {old:yyyy-MM-dd HH:mm:ss} -> {Now:yyyy-MM-dd HH:mm:ss} (offset {Fmt(Offset)})");
        Save();
        return null;
    }

    /// <summary>Back to the PC time (offset 0).</summary>
    public string? Clear(int role, string? user)
    {
        if (SetRefusal(role) is string why) return why;
        var old = Now;
        lock (_gate) _offset = TimeSpan.Zero;
        Add($"cleared by {user ?? "-"}: {old:yyyy-MM-dd HH:mm:ss} -> {Now:yyyy-MM-dd HH:mm:ss} (PC time)");
        Save();
        return null;
    }

    /// <summary>DateTime.DateConfig write: yyyy-MM-dd, keeps the HMI time of day.</summary>
    public string? SetDate(string text, int role, string? user)
    {
        if (!DateTime.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return $"date {text} must be yyyy-MM-dd";
        return Set(d.Date + Now.TimeOfDay, role, user);
    }

    /// <summary>DateTime.TimeConfig write: HH:mm:ss (or HH:mm), keeps the HMI date.</summary>
    public string? SetTime(string text, int role, string? user)
    {
        if (!TimeSpan.TryParseExact(text?.Trim(), [@"hh\:mm\:ss", @"hh\:mm", @"h\:mm\:ss", @"h\:mm"], CultureInfo.InvariantCulture, out var t) || t >= TimeSpan.FromDays(1))
            return $"time {text} must be HH:mm:ss";
        return Set(Now.Date + t, role, user);
    }

    /// <summary>Option B: S:37 year, S:38 month, S:39 day, S:40 hours, S:41 minutes, S:42 seconds, read only, as station
    /// local time. Out of range is ignored (the last offset is kept) and shown on DIAGNOSTICS. A 2-digit year (1 to 99) is 20xx;
    /// year 0 is out of range, and all six words 0 is "PLC clock not set" (TF-1, 0.3.11.1).</summary>
    public string? ApplyPlc(IReadOnlyList<short> s37to42)
    {
        if (!PlcSource) return "station clock source is not the PLC";
        var why = PlcTime(s37to42, out var plc);
        if (why is not null)
        {
            if (PlcError != why) Add("PLC clock ignored: " + why);
            PlcError = why;
            return why;
        }
        lock (_gate) { _offset = DateTime.SpecifyKind(plc, DateTimeKind.Local).ToUniversalTime() - SystemUtc(); _plcGood = true; }
        if (PlcError is not null) Add("PLC clock good again");
        PlcError = null;
        PlcLastGoodUtc = SystemUtc();
        return null;
    }

    /// <summary>No comms: the last offset is kept.</summary>
    public void PlcLost(string reason)
    {
        if (!PlcSource) return;
        var why = "no PLC clock read (" + reason + "); last offset kept";
        if (PlcError != why) PlcError = why;
    }

    /// <summary>TF-1: the reason shown when every PLC clock word reads 0.</summary>
    public const string PlcClockNotSet = "PLC clock not set (all six clock words are 0)";

    public static string? PlcTime(IReadOnlyList<short> w, out DateTime t)
    {
        t = default;
        if (w.Count < 6) return "S:37-S:42 not read";
        // TF-1 (0.3.11.1): all six words zero is an unset (or disabled) clock, not a bad month. Emulator 1.1.1 answers this way.
        if (w.Take(6).All(x => x == 0)) return PlcClockNotSet;
        int y = w[0], mo = w[1], d = w[2], h = w[3], mi = w[4], s = w[5];
        // A 2-digit year is 1 to 99 only (20xx); year 0 is invalid, not 2000 (TF-1).
        if (y >= 1 && y < 100) y += 2000;
        if (y < 1998 || y > 2097) return $"year {w[0]} out of range (1998-2097)";
        if (mo < 1 || mo > 12) return $"month {mo} out of range";
        if (d < 1 || d > DateTime.DaysInMonth(y, mo)) return $"day {d} out of range for {y}-{mo:00}";
        if (h < 0 || h > 23) return $"hour {h} out of range";
        if (mi < 0 || mi > 59) return $"minute {mi} out of range";
        if (s < 0 || s > 59) return $"second {s} out of range";
        t = new DateTime(y, mo, d, h, mi, s, DateTimeKind.Unspecified);
        return null;
    }

    static string Fmt(TimeSpan o) => (o < TimeSpan.Zero ? "-" : "+") + o.Duration().ToString(@"d\.hh\:mm\:ss", CultureInfo.InvariantCulture);

    void Add(string s)
    {
        lock (Log) { Log.Add($"{PcNow:yyyy-MM-dd HH:mm:ss} (PC) {s}"); if (Log.Count > 50) Log.RemoveAt(0); }
    }

    void Load()
    {
        if (FilePath is null || !File.Exists(FilePath)) return;
        try
        {
            var o = JsonNode.Parse(File.ReadAllText(FilePath))!.AsObject();
            // The PLC source ignores a saved HMI offset (the PLC time wins); it is kept in the file for a switch back.
            if (!PlcSource && o["offsetSeconds"] is JsonValue v && v.TryGetValue<double>(out var sec) && Math.Abs(sec) < 100 * 365.25 * 86400)
                _offset = TimeSpan.FromSeconds(sec);
            if (o["log"] is JsonArray a) foreach (var x in a) if (x?.GetValue<string>() is string s) Log.Add(s);
        }
        catch (Exception e) { LoadNotes.Add($"{FilePath}: not read ({e.Message}); using the PC time"); }
    }

    void Save()
    {
        if (FilePath is null) return;
        var log = new JsonArray();
        lock (Log) foreach (var s in Log) log.Add(s);
        var root = new JsonObject
        {
            ["offsetSeconds"] = Math.Round(Offset.TotalSeconds, 3),
            ["source"] = Source,
            ["saved"] = PcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " (PC clock)",
            ["note"] = "Studio 500 View HMI clock offset (0.3.11). The Linux clock is not changed. Delete this file or use Clear offset to go back to the PC time.",
            ["log"] = log,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        File.Move(tmp, FilePath, overwrite: true);
    }
}
