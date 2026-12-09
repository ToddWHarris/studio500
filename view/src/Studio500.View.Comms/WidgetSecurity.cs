using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>
/// Role / PIN defaults (0.3.12.6 / 0.3.12.7). Every newly created item that has MinRole (widgets, screens,
/// popups, tags.json rows, Tag Database tags) stores 0 (None, no login required). A missing minRole on an
/// existing button still means Operator (1); a missing minRole on a Numeric Input still means Maintenance
/// (NumericInputs.DefaultMinRole = 2). Those missing-field fallbacks are not changed.
/// </summary>
public static class WidgetSecurity
{
    public const int None = 0;
    public const int NewPlacementMinRole = 0;
    public const int NewItemMinRole = NewPlacementMinRole;
    public const int LegacyButtonMinRole = 1;

    public static int EffectiveMinRole(JsonObject o)
    {
        if (HasMinRole(o, out var n)) return Math.Clamp(n, 0, 3);
        return NumericInputs.Is(o) ? NumericInputs.DefaultMinRole : LegacyButtonMinRole;
    }

    public static bool HasMinRole(JsonObject o, out int value)
    {
        value = 0;
        if (o["minRole"] is not JsonValue v) return false;
        if (v.TryGetValue<int>(out var n)) { value = n; return true; }
        if (v.TryGetValue<double>(out var d)) { value = (int)d; return true; }
        return false;
    }

    public static bool RequiresPin(int minRole, int userRole, bool disabled = false) =>
        !disabled && minRole > 0 && userRole < minRole;

    public static List<(int Level, string Label)> RoleChoices(IEnumerable<RoleDef>? roles)
    {
        var list = new List<(int Level, string Label)> { (0, "None (no login required)") };
        foreach (var r in roles ?? [])
            if (r.Level > 0 && list.All(x => x.Level != r.Level))
                list.Add((r.Level, string.IsNullOrWhiteSpace(r.Name) ? "Role " + r.Level : r.Name));
        return list;
    }

    /// <summary>0.3.12.8: Screen / Popup Required security labels (None (0), Operator (1), ...).</summary>
    public static List<(int Level, string Label)> RequiredSecurityChoices(IEnumerable<RoleDef>? roles)
    {
        string LabelFor(int level, string? name)
        {
            var n = string.IsNullOrWhiteSpace(name)
                ? level switch { 0 => "None", 1 => "Operator", 2 => "Maintenance", 3 => "Engineer", _ => "Role " + level }
                : name!;
            return n + " (" + level + ")";
        }
        var by = (roles ?? []).Where(r => r.Level > 0)
            .GroupBy(r => r.Level)
            .ToDictionary(g => g.Key, g => g.First().Name);
        var list = new List<(int Level, string Label)> { (0, "None (0)") };
        foreach (var level in new[] { 1, 2, 3 }.Concat(by.Keys).Distinct().OrderBy(x => x))
            list.Add((level, LabelFor(level, by.GetValueOrDefault(level))));
        return list;
    }

    /// <summary>0.4.15 the Min role dropdown on the Tags page and the Tag Database (replaces the 0..3 number spinner),
    /// modeled on the Screen / Popup Required security dropdown: "None / View (0)", "Operator (1)", "Maintenance (2)",
    /// "Engineer (3)" with the station's role names. A stored value outside the list (hand-edited tags.json) is kept as an
    /// extra "Role N (N)" item, so opening and saving never changes it.</summary>
    public static List<(int Level, string Label)> MinRoleChoices(IEnumerable<RoleDef>? roles, int? current = null)
    {
        var list = RequiredSecurityChoices(roles);
        list[0] = (0, "None / View (0)");
        if (current is int c && list.All(x => x.Level != c)) list.Add((c, "Role " + c + " (" + c + ")"));
        return list;
    }
}
