// Copyright (c) Bartlow Enterprises. All rights reserved.
// Readable one-line summaries. Plain English; never shown as a DSL and never parsed back.
namespace Studio500.Sim;

public static class SimSummary
{
    /// <summary>Address text; with a layout, expansion points name their slot module: "I:1/3 (slot 1 1762-IQ16)".</summary>
    static string A(SimIoLayout? L, string? a)
    {
        if (string.IsNullOrWhiteSpace(a)) return "(no address)";
        string t = a.Trim().ToUpperInvariant();
        if (L is null || !SimAddress.TryResolve(t, L, null, out var r, out _)) return t;
        if (r.Kind is not (SimAddrKind.InputBit or SimAddrKind.InputWord or SimAddrKind.OutputBit or SimAddrKind.OutputWord)) return r.Text;
        var (slot, _) = r.Letter == 'I' ? L.InputMap[r.FlatWord] : L.OutputMap[r.FlatWord];
        return slot == 0 ? r.Text : $"{r.Text} (slot {slot} {L.Slot(slot)?.Catalog})";
    }

    public static string Of(SimDevice d, SimIoLayout? L = null) => d switch
    {
        CylinderDevice c => c.Solenoid == "double"
            ? $"{c.Name}: double solenoid. {A(L, c.ExtendOutput)} extends in {c.ExtendMs} ms{To(L, c.ExtendedSensor)}; {A(L, c.RetractOutput)} retracts in {c.RetractMs} ms{To(L, c.RetractedSensor)}. Both on: {c.BothOutputsOn}."
            : $"{c.Name}: single solenoid. {A(L, c.ExtendOutput)} on extends in {c.ExtendMs} ms{To(L, c.ExtendedSensor)}; off springs back in {c.RetractMs} ms{To(L, c.RetractedSensor)}.",
        MotorDevice m => $"{m.Name}: {A(L, m.AuxInput)} turns on {m.StartMs} ms after {A(L, m.RunOutput)} turns on, and off {m.StopMs} ms after it turns off.",
        ConveyorDevice cv => $"{cv.Name}: a placed part reaches {A(L, cv.PartPresentInput)} after {cv.TravelMs} ms of {A(L, cv.RunOutput)} running.",
        PushbuttonDevice p => $"{p.Name}: {(p.Kind == "momentary" ? $"momentary {p.PulseMs} ms" : "maintained")} {(p.NormallyClosed ? "normally closed" : "normally open")} button on {A(L, p.Input)}.",
        SelectorDevice s => $"{s.Name}: {s.Positions.Count} positions ({string.Join(", ", s.Positions.Select(p => p.Name))}), starts at {s.Initial}.",
        GenericDevice g => $"{g.Name}: {g.States.Count} states, {g.Transitions.Count} transitions, starts in {g.InitialState}.",
        AnalogDevice an => an.Mode switch
        {
            "constant" => $"{an.Name}: {A(L, an.Input)} holds {an.Value}.",
            "ramp" => $"{an.Name}: {A(L, an.Input)} ramps from {an.Value} to {an.Target} over {an.RampMs} ms.",
            "follow" => $"{an.Name}: {A(L, an.Input)} follows {A(L, an.Source)} x {an.Scale:0.#####} + {an.Offset:0.###}{(an.LagMs > 0 ? $", lag {an.LagMs} ms" : "")}.",
            _ => $"{an.Name}: {A(L, an.Input)} is a sensor, {an.EuMin} to {an.EuMax} {an.Units} scaled onto the raw range, now {an.Eu} {an.Units}.",
        },
        _ => d.Name,
    };

    static string To(SimIoLayout? L, string? s) => string.IsNullOrWhiteSpace(s) ? "" : $" to {A(L, s)}";

    public static string Of(SimCondition c, SimIoLayout? L = null)
    {
        string f = c.ForMs is int ms && ms > 0 ? $" for {ms} ms" : "";
        string db = c.Deadband is double d && d > 0 ? $" (deadband {d})" : "";
        return c.Op switch
        {
            "on" => $"{A(L, c.Address)} is on{f}",
            "off" => $"{A(L, c.Address)} is off{f}",
            "rising" => $"{A(L, c.Address)} turns on",
            "falling" => $"{A(L, c.Address)} turns off",
            "above" => $"{A(L, c.Address)} is above {c.Value}{db}{f}",
            "below" => $"{A(L, c.Address)} is below {c.Value}{db}{f}",
            "between" => $"{A(L, c.Address)} is between {c.Value} and {c.High}{db}{f}",
            _ => $"{A(L, c.Address)} (no condition)",
        };
    }

    public static string Of(SimRule r, SimIoLayout? L = null)
    {
        string when = string.Join(r.Combine == "any" ? " or " : " and ", r.When.Select(c => Of(c, L)));
        string then = string.Join(", ", r.Then.Select(t => (string.IsNullOrEmpty(t.Action) ? "follow" : t.Action) switch
        {
            "latch" => $"turn {A(L, t.Address)} on and keep it on",
            "unlatch" => $"turn {A(L, t.Address)} off and keep it off",
            _ => $"{A(L, t.Address)} follows",
        }));
        return $"When {(when.Length == 0 ? "(no condition)" : when)}: {(then.Length == 0 ? "(no action)" : then)}.";
    }

    public static string Of(GenericTransition t, SimIoLayout? L = null)
        => $"{t.From} to {t.To} {(t.DelayMs > 0 ? $"{t.DelayMs} ms after" : "when")} {Of(t.When, L)}{(t.DelayMs > 0 ? " (cancelled if that stops first)" : "")}.";

    public static string Of(SimFault f, SimIoLayout? L = null) => f.Mode switch
    {
        "stuckOn" => $"{A(L, f.Target)} stuck on",
        "stuckOff" => $"{A(L, f.Target)} stuck off",
        "chatter" => $"{A(L, f.Target)} chatters every {f.PeriodMs} ms",
        "deviceJam" => $"device {f.Target} jams (never reaches the end)",
        "stuckAt" => $"{A(L, f.Target)} stuck at {f.Value}",
        "master" => "master fault enable (off = every other fault is ignored and cleared)",
        _ => $"{f.Mode} on {A(L, f.Target)}",
    } + (f.Enabled ? " (ACTIVE)" : " (off)");
}
