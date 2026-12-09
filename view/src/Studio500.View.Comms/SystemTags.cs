using System.Globalization;
using System.Runtime.CompilerServices;

namespace Studio500.View.Comms;

/// <summary>One View Designer system tag (::Local:HMIDevice.NAME), parity doc section 5.</summary>
/// <param name="VdAccess">"R" or "R/W" in View Designer.</param>
/// <param name="Provided">False: the name is listed (greyed) so the set matches VD, but it cannot be bound on this HMI.</param>
/// <param name="Writable">R/W on this HMI (before station settings; see SystemTagCatalog.IsWritable).</param>
public sealed record SystemTagDef(string Name, string Type, string VdAccess, bool Provided, bool Writable, string Description, bool Extension = false);

/// <summary>The system tag names (VD 9324-UM002A / VDH System tags), what Studio 500 View provides, and screen numbers.</summary>
public static class SystemTagCatalog
{
    public const string ScreenId = "Display.CurrentScreenId", ScreenNumber = "Display.CurrentScreenNumber", ScreenName = "Display.CurrentScreenName";
    public const string CurrentValue = "DateTime.CurrentValue";

    static SystemTagDef P(string n, string t, string vd, string d, bool w = false, bool ext = false) => new(n, t, vd, true, w, d, ext);
    static SystemTagDef No(string n, string t, string vd, string why) => new(n, t, vd, false, false, "Not on this HMI: " + why);

    public static readonly IReadOnlyList<SystemTagDef> All =
    [
        P(CurrentValue, "LINT", "R", "Date and time now, microseconds since 1970-01-01 UTC (the HMI clock: the PC clock plus the HMI offset, or the PLC clock)"),
        P("DateTime.DateConfig", "STRING", "R/W", "Today's date, yyyy-MM-dd (HMI clock). Writing sets the HMI date (Engineer; the Linux clock is not changed; refused while the time comes from the PLC)", w: true),
        P("DateTime.TimeConfig", "STRING", "R/W", "Time now, HH:mm:ss (HMI clock). Writing sets the HMI time (Engineer; the Linux clock is not changed; refused while the time comes from the PLC)", w: true),
        P("DateTime.TimeZoneConfig", "STRING", "R/W", "The PC's time zone. Read-only on this HMI: set it on the PC"),
        P(ScreenName, "STRING", "R", "Title of the screen shown (as in the banner)"),
        P(ScreenId, "STRING", "-", "Studio 500 View extension: id of the screen shown. Writing a screen id navigates", w: true, ext: true),
        P(ScreenNumber, "DINT", "-", "Studio 500 View extension: number of the screen shown (0 if none). Writing a number navigates", w: true, ext: true),
        P("Display.BlinkFast", "BOOL", "R", "Blinks: 1 s set, 0.5 s clear (View Designer)"),
        P("Display.BlinkMedium", "BOOL", "R", "Blinks: 2 s set, 1 s clear (View Designer)"),
        P("Display.BlinkSlow", "BOOL", "R", "Blinks: 3 s set, 1.5 s clear (View Designer)"),
        P("Display.ResolutionHorizontal", "DINT", "R", "Screen width in pixels (1280)"),
        P("Display.ResolutionVertical", "DINT", "R", "Screen height in pixels (800)"),
        No("Display.BacklightIntensity", "DINT", "R/W", "panel hardware not chosen yet"),
        No("Display.RedAdjustment", "DINT", "R/W", "panel hardware not chosen yet"),
        No("Display.GreenAdjustment", "DINT", "R/W", "panel hardware not chosen yet"),
        No("Display.BlueAdjustment", "DINT", "R/W", "panel hardware not chosen yet"),
        No("Display.ScreenSaverEnable", "BOOL", "R/W", "panel hardware not chosen yet"),
        No("Display.ScreenSaverDelay", "DINT", "R/W", "panel hardware not chosen yet"),
        P("Security.CurrentUserName", "STRING", "R", "Name of the user logged on, empty when nobody is"),
        P("Security.CurrentUserRole", "STRING", "R", "Role of the user logged on (View when nobody is)"),
        P("Device.AutoLogoffEnable", "BOOL", "R/W", "Auto log off on. Writable by an Engineer; this run only, not saved", w: true),
        P("Device.AutoLogoffDelay", "DINT", "R/W", "Auto log off delay in minutes (station autoLogoutMinutes). Writable by an Engineer, 1-240; this run only", w: true),
        P("Device.AutoLogoffRemainingTime", "DINT", "R", "Seconds until auto log off (0 when nobody is logged on or it is off)"),
        P("Alarms.InAlarmUnackCount", "DINT", "R", "Active alarms not acknowledged"),
        P("Alarms.InAlarmAckCount", "DINT", "R", "Active alarms acknowledged"),
        P("Alarms.NormalUnackCount", "DINT", "R", "Cleared alarms not acknowledged (always 0: a cleared alarm leaves the list)"),
        P("Alarms.FaultedCount", "DINT", "R", "Always 0 (no faulted state)"),
        P("Alarms.UnknownCount", "DINT", "R", "Always 0 (no unknown state)"),
        No("Alarms.ExportAlarmHistory", "BOOL", "R/W", "no alarm export yet"),
        P("Controller[0].Present", "BOOL", "R", "Communication with the PLC is good"),
        P("Controller[0].Synchronized", "BOOL", "R", "The last poll succeeded (same as Present on this HMI)"),
        P("Controller[0].ReferenceName", "STRING", "R", "Controller reference name used in bindings (PLC)"),
        P("Controller[0].Path", "STRING", "R", "PLC endpoint host:port"),
        P("Controller[0].ActivityCounter", "DINT", "R", "Good poll cycles since start"),
        P("Controller[0].ActiveDataItems", "DINT", "R", "PLC addresses polled for the screen shown"),
        P("Controller[0].FailedDataItems", "DINT", "R", "PLC addresses not read: those not in the PLC program, or all of them while comms are down"),
        P("Controller[0].ControllerName", "STRING", "R", "The PLC project name (.s5l), else the processor type"),
        No("Controller[0].Mode", "DINT", "R", "needs an emulator check of the S:1 mode bits (Phase 3b)"),
        No("Controller[0].RunMode", "BOOL", "R", "needs an emulator check of the S:1 mode bits (Phase 3b)"),
        No("Controller[0].MajorRev", "DINT", "R", "firmware revision is not read"),
        No("Controller[0].MinorRev", "DINT", "R", "firmware revision is not read"),
    ];

    static readonly Dictionary<string, SystemTagDef> ByName = All.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);
    public static SystemTagDef? Find(string? name) => name is not null && ByName.TryGetValue(name, out var d) ? d : null;

    [ModuleInitializer]
    internal static void Register()
    {
        foreach (var d in All.Where(d => d.Provided)) StationProject.SystemTagNames.Add(d.Name);
    }

    /// <summary>Section 7 default 2: CurrentScreenId and CurrentScreenNumber are R/W unless the station turns it off.</summary>
    public static bool ScreenTagsWritable(StationFile st) => st.ScreenTagsWritable ?? true;

    public static bool IsWritable(string name, StationFile st)
    {
        var d = Find(name);
        if (d is null || !d.Provided || !d.Writable) return false;
        if (d.Name is ScreenId or ScreenNumber) return ScreenTagsWritable(st);
        if (d.Name is "DateTime.DateConfig" or "DateTime.TimeConfig") return !string.Equals(st.ClockSource, HmiClock.SourcePlc, StringComparison.OrdinalIgnoreCase);
        return true;
    }

    /// <summary>Why a system tag write is refused before it reaches the runtime, or null.</summary>
    public static string? WriteRefusal(string name, StationFile st)
    {
        var d = Find(name);
        if (d is null) return $"{name} is not a system tag";
        if (!d.Provided) return $"{d.Name}: {d.Description}";
        if (d.Name == "DateTime.TimeZoneConfig") return $"{d.Name} is read-only on this HMI: set the time zone on the PC";
        if (d.Name is "DateTime.DateConfig" or "DateTime.TimeConfig" && string.Equals(st.ClockSource, HmiClock.SourcePlc, StringComparison.OrdinalIgnoreCase))
            return $"{d.Name} is read-only: time comes from the PLC (station clock source: PLC)";
        if (d.Name is ScreenId or ScreenNumber && !ScreenTagsWritable(st)) return $"{d.Name} is read-only (station setting: screen tags not writable)";
        return d.Writable ? null : $"{d.Name} is read-only";
    }

    // ---------------------------------------------------------------- screen numbers

    /// <summary>Screen numbers: a screen's own Number, else its value in the PLC screen select table (lowest), else none.</summary>
    public static Dictionary<string, int> ScreenNumbers(IEnumerable<ScreenDef> screens, PlcScreenSelectDef? sel)
    {
        var res = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var list = screens.Where(s => s.Kind == "screen").ToList();
        foreach (var s in list) if (s.Number is int n && n > 0) res[s.Id] = n;
        var taken = res.Values.ToHashSet();
        if (sel is not null)
            foreach (var (k, id) in sel.Map.Select(kv => (int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0, kv.Value)).Where(x => x.Item1 > 0).OrderBy(x => x.Item1))
                if (list.Any(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) && !res.ContainsKey(id) && !taken.Contains(k)) { res[id] = k; taken.Add(k); }
        return res;
    }

    /// <summary>The screen a number selects: a screen whose own Number it is, else the PLC screen select table.</summary>
    public static string? ScreenForNumber(IEnumerable<ScreenDef> screens, PlcScreenSelectDef? sel, int number)
    {
        var list = screens.Where(s => s.Kind == "screen").ToList();
        if (list.FirstOrDefault(s => s.Number == number) is { } own) return own.Id;
        if (sel is not null && sel.Map.TryGetValue(number.ToString(CultureInfo.InvariantCulture), out var id) && list.Any(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) return id;
        return null;
    }

    /// <summary>Validate the Phase 3 station settings and screen numbers (errors and warnings).</summary>
    /// <summary>Check a screen-number report target (#14): a bare N word, ::PLC.N7:x, or a ::Tags.NAME PLC tag on an N word,
    /// writable through the normal write check. Returns the error or null; plcAddress is the canonical word.</summary>
    public static string? CheckReportTarget(StationProject p, WritePolicy policy, string target, out string? plcAddress, out string? warning)
    {
        plcAddress = null; warning = null;
        var a = (target ?? "").Trim();
        try
        {
            string addr = a;
            if (!Binding.LooksLikeAddress(a))
            {
                var ctx = new BindingContext(p);
                var b = ctx.Analyze(a);
                if (b.Kind == BindingKind.Invalid) return $"report screen number to {a}: {b.Error}";
                var t = ctx.ResolveWrite(a);
                if (t.PlcAddress is null) return $"report screen number to {a}: the target must be a PLC N word (a ::PLC address or a ::Tags PLC tag)";
                if (ctx.CheckWrite(t, int.MaxValue, policy) is string tw) return $"report screen number to {a} refused: {tw}";
                addr = t.PlcAddress;
            }
            var sa = SlcAddress.Parse(addr, p.Io);
            if (sa.IsBit || sa.IsFloat || sa.IsIo) return $"report screen number to {a}: must be an N word";
            if (sa.Letter != 'N') return $"report screen number to {a}: must be an N word (a screen number is not a preset or a {sa.Letter} word)";
            if (policy.Check(sa.Canonical, int.MaxValue) is string why) return $"report screen number to {a} refused: {why}";
            plcAddress = sa.Canonical;
            if (p.Tags.TryGetValue(sa.Canonical, out var row) && row.MinRole > 0)
                warning = $"report screen number to {a}: tags.json Min role is {row.MinRole}, so the report is refused while the user's role is lower (nobody logged on is View, 0)";
            return null;
        }
        catch (Exception e) { return $"report screen number to {a}: {e.Message}"; }
    }

    public static void Validate(StationProject p, WritePolicy policy, List<string> errs, List<string> warns)
    {
        var screens = p.Screens.Values.Where(s => s.Kind == "screen").ToList();
        foreach (var s in p.Screens.Values.Where(s => s.Number is not null))
        {
            if (s.Kind != "screen") errs.Add($"popup {s.Id}: a popup has no screen number");
            else if (s.Number is < 1 or > 32767) errs.Add($"screen {s.Id}: screen number {s.Number} must be 1 to 32767");
        }
        foreach (var g in screens.Where(s => s.Number is > 0).GroupBy(s => s.Number!.Value).Where(g => g.Count() > 1))
            errs.Add($"screen number {g.Key} is used by {string.Join(" and ", g.Select(s => s.Id))}");
        var sel = p.Station.PlcScreenSelect;
        if (sel is not null)
            foreach (var s in screens.Where(s => s.Number is > 0))
                if (sel.Map.TryGetValue(s.Number!.Value.ToString(CultureInfo.InvariantCulture), out var other) && !other.Equals(s.Id, StringComparison.OrdinalIgnoreCase))
                    warns.Add($"screen {s.Id}: number {s.Number} is {other} in the PLC screen select table ({sel.Word}); writing CurrentScreenNumber {s.Number} opens {s.Id}");
        var (repOn, repTarget) = p.Station.ReportScreen();
        if (repOn && repTarget.Length == 0) errs.Add("report screen number: Enable is on but there is no target address");
        if (repTarget.Length > 0)
        {
            if (CheckReportTarget(p, policy, repTarget, out _, out var warn) is string bad) errs.Add(bad + (repOn ? "" : " (Enable is off)"));
            else if (warn is not null && repOn) warns.Add(warn);
        }
    }
}

/// <summary>Design-time system tags: the catalog names, no values. Used by Validate and the Designer so a binding to a
/// provided name is not flagged, and a write to a read-only one is.</summary>
public sealed class CatalogSystemTags(StationFile station) : ISystemTagSource
{
    public bool Has(string path) => SystemTagCatalog.Find(path) is { Provided: true };
    public bool TryGet(string path, out object? value) { value = null; return false; }
    public bool IsWritable(string path) => SystemTagCatalog.IsWritable(path, station);
    public string? Write(string path, object? value, int role) => "not running";
}

/// <summary>Run-time system tags. The window plugs in the screen, navigation, user, alarm and comms readers; tests plug in
/// fixed ones. Writes never reach the PLC: navigation goes through the window's own rules, the auto log off settings are
/// for this run only; DateConfig and TimeConfig set the HMI clock offset (0.3.11), never the Linux clock.</summary>
public sealed class SystemTagValues : ISystemTagSource
{
    readonly StationProject _p;
    public SystemTagValues(StationProject p) { _p = p; }

    public Func<DateTime> Now { get; set; } = () => DateTime.Now;
    /// <summary>0.3.11 (#15): the HMI clock behind DateConfig / TimeConfig writes (null: they are refused).</summary>
    public HmiClock? Clock { get; set; }
    public Func<long> Ms { get; set; } = () => Environment.TickCount64;
    public Func<string> ScreenIdNow { get; set; } = () => "";
    /// <summary>Navigate to a screen id for a system tag write or a project event; returns null or the refusal.</summary>
    public Func<string, string?> Navigate { get; set; } = _ => "not running";
    public Func<(int W, int H)> Resolution { get; set; } = () => (1280, 800);
    public Func<string?> UserName { get; set; } = () => null;
    public Func<string> RoleName { get; set; } = () => "View";
    public Func<(int Unack, int Ack)> AlarmCounts { get; set; } = () => (0, 0);
    public Func<bool> CommsGood { get; set; } = () => false;
    public Func<string> Path { get; set; } = () => "";
    public Func<long> ActivityCounter { get; set; } = () => 0;
    public Func<int> ActiveItems { get; set; } = () => 0;
    /// <summary>Addresses not in the PLC program while comms are good (0.3.10, #19).</summary>
    public Func<int> FailedItems { get; set; } = () => 0;
    public Func<DateTime> LastActivityUtc { get; set; } = () => DateTime.UtcNow;
    public Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;
    public string ControllerName { get; set; } = "";

    /// <summary>This run's auto log off (Device.AutoLogoffEnable / Delay). Starts from station autoLogoutMinutes.</summary>
    public bool AutoLogoffEnable { get; private set; } = true;
    public int AutoLogoffMinutes { get; private set; } = 10;
    public void InitAutoLogoff() { AutoLogoffMinutes = Math.Clamp(_p.Station.AutoLogoutMinutes, 1, 240); AutoLogoffEnable = _p.Station.AutoLogoutMinutes > 0; }

    public Dictionary<string, int> Numbers => _numbers ??= SystemTagCatalog.ScreenNumbers(_p.Screens.Values, _p.Station.PlcScreenSelect);
    Dictionary<string, int>? _numbers;
    public int NumberOf(string id) => Numbers.TryGetValue(id, out var n) ? n : 0;

    public bool Has(string path) => SystemTagCatalog.Find(path) is { Provided: true };
    public bool IsWritable(string path) => SystemTagCatalog.IsWritable(path, _p.Station);

    public static long ToMicros(DateTime local) => (local.ToUniversalTime() - DateTime.UnixEpoch).Ticks / 10;
    public static DateTime FromMicros(long us) => DateTime.UnixEpoch.AddTicks(us * 10).ToLocalTime();

    public bool TryGet(string path, out object? value)
    {
        value = null;
        var d = SystemTagCatalog.Find(path);
        if (d is null || !d.Provided) return false;
        var now = Now();
        long ms = Ms();
        // 0.4.13: View Designer Help 11.01 "System tags: Display" (topics.md): BlinkFast 1 s set and 0.5 s clear, BlinkMedium
        // 2 s / 1 s, BlinkSlow 3 s / 1.5 s. 0.3.7 to 0.4.12 used 1, 2 and 3 s periods on for half (plan section 11 asked to match).
        static bool Blink(long ms, int set, int clear) => ms % (set + clear) < set;
        (int unack, int ack) Al() => AlarmCounts();
        value = d.Name switch
        {
            SystemTagCatalog.CurrentValue => (object)ToMicros(now),
            "DateTime.DateConfig" => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "DateTime.TimeConfig" => now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            "DateTime.TimeZoneConfig" => TimeZoneInfo.Local.Id,
            SystemTagCatalog.ScreenName => _p.Screens.TryGetValue(ScreenIdNow(), out var s) ? s.Title : "",
            SystemTagCatalog.ScreenId => ScreenIdNow(),
            SystemTagCatalog.ScreenNumber => NumberOf(ScreenIdNow()),
            "Display.BlinkFast" => Blink(ms, 1000, 500),
            "Display.BlinkMedium" => Blink(ms, 2000, 1000),
            "Display.BlinkSlow" => Blink(ms, 3000, 1500),
            "Display.ResolutionHorizontal" => Resolution().W,
            "Display.ResolutionVertical" => Resolution().H,
            "Security.CurrentUserName" => UserName() ?? "",
            "Security.CurrentUserRole" => RoleName(),
            "Device.AutoLogoffEnable" => AutoLogoffEnable,
            "Device.AutoLogoffDelay" => AutoLogoffMinutes,
            "Device.AutoLogoffRemainingTime" => UserName() is null || !AutoLogoffEnable ? 0
                : (int)Math.Max(0, Math.Ceiling(AutoLogoffMinutes * 60 - (UtcNow() - LastActivityUtc()).TotalSeconds)),
            "Alarms.InAlarmUnackCount" => Al().unack,
            "Alarms.InAlarmAckCount" => Al().ack,
            "Alarms.NormalUnackCount" or "Alarms.FaultedCount" or "Alarms.UnknownCount" => 0,
            "Controller[0].Present" or "Controller[0].Synchronized" => CommsGood(),
            "Controller[0].ReferenceName" => string.IsNullOrWhiteSpace(_p.Station.PlcReferenceName) ? Binding.DefaultPlcRef : _p.Station.PlcReferenceName!,
            "Controller[0].Path" => Path(),
            "Controller[0].ActivityCounter" => (int)Math.Min(int.MaxValue, ActivityCounter()),
            "Controller[0].ActiveDataItems" => ActiveItems(),
            "Controller[0].FailedDataItems" => CommsGood() ? FailedItems() : ActiveItems(),
            "Controller[0].ControllerName" => ControllerName,
            _ => null,
        };
        return value is not null;
    }

    public string? Write(string path, object? value, int role)
    {
        if (SystemTagCatalog.WriteRefusal(path, _p.Station) is string why) return why;
        var d = SystemTagCatalog.Find(path)!;
        switch (d.Name)
        {
            case SystemTagCatalog.ScreenId:
            {
                var id = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                if (!_p.Screens.TryGetValue(id.Trim(), out var s) || s.Kind != "screen") return $"no screen {id}";
                return Navigate(s.Id);
            }
            case SystemTagCatalog.ScreenNumber:
            {
                double n;
                try { n = Expr.Num(value!); } catch { return $"screen number {value} is not a number"; }
                if (n != Math.Floor(n) || n < 1 || n > 32767) return $"screen number {value} must be 1 to 32767";
                var id = SystemTagCatalog.ScreenForNumber(_p.Screens.Values, _p.Station.PlcScreenSelect, (int)n);
                return id is null ? $"no screen has number {(int)n}" : Navigate(id);
            }
            case "DateTime.DateConfig":
            case "DateTime.TimeConfig":
            {
                if (Clock is null) return $"{d.Name}: no HMI clock in this run";
                var text = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                return d.Name == "DateTime.DateConfig" ? Clock.SetDate(text, role, UserName()) : Clock.SetTime(text, role, UserName());
            }
            case "Device.AutoLogoffEnable":
                if (role < 3) return "Device.AutoLogoffEnable needs Engineer";
                AutoLogoffEnable = value is bool b ? b : Expr.Truth(value!);
                return null;
            case "Device.AutoLogoffDelay":
            {
                if (role < 3) return "Device.AutoLogoffDelay needs Engineer";
                double n;
                try { n = Expr.Num(value!); } catch { return $"{value} is not a number"; }
                if (n < 1 || n > 240 || n != Math.Floor(n)) return "auto log off delay must be 1 to 240 minutes";
                AutoLogoffMinutes = (int)n;
                return null;
            }
        }
        return $"{d.Name} is read-only";
    }
}
