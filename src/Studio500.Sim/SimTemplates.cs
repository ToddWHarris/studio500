// Copyright (c) Bartlow Enterprises. All rights reserved.
// Device templates for "Add device" (7:28 AM: add a device from a template). Data-driven and small.
// Templates never fill in addresses: the user picks every I:/O: point from the address dropdown, which lists
// only the controller's embedded points and the ioConfig slot modules (slots 1 to 4 on the 1100, 1 to 7 on the 1400).
namespace Studio500.Sim;

public sealed record SimTemplate(string Key, string Title, string Description, Func<SimDevice> Make);

public static class SimTemplates
{
    public static readonly IReadOnlyList<SimTemplate> All = new SimTemplate[]
    {
        new("cylinder-single", "Cylinder, single solenoid", "Spring return. One output extends; it retracts when the output drops (also in Program mode).",
            () => new CylinderDevice { Name = "Cylinder", Solenoid = "single", ExtendMs = 500, RetractMs = 500 }),
        new("cylinder-double", "Cylinder, double solenoid", "Extend and retract outputs. Holds position with both off.",
            () => new CylinderDevice { Name = "Cylinder", Solenoid = "double", ExtendMs = 500, RetractMs = 500, BothOutputsOn = "hold" }),
        new("motor", "Motor with aux contact", "The aux input follows the run output after the start and stop times.",
            () => new MotorDevice { Name = "Motor", StartMs = 100, StopMs = 100 }),
        new("conveyor", "Conveyor", "A part you place travels while the run output is on, then sets the part-present input.",
            () => new ConveyorDevice { Name = "Conveyor", TravelMs = 2000 }),
        new("pushbutton", "Pushbutton", "Momentary or maintained, normally open or closed. Press it from the sim window.",
            () => new PushbuttonDevice { Name = "Pushbutton", Kind = "momentary", PulseMs = 200 }),
        new("selector", "Selector switch", "Named positions; each position sets its inputs.",
            () => new SelectorDevice { Name = "Selector", Initial = "Pos 1",
                Positions = { new SelectorPosition { Name = "Pos 1" }, new SelectorPosition { Name = "Pos 2" } } }),
        new("generic", "Generic state machine", "Named states set I: bits; transitions fire on a condition after a delay.",
            () => new GenericDevice { Name = "Generic device", InitialState = "Idle",
                States = { new GenericState { Name = "Idle" }, new GenericState { Name = "Active" } },
                Transitions =
                {
                    new GenericTransition { From = "Idle", To = "Active", When = new SimCondition { Cond = "on" }, DelayMs = 0 },
                    new GenericTransition { From = "Active", To = "Idle", When = new SimCondition { Cond = "off" }, DelayMs = 0 },
                } }),
        new("analog-constant", "Analog input, constant", "Holds one raw value on an analog input word: I:0.4 or I:0.5 on the 1100 (0 to 1023), I:0.4 to I:0.7 on a 1766-L32 with embedded analog (0 to 4095), or an expansion word whose raw range the ioConfig gives.",
            () => new AnalogDevice { Name = "Analog input", Mode = "constant" }),
        new("analog-ramp", "Analog input, ramp", "Ramps from a start value to a target over a set time.",
            () => new AnalogDevice { Name = "Analog ramp", Mode = "ramp", RampMs = 5000 }),
        new("analog-follow", "Analog input follows an output", "An analog output word drives this input with scale, offset and lag. The source is O:0.4 or O:0.5 on a 1766-L32 with embedded analog (BWAA, AWAA, BXBA), or an expansion slot output word whose raw range the ioConfig gives. The 1100 has no embedded analog outputs.",
            () => new AnalogDevice { Name = "Analog follow", Mode = "follow", Scale = 1, Offset = 0, LagMs = 500 }),
        new("analog-sensor", "Analog sensor (engineering units)", "Type a value in units; it is scaled onto the channel raw range.",
            () => new AnalogDevice { Name = "Analog sensor", Mode = "sensor", EuMin = 0, EuMax = 100, Units = "%" }),
    };

    /// <summary>Make a device from a template with a fresh id (prefix + first free number).</summary>
    public static SimDevice Create(string key, SimDocument doc)
    {
        var t = All.FirstOrDefault(x => x.Key == key) ?? throw new ArgumentException("no template " + key);
        var d = t.Make();
        string prefix = d.TypeName switch { "cylinder" => "cyl", "motor" => "m", "conveyor" => "cv", "pushbutton" => "pb", "selector" => "sel", "generic" => "gen", _ => "ai" };
        var used = doc.Devices.Select(x => x.Id).Concat(doc.Rules.Select(r => r.Id)).Concat(doc.Faults.Select(f => f.Id)).ToHashSet();
        int n = 1; while (used.Contains(prefix + n)) n++;
        d.Id = prefix + n;
        d.Name = $"{d.Name} {n}";
        return d;
    }

    public static string NewId(SimDocument doc, string prefix)
    {
        var used = doc.Devices.Select(x => x.Id).Concat(doc.Rules.Select(r => r.Id)).Concat(doc.Faults.Select(f => f.Id)).ToHashSet();
        int n = 1; while (used.Contains(prefix + n)) n++;
        return prefix + n;
    }
}
