using System.Text.Json;
using Studio500.Sim.Ml1100Host;

namespace Studio500Emulator.MachineSim;

/// <summary>
/// Runtime controls a loaded model can offer (the suite's SimModel API: Press, SetPressed, SelectPosition,
/// PlacePart, RemovePart, SetAnalog, SetFaultEnabled). Each returns false when the id is not a device
/// of that type (or the action does not apply, e.g. SetAnalog on a ramp). All calls are made under Gate.
/// </summary>
public interface ISimControls
{
    bool Press(string id);
    bool SetPressed(string id, bool on);
    bool SelectPosition(string id, string position);
    bool PlacePart(string id);
    bool RemovePart(string id);
    bool SetAnalog(string id, double value);
    bool SetFaultEnabled(string id, bool on);
    bool FaultEnabled(string id);
}

/// <summary>ISimControls over Studio500.Sim (via the suite's StudioSimHook.Model). Pass-through only.</summary>
public sealed class StudioSimControls : ISimControls
{
    private readonly Studio500.Sim.SimModel _m;
    public StudioSimControls(Studio500.Sim.SimModel model) => _m = model;
    public bool Press(string id) => _m.Press(id);
    public bool SetPressed(string id, bool on) => _m.SetPressed(id, on);
    public bool SelectPosition(string id, string position) => _m.SelectPosition(id, position);
    public bool PlacePart(string id) => _m.PlacePart(id);
    public bool RemovePart(string id) => _m.RemovePart(id);
    public bool SetAnalog(string id, double value) => _m.SetAnalog(id, value);
    public bool SetFaultEnabled(string id, bool on) => _m.SetFaultEnabled(id, on);
    public bool FaultEnabled(string id) => _m.FaultEnabled(id);

    /// <summary>Default resolver: a model that implements ISimControls itself, or the suite's StudioSimHook.</summary>
    public static ISimControls? For(ISimModel? model) => model switch
    {
        null => null,
        ISimControls c => c,
        StudioSimHook h => new StudioSimControls(h.Model),
        _ => null,
    };
}

/// <summary>Body parsing and dispatch for POST /sim/device/{id} and /sim/fault/{id}.</summary>
internal static class SimControlRequests
{
    /// <summary>
    /// Device body, one action per request:
    /// {"press":true} momentary pulse (pulseMs) or maintained toggle; {"pressed":true|false} set a pushbutton;
    /// {"select":"Auto"} selector position; {"part":"place"|"remove"} conveyor part;
    /// {"analog":512} or {"value":512} analog device (constant: raw value, sensor: engineering value).
    /// </summary>
    public static (bool ok, string action) Device(ISimControls c, string id, string body)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) throw new InvalidDataException("JSON object required");
        if (r.TryGetProperty("press", out var p) && p.ValueKind == JsonValueKind.True) return (c.Press(id), "press");
        if (r.TryGetProperty("pressed", out var pr) && pr.ValueKind is JsonValueKind.True or JsonValueKind.False) return (c.SetPressed(id, pr.GetBoolean()), "pressed=" + pr.GetBoolean().ToString().ToLowerInvariant());
        if (r.TryGetProperty("select", out var s) && s.ValueKind == JsonValueKind.String) return (c.SelectPosition(id, s.GetString()!), "select " + s.GetString());
        if (r.TryGetProperty("part", out var pt) && pt.ValueKind == JsonValueKind.String)
        {
            return pt.GetString() switch
            {
                "place" => (c.PlacePart(id), "place part"),
                "remove" => (c.RemovePart(id), "remove part"),
                _ => throw new InvalidDataException("part must be \"place\" or \"remove\""),
            };
        }
        if ((r.TryGetProperty("analog", out var a) || r.TryGetProperty("value", out a)) && a.ValueKind == JsonValueKind.Number)
            return (c.SetAnalog(id, a.GetDouble()), "analog " + a.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture));
        throw new InvalidDataException("Provide one of {\"press\":true}, {\"pressed\":bool}, {\"select\":\"name\"}, {\"part\":\"place\"|\"remove\"}, {\"analog\":number}.");
    }

    /// <summary>
    /// Optional "holdMs" (G1 lease). Only with {"pressed":true}; with "pressed":false it is ignored; with any other
    /// action it is refused. Returns the requested value (the caller clamps to SimRuntime.MinHoldMs..MaxHoldMs).
    /// </summary>
    public static int? HoldMs(string body, out bool present)
    {
        present = false;
        if (string.IsNullOrWhiteSpace(body)) return null;
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("holdMs", out var h)) return null;
        present = true;
        if (h.ValueKind != JsonValueKind.Number || !h.TryGetInt32(out int ms)) throw new InvalidDataException("holdMs must be an integer number of milliseconds");
        bool pressedTrue = r.TryGetProperty("pressed", out var p) && p.ValueKind == JsonValueKind.True;
        bool pressedFalse = r.TryGetProperty("pressed", out var pf) && pf.ValueKind == JsonValueKind.False;
        if (pressedFalse) return null;
        if (!pressedTrue) throw new InvalidDataException("holdMs applies only to {\"pressed\":true}");
        return ms;
    }

    /// <summary>Fault body: {"enabled":true|false} or {"toggle":true}.</summary>
    public static (bool ok, string action) Fault(ISimControls c, string id, string body)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var r = doc.RootElement;
        if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("enabled", out var e) && e.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return (c.SetFaultEnabled(id, e.GetBoolean()), e.GetBoolean() ? "enable" : "disable");
        if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("toggle", out var t) && t.ValueKind == JsonValueKind.True)
        {
            bool on = !c.FaultEnabled(id);
            return (c.SetFaultEnabled(id, on), on ? "enable" : "disable");
        }
        throw new InvalidDataException("Provide {\"enabled\":true|false} or {\"toggle\":true}.");
    }
}
