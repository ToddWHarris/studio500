// Copyright (c) Bartlow Enterprises. All rights reserved.
// Validator (spec sections 6 Rules, 7.3, 7.5, 8, 9, 9a). Runs at load and as the user types.
// Any Error refuses the sim. Warnings are shown but do not block.
using Studio500.Sim.Contracts;

namespace Studio500.Sim;

public enum SimSeverity { Error, Warning }

/// <summary>One finding. ItemId is the device, rule or fault id; Field is the JSON field ("extendOutput", "when[0].address").</summary>
public sealed record SimIssue(SimSeverity Severity, string ItemKind, string ItemId, string Field, string Message, bool MissingPoint = false)
{
    public override string ToString() => $"{(Severity == SimSeverity.Error ? "error" : "warning")}: {ItemKind} {ItemId}{(Field.Length > 0 ? "." + Field : "")}: {Message}";
}

public static class SimValidator
{
    /// <summary>Upper bound for any time field (10 minutes); keeps the cylinder fixed-point math exact.</summary>
    public const int MaxMs = 600_000;

    public static readonly string[] BitOps = { "on", "off", "rising", "falling" };
    public static readonly string[] WordOps = { "above", "below", "between" };
    public static readonly string[] FaultModes = { "stuckOn", "stuckOff", "chatter", "deviceJam", "stuckAt" };
    /// <summary>Spec 9: how the controller reports over-range / open wire is "per the manual, to be confirmed". Refused until then.</summary>
    public static readonly string[] FaultModesPendingManual = { "overRange", "underRange", "openWire" };

    public static List<SimIssue> Validate(SimDocument doc, SimIoLayout? layout, ISimTable? table) => Run(doc, layout, table).Issues;

    /// <summary>
    /// Who writes each field input (one-writer rule, spec 6 / 7.3), keyed by canonical address (I:0/5, I:0.4).
    /// Who is "device id" or "rule id"; Latch = latch/unlatch rule. Enabled items only. Used by the address picker.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<(string Who, bool Latch)>> InputWriters(SimDocument doc, SimIoLayout layout, ISimTable? table)
        => Run(doc, layout, table).Writers.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(string, bool)>)kv.Value.Select(w => (w.Who, w.Kind == WriterKind.Latch)).ToList(), StringComparer.Ordinal);

    static Ctx Run(SimDocument doc, SimIoLayout? layout, ISimTable? table)
    {
        var v = new Ctx(layout, table);
        if (doc.Schema != SimDocument.SchemaName) v.Err("file", "", "schema", $"schema must be \"{SimDocument.SchemaName}\"");
        if (doc.Version > SimDocument.CurrentVersion) v.Err("file", "", "version", $"version {doc.Version} is newer than this reader ({SimDocument.CurrentVersion})");
        if (layout is null)
        {
            v.Err("file", "", "processor", "no I/O layout for this project, so no address can be checked");
            return v;
        }
        if (!SimIoLayout.TryCreate(doc.Processor, null, out _, out var perr)) v.Err("file", "", "processor", perr!);
        else if (!string.Equals(doc.Processor.Trim(), layout.Catalog, StringComparison.OrdinalIgnoreCase))
            v.Err("file", "", "processor", $"the sim file says {doc.Processor} but the project controller is {layout.Catalog}; re-check the sim for the new controller");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        void Id(string kind, string id)
        {
            if (string.IsNullOrWhiteSpace(id)) v.Err(kind, "(no id)", "id", "id is required");
            else if (!ids.Add(id)) v.Err(kind, id, "id", "id is used more than once");
        }

        foreach (var d in doc.Devices)
        {
            Id("device", d.Id);
            switch (d)
            {
                case CylinderDevice c: Cylinder(v, c); break;
                case MotorDevice m:
                    v.Out(m, "runOutput", m.RunOutput, true);
                    v.InBit(m, "auxInput", m.AuxInput, true, owner: true);
                    v.Ms(m, "startMs", m.StartMs, false); v.Ms(m, "stopMs", m.StopMs, false);
                    break;
                case ConveyorDevice cv:
                    v.Out(cv, "runOutput", cv.RunOutput, true);
                    v.InBit(cv, "partPresentInput", cv.PartPresentInput, true, owner: true);
                    v.Ms(cv, "travelMs", cv.TravelMs, true);
                    if (cv.PartSource != "manual") v.Err(cv, "partSource", "v1 supports partSource \"manual\" only");
                    break;
                case PushbuttonDevice pb:
                    v.InBit(pb, "input", pb.Input, true, owner: true);
                    if (pb.Kind is not ("momentary" or "maintained")) v.Err(pb, "kind", "kind is momentary or maintained");
                    if (pb.Kind == "momentary") v.Ms(pb, "pulseMs", pb.PulseMs, true);
                    break;
                case SelectorDevice s: Selector(v, s); break;
                case GenericDevice g: Generic(v, g); break;
                case AnalogDevice a: Analog(v, a); break;
            }
        }

        for (int r = 0; r < doc.Rules.Count; r++)
        {
            var rule = doc.Rules[r];
            Id("rule", rule.Id);
            if (rule.Combine is not ("all" or "any")) v.Err("rule", rule.Id, "combine", "combine is all or any");
            if (rule.When.Count == 0) v.Err("rule", rule.Id, "when", "a rule needs at least one WHEN condition");
            if (rule.Then.Count == 0) v.Err("rule", rule.Id, "then", "a rule needs at least one THEN action");
            for (int i = 0; i < rule.When.Count; i++) v.Condition("rule", rule.Id, $"when[{i}]", rule.When[i]);
            for (int i = 0; i < rule.Then.Count; i++)
            {
                var a = rule.Then[i];
                string act = string.IsNullOrEmpty(a.Action) ? "follow" : a.Action;
                if (act is not ("follow" or "latch" or "unlatch")) { v.Err("rule", rule.Id, $"then[{i}].action", "action is follow, latch or unlatch"); continue; }
                if (v.TryInBit("rule", rule.Id, $"then[{i}].address", a.Address, out var addr) && rule.Enabled)
                    v.AddWriter(addr, act == "follow" ? WriterKind.Follow : WriterKind.Latch, $"rule {rule.Id}");
            }
        }

        foreach (var f in doc.Faults)
        {
            Id("fault", f.Id);
            if (Array.IndexOf(FaultModesPendingManual, f.Mode) >= 0)
            { v.Err("fault", f.Id, "mode", $"{f.Mode} is not in v1: how the controller reports an analog over-range or open wire is not confirmed from the manual yet"); continue; }
            if (f.Mode == "master")
            { if (doc.Faults.Count(x => x.Mode == "master") > 1) v.Err("fault", f.Id, "mode", "only one master fault-enable per sim"); continue; }
            if (Array.IndexOf(FaultModes, f.Mode) < 0) { v.Err("fault", f.Id, "mode", "mode is stuckOn, stuckOff, chatter, deviceJam or stuckAt"); continue; }
            switch (f.Mode)
            {
                case "stuckOn": case "stuckOff": case "chatter":
                    v.TryInBit("fault", f.Id, "target", f.Target, out _);
                    if (f.Mode == "chatter")
                    {
                        if (f.PeriodMs is not int p || p <= 0 || p > MaxMs) v.Err("fault", f.Id, "periodMs", $"chatter needs periodMs from 1 to {MaxMs}");
                    }
                    break;
                case "stuckAt":
                    if (v.TryInWord("fault", f.Id, "target", f.Target, out var aw) && v.RangeKnownForWrite("fault", f.Id, "target", aw))
                    {
                        if (f.Value is not double val) v.Err("fault", f.Id, "value", "stuckAt needs a raw value");
                        else v.RawRange("fault", f.Id, "value", aw, val);
                    }
                    break;
                case "deviceJam":
                    var dev = doc.Devices.FirstOrDefault(d => d.Id == f.Target);
                    if (dev is null) v.Err("fault", f.Id, "target", $"no device with id {f.Target}");
                    else if (dev is not (CylinderDevice or MotorDevice or ConveyorDevice or GenericDevice))
                        v.Err("fault", f.Id, "target", $"{dev.TypeName} devices cannot jam (use stuckOn, stuckOff or stuckAt)");
                    break;
            }
        }
        foreach (var g in doc.Faults.Where(f => f.Enabled).GroupBy(f => (f.Target ?? "").Trim().ToUpperInvariant()).Where(g => g.Key.Length > 0 && g.Count() > 1))
            v.Warn("fault", string.Join(", ", g.Select(f => f.Id)), "target", $"{g.Count()} enabled faults on {g.Key}; stuckOff wins over stuckOn, otherwise the last one in the list wins");

        Operator(v, doc);
        Hmi(v, doc);
        v.CheckWriters();
        return v;
    }

    public static bool HasErrors(IEnumerable<SimIssue> issues) => issues.Any(i => i.Severity == SimSeverity.Error);

    /// <summary>
    /// Spec 9: after a controller change, list the items whose addresses no longer exist and disable them
    /// (never silently drop). Returns the ids that were disabled.
    /// </summary>
    public static List<string> DisableMissingPoints(SimDocument doc, SimIoLayout layout, ISimTable? table)
    {
        var bad = Validate(doc, layout, table)
            .Where(i => i.Severity == SimSeverity.Error && i.MissingPoint)
            .Select(i => i.ItemId).ToHashSet();
        var done = new List<string>();
        foreach (var d in doc.Devices) if (bad.Contains(d.Id) && d.Enabled) { d.Enabled = false; done.Add(d.Id); }
        foreach (var r in doc.Rules) if (bad.Contains(r.Id) && r.Enabled) { r.Enabled = false; done.Add(r.Id); }
        foreach (var f in doc.Faults) if (bad.Contains(f.Id) && f.Enabled) { f.Enabled = false; done.Add(f.Id); }
        return done;
    }

    private static void Cylinder(Ctx v, CylinderDevice c)
    {
        v.Out(c, "extendOutput", c.ExtendOutput, true);
        if (c.Solenoid == "double") v.Out(c, "retractOutput", c.RetractOutput, true);
        else if (c.Solenoid == "single") { if (!string.IsNullOrWhiteSpace(c.RetractOutput)) v.Warn(c, "retractOutput", "single solenoid (spring return) ignores retractOutput"); }
        else v.Err(c, "solenoid", "solenoid is single or double");
        if (string.IsNullOrWhiteSpace(c.ExtendedSensor) && string.IsNullOrWhiteSpace(c.RetractedSensor))
            v.Warn(c, "extendedSensor", "no end-of-stroke sensor, so the PLC cannot see this cylinder");
        if (!string.IsNullOrWhiteSpace(c.ExtendedSensor)) v.InBit(c, "extendedSensor", c.ExtendedSensor, true, owner: true);
        if (!string.IsNullOrWhiteSpace(c.RetractedSensor)) v.InBit(c, "retractedSensor", c.RetractedSensor, true, owner: true);
        v.Ms(c, "extendMs", c.ExtendMs, true); v.Ms(c, "retractMs", c.RetractMs, true);
        if (c.BothOutputsOn is not ("hold" or "extend" or "retract")) v.Err(c, "bothOutputsOn", "bothOutputsOn is hold, extend or retract");
        if (c.Initial is not ("retracted" or "extended")) v.Err(c, "initial", "initial is retracted or extended");
    }

    private static void Selector(Ctx v, SelectorDevice s)
    {
        if (s.Positions.Count < 2) v.Err(s, "positions", "a selector needs at least two positions");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var bits = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < s.Positions.Count; i++)
        {
            var p = s.Positions[i];
            if (string.IsNullOrWhiteSpace(p.Name) || !names.Add(p.Name)) v.Err(s, $"positions[{i}].name", "position names must be unique and not empty");
            foreach (var a in p.Inputs.Keys)
                if (v.TryInBit("device", s.Id, $"positions[{i}].inputs", a, out var addr) && bits.Add(addr.Text) && s.Enabled)
                    v.AddWriter(addr, WriterKind.Device, $"device {s.Id}");
        }
        if (!names.Contains(s.Initial)) v.Err(s, "initial", $"initial position \"{s.Initial}\" is not one of the positions");
    }


    /// <summary>HMI simulation whitelist and buttons. I: and O: points are refused here
    /// (those stay on devices). An empty whitelist is valid and refuses every write. Button
    /// addresses must be on the whitelist.</summary>
    private static void Hmi(Ctx v, SimDocument doc)
    {
        var list = doc.HmiWhitelist ?? new List<string>();
        for (int i = 0; i < list.Count; i++)
        {
            string e = list[i] ?? "";
            if (!HmiSimulation.TryParse(e, out _, out _, out _, out _))
                v.Err("hmi", "whitelist " + (i + 1), "hmiWhitelist", "hmiWhitelist entry is a data-file address or bit range (for example B3:70/0-7)");
            else if (HmiSimulation.LooksLikeFieldIo(e))
                v.Err("hmi", "whitelist " + (i + 1), "hmiWhitelist", "hmiWhitelist is for data-file addresses (HMI simulation), not I: or O: points");
        }
        var buttons = doc.HmiButtons ?? new List<SimHmiButton>();
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = buttons[i];
            string id = "button " + (i + 1);
            if (string.IsNullOrWhiteSpace(b.Label)) v.Err("hmi", id, "label", "HMI simulation button needs a label");
            if (string.IsNullOrWhiteSpace(b.Address) || !HmiSimulation.TryParse(b.Address, out _, out _, out _, out _))
                v.Err("hmi", id, "address", "HMI simulation button needs a data-file address");
            else if (HmiSimulation.LooksLikeFieldIo(b.Address))
                v.Err("hmi", id, "address", "HMI simulation buttons write data-file addresses through /hmi/write, not I: or O: points");
            else if (!HmiSimulation.Allows(list, b.Address))
                v.Err("hmi", id, "address", b.Address + " is not on the HMI simulation whitelist");
        }
        if (buttons.Count > 0)
            v.Warn("hmi", "buttons", "hmiButtons", $"{buttons.Count} HMI simulation button(s) show on the Operator Station panel. {StationOnlyInputs} HMI controls belong in the HMI (Studio 500 View).");
    }

    /// <summary>Operator Station entries (storage only). The devices they point at own the I: points, so the
    /// one-writer rule is already applied to them; this checks the layout and that each device fits its kind.</summary>
    /// <summary> rule text used by the Operator Station warnings.</summary>
    public const string StationOnlyInputs = "The Operator Station shows only hard-wired PLC inputs the operator works (E-stop, cycle start, key reset, mode or selector switches).";

    private static void Operator(Ctx v, SimDocument doc)
    {
        var st = doc.OperatorStation;
        if (st is null) return;
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < st.Items.Count; i++)
        {
            var it = st.Items[i];
            string id = (it.Kind == SimOperator.Pilot ? "pilot " : it.Kind == SimOperator.Readout ? "readout " : "control ") + (i + 1);
            if (Array.IndexOf(SimOperator.Kinds, it.Kind) < 0)
            { v.Err("operator", id, "kind", "kind is momentary, maintained, estop, selector2, selector3, selector, pilot, cosmetic or readout"); continue; }
            // Operator panel (17 Dec 2026): cosmetic panel items are drawn only. No device, no output, so they can never write I:.
            if (it.Kind == SimOperator.Cosmetic)
            {
                if (!string.IsNullOrWhiteSpace(it.Device)) v.Err("operator", id, "device", "a cosmetic panel item has no device (no PLC I/O)");
                if (!string.IsNullOrWhiteSpace(it.Output)) v.Err("operator", id, "output", "a cosmetic panel item has no output (no PLC I/O)");
                if (it.Style is not null && Array.IndexOf(SimOperator.CosmeticStyles, it.Style) < 0)
                    v.Err("operator", id, "style", "cosmetic style is control_power, label or safety_module");
                continue;
            }
            if (it.Style is not null && !(it.Kind == SimOperator.Momentary && it.Style == SimOperator.StyleOptoTouch) && !(it.Kind == SimOperator.EStop))
                v.Warn("operator", id, "style", $"style {it.Style} is not used by a {it.Kind} control; the standard look is drawn");
            if (it.Kind == SimOperator.Pilot)
            {
                if (!string.IsNullOrWhiteSpace(it.Device)) v.Err("operator", id, "device", "a pilot light shows an O: bit or a B: bit; it has no device and writes nothing");
                if (string.IsNullOrWhiteSpace(it.Output)) v.Err("operator", id, "output", "a pilot light needs an O: bit or a B: bit");
                else if (!SimAddress.TryResolve(it.Output, v.Layout!, v.Table, out var a, out var e)) v.Missing("operator", id, "output", e!);
                else if (!SimOperator.IsPilotAddress(a)) v.Err("operator", id, "output", $"{a.Text} must be an O: bit or a B: bit (a pilot light shows what the PLC drives or a binary bit)");
                if (it.Color is not null && Array.IndexOf(SimOperator.PilotColors, it.Color) < 0) v.Err("operator", id, "color", "color is green, red, amber, white or blue");
                v.Warn("operator", id, "kind", StationOnlyInputs + " A pilot light is a PLC output; show it in the HMI or read it in the device list.");
                continue;
            }
            // Numeric readout: read-only N: word, no device.
            if (it.Kind == SimOperator.Readout)
            {
                if (!string.IsNullOrWhiteSpace(it.Device)) v.Err("operator", id, "device", "a numeric readout shows an N: word; it has no device and writes nothing");
                if (string.IsNullOrWhiteSpace(it.Output)) v.Err("operator", id, "output", "a numeric readout needs an N: word");
                else if (!SimAddress.TryResolve(it.Output, v.Layout!, v.Table, out var a, out var e)) v.Missing("operator", id, "output", e!);
                else if (!SimOperator.IsReadoutAddress(a)) v.Err("operator", id, "output", $"{a.Text} must be an N: word (a numeric readout shows an integer word)");
                if (it.Color is not null && Array.IndexOf(SimOperator.PilotColors, it.Color) < 0) v.Err("operator", id, "color", "color is green, red, amber, white or blue");
                continue;
            }
            if (!string.IsNullOrWhiteSpace(it.Output)) v.Err("operator", id, "output", "only a pilot light or a numeric readout has an output");
            if (it.HoldTimeMs is int hold && (it.Kind != SimOperator.Momentary || Array.IndexOf(SimOperator.HoldTimeChoices, hold) < 0))
                v.Err("operator", id, "holdTimeMs", it.Kind != SimOperator.Momentary ? "only a momentary pushbutton has a hold time"
                    : "hold time is " + string.Join(", ", SimOperator.HoldTimeChoices) + " ms");
            if (string.IsNullOrWhiteSpace(it.Device)) { v.Err("operator", id, "device", "pick the pushbutton or selector device this control drives"); continue; }
            var dev = doc.Devices.FirstOrDefault(d => d.Id == it.Device);
            if (dev is null) { v.Err("operator", id, "device", $"no device with id {it.Device}"); continue; }
            if (seen.TryGetValue(dev.Id, out var other)) { v.Err("operator", id, "device", $"device {dev.Id} is already on the station as {other}; one control per device"); continue; }
            seen[dev.Id] = id;
            if (SimOperator.Mismatch(it.Kind, dev) is { } why) v.Err("operator", id, "kind", why);
            if (!dev.Enabled) v.Warn("operator", id, "device", $"device {dev.Id} is disabled, so this control is greyed and writes nothing");
            foreach (var a in SimOperator.Inputs(dev))
                if (a.Length > 0 && !SimOperator.IsHardWiredInput(a))
                    v.Err("operator", id, "device", $"{a} is not a hard-wired I: input. {StationOnlyInputs} HMI bits belong in the HMI.");
            // (station A example): a toggle in a named station group is a deliberate presence input, no sensor warning.
            if (string.IsNullOrWhiteSpace(it.Group) && SimOperator.Classify(dev.Name, it.Label) == SimOperator.InputClass.Machine)
                v.Warn("operator", id, "device", $"{dev.Name} reads like a machine sensor or cylinder switch. {StationOnlyInputs} Drive sensors from sim rules instead.");
            if (dev is SelectorDevice sd && SimOperator.DuplicatePatterns(sd) is { Count: > 0 } dup)
                v.Warn("operator", id, "positions", "two positions write the same input pattern, so the PLC cannot tell them apart: " + string.Join("; ", dup));
        }
    }

    private static void Generic(Ctx v, GenericDevice g)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var bits = new HashSet<string>(StringComparer.Ordinal);
        if (g.States.Count == 0) v.Err(g, "states", "a generic device needs at least one state");
        for (int i = 0; i < g.States.Count; i++)
        {
            var st = g.States[i];
            if (string.IsNullOrWhiteSpace(st.Name)) v.Err(g, $"states[{i}].name", "state name is required");
            else if (!names.Add(st.Name)) v.Err(g, $"states[{i}].name", $"duplicate state name \"{st.Name}\"");
            for (int k = 0; k < st.Set.Count; k++)
            {
                var set = st.Set[k];
                if (set.Value is not (0 or 1)) v.Err(g, $"states[{i}].set[{k}].value", "value is 0 or 1");
                if (v.TryInBit("device", g.Id, $"states[{i}].set[{k}].address", set.Address, out var addr) && bits.Add(addr.Text) && g.Enabled)
                    v.AddWriter(addr, WriterKind.Device, $"device {g.Id}");
            }
        }
        if (!names.Contains(g.InitialState)) v.Err(g, "initialState", $"initial state \"{g.InitialState}\" does not exist");
        for (int i = 0; i < g.Transitions.Count; i++)
        {
            var t = g.Transitions[i];
            if (!names.Contains(t.From)) v.Err(g, $"transitions[{i}].from", $"state \"{t.From}\" does not exist");
            if (!names.Contains(t.To)) v.Err(g, $"transitions[{i}].to", $"state \"{t.To}\" does not exist");
            v.Ms(g, $"transitions[{i}].delayMs", t.DelayMs, false);
            v.Condition("device", g.Id, $"transitions[{i}].when", t.When);
        }
    }

    private static void Analog(Ctx v, AnalogDevice a)
    {
        if (!v.TryInWord("device", a.Id, "input", a.Input, out var aw)) return;
        if (a.Enabled) v.AddWriter(aw, WriterKind.Device, $"device {a.Id}");
        v.RangeKnownForWrite("device", a.Id, "input", aw, a.Enabled);
        switch (a.Mode)
        {
            case "constant": v.RawRange("device", a.Id, "value", aw, a.Value); break;
            case "ramp":
                v.RawRange("device", a.Id, "value", aw, a.Value); v.RawRange("device", a.Id, "target", aw, a.Target);
                v.Ms(a, "rampMs", a.RampMs, true);
                break;
            case "follow":
                if (string.IsNullOrWhiteSpace(a.Source)) { v.Err(a, "source", "follow needs an analog output word"); break; }
                if (!SimAddress.TryResolve(a.Source, v.Layout!, v.Table, out var src, out var e)) v.Missing("device", a.Id, "source", e!);
                else if (src.Kind != SimAddrKind.OutputWord) v.Err(a, "source", $"{src.Text} is not an analog output word (O:s.w)");
                if (!double.IsFinite(a.Scale) || !double.IsFinite(a.Offset)) v.Err(a, "scale", "scale and offset must be numbers");
                v.Ms(a, "lagMs", a.LagMs, false);
                break;
            case "sensor":
                if (!(a.EuMax > a.EuMin)) v.Err(a, "euMax", "euMax must be greater than euMin");
                else if (a.Eu < a.EuMin || a.Eu > a.EuMax) v.Warn(a, "eu", $"{a.Eu} is outside {a.EuMin} to {a.EuMax}; it will be clamped");
                break;
            default: v.Err(a, "mode", "mode is constant, ramp, follow or sensor"); break;
        }
    }

    internal enum WriterKind { Device, Follow, Latch }

    internal sealed class Ctx
    {
        public readonly List<SimIssue> Issues = new();
        public readonly SimIoLayout? Layout;
        public readonly ISimTable? Table;
        private readonly Dictionary<string, List<(WriterKind Kind, string Who)>> _writers = new(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, List<(WriterKind Kind, string Who)>> Writers => _writers;
        public Ctx(SimIoLayout? layout, ISimTable? table) { Layout = layout; Table = table; }

        public void Err(string kind, string id, string field, string msg) => Issues.Add(new(SimSeverity.Error, kind, id, field, msg));
        /// <summary>An address that does not exist on this controller and I/O config (spec 9: disable the row, never drop it).</summary>
        public void Missing(string kind, string id, string field, string msg) => Issues.Add(new(SimSeverity.Error, kind, id, field, msg, true));
        public void Warn(string kind, string id, string field, string msg) => Issues.Add(new(SimSeverity.Warning, kind, id, field, msg));
        public void Err(SimDevice d, string field, string msg) => Err("device", d.Id, field, msg);
        public void Warn(SimDevice d, string field, string msg) => Warn("device", d.Id, field, msg);

        public void Ms(SimDevice d, string field, int ms, bool positive)
        {
            if (ms < (positive ? 1 : 0) || ms > MaxMs) Err(d, field, $"{field} must be {(positive ? 1 : 0)} to {MaxMs} ms");
        }

        public void Out(SimDevice d, string field, string? text, bool required)
        {
            if (string.IsNullOrWhiteSpace(text)) { if (required) Err(d, field, "an output address is required"); return; }
            if (!SimAddress.TryResolve(text, Layout!, Table, out var a, out var e)) { Missing("device", d.Id, field, e!); return; }
            if (a.Kind != SimAddrKind.OutputBit) Err(d, field, $"{a.Text} must be an O: bit (device outputs are what the PLC drives)");
        }

        public void InBit(SimDevice d, string field, string? text, bool required, bool owner)
        {
            if (string.IsNullOrWhiteSpace(text)) { if (required) Err(d, field, "an input address is required"); return; }
            if (TryInBit("device", d.Id, field, text, out var a) && owner && d.Enabled) AddWriter(a, WriterKind.Device, $"device {d.Id}");
        }

        public bool TryInBit(string kind, string id, string field, string? text, out SimAddr a)
        {
            if (!SimAddress.TryResolve(text, Layout!, Table, out a, out var e)) { Missing(kind, id, field, e!); return false; }
            if (a.Kind != SimAddrKind.InputBit) { Err(kind, id, field, $"{a.Text} must be an I: bit (the sim writes field inputs only)"); return false; }
            return true;
        }

        public bool TryInWord(string kind, string id, string field, string? text, out SimAddr a)
        {
            if (!SimAddress.TryResolve(text, Layout!, Table, out a, out var e)) { Missing(kind, id, field, e!); return false; }
            if (a.Kind != SimAddrKind.InputWord) { Err(kind, id, field, $"{a.Text} must be an analog I: word, for example I:0.4"); return false; }
            return true;
        }

        /// <summary>The sim never drives an analog word whose range is unknown (IoWord.RangeKnown false, for example a
        /// 1762-IT4 channel). Error for anything that can write it; a disabled device only gets a warning.</summary>
        public bool RangeKnownForWrite(string kind, string id, string field, SimAddr a, bool enabled = true)
        {
            var w = Layout!.Inputs[a.FlatWord];
            if (w.RangeKnown) return true;
            string msg = $"{a.Text} range unknown: {w.Label}. The sim will not drive it until the I/O config gives its raw range from the module manual";
            if (enabled) Err(kind, id, field, msg); else Warn(kind, id, field, msg + " (disabled, so nothing is written now)");
            return false;
        }

        public void RawRange(string kind, string id, string field, SimAddr a, double value)
        {
            var w = Layout!.Inputs[a.FlatWord];
            if (!w.RangeKnown) return; // reported once by RangeKnownForWrite
            if (w.RawMax < w.RawMin) { Err(kind, id, field, $"{w.Label}: raw range is inverted (rawMin {w.RawMin}, rawMax {w.RawMax}); fix it in the I/O config"); return; }
            if (!double.IsFinite(value)) Err(kind, id, field, "value must be a number");
            else if (value < w.RawMin || value > w.RawMax) Warn(kind, id, field, $"{value} is outside the {a.Text} raw range {w.RawMin} to {w.RawMax}; it will be clamped");
        }

        public void Condition(string kind, string id, string field, SimCondition c)
        {
            string op = c.Op;
            bool bitOp = Array.IndexOf(BitOps, op) >= 0, wordOp = Array.IndexOf(WordOps, op) >= 0;
            if (!bitOp && !wordOp) { Err(kind, id, field + ".is", "is: on, off, rising, falling, above, below or between"); return; }
            if (!SimAddress.TryResolve(c.Address, Layout!, Table, out var a, out var e)) { Missing(kind, id, field + ".address", e!); return; }
            if (bitOp && !a.IsBit) Err(kind, id, field + ".address", $"{a.Text} is a word; {op} needs a bit");
            if (wordOp && !a.IsWord) Err(kind, id, field + ".address", $"{a.Text} is a bit; {op} needs a word (I:0.4, N7:0, T4:0.ACC)");
            if (c.ForMs is int f)
            {
                if (op is "rising" or "falling") Err(kind, id, field + ".forMs", "forMs is for on, off, above, below and between, not for edges");
                else if (f < 0 || f > MaxMs) Err(kind, id, field + ".forMs", $"forMs must be 0 to {MaxMs}");
            }
            if (wordOp)
            {
                if (c.Value is null) Err(kind, id, field + ".value", $"{op} needs a value");
                if (op == "between" && (c.High is null || c.Value is double lo && c.High < lo)) Err(kind, id, field + ".high", "between needs high, at least value");
                if (c.Deadband is double db && (db < 0 || !double.IsFinite(db))) Err(kind, id, field + ".deadband", "deadband must be 0 or more");
            }
        }

        public void AddWriter(SimAddr a, WriterKind kind, string who)
        {
            if (!_writers.TryGetValue(a.Text, out var list)) _writers[a.Text] = list = new();
            list.Add((kind, who));
        }

        /// <summary>
        /// One writer per input (spec 6, 7.3): an I: bit has either one device or follow rule, or any number of
        /// latch/unlatch rules, never a mix. An analog word has one device. Faults are the only override.
        /// </summary>
        public void CheckWriters()
        {
            foreach (var (addr, list) in _writers)
            {
                int solid = list.Count(w => w.Kind != WriterKind.Latch);
                int latch = list.Count - solid;
                if (solid > 1 || solid == 1 && latch > 0)
                {
                    string who = string.Join(", ", list.Select(w => w.Who + (w.Kind == WriterKind.Latch ? " (latch/unlatch)" : w.Kind == WriterKind.Follow ? " (follow)" : "")));
                    foreach (var w in list)
                    {
                        var parts = w.Who.Split(' ', 2);
                        Err(parts[0], parts[1], "", $"{addr} has more than one writer: {who}. One device or follow rule per input, or only latch/unlatch rules");
                    }
                }
            }
        }
    }
}
