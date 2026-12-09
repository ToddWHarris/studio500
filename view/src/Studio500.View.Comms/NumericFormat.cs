using System.Globalization;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>
/// 0.3.12.7: View Designer style digit formatting for Numeric Display and Numeric Input.
/// New placements store integerDigits (0..10, default 5; 0 is allowed when decimalPlaces is greater than 0), decimalPlaces (0..6, default 0) and leadingZeros (default false).
/// Existing objects with none of those keys keep the historical Hashes() / 0.### look (####).
/// Overflow (the integer part wider than integerDigits) shows the placeholder mask, with a leading minus when the value is negative.
/// minValue / maxValue are aliases of min / max. confirmWrite defaults to false on new placements; a missing confirm field still means true.
/// </summary>
public static class NumericFormat
{
    public const int MinIntegerDigits = 0, MaxIntegerDigits = 10, DefaultIntegerDigits = 5;
    public const int MinDecimalPlaces = 0, MaxDecimalPlaces = 6, DefaultDecimalPlaces = 0;

    public static bool UsesFormat(JsonObject o) =>
        o["integerDigits"] is not null || o["decimalPlaces"] is not null || o["leadingZeros"] is not null;

    public static int IntegerDigits(JsonObject o)
    {
        var n = NumericInputs.Num(o, "integerDigits");
        int raw = n is null ? DefaultIntegerDigits : (int)Math.Clamp(n.Value, MinIntegerDigits, MaxIntegerDigits);
        // Both 0 is not a valid format: use 1 digit left of the decimal.
        if (raw == 0 && DecimalPlaces(o) == 0) return 1;
        return raw;
    }

    /// <summary>True when the stored keys are both 0, so IntegerDigits was clamped to 1 for display.</summary>
    public static bool BothZeroClamped(JsonObject o)
    {
        var n = NumericInputs.Num(o, "integerDigits");
        if (n is null) return false;
        int raw = (int)Math.Clamp(n.Value, MinIntegerDigits, MaxIntegerDigits);
        return raw == 0 && DecimalPlaces(o) == 0;
    }

    public static int DecimalPlaces(JsonObject o)
    {
        var n = NumericInputs.Num(o, "decimalPlaces");
        if (n is null) return DefaultDecimalPlaces;
        return (int)Math.Clamp(n.Value, MinDecimalPlaces, MaxDecimalPlaces);
    }

    public static bool LeadingZeros(JsonObject o) =>
        o["leadingZeros"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static string Placeholder(JsonObject o, bool negative = false)
    {
        int intDigs = IntegerDigits(o), dec = DecimalPlaces(o);
        char ch = LeadingZeros(o) ? '0' : '#';
        var body = (intDigs == 0 ? "" : new string(ch, intDigs)) + (dec > 0 ? "." + new string(ch, dec) : "");
        return negative ? "-" + body : body;
    }

    /// <summary>Format a live number. Overflow (integer digits past the width) returns the placeholder mask.</summary>
    public static string Format(double value, JsonObject o)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return Placeholder(o);
        bool neg = value < 0;
        decimal rounded = Math.Round((decimal)Math.Abs(value), DecimalPlaces(o), MidpointRounding.AwayFromZero);
        string intStr = decimal.Truncate(rounded).ToString(CultureInfo.InvariantCulture);
        int intDigs = IntegerDigits(o);
        bool zeroInt = intStr == "0";
        if (!(intDigs == 0 && zeroInt) && intStr.Length > intDigs) return Placeholder(o, neg);
        int dec = DecimalPlaces(o);
        string body;
        if (intDigs == 0)
        {
            // ".25" / ".00" (no integer digits). Overflow already handled when the integer part is not 0.
            string frac = dec > 0
                ? rounded.ToString("0." + new string('0', dec), CultureInfo.InvariantCulture)
                : "0";
            body = frac.StartsWith("0.", StringComparison.Ordinal) ? frac[1..] : (zeroInt && dec > 0 ? "." + new string('0', dec) : frac);
        }
        else if (LeadingZeros(o))
        {
            string fmt = new string('0', intDigs) + (dec > 0 ? "." + new string('0', dec) : "");
            body = rounded.ToString(fmt, CultureInfo.InvariantCulture);
        }
        else
        {
            body = dec > 0
                ? rounded.ToString("0." + new string('0', dec), CultureInfo.InvariantCulture)
                : intStr;
        }
        return neg ? "-" + body : body;
    }

    public static string UnitsSuffix(string? units) => string.IsNullOrEmpty(units) ? "" : " " + units;

    /// <summary>Live or placeholder text. When the new format keys are absent, legacyHashes / legacyLive are used so older projects stay ####.</summary>
    public static string Display(object? v, JsonObject o, string? units, Func<JsonObject, string> legacyHashes, Func<object, string> legacyLive)
    {
        // Historical Hashes() did not append units when there was no data (####, not "#### s").
        // New-format placeholders follow the same rule: units only appear on a live value.
        if (!UsesFormat(o))
            return v is null ? legacyHashes(o) : legacyLive(v) + UnitsSuffix(units);
        if (v is null) return Placeholder(o);
        double d = v switch
        {
            double x => x,
            float f => f,
            int i => i,
            long l => l,
            short s => s,
            byte b => b,
            decimal m => (double)m,
            bool bit => bit ? 1 : 0,
            string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) => p,
            _ => double.NaN
        };
        if (double.IsNaN(d)) return Placeholder(o) + UnitsSuffix(units);
        return Format(d, o) + UnitsSuffix(units);
    }
}
