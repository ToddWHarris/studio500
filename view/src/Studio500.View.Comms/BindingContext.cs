using System.Collections.Concurrent;

namespace Studio500.View.Comms;

/// <summary>System tags (::Local:HMIDevice.*). Implemented by the runtime (docs/view-designer-parity.md section 5).</summary>
public interface ISystemTagSource
{
    bool Has(string path);
    bool TryGet(string path, out object? value);
    /// <summary>Write a R/W system tag. Returns null on success or the refusal reason. Never writes the PLC.</summary>
    string? Write(string path, object? value, int role);
    bool IsWritable(string path);
}

/// <summary>Where a write goes, after resolving the target text (parity doc 3.6).</summary>
public sealed record WriteTarget(BindingKind Kind, string Text, string? PlcAddress = null, TagDbTag? Tag = null, string? SysPath = null, RefToken? Prop = null, string? Error = null)
{
    public bool IsHmiTag => Kind == BindingKind.Tag && Tag is { IsPlc: false };
}

/// <summary>A reference after looking it up in the project: the PLC address it reads, or why it cannot be resolved.</summary>
public sealed record ResolvedRef(RefToken Ref, string? PlcAddress, TagDbTag? Tag, string? Error)
{
    public bool Ok => Error is null;
}

/// <summary>
/// Resolves and evaluates bindings for one project: direct PLC addresses, Tag Database tags, system tags, element properties
/// and expressions. The runtime plugs in live PLC values, the HMI tag store, system tags and element properties;
/// tests plug in fixed values. Writes are resolved here and then always go through WritePolicy for any PLC address.
/// </summary>
public sealed class BindingContext : IRefSource
{
    public StationProject Project { get; }
    public string PlcRef => string.IsNullOrWhiteSpace(Project.Station.PlcReferenceName) ? Binding.DefaultPlcRef : Project.Station.PlcReferenceName!;
    public TagDatabase TagDb => Project.TagDb ?? Empty;
    static readonly TagDatabase Empty = new();

    /// <summary>Live PLC value by canonical address, or null when not read yet.</summary>
    public Func<string, object?> PlcValue { get; set; } = _ => null;
    public Func<Quality> PlcQuality { get; set; } = () => Quality.Unknown;
    public HmiTagStore Hmi { get; }
    public ISystemTagSource? Sys { get; set; }
    /// <summary>Element property values on the current screen: (element id, property) -> value, false when unknown.</summary>
    public Func<string, string, (bool Ok, object? Value)>? PropValue { get; set; }

    readonly ConcurrentDictionary<string, BindingInfo> _cache = new(StringComparer.Ordinal);

    public BindingContext(StationProject project, HmiTagStore? hmi = null)
    {
        Project = project;
        Hmi = hmi ?? new HmiTagStore(project.TagDb);
    }

    public BindingInfo Analyze(string? text) => _cache.GetOrAdd((text ?? "").Trim(), t => Binding.Analyze(t, PlcRef));

    public ResolvedRef Resolve(RefToken r)
    {
        switch (r.Kind)
        {
            case RefKind.Plc:
                if (!r.RefName.Equals(PlcRef, StringComparison.OrdinalIgnoreCase))
                    return new(r, null, null, $"unknown controller reference ::{r.RefName} (this project's PLC is ::{PlcRef})");
                try { SlcAddress.Parse(r.Path, Project.Io); } catch (Exception e) { return new(r, null, null, e.Message); }
                return new(r, r.Path, null, null);
            case RefKind.Tag:
            {
                var t = TagDb.Find(r.Path);
                if (t is null) return new(r, null, null, $"{r.Path} is not in the Tag Database");
                if (!t.IsPlc) return new(r, null, t, null);
                try { return new(r, SlcAddress.Parse(t.PlcAddress!, Project.Io).Canonical, t, null); }
                catch (Exception e) { return new(r, null, t, $"tag {t.Name}: {e.Message}"); }
            }
            case RefKind.Sys:
                if (Sys is null) return new(r, null, null, null);
                return Sys.Has(r.Path) ? new(r, null, null, null) : new(r, null, null, $"{r.Path} is not a system tag on this HMI");
            default:
                return new(r, null, null, null);
        }
    }

    /// <summary>PLC addresses a binding text reads (for polling). Bare 0.3.x addresses included.</summary>
    public IEnumerable<string> PlcAddresses(string? text)
    {
        var b = Analyze(text);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in b.Refs)
        {
            if (r.Extended is not null) continue;
            var res = Resolve(r);
            if (res.PlcAddress is not null && seen.Add(res.PlcAddress)) yield return res.PlcAddress;
        }
    }

    /// <summary>The single PLC address a binding reads directly (::PLC.X, a bare address, or a PLC tag), else null.</summary>
    public string? SingleAddress(string? text)
    {
        var b = Analyze(text);
        return b.Single is { Extended: null } s ? Resolve(s).PlcAddress : null;
    }

    /// <summary>Evaluate binding text. Null when there is no data (comms not Good for a PLC value, missing tag, divide by zero).</summary>
    public object? Read(string? text)
    {
        var b = Analyze(text);
        if (b.Node is null) return null;
        return Expr.TryEvaluate(b.Node, this);
    }

    public bool TryGet(RefToken r, out object? value)
    {
        value = null;
        var res = Resolve(r);
        if (!res.Ok) return false;
        if (r.Extended is not null) { value = Extended(r, res); return value is not null; }
        switch (r.Kind)
        {
            case RefKind.Plc:
            case RefKind.Tag when res.Tag is { IsPlc: true }:
                if (PlcQuality() != Quality.Good || res.PlcAddress is null) return false;
                value = PlcValue(res.PlcAddress);
                return value is not null;
            case RefKind.Tag:
                return Hmi.TryGet(res.Tag!.Name, out value);
            case RefKind.Sys:
                return Sys is not null && Sys.TryGet(r.Path, out value) && value is not null;
            case RefKind.Prop:
                if (PropValue is null) return false;
                var (ok, v) = PropValue(r.Element, r.Property);
                value = v;
                return ok && v is not null;
        }
        return false;
    }

    /// <summary>.@ extended properties: from the Tag Database row, falling back to the tags.json (.s5l synced) row.</summary>
    object? Extended(RefToken r, ResolvedRef res)
    {
        var row = res.Tag ?? (res.PlcAddress is null ? null : TagDb.ForAddress(res.PlcAddress).FirstOrDefault());
        TagDef? plc = res.PlcAddress is null ? null : Project.Tags.GetValueOrDefault(res.PlcAddress);
        return r.Extended switch
        {
            "Name" => res.Tag?.Name ?? plc?.Name ?? row?.Name,
            "Symbol" => plc?.Symbol,
            "Description" => row?.Description ?? plc?.Description ?? plc?.Name,
            "Units" => row?.Units,
            "Min" => row?.Min,
            "Max" => row?.Max,
            "State0" => row?.State0,
            "State1" => row?.State1,
            _ => null,
        };
    }

    // ---------------- writes ----------------

    /// <summary>Resolve a write target. Only a single reference can be written (VD Write command: "Write To" is a tag or
    /// property, never an expression).</summary>
    public WriteTarget ResolveWrite(string? text)
    {
        var b = Analyze(text);
        switch (b.Kind)
        {
            case BindingKind.None: return new(b.Kind, b.Text, Error: "no write target");
            case BindingKind.Invalid: return new(b.Kind, b.Text, Error: b.Error);
            case BindingKind.Expression: return new(b.Kind, b.Text, Error: "an expression cannot be written; write to one tag or address");
        }
        var r = b.Single!;
        if (r.Extended is not null) return new(b.Kind, b.Text, Error: $".@{r.Extended} is read-only");
        var res = Resolve(r);
        if (!res.Ok) return new(b.Kind, b.Text, Error: res.Error);
        return b.Kind switch
        {
            BindingKind.Plc => new(b.Kind, b.Text, PlcAddress: res.PlcAddress),
            BindingKind.Tag => new(b.Kind, b.Text, PlcAddress: res.PlcAddress, Tag: res.Tag),
            BindingKind.Sys => new(b.Kind, b.Text, SysPath: r.Path),
            _ => new(b.Kind, b.Text, Prop: r, Error: "element properties are not writable yet"),
        };
    }

    /// <summary>Every check before a write, in order. Null = allowed. A PLC address (direct or through a tag) always ends in
    /// WritePolicy.Check (readOnly endpoint, file-type guard I O S (T C .PRE only), project neverWrite, writableFiles, tags.json
    /// writable row, min role). A tag can only tighten that (Access and Min role are ANDed). HMI tags never touch the PLC.</summary>
    public string? CheckWrite(WriteTarget t, int role, WritePolicy policy)
    {
        if (t.Error is not null) return t.Error;
        switch (t.Kind)
        {
            case BindingKind.Plc:
                return policy.Check(t.PlcAddress!, role);
            case BindingKind.Tag:
                if (!t.Tag!.IsReadWrite) return $"tag {t.Tag.Name} is Read only";
                if (role < t.Tag.MinRole) return $"tag {t.Tag.Name} needs role {t.Tag.MinRole}";
                if (t.Tag.IsPlc)
                {
                    if (HardWriteGuard.Check(t.PlcAddress!, Project.Io) is string hard) return hard;
                    return policy.Check(t.PlcAddress!, role);
                }
                return null;
            case BindingKind.Sys:
                if (Sys is null || !Sys.Has(t.SysPath!)) return $"{t.SysPath} is not a system tag on this HMI";
                return Sys.IsWritable(t.SysPath!) ? null : $"{t.SysPath} is read-only";
            default:
                return "not writable";
        }
    }
}

/// <summary>In-memory values of HMI tags (Tag Database tags with no PLC address). No polling, no PCCC.</summary>
public class HmiTagStore
{
    protected readonly Dictionary<string, object> Values = new(StringComparer.OrdinalIgnoreCase);
    protected TagDatabase? Db;
    public event Action<string>? Changed;

    public HmiTagStore(TagDatabase? db) { Reset(db); }

    public virtual void Reset(TagDatabase? db)
    {
        Db = db;
        lock (Values)
        {
            Values.Clear();
            foreach (var t in db?.Tags ?? []) if (!t.IsPlc) Values[t.Name] = TagDatabase.InitialOf(t);
        }
    }

    public bool TryGet(string name, out object? value)
    {
        lock (Values) { var ok = Values.TryGetValue(name, out var v); value = v; return ok; }
    }

    /// <summary>Set an HMI tag (caller has done the Access and Min role checks). Returns an error for a bad value.</summary>
    public virtual string? Set(string name, object? value)
    {
        var t = Db?.Find(name);
        if (t is null || t.IsPlc) return $"{name} is not an HMI tag";
        var v = TagDatabase.Coerce(t.DataType, value);
        if (v is null) return $"{value} does not fit {t.DataType} tag {t.Name}";
        if (t.Min is double mn && v is not string && v is not bool && Expr.Num(v) < mn) return $"{v} is below Min {mn} of {t.Name}";
        if (t.Max is double mx && v is not string && v is not bool && Expr.Num(v) > mx) return $"{v} is above Max {mx} of {t.Name}";
        lock (Values) Values[t.Name] = v;
        Changed?.Invoke(t.Name);
        return null;
    }

    public IReadOnlyDictionary<string, object> Snapshot() { lock (Values) return new Dictionary<string, object>(Values, StringComparer.OrdinalIgnoreCase); }
}
