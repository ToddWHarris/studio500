namespace Studio500.View.Comms;

/// <summary>
/// Write refusals by file type that the HMI editor cannot loosen. Enforced in WritePolicy even if station.json is
/// hand-edited: I, O and S are never HMI-writable; T and C only through a .PRE word (Write whitelist T / C boxes).
/// 0.4.15 (ET, "there should never be permanent blocked addresses, ever"): there is no
/// built-in address list any more. Read-only addresses are the project's own never-write list (station.json neverWrite),
/// which the Write whitelist page edits. A new project starts with an empty list.
/// 0.4.15 F (Float, e.g. F8) is no longer refused here. It is writable only when the
/// project checks F under Allowed writable file types (default off) and the tags.json row is Writable with its Min role.
/// Endpoint refusals (non-loopback without Real PLC confirm, plc-access.json blocked hosts, real PLC writes not in allowedWriteIps) stay in PcccClient.
/// </summary>
public static class HardWriteGuard
{
    public static readonly char[] RefusedFiles = ['I', 'O', 'S', 'T', 'C'];
    /// <summary>File types the Write whitelist lets a project check (default B and N on, F off).</summary>
    public static readonly string[] SelectableFiles = ["B", "N", "F"];
    /// <summary>MicroLogix 1100/1400 F file element limits: a 32-bit IEEE-754 value, valid range +/-3.4028 x 10^38
    /// (1766-RM001J-EN-P p.135-136; 1763-RM001D-EN-P p.190-191).</summary>
    public const double FloatMax = 3.4028234663852886e38;

    /// <summary>True when the address is on the project's never-write list (station.json neverWrite).</summary>
    public static bool IsNeverWrite(StationFile? st, string address) => IsNeverWrite(st?.NeverWrite, address);

    public static bool IsNeverWrite(IEnumerable<string>? list, string address)
    {
        if (list is null) return false;
        string a;
        try { a = SlcAddress.Parse(address).Canonical; } catch { return false; }
        foreach (var n in list)
        {
            try { if (SlcAddress.Parse(n).Canonical == a) return true; } catch { }
        }
        return false;
    }

    public static bool IsRefusedFile(char letter) =>
        RefusedFiles.Contains(char.ToUpperInvariant(letter));

    /// <summary>Reason the write is refused by the hard guard, or null if this class does not block it.</summary>
    public static string? Check(string address, IoLayout? io = null)
    {
        SlcAddress a;
        try { a = io is null ? SlcAddress.Parse(address) : SlcAddress.Parse(address, io); }
        catch (Exception e) { return e.Message; }
        if (IsRefusedFile(a.Letter) && !PlcLinkOptions.IsPresetWriteException(a))
        {
            if (a.Letter is 'T' or 'C')
            {
                if (a.IsBit) return $"{a.Canonical} is a {(a.Letter == 'T' ? "timer" : "counter")} status bit; only the .PRE word is HMI-writable (hard guard)";
                if (a.Sub == 2) return $"{a.Canonical} is the accumulator (.ACC); only the .PRE word is HMI-writable (hard guard)";
                if (a.Sub == 1) return $"{a.Canonical}: presets are read-only (Address Browser default (a) is off)";
                return $"{a.Canonical}: only the .PRE word of a {(a.Letter == 'T' ? "timer" : "counter")} is HMI-writable (hard guard)";
            }
            return $"file type {a.Letter} is not HMI-writable (hard guard)";
        }
        return null;
    }

    /// <summary>Value rule the HMI editor cannot loosen (0.3.9, #7 / #18): a T/C .PRE gets a whole number from 0 to 32767
    /// (a 16-bit word; a negative preset is refused). Null = fine (other addresses have no value rule here).</summary>
    public static string? CheckValue(string address, object? value, IoLayout? io = null)
    {
        SlcAddress a;
        try { a = io is null ? SlcAddress.Parse(address) : SlcAddress.Parse(address, io); } catch { return null; }
        if (a.IsFloat) return CheckFloatValue(a, value);
        if (!PlcLinkOptions.IsPreset(a)) return null;
        if (value is null) return $"{a.Canonical}: the preset must be a number";
        double d;
        try { d = value is bool b ? (b ? 1 : 0) : Expr.Num(value); } catch { return $"{a.Canonical}: the preset must be a number"; }
        if (double.IsNaN(d) || d != Math.Truncate(d)) return $"{a.Canonical}: the preset must be a whole number";
        if (d < 0 || d > PlcLinkOptions.PresetMax) return $"{a.Canonical}: the preset must be 0 to {PlcLinkOptions.PresetMax} (got {d})";
        return null;
    }

    /// <summary>0.4.15 an F element is one 32-bit IEEE-754 float (1766-RM001J-EN-P p.135 Table 70; 1763-RM001D-EN-P
    /// p.190). A number or bool is fine if it is finite and inside +/-3.4028 x 10^38 (p.136 / p.191); NaN, infinity and text are
    /// refused so the HMI never writes an exception value into the PLC.</summary>
    static string? CheckFloatValue(SlcAddress a, object? value)
    {
        if (value is null) return $"{a.Canonical}: a float needs a number";
        double d;
        try { d = value is bool b ? (b ? 1 : 0) : Expr.Num(value); } catch { return $"{a.Canonical}: a float needs a number"; }
        if (double.IsNaN(d) || double.IsInfinity(d)) return $"{a.Canonical}: not a number (NaN or infinity is never written)";
        if (Math.Abs(d) > FloatMax) return $"{a.Canonical}: outside the float range +/-3.4028E+38 (got {d})";
        return null;
    }

    /// <summary>tags.json row rules when Writable is set (0.3.9): a row the hard guard refuses cannot be writable; a T/C .PRE
    /// made writable gets Min role at least Maintenance (2). Returns a note for the user, or null.</summary>
    public static string? NormalizeWritable(TagDef t, bool wasWritable)
    {
        if (!t.Writable) return null;
        if (Check(t.Address) is string why) { t.Writable = false; return $"{t.Address} stays read-only: {why}"; }
        SlcAddress a;
        try { a = SlcAddress.Parse(t.Address); } catch { return null; }
        if (PlcLinkOptions.IsPreset(a) && !wasWritable && t.MinRole < PlcLinkOptions.PresetMinRole)
        {
            t.MinRole = PlcLinkOptions.PresetMinRole;
            return $"{t.Address}: a preset made writable gets Min role {PlcLinkOptions.PresetMinRole} (Maintenance) by default";
        }
        return null;
    }

    /// <summary>station.json neverWrite cleaned up: canonical addresses, no duplicates, order kept, unparsable entries dropped.
    /// 0.4.15 nothing is added (before, B3:0/5, /11 and /12 were forced into every project).</summary>
    public static List<string> NormalizeNeverWrite(IEnumerable<string>? listed)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outList = new List<string>();
        foreach (var n in listed ?? [])
        {
            string canon;
            try { canon = SlcAddress.Parse(n).Canonical; } catch { continue; }
            if (!seen.Add(canon)) continue;
            outList.Add(canon);
        }
        return outList;
    }

    public static List<string> AllowedWritableFiles(IEnumerable<string>? listed)
    {
        var src = (listed ?? []).DefaultIfEmpty("B").ToList();
        if (src.Count == 0) src = ["B", "N"];
        return src.Where(s => s.Length == 1 && !IsRefusedFile(s[0]))
            .Select(s => s.ToUpperInvariant())
            .Distinct()
            .ToList();
    }
}
