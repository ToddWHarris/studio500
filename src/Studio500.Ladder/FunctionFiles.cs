// Copyright (c) Bartlow Enterprises. All rights reserved.
// Function file operands (RTC:0.HR, HSC:0/DN, STI:0.SPM, CS0:0.4/0 ...). Names per processor are from
// 1763-RM001D "User Memory" table (lines 1675-1700) and 1766-RM001J Table 10 (lines 1702-1730).
// Members are checked against a table only where the manual table was read for this build (RTC: 1766-RM001J
// Table 12 lines 2348-2358); other members are accepted by form (letters/digits) and kept as written.
// Text form (serialization): NAME[digits]:ELEMENT[.MEMBER|.WORD][/BIT|/BITNAME], upper case, exactly as parsed.
using System.Globalization;
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public static partial class FunctionFiles
{
    /// <summary>MicroLogix 1100 function files (1763-RM001D lines 1675-1700).</summary>
    public static readonly string[] Ml1100 = { "HSC", "PTO", "PWM", "STI", "EII", "RTC", "MMI", "BHI", "CS", "IOS", "DLS", "LCD", "ES" };
    /// <summary>MicroLogix 1400 function files (1766-RM001J Table 10, lines 1702-1730).</summary>
    public static readonly string[] Ml1400 = { "HSC", "PTOX", "PWMX", "STI", "EII", "RTC", "MMI", "BHI", "CS0", "CS2", "IOS", "DLS", "LCD", "ES1" };
    public static readonly string[] All = Ml1100.Union(Ml1400).ToArray();

    /// <summary>RTC members (1766-RM001J Table 12): words YR MON DAY HR MIN SEC DOW; bits DS BL.</summary>
    public static readonly string[] RtcWords = { "YR", "MON", "DAY", "HR", "MIN", "SEC", "DOW" };
    public static readonly string[] RtcBits = { "DS", "BL" };

    [GeneratedRegex(@"^(?<name>[A-Z]+\d?):(?<elem>\d+)(?:\.(?<sub>[A-Z0-9]+))?(?:/(?<bit>[A-Z0-9]+))?$")] private static partial Regex Rx();

    /// <summary>True when the processor family has this function file; null family accepts both lists.</summary>
    public static bool Exists(string name, string? family)
        => family switch { "ML1100" => Ml1100.Contains(name), "ML1400" => Ml1400.Contains(name), _ => All.Contains(name) };

    /// <summary>Parse a function file operand. False with an error when the token looks like one but is malformed or unknown.</summary>
    public static bool TryParse(string tok, out Operand? op, out string? error)
    {
        op = null; error = null;
        var up = tok.Trim().ToUpperInvariant();
        var m = Rx().Match(up);
        if (!m.Success) return false;
        string name = m.Groups["name"].Value;
        if (!All.Contains(name))
        {
            error = $"{name} is not a MicroLogix 1100/1400 function file ({tok}); function files are {string.Join(", ", All)} (1763-RM001D, 1766-RM001J Table 10)";
            return false;
        }
        int elem = int.Parse(m.Groups["elem"].Value, CultureInfo.InvariantCulture);
        string? member = null; int word = 0; int? bit = null;
        if (m.Groups["sub"].Success)
        {
            var sub = m.Groups["sub"].Value;
            if (sub.All(char.IsDigit)) word = int.Parse(sub, CultureInfo.InvariantCulture);
            else member = sub;
        }
        string? bitName = null;
        if (m.Groups["bit"].Success)
        {
            var b = m.Groups["bit"].Value;
            if (b.All(char.IsDigit)) bit = int.Parse(b, CultureInfo.InvariantCulture);
            else bitName = b;
        }
        if (name == "RTC")
        {
            if (member is not null && !RtcWords.Contains(member)) { error = $"RTC has no word .{member} ({tok}); RTC words are {string.Join(", ", RtcWords)} (1766-RM001J Table 12)"; return false; }
            if (bitName is not null && !RtcBits.Contains(bitName)) { error = $"RTC has no bit /{bitName} ({tok}); RTC bits are {string.Join(", ", RtcBits)} (1766-RM001J Table 12)"; return false; }
        }
        op = new Operand(OperandKind.FunctionFile, FileNumber: 0, Element: elem, Word: word, Bit: bit, Value: up,
            Function: name, Member: member ?? (bitName is null ? null : "/" + bitName));
        return true;
    }
}
