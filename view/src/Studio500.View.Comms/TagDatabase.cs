using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Studio500.View.Comms;

/// <summary>One Tag Database tag (tagdb.json, docs/view-designer-parity.md 4.2). PlcAddress set = PLC tag, else an HMI tag.</summary>
public sealed class TagDbTag
{
    public string Name { get; set; } = "";
    public string? Folder { get; set; }
    public string? Description { get; set; }
    /// <summary>BOOL, INT (16 bit), DINT, REAL, STRING. Locked to the address type for PLC tags.</summary>
    public string DataType { get; set; } = "INT";
    public string? PlcAddress { get; set; }
    /// <summary>ReadWrite or ReadOnly. Only tightens the tags.json row for PLC tags.</summary>
    public string Access { get; set; } = "ReadOnly";
    public int MinRole { get; set; } = 0;
    /// <summary>HMI tags only.</summary>
    public JsonNode? InitialValue { get; set; }
    public bool Retentive { get; set; }
    public string? State0 { get; set; }
    public string? State1 { get; set; }
    public string? Units { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
    public string? Note { get; set; }

    public bool IsPlc => !string.IsNullOrWhiteSpace(PlcAddress);
    public bool IsReadWrite => string.Equals(Access, "ReadWrite", StringComparison.OrdinalIgnoreCase);
    public TagDbTag Clone() => new()
    {
        Name = Name, Folder = Folder, Description = Description, DataType = DataType, PlcAddress = PlcAddress, Access = Access,
        MinRole = MinRole, InitialValue = InitialValue?.DeepClone(), Retentive = Retentive, State0 = State0, State1 = State1,
        Units = Units, Min = Min, Max = Max, Note = Note,
    };
}

public sealed class TagDatabase
{
    public const string FileName = "tagdb.json";
    public const int MaxNameLength = 40;
    public static readonly string[] DataTypes = ["BOOL", "INT", "DINT", "REAL", "STRING"];
    public static readonly string[] Reserved = ["Tags", "PLC", "Local", "HMIDevice", "parent", "type", "this", "true", "false", "null"];

    public int Version { get; set; } = 1;
    public List<string> Folders { get; set; } = [];
    public List<TagDbTag> Tags { get; set; } = [];

    public TagDbTag? Find(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Tags.FirstOrDefault(t => t.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    public IEnumerable<TagDbTag> ForAddress(string address)
    {
        string canon;
        try { canon = SlcAddress.Parse(address).Canonical; } catch { yield break; }
        foreach (var t in Tags)
            if (t.IsPlc && SafeCanon(t.PlcAddress!) == canon) yield return t;
    }

    static string SafeCanon(string a) { try { return SlcAddress.Parse(a).Canonical; } catch { return a.Trim().ToUpperInvariant(); } }

    public static TagDatabase? Load(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<TagDatabase>(File.ReadAllText(path), StationProject.Json) ?? new TagDatabase();
    }

    public void Save(string folder) =>
        File.WriteAllText(Path.Combine(folder, FileName), JsonSerializer.Serialize(this, StationProject.Json) + "\n");

    public TagDatabase Clone() => new() { Version = Version, Folders = [.. Folders], Tags = Tags.Select(t => t.Clone()).ToList() };

    /// <summary>Name rules: letters, digits, underscore; starts with a letter; 40 or fewer; not reserved; unique without regard to case.</summary>
    public string? CheckName(string? name, TagDbTag? self = null, string plcRef = Binding.DefaultPlcRef)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "a tag needs a name";
        if (n.Length > MaxNameLength) return $"a tag name is {MaxNameLength} characters or fewer";
        if (!Regex.IsMatch(n, "^[A-Za-z][A-Za-z0-9_]*$")) return "a tag name uses letters, digits and underscore, and starts with a letter";
        if (Reserved.Any(r => r.Equals(n, StringComparison.OrdinalIgnoreCase)) || n.Equals(plcRef, StringComparison.OrdinalIgnoreCase)
            || n.StartsWith("Local", StringComparison.OrdinalIgnoreCase))
            return $"{n} is a reserved word";
        var other = Find(n);
        if (other is not null && !ReferenceEquals(other, self)) return $"a tag named {other.Name} already exists";
        return null;
    }

    /// <summary>Make a valid, unique name from free text ("PAD MISSING" -> PAD_MISSING; collisions get _001, _002, like VD default names).</summary>
    public string SuggestName(string? raw, string fallback = "TAG", string plcRef = Binding.DefaultPlcRef)
    {
        var s = Regex.Replace((raw ?? "").Trim(), "[^A-Za-z0-9_]+", "_").Trim('_');
        s = Regex.Replace(s, "_+", "_");
        if (s.Length == 0) s = fallback;
        if (!char.IsLetter(s[0])) s = "T_" + s;
        if (s.Length > MaxNameLength) s = s[..MaxNameLength].TrimEnd('_');
        var b = s;
        if (CheckName(b, null, plcRef) is null) return b;
        for (int i = 1; i < 1000; i++)
        {
            var suf = "_" + i.ToString("000", CultureInfo.InvariantCulture);
            var c = (b.Length + suf.Length > MaxNameLength ? b[..(MaxNameLength - suf.Length)] : b) + suf;
            if (CheckName(c, null, plcRef) is null) return c;
        }
        return b + "_" + Guid.NewGuid().ToString("N")[..6];
    }

    /// <summary>Data type derived from a PLC address (locked for PLC tags): bit BOOL, N/B word and T/C .PRE/.ACC INT, F REAL, L DINT, ST STRING.</summary>
    public static string TypeForAddress(string address)
    {
        var a = SlcAddress.Parse(address);
        if (a.IsBit) return "BOOL";
        if (a.IsFloat) return "REAL";
        if (a.IsLong) return "DINT";
        if (a.IsString) return "STRING";
        return "INT";
    }

    /// <summary>The type default for an HMI tag: 0, false or "".</summary>
    public static object DefaultValue(string dataType) => dataType.ToUpperInvariant() switch
    {
        "BOOL" => false, "REAL" => 0.0, "STRING" => "", "DINT" => 0, _ => (short)0,
    };

    /// <summary>Coerce a value to an HMI tag type. Returns null when it does not fit.</summary>
    public static object? Coerce(string dataType, object? v)
    {
        if (v is null) return null;
        try
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BOOL":
                    if (v is bool b) return b;
                    if (v is string sb) return sb.Trim() is "1" or "true" or "True" or "TRUE" ? true : sb.Trim() is "0" or "false" or "False" or "FALSE" or "" ? false : null;
                    return Expr.Num(v) != 0;
                case "INT":
                {
                    var d = v is string si ? double.Parse(si, CultureInfo.InvariantCulture) : Expr.Num(v);
                    d = Math.Truncate(d);
                    if (d < short.MinValue || d > short.MaxValue) return null;
                    return (short)d;
                }
                case "DINT":
                {
                    var d = v is string si ? double.Parse(si, CultureInfo.InvariantCulture) : Expr.Num(v);
                    d = Math.Truncate(d);
                    if (d < int.MinValue || d > int.MaxValue) return null;
                    return (int)d;
                }
                case "REAL": return v is string sr ? double.Parse(sr, CultureInfo.InvariantCulture) : Expr.Num(v);
                case "STRING": return Expr.Text(v);
            }
        }
        catch (Exception e) when (e is FormatException or ExprNoDataException or OverflowException) { return null; }
        return null;
    }

    public static object InitialOf(TagDbTag t)
    {
        if (t.InitialValue is JsonValue jv)
        {
            object? raw = jv.GetValueKind() switch
            {
                System.Text.Json.JsonValueKind.True => true,
                System.Text.Json.JsonValueKind.False => false,
                System.Text.Json.JsonValueKind.Number => double.Parse(jv.ToJsonString(), CultureInfo.InvariantCulture),
                System.Text.Json.JsonValueKind.String => jv.GetValue<string>(),
                _ => null,
            };
            if (Coerce(t.DataType, raw) is { } ok) return ok;
        }
        return DefaultValue(t.DataType);
    }

    /// <summary>Folder default by data file (migration 4.5): Inputs, Outputs, B3, N7, T4, C5, S...</summary>
    public static string FolderForAddress(string address)
    {
        var a = SlcAddress.Parse(address);
        return a.Letter switch { 'I' => "Inputs", 'O' => "Outputs", _ => a.FilePrefix + (a.Letter == 'S' && a.File == 2 ? "" : a.File.ToString(CultureInfo.InvariantCulture)) };
    }
}
