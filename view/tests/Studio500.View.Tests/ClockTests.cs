using System.Text.Json.Nodes;
using Studio500.View.Comms;

/// <summary>clock: 0.3.11 (#15 options A and B). The HMI clock with a fake PC clock and a temp offset file: set from the
/// HMI (role, ask twice past a year, log, atomic file, Clear offset), DateConfig / TimeConfig writes, the PLC source
/// (S:37-S:42 range checks, 2-digit year, keep the last offset), and that S stays never-write. No socket, no system
/// clock change. Usage: Studio500.View.Tests clock [projectFolder]</summary>
static class ClockTests
{
    public static void Run(Action<bool, string> Check, string projectFolder)
    {
        var dir = Path.Combine(Path.GetTempPath(), "studio500-view-clock-test-" + Guid.NewGuid().ToString("N")[..8]);
        try { Body(Check, projectFolder, dir); }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static void Body(Action<bool, string> Check, string projectFolder, string dir)
    {
        var p = StationProject.Open(projectFolder);
        var st = p.Station;
        Check(st.ClockSource is null && st.ClockPlcSeconds is null && st.ClockSetMinRole is null, "Sample-Station station.json has no clock keys (defaults: HMI offset, Engineer, 10 s)");
        var file = HmiClock.PathFor(st.Station, dir);
        Check(Path.GetFileName(file) == $"clock-{st.Station}.json" && file.StartsWith(dir), "offset file clock-STATION.json in the View data folder: " + Path.GetFileName(file));
        Check(HmiClock.PathFor(st.Station).Contains(Path.Combine(".local", "share", "studio500", "view")) || HmiClock.PathFor(st.Station).Contains(Path.Combine(".local", "share", ViewLegacyNames.DataFolder)) || ViewEnv.Get("RETENTIVE_DIR") is not null, "default folder ~/.local/share/studio500/view (the older folder when only that exists)");

        var pc = new DateTime(2026, 11, 25, 23, 0, 0, DateTimeKind.Utc);
        HmiClock New(bool plc = false) => new(file, plc) { SystemUtc = () => pc };
        var c = New();
        Check(c.Source == "pc" && c.Offset == TimeSpan.Zero && c.Now == pc.ToLocalTime() && !c.PlcSource && c.SetRole == 3, "default: PC clock, no offset, set role 3");
        Check(!File.Exists(file), "no file until the first set");
        var target = pc.ToLocalTime().AddHours(2).AddMinutes(3);
        Check(c.Set(target, 2, "op") is string r2 && r2.Contains("role 3") && c.Offset == TimeSpan.Zero, "Maintenance (2) is refused: needs role 3");
        Check(c.Set(target, 3, "eng") is null && c.Now == target && c.Source == "hmi-set" && c.Offset == TimeSpan.FromMinutes(123), "Engineer sets +2:03: HMI time follows, source hmi-set");
        Check(File.Exists(file) && !File.Exists(file + ".tmp"), "offset file written (atomic, no .tmp left)");
        var j = JsonNode.Parse(File.ReadAllText(file))!;
        Check((double?)j["offsetSeconds"] == 7380 && (string?)j["source"] == "hmi-set", "file: offsetSeconds 7380, source hmi-set");
        Check(c.Log.Count == 1 && c.Log[0].Contains("set by eng") && c.Log[0].Contains("->"), "the set is logged with user, old and new time: " + c.Log[0]);
        pc = pc.AddSeconds(10);
        Check(c.Now == target.AddSeconds(10), "the PC clock moves 10 s (NTP or time passing): the HMI time moves with it (offset, not a fixed time)");
        var c2 = New();
        Check(c2.Offset == TimeSpan.FromMinutes(123) && c2.Source == "hmi-set" && c2.Log.Count == 1, "restart: the offset and log load from the file");

        var far = pc.ToLocalTime().AddYears(2);
        Check(c.IsFar(far) && c.Set(far, 3, "eng") is string rf && rf.Contains("more than 1 year") && c.Offset == TimeSpan.FromMinutes(123), "more than 1 year from the PC clock is refused without the second ask");
        Check(c.Set(far, 3, "eng", farConfirmed: true) is null && c.Now == far, "with the second ask it is set");
        Check(c.Set(new DateTime(1999, 1, 1), 3, "eng", true) is string ry && ry.Contains("2000 to 2099"), "year 1999 refused");

        Check(c.Clear(2, "op") is not null && c.Clear(3, "eng") is null && c.Offset == TimeSpan.Zero && c.Source == "pc" && c.Now == pc.ToLocalTime(), "Clear offset (Engineer): back to the PC time");
        Check((double?)JsonNode.Parse(File.ReadAllText(file))!["offsetSeconds"] == 0 && c.Log.Last().Contains("cleared by eng"), "file offset 0, clear logged");

        var nowL = c.Now;
        Check(c.SetDate("2026-12-01", 3, "eng") is null && c.Now.Date == new DateTime(2026, 12, 1) && Math.Abs((c.Now.TimeOfDay - nowL.TimeOfDay).TotalSeconds) < 1, "DateConfig 2026-12-01 keeps the time of day");
        Check(c.SetTime("07:15:00", 3, "eng") is null && c.Now.ToString("yyyy-MM-dd HH:mm:ss") == "2026-12-01 07:15:00", "TimeConfig 07:15:00 keeps the date");
        Check(c.SetDate("12/01/2026", 3, "eng") is string bd && bd.Contains("yyyy-MM-dd") && c.SetTime("25:00", 3, "eng") is string bt && bt.Contains("HH:mm:ss"), "bad formats refused");
        c.Clear(3, "eng");

        // System tags through the clock
        var sys = new SystemTagValues(p) { Now = () => c.Now, Clock = c, UserName = () => "eng" };
        Check(sys.Write("DateTime.TimeConfig", "06:00:00", 2) is string sr && sr.Contains("role 3"), "TimeConfig write by Maintenance refused");
        Check(sys.Write("DateTime.TimeConfig", "06:00:00", 3) is null && sys.TryGet("DateTime.TimeConfig", out var tv) && (string?)tv == "06:00:00", "TimeConfig write by Engineer sets the HMI time; TimeConfig reads 06:00:00");
        Check(sys.Write("DateTime.DateConfig", "2029-01-01", 3) is string sf && sf.Contains("more than 1 year"), "a tag write past a year is refused (only the keypad asks twice)");
        Check(sys.TryGet("DateTime.CurrentValue", out var cv) && cv is long us && Math.Abs((SystemTagValues.FromMicros(us) - c.Now).TotalSeconds) < 1, "CurrentValue follows the HMI clock");
        c.Clear(3, "eng");

        // Option B: the PLC clock
        var cp = New(plc: true);
        Check(cp.PlcSource && cp.Offset == TimeSpan.Zero && cp.Source == "pc", "PLC source ignores the saved HMI offset; source pc until a good PLC read");
        Check(cp.Set(pc.ToLocalTime().AddHours(1), 3, "eng") is string rp && rp.Contains("time comes from the PLC") && cp.Clear(3, "eng") is string rc && rc.Contains("PLC"), "PLC source: the HMI set and Clear are refused (time comes from the PLC)");
        var local = pc.ToLocalTime();
        short[] W(int y, int mo, int d, int h, int mi, int s) => [(short)y, (short)mo, (short)d, (short)h, (short)mi, (short)s];
        var plcT = local.AddMinutes(-7);
        Check(cp.ApplyPlc(W(plcT.Year, plcT.Month, plcT.Day, plcT.Hour, plcT.Minute, plcT.Second)) is null && cp.Source == "plc" && cp.Now == new DateTime(plcT.Year, plcT.Month, plcT.Day, plcT.Hour, plcT.Minute, plcT.Second) && cp.PlcError is null,
            "a good S:37-S:42 read sets the HMI time to the PLC time (station local), source plc");
        var off = cp.Offset;
        Check(cp.ApplyPlc(W(26, plcT.Month, plcT.Day, plcT.Hour, plcT.Minute, plcT.Second)) is null && cp.Now.Year == 2026, "a 2-digit year (26) is read as 2026");
        foreach (var (w, what) in new[] { (W(2026, 0, 1, 0, 0, 0), "month 0"), (W(2026, 1, 1, 0, 0, 60), "second 60"), (W(2098, 1, 1, 0, 0, 0), "year 2098"), (W(1997, 1, 1, 0, 0, 0), "year 1997"), (W(2026, 2, 30, 0, 0, 0), "day 30 in February"), (W(2026, 1, 1, 24, 0, 0), "hour 24") })
        {
            var e = cp.ApplyPlc(w);
            Check(e is not null && cp.PlcError == e && cp.Offset == off, $"{what} is ignored and shown ({e}); the last offset is kept");
        }
        // TF-1 (0.3.11.1): all six words 0 = "PLC clock not set"; year 0 is invalid (not 2000); 2-digit years are 1 to 99.
        var z = cp.ApplyPlc(W(0, 0, 0, 0, 0, 0));
        Check(z == HmiClock.PlcClockNotSet && cp.PlcError == z && cp.Offset == off && !z.Contains("month"), $"all six words 0 is ignored as \"{z}\" (not month 0); the last offset is kept");
        Check(cp.Log.Any(l => l.Contains("PLC clock ignored: " + HmiClock.PlcClockNotSet)), "the clock log says PLC clock not set");
        var y0 = cp.ApplyPlc(W(0, plcT.Month, plcT.Day, plcT.Hour, plcT.Minute, plcT.Second));
        Check(y0 is string y0s && y0s.StartsWith("year 0 out of range") && cp.Offset == off, $"year 0 with a valid date is refused ({y0}), not read as 2000");
        Check(HmiClock.PlcTime(W(0, 1, 1, 0, 0, 0), out _) is string y0b && y0b.StartsWith("year 0"), "PlcTime: 0000-01-01 is year 0 out of range");
        Check(HmiClock.PlcTime(W(1, 1, 1, 0, 0, 0), out var t1) is null && t1.Year == 2001, "PlcTime: 2-digit year 1 is 2001");
        Check(HmiClock.PlcTime(W(97, 12, 31, 23, 59, 59), out var t97) is null && t97.Year == 2097, "PlcTime: 2-digit year 97 is 2097 (top of 1998-2097)");
        Check(HmiClock.PlcTime(W(99, 1, 1, 0, 0, 0), out _) is string y99 && y99.Contains("out of range"), "PlcTime: 2-digit year 99 (2099) is out of range");
        Check(HmiClock.PlcTime(W(0, 0, 0, 0, 0, 1), out _) is string nz && nz.StartsWith("year 0"), "PlcTime: zeros with one non-zero word are not 'not set' (year 0 out of range)");
        Check(HmiClock.PlcTime(W(0, 0, 0, 0, 0, 0), out var tz) == HmiClock.PlcClockNotSet && tz == default, "PlcTime: all zero gives no time (default)");
        cp.PlcLost("no comms");
        Check(cp.Offset == off && cp.PlcError!.Contains("last offset kept"), "no comms: the last offset is kept");
        Check(cp.ApplyPlc(W(plcT.Year, plcT.Month, plcT.Day, plcT.Hour, plcT.Minute, plcT.Second)) is null && cp.PlcError is null && cp.Log.Any(l => l.Contains("good again")), "a good read clears the error");
        Check(HmiClock.For(new StationFile { Station = "X", ClockSource = "PLC", ClockSetMinRole = 2, ClockPlcSeconds = 30 }, dir) is { PlcSource: true, SetRole: 2, PlcSeconds: 30 }, "station settings: clockSource plc (any case), clockSetMinRole, clockPlcSeconds");

        var pv = StationProject.Open(projectFolder);
        pv.Station.ClockSource = "rtc"; pv.Station.ClockPlcSeconds = 1; pv.Station.ClockSetMinRole = 5;
        var ve = pv.Validate();
        Check(ve.Count(e => e.StartsWith("station clock")) == 3, "Validate: a bad clockSource, clockPlcSeconds or clockSetMinRole is an error");
        pv.Station.ClockSource = "plc"; pv.Station.ClockPlcSeconds = null; pv.Station.ClockSetMinRole = null;
        Check(!pv.Validate().Any(e => e.StartsWith("station clock")), "clockSource plc validates");

        // S stays never-write: the HMI never sets the PLC clock
        foreach (var a in new[] { "S:37", "S:38", "S:42", "S:53" })
            Check(HardWriteGuard.Check(a) is not null && new WritePolicy(p).Check(a, 3) is not null, $"{a} is refused by the hard guard (the HMI never writes the PLC clock)");
        Check(!File.Exists(Path.Combine(dir, "clock-X.json")), "no file for a station that was never set");
    }
}
