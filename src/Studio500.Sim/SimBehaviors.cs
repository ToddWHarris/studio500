// Copyright (c) Bartlow Enterprises. All rights reserved.
// "Add input behavior" (Dec 2026: "a human can build and edit the simulator program ... and it needs to be intuitive").
// A person picks one input from the program's real I/O (embedded and expansion slots) and says in plain words what drives it:
// a manual switch, an input that follows a PLC bit or output (with delays), a blinking timer, a one-shot pulse after a trigger,
// or a PLC step number. This class turns that choice into the ordinary devices and rules of the sim (the engine is unchanged),
// remembers the choice in SimDocument.Behaviors so it can be edited again, and explains every problem in plain language.
// No JSON is typed by the person. Nothing here talks to a PLC or an emulator.
using Studio500.Sim.Contracts;

namespace Studio500.Sim;

/// <summary>What one input behavior is. Stored in the sim file; the devices and rules it made are listed in Items.</summary>
public sealed class SimBehavior
{
    /// <summary>bh1, bh2 ... Also the id prefix of the generated devices and rules.</summary>
    public string Id { get; set; } = "";
    /// <summary>manual, follow, blink, pulse or step.</summary>
    public string Kind { get; set; } = "manual";
    /// <summary>The input this behavior drives, for example I:1/3 (slot 1) or I:0/5. One driver per input.</summary>
    public string Input { get; set; } = "";
    /// <summary>Optional short name shown in lists. Empty = made from the choice.</summary>
    public string? Label { get; set; }
    /// <summary>follow, pulse: the PLC bit that triggers it (an O: output, an I: input or a documented B/T/C bit). blink: optional "only while" bit.</summary>
    public string? Source { get; set; }
    /// <summary>follow, blink-while: act when the source is OFF instead of ON. manual: normally closed contact (reads 1 until pressed).</summary>
    public bool Invert { get; set; }
    /// <summary>follow, pulse, step: wait this long after the trigger before the input turns on (0 = at once).</summary>
    public int DelayOnMs { get; set; }
    /// <summary>follow: wait this long after the trigger drops before the input turns off (0 = at once).</summary>
    public int DelayOffMs { get; set; }
    /// <summary>blink: how long the input stays on in each cycle.</summary>
    public int OnMs { get; set; } = 500;
    /// <summary>blink: how long the input stays off in each cycle.</summary>
    public int OffMs { get; set; } = 500;
    /// <summary>pulse: how long the input stays on. manual momentary: hold time.</summary>
    public int PulseMs { get; set; } = 500;
    /// <summary>manual: a press-and-release button instead of a switch that stays where you leave it.</summary>
    public bool Momentary { get; set; }
    /// <summary>manual: also put a control for it on the Operator Station.</summary>
    public bool OnStation { get; set; }
    /// <summary>step: the PLC step word (for example N7:10) and the number it must show for the input to be on.</summary>
    public string? StepWord { get; set; }
    public int StepValue { get; set; }
    /// <summary>Ids of the devices and rules this behavior generated (set by SimBehaviors.Apply).</summary>
    public List<string> Items { get; set; } = new();
}

public sealed record SimBehaviorKind(string Key, string Title, string Help);

/// <summary>Result of applying a behavior: Errors are plain sentences; when there are any, the document is unchanged.</summary>
public sealed record SimBehaviorResult(bool Ok, List<string> Errors, List<string> Warnings, SimBehavior? Behavior);

public static class SimBehaviors
{
    public static readonly SimBehaviorKind[] Kinds =
    {
        new("manual", "A switch I flip by hand", "The input stays on or off until you click it (or, for a pushbutton, only while you hold it). Optionally shown on the Operator Station."),
        new("follow", "Follows a PLC output or bit", "The input turns on when a PLC output or bit turns on, after a delay you choose, and off again when it turns off (also with a delay). Use it for a cylinder sensor or a clamp switch."),
        new("blink", "Blinks on a timer", "The input turns on and off by itself, for the on and off times you choose, optionally only while a PLC bit is on. Use it for a pulsing signal such as a counted sensor."),
        new("pulse", "One pulse after a trigger", "When a PLC bit turns on, wait a delay, then turn the input on for a set time and off again. Once per trigger."),
        new("step", "On while the PLC is on a step", "The input is on while a PLC step number (for example N7:10) equals the number you choose, after an optional delay."),
    };

    public const int MaxMs = SimValidator.MaxMs;
    public const int MinCycleMs = 20;

    public static SimBehaviorKind KindOf(string? key) => Kinds.FirstOrDefault(k => k.Key == key) ?? Kinds[0];

    /// <summary>A fresh behavior id: bh1, bh2 ... not used by any behavior, device, rule or fault.</summary>
    public static string NewId(SimDocument doc)
    {
        var used = doc.Devices.Select(x => x.Id).Concat(doc.Rules.Select(r => r.Id)).Concat(doc.Faults.Select(f => f.Id))
            .Concat((doc.Behaviors ?? new()).Select(b => b.Id)).ToHashSet(StringComparer.Ordinal);
        int n = 1; while (used.Contains("bh" + n) || used.Any(u => u.StartsWith("bh" + n + "-", StringComparison.Ordinal))) n++;
        return "bh" + n;
    }

    // ------------------------------------------------------------------ plain-language description

    static string Addr(SimIoLayout? L, string? a)
    {
        if (string.IsNullOrWhiteSpace(a)) return "(nothing picked)";
        string t = a.Trim().ToUpperInvariant();
        if (L is null || !SimAddress.TryResolve(t, L, null, out var r, out _)) return t;
        if (r.Kind is SimAddrKind.InputBit or SimAddrKind.OutputBit)
        {
            var (slot, _) = r.Letter == 'I' ? L.InputMap[r.FlatWord] : L.OutputMap[r.FlatWord];
            if (slot != 0) return $"{r.Text} (slot {slot} {L.Slot(slot)?.Catalog})";
        }
        return r.Text;
    }

    static string Ms(int ms) => ms == 0 ? "at once" : ms % 1000 == 0 ? $"after {ms / 1000} s" : $"after {ms} ms";
    static string Len(int ms) => ms % 1000 == 0 ? $"{ms / 1000} s" : $"{ms} ms";

    /// <summary>One plain sentence saying what the sim will do. Shown in the wizard as you type, and in the item list.</summary>
    public static string Describe(SimBehavior b, SimIoLayout? L = null, Func<string?, string?>? symbolOf = null)
    {
        string inp = Addr(L, b.Input);
        string? sym = symbolOf?.Invoke(b.Input);
        if (!string.IsNullOrWhiteSpace(sym)) inp += " " + sym;
        string src = Addr(L, b.Source);
        string on = b.Invert ? "off" : "on";
        switch (b.Kind)
        {
            case "manual":
                return b.Momentary
                    ? $"{inp} is a pushbutton: it reads {(b.Invert ? "0 while held and 1 otherwise" : "1 only while you hold it")} (hold time {Len(b.PulseMs)})." + (b.OnStation ? " It is on the Operator Station." : "")
                    : $"{inp} is a switch you flip by hand: it stays {(b.Invert ? "closed (1) until you open it" : "off until you turn it on")}." + (b.OnStation ? " It is on the Operator Station." : "");
            case "follow":
                string a = $"{inp} turns on {Ms(b.DelayOnMs)} when {src} is {on}";
                string o = b.DelayOffMs == 0 ? "and turns off at once when that stops" : $"and turns off {Ms(b.DelayOffMs)} when that stops";
                return $"{a}, {o}.";
            case "blink":
                string w = string.IsNullOrWhiteSpace(b.Source) ? "all the time" : $"only while {src} is {on}";
                return $"{inp} blinks {w}: on for {Len(b.OnMs)}, off for {Len(b.OffMs)}, repeating.";
            case "pulse":
                return $"When {src} is {on}, {inp} turns on {Ms(b.DelayOnMs)} and stays on for {Len(b.PulseMs)}, once per trigger.";
            case "step":
                return $"{inp} is on while {Addr(L, b.StepWord)} equals {b.StepValue}" + (b.DelayOnMs > 0 ? $", {Ms(b.DelayOnMs)}" : "") + ".";
            default: return $"{inp}: unknown behavior \"{b.Kind}\".";
        }
    }

    // ------------------------------------------------------------------ checking (plain sentences)

    /// <summary>Plain-language problems with a behavior before it is built. Empty = fine. Warnings are advice only.</summary>
    public static List<string> Check(SimBehavior b, SimDocument doc, SimIoLayout layout, ISimTable? table, List<string>? warnings = null)
    {
        var e = new List<string>();
        void Time(string what, int ms, bool allowZero)
        {
            if (ms < 0 || ms > MaxMs) e.Add($"{what} must be between 0 and {MaxMs} ms (10 minutes). You typed {ms} ms.");
            else if (!allowZero && ms == 0) e.Add($"{what} must be more than 0 ms.");
        }
        if (Kinds.All(k => k.Key != b.Kind)) { e.Add($"I do not know the behavior \"{b.Kind}\". Pick one of the choices in the list."); return e; }

        // the input
        SimAddr inp = default;
        if (string.IsNullOrWhiteSpace(b.Input)) e.Add("Pick the input this behavior drives. The list shows every input of the program, including the expansion modules.");
        else if (!SimAddress.TryResolve(b.Input, layout, table, out inp, out var ie))
            e.Add($"\"{b.Input}\" is not an address this program has: {PlainReason(ie)} Pick an input from the list.");
        else if (inp.Kind != SimAddrKind.InputBit)
            e.Add(inp.Kind == SimAddrKind.OutputBit
                ? $"{inp.Text} is an output: the PLC drives it, the sim cannot. Pick an input (an I: address)."
                : $"{inp.Text} is not a single input bit. Pick an input bit (an I: address such as I:0/5 or I:1/3).");
        else
        {
            string? other = OtherDriver(doc, inp, b.Id, layout, table);
            if (other is not null) e.Add($"{inp.Text} is already driven by {other}. An input can have only one driver. Remove that one first, or pick another input.");
        }

        bool needSource = b.Kind is "follow" or "pulse";
        if (needSource || (b.Kind == "blink" && !string.IsNullOrWhiteSpace(b.Source)))
        {
            if (string.IsNullOrWhiteSpace(b.Source)) e.Add(b.Kind == "pulse" ? "Pick the trigger: the PLC bit whose turning on starts the pulse." : "Pick the PLC output or bit this input follows.");
            else if (!SimAddress.TryResolve(b.Source, layout, table, out var s, out var se)) e.Add($"\"{b.Source}\" is not an address this program has: {PlainReason(se)} Pick one from the list.");
            else if (!s.IsBit) e.Add($"{s.Text} is a number, not a single bit. Pick a bit (for example O:0/3 or B3:17/8), or use \"On while the PLC is on a step\" for a number.");
            else if (s.Kind == SimAddrKind.InputBit && inp.Kind == SimAddrKind.InputBit && s.FlatWord == inp.FlatWord && s.Bit == inp.Bit)
                e.Add("An input cannot follow itself. Pick a different bit.");
        }

        switch (b.Kind)
        {
            case "manual":
                if (b.Momentary) Time("The hold time", b.PulseMs, false);
                break;
            case "follow":
                Time("The delay before turning on", b.DelayOnMs, true); Time("The delay before turning off", b.DelayOffMs, true);
                break;
            case "blink":
                Time("The on time", b.OnMs, false); Time("The off time", b.OffMs, false);
                if (b.OnMs is > 0 and < MinCycleMs || b.OffMs is > 0 and < MinCycleMs) e.Add($"The on and off times must be at least {MinCycleMs} ms each; the PLC cannot see anything faster.");
                break;
            case "pulse":
                Time("The delay before the pulse", b.DelayOnMs, true); Time("The pulse length", b.PulseMs, false);
                if (b.PulseMs is > 0 and < MinCycleMs) e.Add($"The pulse must be at least {MinCycleMs} ms long; the PLC cannot see anything shorter.");
                break;
            case "step":
                Time("The delay", b.DelayOnMs, true);
                if (string.IsNullOrWhiteSpace(b.StepWord)) e.Add("Pick the PLC step word (for example N7:10).");
                else if (!SimAddress.TryResolve(b.StepWord, layout, table, out var w, out var we)) e.Add($"\"{b.StepWord}\" is not an address this program has: {PlainReason(we)}");
                else if (!w.IsWord || w.Kind is SimAddrKind.InputWord or SimAddrKind.OutputWord) e.Add($"{w.Text} is not a PLC data-table number. Pick a step word such as N7:10.");
                break;
        }
        return e;
    }

    static string PlainReason(string? r)
    {
        if (string.IsNullOrWhiteSpace(r)) return "";
        r = r.Trim();
        return char.ToUpperInvariant(r[0]) + r[1..] + (r.EndsWith('.') ? "" : ".");
    }

    /// <summary>Name of whatever else already writes this input (another behavior, a device or a rule), or null.</summary>
    static string? OtherDriver(SimDocument doc, SimAddr inp, string ownId, SimIoLayout layout, ISimTable? table)
    {
        var own = doc.Behaviors?.FirstOrDefault(x => x.Id == ownId)?.Items.ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>();
        var writers = SimValidator.InputWriters(doc, layout, table);
        if (!writers.TryGetValue(inp.Text, out var ws)) return null;
        var others = ws.Where(w => { var id = w.Who.Split(' ', 2).Last(); return !own.Contains(id); }).ToList();
        if (others.Count == 0) return null;
        return string.Join(" and ", others.Select(w => { var n = SimPicker.OwnerName(doc, w.Who); if (n.Length > 70) n = n[..67] + "..."; return "\"" + n + "\""; }).Distinct());
    }

    // ------------------------------------------------------------------ build

    /// <summary>
    /// Check, then (re)build the devices and rules of this behavior. An existing behavior with the same Id is replaced
    /// (its generated items are removed first). On any error nothing in the document changes.
    /// </summary>
    public static SimBehaviorResult Apply(SimDocument doc, SimBehavior spec, SimIoLayout layout, ISimTable? table)
    {
        var warnings = new List<string>();
        var b = Clone(spec);
        if (string.IsNullOrWhiteSpace(b.Id)) b.Id = NewId(doc);
        b.Input = Canon(b.Input, layout, table); b.Source = string.IsNullOrWhiteSpace(b.Source) ? null : Canon(b.Source, layout, table);
        if (!string.IsNullOrWhiteSpace(b.StepWord)) b.StepWord = Canon(b.StepWord, layout, table);
        var errors = Check(b, doc, layout, table, warnings);
        if (errors.Count > 0) return new SimBehaviorResult(false, errors, warnings, null);

        // work on a copy so a failure leaves the document alone
        var backup = SimJson.TryParse(SimJson.Serialize(doc), out _)!;
        RemoveItems(doc, b.Id);
        doc.Behaviors ??= new();
        var items = Generate(b, doc);
        b.Items = items;
        doc.Behaviors.Add(b);
        var issues = SimValidator.Validate(doc, layout, table).Where(i => i.Severity == SimSeverity.Error && items.Contains(i.ItemId)).ToList();
        if (issues.Count > 0)
        {
            Restore(doc, backup);
            return new SimBehaviorResult(false, issues.Select(i => PlainIssue(i, doc)).ToList(), warnings, null);
        }
        foreach (var w in SimValidator.Validate(doc, layout, table).Where(i => i.Severity == SimSeverity.Warning && items.Contains(i.ItemId))) warnings.Add(PlainIssue(w, doc));
        return new SimBehaviorResult(true, new(), warnings, b);
    }

    /// <summary>Remove a behavior and everything it generated (devices, rules, Operator Station control).</summary>
    public static bool Remove(SimDocument doc, string id)
    {
        var b = doc.Behaviors?.FirstOrDefault(x => x.Id == id);
        if (b is null) return false;
        RemoveItems(doc, id);
        return true;
    }

    /// <summary>The behavior that made this device or rule id, or null.</summary>
    public static SimBehavior? Owner(SimDocument doc, string itemId) => doc.Behaviors?.FirstOrDefault(x => x.Items.Contains(itemId));

    static void RemoveItems(SimDocument doc, string id)
    {
        var b = doc.Behaviors?.FirstOrDefault(x => x.Id == id);
        if (b is null) return;
        var items = b.Items.ToHashSet(StringComparer.Ordinal);
        doc.Devices.RemoveAll(d => items.Contains(d.Id));
        doc.Rules.RemoveAll(r => items.Contains(r.Id));
        doc.OperatorStation?.Items.RemoveAll(i => i.Device is not null && items.Contains(i.Device));
        doc.Behaviors!.Remove(b);
        if (doc.Behaviors.Count == 0) doc.Behaviors = null;
    }

    static void Restore(SimDocument doc, SimDocument backup)
    {
        doc.Devices = backup.Devices; doc.Rules = backup.Rules; doc.Faults = backup.Faults; doc.Behaviors = backup.Behaviors; doc.OperatorStation = backup.OperatorStation;
    }

    static SimBehavior Clone(SimBehavior b) => new()
    {
        Id = b.Id, Kind = b.Kind, Input = b.Input, Label = b.Label, Source = b.Source, Invert = b.Invert, DelayOnMs = b.DelayOnMs, DelayOffMs = b.DelayOffMs,
        OnMs = b.OnMs, OffMs = b.OffMs, PulseMs = b.PulseMs, Momentary = b.Momentary, OnStation = b.OnStation, StepWord = b.StepWord, StepValue = b.StepValue,
        Items = new List<string>(b.Items),
    };

    static string Canon(string? a, SimIoLayout layout, ISimTable? table)
        => SimAddress.TryResolve(a, layout, table, out var r, out _) ? r.Text : (a ?? "").Trim();

    static SimCondition C(string addr, string op, int forMs = 0) => new() { Address = addr, Is = op, ForMs = forMs > 0 ? forMs : null };

    static List<string> Generate(SimBehavior b, SimDocument doc)
    {
        var ids = new List<string>();
        string what = Describe(b);
        string head = string.IsNullOrWhiteSpace(b.Label) ? "" : b.Label + ". ";
        SimRule R(string suffix, string text, IEnumerable<SimCondition> when, string action, string combine = "all")
        {
            var r = new SimRule { Id = b.Id + "-" + suffix, Name = head + text, Combine = combine, When = when.ToList(), Then = { new SimAction { Address = b.Input, Action = action } } };
            doc.Rules.Add(r); ids.Add(r.Id); return r;
        }
        string on = b.Invert ? "off" : "on";
        switch (b.Kind)
        {
            case "manual":
            {
                var d = new PushbuttonDevice { Id = b.Id, Name = string.IsNullOrWhiteSpace(b.Label) ? what : b.Label, Input = b.Input, Kind = b.Momentary ? "momentary" : "maintained", NormallyClosed = b.Invert, PulseMs = b.PulseMs };
                doc.Devices.Add(d); ids.Add(d.Id);
                if (b.OnStation)
                {
                    doc.OperatorStation ??= new SimOperatorStation();
                    doc.OperatorStation.Items.Add(new SimOperatorItem { Kind = b.Momentary ? "momentary" : "maintained", Device = d.Id, Label = d.Name, HoldTimeMs = b.Momentary ? b.PulseMs : null });
                }
                break;
            }
            case "follow":
                if (b.DelayOffMs == 0)
                    R("a", what, new[] { C(b.Source!, on, b.DelayOnMs) }, "follow");
                else
                {
                    R("a", $"{what} (turn on)", new[] { C(b.Source!, on, b.DelayOnMs) }, "latch");
                    R("b", $"{what} (turn off)", new[] { C(b.Source!, b.Invert ? "on" : "off", b.DelayOffMs) }, "unlatch");
                }
                break;
            case "blink":
            {
                var whenOn = new List<SimCondition>(); var whenOff = new List<SimCondition>();
                if (!string.IsNullOrWhiteSpace(b.Source)) { whenOn.Add(C(b.Source!, on, b.OffMs)); whenOff.Add(C(b.Source!, on)); }
                whenOn.Add(C(b.Input, "off", b.OffMs)); whenOff.Add(C(b.Input, "on", b.OnMs));
                R("a", $"{what} (turn on)", whenOn, "latch");
                R("b", $"{what} (turn off)", whenOff, "unlatch");
                // when the "only while" bit drops, the input must not stay stuck on
                if (!string.IsNullOrWhiteSpace(b.Source)) R("c", $"{what} (stop when the trigger drops)", new[] { C(b.Source!, b.Invert ? "on" : "off", 100) }, "unlatch");
                break;
            }
            case "pulse":
                R("a", $"{what} (start)", new[] { C(b.Source!, on, b.DelayOnMs) }, "latch");
                R("b", $"{what} (end)", new[] { C(b.Input, "on", b.PulseMs) }, "unlatch");
                break;
            case "step":
                R("a", what, new[] { new SimCondition { Address = b.StepWord!, Is = "between", Value = b.StepValue, High = b.StepValue, ForMs = b.DelayOnMs > 0 ? b.DelayOnMs : null } }, "follow");
                break;
        }
        return ids;
    }

    // ------------------------------------------------------------------ plain-language problem text

    /// <summary>Turn one validator finding into a sentence a person can act on ("Rule X has no address picked" instead of "rule r1.when[0].address: address is empty").</summary>
    public static string PlainIssue(SimIssue i, SimDocument doc)
    {
        string name = i.ItemKind switch
        {
            "device" => doc.Devices.FirstOrDefault(d => d.Id == i.ItemId)?.Name,
            "rule" => doc.Rules.FirstOrDefault(r => r.Id == i.ItemId)?.Name,
            "fault" => doc.Faults.FirstOrDefault(f => f.Id == i.ItemId)?.Name,
            _ => null,
        } ?? i.ItemId;
        if (name.Length > 60) name = name[..57] + "...";
        string who = i.ItemKind == "file" ? "This sim file" : $"The {i.ItemKind} \"{name}\"";
        string m = i.Message;
        string field = i.Field;
        string row = "";
        var mm = System.Text.RegularExpressions.Regex.Match(field, @"^(when|then)\[(\d+)\]");
        if (mm.Success) row = $" ({(mm.Groups[1].Value == "when" ? "WHEN" : "THEN")} row {int.Parse(mm.Groups[2].Value) + 1})";
        if (m == "address is empty") return $"{who}{row} has no address picked yet. Pick one from the list.";
        if (m == "id is required") return $"{who} has no id. Give it one.";
        if (m == "id is used more than once") return $"{who} uses an id that another item already has. Ids must be different.";
        if (m.StartsWith("schema must be")) return "This file is not a Machine Sim file (the schema line is wrong).";
        if (m.StartsWith("version ") && m.Contains("newer")) return "This file was made by a newer Studio 500 than this one. Update Studio 500 to open it.";
        if (m.Contains("another writer") || m.Contains("written by") || m.Contains("one writer")) return $"{who}{row}: two things try to drive the same input. An input can have only one driver. {Cap(m)}";
        return $"{who}{row}: {Cap(m)}";
    }

    static string Cap(string m) { m = m.Trim(); if (m.Length == 0) return m; m = char.ToUpperInvariant(m[0]) + m[1..]; return m.EndsWith('.') ? m : m + "."; }
}
