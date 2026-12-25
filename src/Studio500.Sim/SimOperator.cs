// Copyright (c) Bartlow Enterprises. All rights reserved.
// Operator Station (9:59 AM: "a mockup operator control station to hold any select switches or push
// buttons that the Operator interacts with for operating the machine. This will reference the Inputs that are
// configured already"). Design agreed with the panel drives the existing /sim/device press and select
// endpoints; each control points at a pushbutton or selector device that owns its I: point (one writer per input);
// pilot lights are read-only O: bits. The .sim.json stores the layout only.
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Studio500.Sim.Contracts;

namespace Studio500.Sim;

public static class SimOperator
{
    public const string Momentary = "momentary", Maintained = "maintained", EStop = "estop", Selector2 = "selector2", Selector3 = "selector3", SelectorN = "selector", Pilot = "pilot";
    /// <summary>Operator panel (17 Dec 2026): a panel item that is drawn only. It has no device and no address, and the
    /// runtime panel never sends /sim/device for it. Always shown with the "no PLC I/O" badge.</summary>
    public const string Cosmetic = "cosmetic";
    /// <summary>Numeric readout (read-only): shows the signed value of an N: integer word in a numeric display box.
    /// No device. The address is kept in the item's Output field (the same field a pilot light uses for its bit).
    /// The runtime panel reads it with POST /data/read and never writes it.</summary>
    public const string Readout = "readout";
    public static readonly string[] Kinds = { Momentary, Maintained, EStop, Selector2, Selector3, SelectorN, Pilot, Cosmetic, Readout };
    /// <summary>Read-only station items (pilot light, numeric readout): no device, never written.</summary>
    public static bool IsReadOnlyIndicator(string kind) => kind == Pilot || kind == Readout;
    /// <summary>A pilot light may show an O: bit or a B: (binary) bit.</summary>
    public static bool IsPilotAddress(SimAddr a) => a.Kind == SimAddrKind.OutputBit || (a.Kind == SimAddrKind.TableBit && a.Letter == 'B');
    /// <summary>A numeric readout shows an N: (integer) word.</summary>
    public static bool IsReadoutAddress(SimAddr a) => a.Kind == SimAddrKind.TableWord && a.Letter == 'N';
    /// <summary>True when the station has an indicator the runtime must read with POST /data/read (a B: pilot or a readout).</summary>
    public static bool NeedsDataRead(IEnumerable<SimOperatorItem> items) => items.Any(i =>
        (i.Kind == Readout) || (i.Kind == Pilot && i.Output is { } o && o.TrimStart().StartsWith("B", StringComparison.OrdinalIgnoreCase)));
    /// <summary>Addresses to read with POST /data/read for the read-only indicators.</summary>
    public static List<string> DataReadAddresses(IEnumerable<SimOperatorCard> cards) => cards
        .Where(c => c.Kind == Readout || (c.Kind == Pilot && c.Addresses.Count == 1 && c.Addresses[0].TrimStart().StartsWith("B", StringComparison.OrdinalIgnoreCase)))
        .SelectMany(c => c.Addresses).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Parse POST /data/read. Keys are the addresses as requested (case-insensitive). Null when the reply is not ok.</summary>
    public static Dictionary<string, int>? ParseDataRead(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True) return null;
            if (!r.TryGetProperty("values", out var vals) || vals.ValueKind != JsonValueKind.Array) return null;
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in vals.EnumerateArray())
            {
                if (v.TryGetProperty("address", out var a) && a.GetString() is { } addr
                    && v.TryGetProperty("ok", out var vok) && vok.ValueKind == JsonValueKind.True
                    && v.TryGetProperty("value", out var vv) && vv.TryGetInt32(out int n))
                    map[addr.Trim()] = n;
            }
            return map;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Value of a read-only indicator address from the last /data/read. Null = not read.</summary>
    public static int? DataValue(IReadOnlyDictionary<string, int>? values, string? address) =>
        values is not null && address is { Length: > 0 } && values.TryGetValue(address.Trim(), out int v) ? v : null;
    /// <summary>Style "optotouch" on a momentary control: the single Banner OptoTouch START pad (panel photo).</summary>
    public const string StyleOptoTouch = "optotouch";
    /// <summary>Cosmetic styles: CONTROL POWER ON pushbutton, a small legend plate, the Schneider reader module.</summary>
    public const string StyleControlPower = "control_power", StyleLabel = "label", StyleSafetyModule = "safety_module";
    public static readonly string[] CosmeticStyles = { StyleControlPower, StyleLabel, StyleSafetyModule };
    public const string NoPlcIo = "no PLC I/O";
    public static bool IsCosmetic(string kind) => kind == Cosmetic;
    public static bool IsOptoTouch(string kind, string? style) => kind == Momentary && style == StyleOptoTouch;
    /// <summary>Kinds offered by "Add operator control" (2026: the Operator Station shows only
    /// hard-wired PLC inputs the operator works, so no pilot lights are added; old files with pilots still load).</summary>
    public static readonly string[] AddKinds = { Momentary, Maintained, EStop, SelectorN };
    /// <summary>A configurable selector has 2 to MaxPositions positions on 1 to MaxBits input bits.</summary>
    public const int MaxPositions = 8, MaxBits = 4;
    /// <summary>a stuckOff fault whose id starts with this is a "part missing" override (the PLC sees the input OFF whatever the
    /// toggle or a rule says; faults are composed last in SimModel.ComposeFaults). The Machine Sim window lists them live.</summary>
    public const string PartMissingPrefix = "miss-";
    public static bool IsPartMissing(SimFault f) => f.Id.StartsWith(PartMissingPrefix, StringComparison.Ordinal) && f.Mode == "stuckOff";

    /// <summary>The part-missing faults of a sim with the Operator Station group of the toggle that drives the same input
    /// (blank group = no toggle on the station). Order is the file order.</summary>
    public static List<(SimFault Fault, string Group, string Label)> PartMissing(SimDocument doc)
    {
        var res = new List<(SimFault, string, string)>();
        foreach (var f in doc.Faults)
        {
            if (!IsPartMissing(f)) continue;
            string group = f.Group ?? "";
            foreach (var it in group.Length > 0 ? new List<SimOperatorItem>() : (doc.OperatorStation?.Items ?? new()))
            {
                var dev = it.Device is null ? null : doc.Devices.FirstOrDefault(d => d.Id == it.Device);
                if (dev is not null && Inputs(dev).Any(a => SameInput(a, f.Target))) { group = it.Group ?? ""; break; }
            }
            res.Add((f, group, string.IsNullOrWhiteSpace(f.Name) ? f.Target : f.Name));
        }
        return res;
    }

    /// <summary>Fault injection: the fault-injection window rows. One row per input that has a stuckOff fault (id "miss-...") and/or a
    /// stuckOn fault (id "on-..."); label = the fault name without its trailing "(stuck ...)" so it reads "I:1.0/3 PART CYL EXT".
    /// Groups are listed like the Operator Station (station order from the station groups), then any others in file order.</summary>
    public sealed record FaultRow(string Target, string Group, string Label, string? OffId, string? OnId);

    public const string StuckOnPrefix = "on-";
    public static string? FaultMasterId(SimDocument doc) => doc.Faults.FirstOrDefault(f => f.Mode == "master")?.Id;

    public static List<FaultRow> FaultRows(SimDocument doc)
    {
        var rows = new List<(string Key, string Target, string Group, string Label, string? Off, string? On)>();
        foreach (var f in doc.Faults)
        {
            bool off = f.Mode == "stuckOff" && f.Id.StartsWith(PartMissingPrefix, StringComparison.Ordinal);
            bool on = f.Mode == "stuckOn" && f.Id.StartsWith(StuckOnPrefix, StringComparison.Ordinal);
            if (!off && !on) continue;
            string key = NormInput(f.Target);
            int i = rows.FindIndex(r => r.Key == key);
            if (i < 0)
            {
                string name = string.IsNullOrWhiteSpace(f.Name) ? f.Target : f.Name;
                int cut = name.LastIndexOf(" (stuck ", StringComparison.Ordinal);
                if (cut > 0) name = name.Substring(0, cut);
                rows.Add((key, f.Target, string.IsNullOrWhiteSpace(f.Group) ? "Other" : f.Group!, name, null, null));
                i = rows.Count - 1;
            }
            var r0 = rows[i];
            rows[i] = off ? r0 with { Off = f.Id } : r0 with { On = f.Id };
        }
        var order = new List<string>();
        foreach (var it in doc.OperatorStation?.Items ?? new()) if (!string.IsNullOrEmpty(it.Group) && !order.Contains(it.Group!)) order.Add(it.Group!);
        foreach (var r in rows) if (!order.Contains(r.Group)) order.Add(r.Group);
        return rows.OrderBy(r => order.IndexOf(r.Group)).Select(r => new FaultRow(r.Target, r.Group, r.Label, r.Off, r.On)).ToList();
    }

    /// <summary>I:1/0 and I:1.0/0 are the same bit; compare by text after dropping the ".0" slot suffix of a one-word-per-slot address.</summary>
    static bool SameInput(string a, string b) => string.Equals(NormInput(a), NormInput(b), StringComparison.OrdinalIgnoreCase);
    static string NormInput(string s) => s.Trim().Replace("I:1.0/", "I:1/", StringComparison.OrdinalIgnoreCase).Replace("I:3.0/", "I:3/", StringComparison.OrdinalIgnoreCase).Replace("I:0.0/", "I:0/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Body of POST /sim/fault/{id}: {"enabled":true|false}.</summary>
    public static string FaultBody(bool enabled) => enabled ? "{\"enabled\":true}" : "{\"enabled\":false}";

    /// <summary>Panel groups in order of first appearance: "" (ungrouped, shown first) then each named group left to right.</summary>
    public static List<(string Group, List<SimOperatorCard> Cards)> GroupCards(IReadOnlyList<SimOperatorCard> cards)
    {
        var res = new List<(string, List<SimOperatorCard>)>();
        foreach (var c in cards)
        {
            string g = c.Group ?? "";
            var hit = res.FindIndex(x => x.Item1 == g);
            if (hit < 0) { res.Add((g, new List<SimOperatorCard>())); hit = res.Count - 1; }
            res[hit].Item2.Add(c);
        }
        // The ungrouped controls (E-stop, start, fixture select, key) are shown first even when listed after a group.
        int u = res.FindIndex(x => x.Item1 == "");
        if (u > 0) { var x = res[u]; res.RemoveAt(u); res.Insert(0, x); }
        return res;
    }

    /// <summary>True when the Operator Station groupLayouts entry for this named group is "row" (case-insensitive).</summary>
    public static bool IsRowGroup(SimDocument doc, string group)
    {
        if (group.Length == 0 || doc.OperatorStation?.GroupLayouts is not { } map) return false;
        foreach (var kv in map)
            if (string.Equals(kv.Key?.Trim(), group.Trim(), StringComparison.OrdinalIgnoreCase))
                return string.Equals(kv.Value?.Trim(), "row", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    /// <summary>window height that fits the screen work area (device independent units, scale already applied), so the bottom
    /// of the panel (KEY_RESET at 175% scaling) is never off screen; the panel scrolls inside. margin = title bar and taskbar slack.</summary>
    public static double FitHeight(double desired, double workAreaDip, double margin = 48)
        => workAreaDip <= 0 ? desired : Math.Max(300, Math.Min(desired, workAreaDip - margin));

    public static bool IsSelector(string kind) => kind is Selector2 or Selector3 or SelectorN;
    public static readonly string[] PilotColors = { "green", "red", "amber", "white", "blue" };

    public static string Title(string kind) => kind switch
    {
        Momentary => "Momentary pushbutton",
        Maintained => "Maintained pushbutton",
        EStop => "E-stop (maintained, NC)",
        Selector2 => "2-position selector",
        Selector3 => "3-position selector (2 bits)",
        SelectorN => "Selector switch (2 or more positions)",
        Pilot => "Pilot light (read-only O: or B:)",
        Readout => "Numeric readout (read-only N:)",
        Cosmetic => "Panel item (no PLC I/O)",
        _ => kind,
    };

    /// <summary>Short card header on the runtime panel (Logic 1.7.5: "Selector switch", so it fits the card).</summary>
    public static string CardTitle(string kind) => kind == SelectorN ? "Selector switch" : Title(kind);

    public static string Help(string kind) => kind switch
    {
        Momentary => "Press and hold on the panel: the input is on while you hold it and off when you let go.",
        Maintained => "Push on, push off. The input stays where you left it.",
        EStop => "Normally closed: released = 1, pushed in = 0. It stays pushed in until you pull it out.",
        Selector2 => "Two positions on one input bit: first position = 0, second = 1.",
        Selector3 => "Three positions on two input bits: left = A on, center = both off, right = B on. One /sim/device select sets both bits in the same tick.",
        SelectorN => "A hard-wired selector or mode switch with 2 to 8 positions on 1 to 4 input bits. Name each position and tick which input bits are on in it. One /sim/device select sets every bit in the same tick.",
        Pilot => "Shows an O: bit the ladder drives, or a B: bit in the data table. Read-only: it never writes anything.",
        Readout => "Shows the signed value of an N: integer word. Read-only: it never writes anything.",
        Cosmetic => "Drawn to match the real panel only. No PLC I/O: it never sends anything to the emulator.",
        _ => "",
    };

    /// <summary>Number of I: bits the control writes.</summary>
    public static int InputCount(string kind) => kind switch { Selector3 => 2, Pilot or Cosmetic or Readout => 0, _ => 1 };

    /// <summary>Number of I: bits a control writes, read from its device (a configurable selector has 1 to 4).</summary>
    public static int InputCount(string kind, SimDevice? d) => kind == SimOperator.SelectorN && d is SelectorDevice s ? Math.Max(1, SelectorBits(s).Count) : InputCount(kind);

    public static bool IsPushbutton(string kind) => kind is Momentary or Maintained or EStop;

    public static SimOperatorStation Station(SimDocument doc) => doc.OperatorStation ??= new SimOperatorStation();

    /// <summary>The station kind an existing device fits, or null if it cannot go on the station as it is.</summary>
    public static string? KindOf(SimDevice d) => d switch
    {
        PushbuttonDevice { Kind: "momentary" } => Momentary,
        PushbuttonDevice { Kind: "maintained", NormallyClosed: true } => EStop,
        PushbuttonDevice { Kind: "maintained" } => Maintained,
        SelectorDevice s when s.Positions.Count == 2 && SelectorBits(s).Count <= 1 => Selector2,
        SelectorDevice s when s.Positions.Count == 3 && SelectorBits(s).Count <= 2 => Selector3,
        SelectorDevice s when s.Positions.Count >= 2 && s.Positions.Count <= MaxPositions && SelectorBits(s).Count is >= 1 and <= MaxBits => SelectorN,
        _ => null,
    };

    /// <summary>Why a device does not fit a kind, or null when it does.</summary>
    public static string? Mismatch(string kind, SimDevice d) => kind switch
    {
        Momentary => d is PushbuttonDevice { Kind: "momentary" } ? null : $"a momentary control needs a momentary pushbutton device; {d.Id} is a {Describe(d)}",
        Maintained => d is PushbuttonDevice { Kind: "maintained", NormallyClosed: false } ? null : $"a maintained control needs a maintained, normally open pushbutton device; {d.Id} is a {Describe(d)}",
        EStop => d is PushbuttonDevice { Kind: "maintained", NormallyClosed: true } ? null : $"an E-stop needs a maintained pushbutton with a normally closed contact (released = 1); {d.Id} is a {Describe(d)}",
        Selector2 => d is SelectorDevice s2 && s2.Positions.Count == 2 && SelectorBits(s2).Count == 1 ? null : $"a 2-position selector needs a selector device with 2 positions on 1 input bit; {d.Id} is a {Describe(d)}",
        Selector3 => d is SelectorDevice s3 && s3.Positions.Count == 3 && SelectorBits(s3).Count == 2 ? null : $"a 3-position selector needs a selector device with 3 positions on 2 input bits; {d.Id} is a {Describe(d)}",
        SelectorN => d is SelectorDevice sn && sn.Positions.Count is >= 2 and <= MaxPositions && SelectorBits(sn).Count is >= 1 and <= MaxBits ? null : $"a selector switch needs a selector device with 2 to {MaxPositions} positions on 1 to {MaxBits} input bits; {d.Id} is a {Describe(d)}",
        _ => $"{kind} has no device",
    };

    static string Describe(SimDevice d) => d switch
    {
        PushbuttonDevice p => $"{p.Kind} pushbutton, {(p.NormallyClosed ? "normally closed" : "normally open")}",
        SelectorDevice s => $"selector with {s.Positions.Count} positions on {SelectorBits(s).Count} input bit(s)",
        _ => d.TypeName + " device",
    };

    /// <summary>Input keys of a selector in first-seen order (placeholders "?A", "?B" included).</summary>
    public static List<string> SelectorBits(SelectorDevice s)
    {
        var list = new List<string>();
        foreach (var p in s.Positions) foreach (var k in p.Inputs.Keys) if (!list.Contains(k)) list.Add(k);
        return list;
    }

    /// <summary>The I: addresses a control writes, in order (empty string = not picked yet).</summary>
    public static List<string> Inputs(SimDevice? d) => d switch
    {
        PushbuttonDevice p => new() { p.Input },
        SelectorDevice s => SelectorBits(s).Select(k => k.StartsWith('?') ? "" : k).ToList(),
        _ => new(),
    };

    /// <summary>Set input bit n of a control (pushbutton: n = 0; selector: re-key that bit in every position).</summary>
    public static void SetInput(SimDevice d, int n, string address)
    {
        if (d is PushbuttonDevice p) { p.Input = address; return; }
        if (d is not SelectorDevice s) return;
        var bits = SelectorBits(s);
        if ((uint)n >= (uint)bits.Count) return;
        string old = bits[n], key = address.Length == 0 ? "?" + (char)('A' + n) : address;
        if (key == old || bits.Contains(key)) return;
        foreach (var pos in s.Positions)
            pos.Inputs = pos.Inputs.ToDictionary(kv => kv.Key == old ? key : kv.Key, kv => kv.Value, StringComparer.Ordinal);
    }

    /// <summary>Positions for a fresh 2- or 3-position selector. Bits keep their addresses; names are defaults the user can rename.</summary>
    public static void ShapeSelector(SelectorDevice s, string kind)
    {
        var bits = SelectorBits(s);
        string a = bits.Count > 0 ? bits[0] : "?A", b = bits.Count > 1 ? bits[1] : "?B";
        if (b == a) b = "?B";
        if (kind == SelectorN)
        {
            // Keep a usable shape; never drop the user's positions or bits.
            if (bits.Count == 0) { bits.Add("?A"); foreach (var p in s.Positions) p.Inputs["?A"] = false; }
            while (s.Positions.Count < 2) AddPosition(s);
            if (!s.Positions.Any(p => p.Name == s.Initial)) s.Initial = s.Positions[0].Name;
            return;
        }
        if (kind == Selector2)
        {
            s.Positions = new() { new() { Name = "Off", Inputs = { [a] = false } }, new() { Name = "On", Inputs = { [a] = true } } };
            s.Initial = "Off";
        }
        else
        {
            s.Positions = new()
            {
                new() { Name = "Left", Inputs = { [a] = true, [b] = false } },
                new() { Name = "Center", Inputs = { [a] = false, [b] = false } },
                new() { Name = "Right", Inputs = { [a] = false, [b] = true } },
            };
            s.Initial = "Center";
        }
    }

    /// <summary>Add a new control: its device (no addresses filled in: the user picks them) and the station entry.</summary>
    public static SimOperatorItem Add(SimDocument doc, string kind)
    {
        if (Array.IndexOf(Kinds, kind) < 0) throw new ArgumentException("unknown operator kind " + kind);
        var st = Station(doc);
        var item = new SimOperatorItem { Kind = kind };
        if (kind == Pilot) { item.Color = "green"; st.Items.Add(item); return item; }
        if (kind == Readout) { st.Items.Add(item); return item; }
        SimDevice d;
        if (IsPushbutton(kind))
        {
            string id = SimTemplates.NewId(doc, kind == EStop ? "es" : "pb");
            d = new PushbuttonDevice
            {
                Id = id, Kind = kind == Momentary ? "momentary" : "maintained", NormallyClosed = kind == EStop, PulseMs = 200,
                Name = kind switch { EStop => "E-stop", Maintained => "Maintained pushbutton", _ => "Pushbutton" } + " " + id[2..],
            };
        }
        else
        {
            string id = SimTemplates.NewId(doc, "sel");
            var s = new SelectorDevice { Id = id, Name = (kind == Selector3 ? "3-position selector " : kind == SelectorN ? "Selector switch " : "Selector ") + id[3..] };
            if (kind == SelectorN) ShapeSelector(s, Selector2);
            ShapeSelector(s, kind);
            d = s;
        }
        doc.Devices.Add(d);
        item.Device = d.Id;
        st.Items.Add(item);
        return item;
    }

    /// <summary>Put an existing pushbutton or selector device on the station. Null with a reason when it does not fit.</summary>
    public static SimOperatorItem? AddExisting(SimDocument doc, SimDevice d, out string? why)
    {
        why = null;
        var st = Station(doc);
        if (st.Items.Any(i => i.Device == d.Id)) { why = $"{d.Id} is already on the Operator Station"; return null; }
        var k = KindOf(d);
        if (k is null) { why = $"{d.Id} is a {Describe(d)}: the station takes pushbuttons and 2- or 3-position selectors"; return null; }
        var item = new SimOperatorItem { Kind = k, Device = d.Id };
        st.Items.Add(item);
        return item;
    }

    /// <summary>Change the kind inside its family (pushbutton kinds, or 2 and 3 position selectors). False when not allowed.</summary>
    public static bool SetKind(SimDocument doc, SimOperatorItem item, string kind)
    {
        if (item.Kind == kind) return true;
        var d = doc.Devices.FirstOrDefault(x => x.Id == item.Device);
        if (IsPushbutton(item.Kind) && IsPushbutton(kind) && d is PushbuttonDevice p)
        {
            p.Kind = kind == Momentary ? "momentary" : "maintained";
            p.NormallyClosed = kind == EStop;
            // Logic 1.7.11: a momentary control gets the default Minimum Hold Time; other kinds have none.
            item.HoldTimeMs = kind == Momentary ? item.HoldTimeMs ?? DefaultHoldTimeMs : null;
            if (kind == Momentary && p.PulseMs <= 0) p.PulseMs = DefaultHoldTimeMs;
            item.Kind = kind; return true;
        }
        if (IsSelector(item.Kind) && IsSelector(kind) && d is SelectorDevice s)
        {
            ShapeSelector(s, kind);
            item.Kind = kind; return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- configurable selector

    /// <summary>Add a position with every input bit off. False at MaxPositions.</summary>
    public static bool AddPosition(SelectorDevice s)
    {
        if (s.Positions.Count >= MaxPositions) return false;
        var bits = SelectorBits(s);
        int n = s.Positions.Count + 1;
        string name = "Position " + n;
        while (s.Positions.Any(p => p.Name == name)) name = "Position " + (++n);
        var pos = new SelectorPosition { Name = name };
        foreach (var b in bits) pos.Inputs[b] = false;
        s.Positions.Add(pos);
        return true;
    }

    /// <summary>Remove a position. A selector keeps at least two. Initial moves to the first position if it was removed.</summary>
    public static bool RemovePosition(SelectorDevice s, int index)
    {
        if (s.Positions.Count <= 2 || (uint)index >= (uint)s.Positions.Count) return false;
        string gone = s.Positions[index].Name;
        s.Positions.RemoveAt(index);
        if (s.Initial == gone || !s.Positions.Any(p => p.Name == s.Initial)) s.Initial = s.Positions[0].Name;
        return true;
    }

    /// <summary>Rename a position (unique, not empty) and keep Initial pointing at it.</summary>
    public static bool RenamePosition(SelectorDevice s, int index, string name)
    {
        name = name.Trim();
        if ((uint)index >= (uint)s.Positions.Count || name.Length == 0) return false;
        if (s.Positions.Where((p, i) => i != index).Any(p => p.Name == name)) return false;
        string old = s.Positions[index].Name;
        s.Positions[index].Name = name;
        if (s.Initial == old) s.Initial = name;
        return true;
    }

    /// <summary>Add an input bit (not picked yet, off in every position). False at MaxBits.</summary>
    public static bool AddBit(SelectorDevice s)
    {
        var bits = SelectorBits(s);
        if (bits.Count >= MaxBits) return false;
        char c = 'A';
        while (bits.Contains("?" + c)) c++;
        foreach (var p in s.Positions) p.Inputs["?" + c] = false;
        return true;
    }

    /// <summary>Remove input bit n from every position. A selector keeps at least one bit.</summary>
    public static bool RemoveBit(SelectorDevice s, int n)
    {
        var bits = SelectorBits(s);
        if (bits.Count <= 1 || (uint)n >= (uint)bits.Count) return false;
        string key = bits[n];
        foreach (var p in s.Positions) p.Inputs.Remove(key);
        return true;
    }

    /// <summary>Set whether input bit n is on in a position (the position-to-input mapping table).</summary>
    public static void SetMapping(SelectorDevice s, int position, int bit, bool on)
    {
        var bits = SelectorBits(s);
        if ((uint)position >= (uint)s.Positions.Count || (uint)bit >= (uint)bits.Count) return;
        var keep = bits.ToDictionary(b => b, b => s.Positions[position].Inputs.TryGetValue(b, out var v) && v, StringComparer.Ordinal);
        keep[bits[bit]] = on;
        // Rebuild in bit order so SelectorBits order stays stable.
        s.Positions[position].Inputs = bits.ToDictionary(b => b, b => keep[b], StringComparer.Ordinal);
    }

    /// <summary>Positions whose input pattern repeats an earlier position (the PLC could not tell them apart).</summary>
    public static List<string> DuplicatePatterns(SelectorDevice s)
    {
        var bits = SelectorBits(s);
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var dup = new List<string>();
        foreach (var p in s.Positions)
        {
            string key = string.Concat(bits.Select(b => p.Inputs.TryGetValue(b, out var v) && v ? '1' : '0'));
            if (seen.TryGetValue(key, out var first)) dup.Add($"{p.Name} = {first}"); else seen[key] = p.Name;
        }
        return dup;
    }

    // ---------------------------------------------------------------- operator-input classification

    /// <summary>
    /// 2026: the Operator Station shows ONLY hard-wired PLC inputs that the operator works (E-stop,
    /// cycle start, key reset, mode or selector switches). Machine sensors, cylinder switches and HMI controls
    /// stay off it (they belong in sim rules or in the HMI). This sorts an input from its symbol and description
    /// text as documented in the program; it never guesses an address. Unknown means "read the I/O list".
    /// </summary>
    public enum InputClass { Operator, Selector, Machine, Unknown }

    static readonly string[] OperatorWords = { "ESTOP", "EMERGENCY", "START", "STOP", "RESET", "KEY", "KEYSWITCH", "PUSHBUTTON", "PB", "PALM", "CYCLE", "JOG", "ACK", "ACKNOWLEDGE", "SILENCE", "ABORT", "MUTE", "ENABLE" };
    static readonly string[] SelectorWords = { "SELECT", "SELECTOR", "SEL", "MODE", "AUTO", "MANUAL", "MAN", "HAND" };
    static readonly string[] MachineWords = { "PRESENT", "SENSOR", "PROX", "PHOTO", "EYE", "CYL", "CYLINDER", "ADVANCED", "EXTENDED", "EXTEND", "EXT", "RETRACTED", "RET", "CLAMP", "CLMP", "CLOSED", "OPENED", "CURTAIN", "VAC", "VACUUM", "OK", "NOK", "RUNNING", "HOME", "POSITION", "LOWERED", "RAISED", "INSERTED", "FOAM", "PAD", "PRESSURE", "FLOW", "LEVEL", "LIMIT", "LS", "CAMERA", "FAULT", "READY", "DONE", "COMPLETE", "REVERSE", "OVERLOAD", "MONITOR" };

    static HashSet<string> Words(string? text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return set;
        string up = text.ToUpperInvariant().Replace("E-STOP", "ESTOP").Replace("E STOP", "ESTOP");
        foreach (var w in System.Text.RegularExpressions.Regex.Split(up, "[^A-Z0-9]+")) if (w.Length > 0) set.Add(w);
        return set;
    }

    /// <summary>Classify one documented input. E-stop wins over MONITOR; a selector/mode word wins over sensor words.</summary>
    public static InputClass Classify(string? symbol, string? description)
    {
        var w = Words((symbol ?? "") + " " + (description ?? ""));
        if (w.Count == 0) return InputClass.Unknown;
        if (w.Contains("ESTOP") || w.Contains("EMERGENCY")) return InputClass.Operator;
        bool sel = SelectorWords.Any(w.Contains);
        bool op = OperatorWords.Any(w.Contains);
        bool machine = MachineWords.Any(w.Contains);
        if (sel) return InputClass.Selector;
        if (op && !machine) return InputClass.Operator;
        if (machine) return InputClass.Machine;
        return InputClass.Unknown;
    }

    /// <summary>True for a hard-wired field input bit (I:...). HMI bits (B3, N7, ...) never go on the station.</summary>
    public static bool IsHardWiredInput(string? address) => address is { Length: > 2 } a && a.StartsWith("I:", StringComparison.OrdinalIgnoreCase) && a.Contains('/');

    public static string ClassText(InputClass c) => c switch
    {
        InputClass.Operator => "operator input",
        InputClass.Selector => "selector or mode switch bit",
        InputClass.Machine => "machine sensor or cylinder switch (belongs in sim rules, not the Operator Station)",
        _ => "not classified (check the I/O list)",
    };

    /// <summary>
    /// Documented I: bits that look like operator inputs and are not on the station yet, for "Suggest operator inputs".
    /// symbols/descriptions come from the ladder program documentation; nothing is invented.
    /// </summary>
    public static List<(string Address, string Text, InputClass Class)> SuggestOperatorInputs(SimDocument doc, IEnumerable<string> documented, Func<string, (string? Symbol, string? Description)> docOf)
    {
        var onStation = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in doc.OperatorStation?.Items ?? new())
            foreach (var a in Inputs(doc.Devices.FirstOrDefault(d => d.Id == it.Device))) if (a.Length > 0) onStation.Add(a);
        var list = new List<(string, string, InputClass)>();
        foreach (var a in documented.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsHardWiredInput(a) || onStation.Contains(a)) continue;
            var (sym, desc) = docOf(a);
            var c = Classify(sym, desc);
            if (c is InputClass.Operator or InputClass.Selector)
                list.Add((a, string.Join(" ", new[] { sym, desc }.Where(x => !string.IsNullOrWhiteSpace(x))), c));
        }
        return list;
    }

    public static void Move(SimDocument doc, SimOperatorItem item, int delta)
    {
        var list = Station(doc).Items;
        int i = list.IndexOf(item), j = i + delta;
        if (i < 0 || j < 0 || j >= list.Count) return;
        list.RemoveAt(i); list.Insert(j, item);
    }

    /// <summary>Remove the control from the station. Its device stays (it still owns the I: point) unless removeDevice.</summary>
    public static void Remove(SimDocument doc, SimOperatorItem item, bool removeDevice)
    {
        Station(doc).Items.Remove(item);
        if (removeDevice && item.Device is { Length: > 0 } id) doc.Devices.RemoveAll(d => d.Id == id);
        if (doc.OperatorStation is { Items.Count: 0 } st && st.Title == new SimOperatorStation().Title) doc.OperatorStation = null;
    }

    /// <summary>Validation id of a station entry: "control 2" or "pilot 3" (1-based, layout order).</summary>
    public static string ItemId(SimDocument doc, SimOperatorItem item)
    {
        int n = doc.OperatorStation?.Items.IndexOf(item) ?? -1;
        return (item.Kind == Pilot ? "pilot " : "control ") + (n + 1);
    }

    // ---------------------------------------------------------------- runtime panel model

    /// <summary>
    /// Request body for POST /sim/device/{id}. Uses {"pressed":bool} and {"select":name}, never the {"press":true}
    /// toggle, so a repeated or late request cannot flip a maintained button the wrong way.
    /// action: down / up (momentary hold), on / off (maintained), push / pull (E-stop), select (selectors).
    /// </summary>
    /// <summary>G1: while a momentary button is held the panel sends this body every HoldRenewMs.</summary>
    public const int HoldMs = 500, HoldRenewMs = 250;

    /// <summary>Logic 1.7.11: momentary Minimum Hold Time choices in ms (500 ms maximum, like a Studio 5000 View Designer momentary pushbutton) and the default.
    /// A click shorter than the hold time still holds the input on for the whole hold time, so the PLC sees it across scans;
    /// a press held longer releases when the button is let go. The panel does not take a new press until the hold expires.</summary>
    public static readonly int[] HoldTimeChoices = { 0, 50, 100, 250, 500 };
    public const int DefaultHoldTimeMs = 250, MaxHoldTimeMs = 500;

    /// <summary>The hold time a momentary control uses: its HoldTimeMs when it is a listed choice, else the default.</summary>
    public static int HoldTimeOf(SimOperatorItem? it) => it?.HoldTimeMs is int h && Array.IndexOf(HoldTimeChoices, h) >= 0 ? h : DefaultHoldTimeMs;

    /// <summary>How long to wait before sending the release: the input stays 1 for max(held, holdTimeMs).</summary>
    public static int ReleaseDelayMs(int holdTimeMs, double heldMs) => Math.Max(0, (int)Math.Ceiling(Math.Min(holdTimeMs, MaxHoldTimeMs) - Math.Max(0, heldMs)));

    public static string HoldTimeText(int ms) => ms + " ms";

    /// <summary>Logic 1.7.11: the Run sim / Stop sim toggle for a /sim/status state. Running shows "Stop sim"
    /// (POST /sim/pause stops the sim loop); loaded or paused shows "Run sim" (POST /sim/run); anything else (no emulator,
    /// no sim loaded, faulted) shows a disabled "Run sim".</summary>
    public static (string Label, bool Stop, bool Enabled) RunToggle(string? simState) => simState switch
    {
        "running" => ("Stop sim", true, true),
        "loaded" or "paused" => ("Run sim", false, true),
        _ => ("Run sim", false, false),
    };

    public static string Body(string kind, string action, string? position = null) => (kind, action) switch
    {
        (Momentary, "down") => "{\"pressed\":true,\"holdMs\":500}",
        (Maintained, "on") or (EStop, "push") => "{\"pressed\":true}",
        (Momentary, "up") or (Maintained, "off") or (EStop, "pull") => "{\"pressed\":false}",
        (Selector2 or Selector3 or SelectorN, "select") when position is not null => JsonSerializer.Serialize(new { select = position }),
        _ => throw new ArgumentException($"no {action} action for a {kind} control"),
    };

    /// <summary>What the sim writes to the input(s) for a device state, for the card ("I:0/8 = 1").</summary>
    public static IReadOnlyList<bool>? Written(SimDevice d, string? state)
    {
        if (state is null) return null;
        if (d is PushbuttonDevice p) return new[] { (state == "Pressed") ^ p.NormallyClosed };
        if (d is SelectorDevice s && s.Positions.FirstOrDefault(x => x.Name == state) is { } pos)
            return SelectorBits(s).Select(b => pos.Inputs.TryGetValue(b, out var v) && v).ToArray();
        return null;
    }

    /// <summary>Parse GET /sim/status. Null when the body is not the emulator's sim status.</summary>
    public static SimHostStatus? ParseStatus(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("state", out var st) || st.ValueKind != JsonValueKind.String) return null;
            string? S(string n) => r.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            var devs = new Dictionary<string, string>(StringComparer.Ordinal);
            if (r.TryGetProperty("devices", out var da) && da.ValueKind == JsonValueKind.Array)
                foreach (var x in da.EnumerateArray())
                    if (x.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                        devs[id.GetString()!] = x.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()! : "";
            var errors = new List<string>();
            if (r.TryGetProperty("errors", out var ea) && ea.ValueKind == JsonValueKind.Array)
                foreach (var e in ea.EnumerateArray()) errors.Add(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.ToString());
            var faults = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (r.TryGetProperty("faults", out var fa) && fa.ValueKind == JsonValueKind.Array)
                foreach (var x in fa.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty("id", out var fid) && fid.ValueKind == JsonValueKind.String)
                        faults[fid.GetString()!] = x.TryGetProperty("active", out var act) && act.ValueKind == JsonValueKind.True;
            return new SimHostStatus(st.GetString()!, S("mode"), S("file"), devs, S("fault"), errors) { Catalog = S("catalog"), Faults = faults };
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Parse GET /sim/outputs, or the "outputs" array on GET /sim/status. Null when the body has no
    /// slots/outputs array in that shape.
    /// </summary>
    /// <summary>
    /// Parse GET /io (Emulator 1.4.0, API-NOTES.md): every configured slot with its I: and O: words and their live values. Null when the
    /// body is not that shape (an older emulator answers 404, so the caller falls back to /sim/outputs).
    /// </summary>
    public static SimHostIo? ParseIo(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("slots", out var sl) || sl.ValueKind != JsonValueKind.Array) return null;
            JsonElement P(JsonElement e, string n) { foreach (var p in e.EnumerateObject()) if (string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)) return p.Value; return default; }
            var words = new List<SimHostIoWord>();
            foreach (var s in sl.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object) continue;
                foreach (var dir in new[] { "Inputs", "Outputs" })
                {
                    var arr = P(s, dir);
                    if (arr.ValueKind != JsonValueKind.Array) continue;
                    foreach (var w in arr.EnumerateArray())
                    {
                        if (w.ValueKind != JsonValueKind.Object) continue;
                        var slot = P(w, "Slot"); var word = P(w, "WordInSlot"); var val = P(w, "Value"); var fm = P(w, "ForceMask");
                        if (slot.ValueKind != JsonValueKind.Number || word.ValueKind != JsonValueKind.Number || val.ValueKind != JsonValueKind.Number) continue;
                        words.Add(new SimHostIoWord(dir == "Inputs", slot.GetInt32(), word.GetInt32(), val.GetInt32(), fm.ValueKind == JsonValueKind.Number ? fm.GetInt32() : 0));
                    }
                }
            }
            bool sim = r.TryGetProperty("simLoaded", out var sm) && sm.ValueKind == JsonValueKind.True;
            return new SimHostIo(sim, words);
        }
        catch (JsonException) { return null; }
    }

    public static SimHostOutputs? ParseOutputs(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            JsonElement slotsEl;
            if (r.TryGetProperty("slots", out var sl) && sl.ValueKind == JsonValueKind.Array) slotsEl = sl;
            else if (r.TryGetProperty("outputs", out var ou) && ou.ValueKind == JsonValueKind.Array) slotsEl = ou;
            else return null;
            string? S(string n) => r.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            bool? live = r.TryGetProperty("terminalsLive", out var tl) && (tl.ValueKind is JsonValueKind.True or JsonValueKind.False) ? tl.GetBoolean() : null;
            var slots = new List<SimHostOutputSlot>();
            foreach (var s in slotsEl.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object || !s.TryGetProperty("slot", out var sn) || !sn.TryGetInt32(out int slot)) continue;
                string? cat = s.TryGetProperty("catalog", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                var words = new List<SimHostOutputWord>();
                if (s.TryGetProperty("words", out var wa) && wa.ValueKind == JsonValueKind.Array)
                    foreach (var w in wa.EnumerateArray())
                    {
                        if (w.ValueKind != JsonValueKind.Object) continue;
                        if (!w.TryGetProperty("index", out var ix) || !ix.TryGetInt32(out int index)) continue;
                        int word = w.TryGetProperty("word", out var wn) && wn.TryGetInt32(out int wv) ? wv : 0;
                        int value = w.TryGetProperty("value", out var vv) && vv.TryGetInt32(out int val) ? val : 0;
                        string? kind = w.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                        words.Add(new SimHostOutputWord(word, index, kind, value));
                    }
                slots.Add(new SimHostOutputSlot(slot, cat, words));
            }
            return new SimHostOutputs(S("mode"), live, slots);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Pilot light from GET /sim/outputs (or /sim/status "outputs"). Matches the flat output index, which covers
    /// expansion O:. Null when that word is not in the payload (do not guess).
    /// </summary>
    public static bool? PilotFromOutputs(SimHostOutputs outputs, SimAddr a)
    {
        if (a.Kind != SimAddrKind.OutputBit) return null;
        foreach (var s in outputs.Slots)
            foreach (var w in s.Words)
                if (w.Index == a.FlatWord) return (w.Value & (1 << a.Bit)) != 0;
        return null;
    }

    /// <summary>
    /// When /sim/outputs (or status.outputs) exists, use it and never fall back to /state. Older emulators without
    /// that endpoint still use GET /state for O:0 only; expansion bits stay null so the light shows "no host read"
    /// instead of a guess.
    /// </summary>
    public static bool? PilotValue(SimAddr a, SimHostOutputs? outputs, string? stateJson)
    {
        if (outputs is not null) return PilotFromOutputs(outputs, a);
        if (stateJson is not null) return PilotFromState(stateJson, a);
        return null;
    }

    /// <summary>
    /// Pilot light value from GET /state (fallback for older emulators without GET /sim/outputs):
    /// /state gives the O:0.0 data-table word (o0) and the output forces. A force is applied the same way the
    /// terminals see it. Null = this O: bit cannot be read from /state (expansion slots).
    /// </summary>
    public static bool? PilotFromState(string stateJson, SimAddr a)
    {
        if (a.Kind != SimAddrKind.OutputBit || a.FlatWord != 0 || !a.Text.StartsWith("O:0/", StringComparison.Ordinal)) return null;
        try
        {
            using var d = JsonDocument.Parse(stateJson);
            var r = d.RootElement;
            if (!r.TryGetProperty("o0", out var o) || !o.TryGetInt32(out int o0)) return null;
            int mask = 1 << a.Bit;
            bool v = (o0 & mask) != 0;
            if (r.TryGetProperty("outputForces", out var fa) && fa.ValueKind == JsonValueKind.Array)
                foreach (var f in fa.EnumerateArray())
                    if (f.TryGetProperty("word", out var w) && w.GetInt32() == 0 && (f.GetProperty("mask").GetInt32() & mask) != 0)
                        v = (f.GetProperty("value").GetInt32() & mask) != 0;
            return v;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { return null; }
    }

    /// <summary>Cards in layout order for the runtime panel and its tests.</summary>
    public static List<SimOperatorCard> Cards(SimDocument doc, SimIoLayout layout, ISimTable? table, Func<string, (string? Symbol, string? Description)>? docOf = null)
    {
        var cards = new List<SimOperatorCard>();
        var items = doc.OperatorStation?.Items ?? new();
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var dev = it.Device is null || it.Kind == Cosmetic || it.Kind == Readout ? null : doc.Devices.FirstOrDefault(d => d.Id == it.Device);   // cosmetic items and readouts never bind a device
            var addrs = it.Kind == Pilot || it.Kind == Readout ? new List<string> { it.Output ?? "" } : it.Kind == Cosmetic ? new List<string>() : Inputs(dev);
            var syms = new List<string?>(); var descs = new List<string?>();
            foreach (var a in addrs) { var (s, de) = a.Length > 0 && docOf is not null ? docOf(a) : (null, null); syms.Add(s); descs.Add(de); }
            string? problem = null;
            if (Array.IndexOf(Kinds, it.Kind) < 0) problem = "unknown kind " + it.Kind;
            else if (it.Kind == Cosmetic && (!string.IsNullOrWhiteSpace(it.Device) || !string.IsNullOrWhiteSpace(it.Output))) problem = "a cosmetic panel item has no device and writes nothing (no PLC I/O)";
            else if (it.Kind == Readout && !string.IsNullOrWhiteSpace(it.Device)) problem = "a numeric readout has no device and writes nothing";
            else if (it.Kind == Readout && addrs.Count == 1 && addrs[0].Length > 0 && SimAddress.TryResolve(addrs[0], layout, table, out var ra) && !IsReadoutAddress(ra)) problem = $"{ra.Text} must be an N: word (a numeric readout shows an integer word)";
            else if (it.Kind == Pilot && addrs.Count == 1 && addrs[0].Length > 0 && SimAddress.TryResolve(addrs[0], layout, table, out var pa0) && !IsPilotAddress(pa0)) problem = $"{pa0.Text} must be an O: bit or a B: bit";
            else if (!IsReadOnlyIndicator(it.Kind) && it.Kind != Cosmetic && dev is null) problem = $"no device {it.Device}";
            else if (it.Kind != Pilot && it.Kind != Cosmetic && it.Kind != Readout && Mismatch(it.Kind, dev!) is { } mm) problem = mm;
            else if (addrs.Any(a => a.Length == 0)) problem = "address not picked yet";
            else if (addrs.Any(a => !SimAddress.TryResolve(a, layout, table, out _))) problem = "address not on this controller";
            string caption = !string.IsNullOrWhiteSpace(it.Label) ? it.Label!
                : it.Kind == Cosmetic ? Title(Cosmetic)
                : dev is not null && dev.Name.Length > 0 ? dev.Name
                : syms.FirstOrDefault(s => s is not null) ?? (addrs.Count > 0 && addrs[0].Length > 0 ? addrs[0] : Title(it.Kind));
            var positions = dev is SelectorDevice sd ? sd.Positions.Select(p => p.Name).ToList() : new List<string>();
            cards.Add(new SimOperatorCard(i, it.Kind, dev?.Id, caption, addrs, syms, descs, positions,
                it.Kind == Pilot ? (it.Color ?? "green") : it.Kind == Readout ? it.Color : null, dev?.Enabled ?? true, problem, dev) { HoldTimeMs = HoldTimeOf(it), Group = string.IsNullOrWhiteSpace(it.Group) ? null : it.Group, Style = string.IsNullOrWhiteSpace(it.Style) ? null : it.Style });
        }
        return cards;
    }
}

public sealed record SimHostStatus(string State, string? Mode, string? File, IReadOnlyDictionary<string, string> Devices, string? Fault, IReadOnlyList<string> Errors)
{
    public bool Active => State is "running" or "paused" or "loaded";
    /// <summary>The emulator's controller catalog from /sim/status "catalog" (its identity for the guard), or null.</summary>
    public string? Catalog { get; init; }
    /// <summary>GET /sim/status "faults" id to active (a stuckOff part-missing override is on). Empty when the emulator lists none.</summary>
    public IReadOnlyDictionary<string, bool> Faults { get; init; } = new Dictionary<string, bool>();
}

public sealed record SimHostOutputs(string? Mode, bool? TerminalsLive, IReadOnlyList<SimHostOutputSlot> Slots);
/// <summary>GET /io: one I: or O: word with its live table value and force mask (bits forced).</summary>
public sealed record SimHostIoWord(bool IsInput, int Slot, int Word, int Value, int ForceMask);
public sealed record SimHostIo(bool SimLoaded, IReadOnlyList<SimHostIoWord> Words)
{
    public bool? Bit(bool input, int slot, int word, int bit, out bool forced)
    {
        forced = false;
        var w = Words.FirstOrDefault(x => x.IsInput == input && x.Slot == slot && x.Word == word);
        if (w is null) return null;
        forced = ((w.ForceMask >> bit) & 1) != 0;
        return ((w.Value >> bit) & 1) != 0;
    }
}
public sealed record SimHostOutputSlot(int Slot, string? Catalog, IReadOnlyList<SimHostOutputWord> Words);
public sealed record SimHostOutputWord(int Word, int Index, string? Kind, int Value);

public sealed record SimOperatorCard(int Index, string Kind, string? DeviceId, string Caption, IReadOnlyList<string> Addresses,
    IReadOnlyList<string?> Symbols, IReadOnlyList<string?> Descriptions, IReadOnlyList<string> Positions, string? Color, bool Enabled,
    string? Problem, SimDevice? Device)
{
    /// <summary>Momentary Minimum Hold Time in ms (Logic 1.7.11).</summary>
    public int HoldTimeMs { get; init; } = SimOperator.DefaultHoldTimeMs;
    /// <summary>station heading from the item (null = ungrouped).</summary>
    public string? Group { get; init; }
    /// <summary>Operator panel optional look ("optotouch", "control_power", "label", "safety_module"); null = standard look.</summary>
    public string? Style { get; init; }
}

/// <summary>
/// HTTP client for the emulator admin port. Loopback only (the admin server listens on 127.0.0.1 only; a
/// non-loopback host is refused here so the panel can never be pointed at another machine).
/// </summary>
public sealed class SimHostClient : IDisposable
{
    readonly HttpClient _http;
    public int Port { get; }
    public SimHostClient(int port, TimeSpan? timeout = null)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        Port = port;
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = timeout ?? TimeSpan.FromSeconds(1.5) };
    }

    public static bool IsLoopback(string host) => host is "127.0.0.1" or "localhost" or "::1" or "[::1]";

    public async Task<(int Code, string Body)> Get(string path, CancellationToken ct = default)
    {
        using var r = await _http.GetAsync(path.TrimStart('/'), ct).ConfigureAwait(false);
        return ((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    public async Task<(int Code, string Body)> Post(string path, string body, CancellationToken ct = default)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var r = await _http.PostAsync(path.TrimStart('/'), content, ct).ConfigureAwait(false);
        return ((int)r.StatusCode, await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    public Task<(int Code, string Body)> Device(string id, string body, CancellationToken ct = default) => Post("sim/device/" + Uri.EscapeDataString(id), body, ct);
    public Task<(int Code, string Body)> Status(CancellationToken ct = default) => Get("sim/status", ct);
    public Task<(int Code, string Body)> Outputs(CancellationToken ct = default) => Get("sim/outputs", ct);
    public Task<(int Code, string Body)> Io(CancellationToken ct = default) => Get("io", ct);
    public Task<(int Code, string Body)> State(CancellationToken ct = default) => Get("state", ct);
    public Task<(int Code, string Body)> Load(string path, CancellationToken ct = default) => Post("sim/load", JsonSerializer.Serialize(new { path }), ct);
    public Task<(int Code, string Body)> Run(CancellationToken ct = default) => Post("sim/run", "{}", ct);
    /// <summary>POST /sim/pause: stop the sim loop (emulator AdminServer). Machine Sim File &gt; Close Project.</summary>
    public Task<(int Code, string Body)> Pause(CancellationToken ct = default) => Post("sim/pause", "{}", ct);
    /// <summary>POST /sim/fault/{id}: turn a fault (a part-missing override) on or off. Existing emulator endpoint.</summary>
    public Task<(int Code, string Body)> Fault(string id, bool enabled, CancellationToken ct = default) => Post("sim/fault/" + Uri.EscapeDataString(id), SimOperator.FaultBody(enabled), ct);
    public Task<(int Code, string Body)> HmiWrite(string address, object value, CancellationToken ct = default) =>
        Post("hmi/write", JsonSerializer.Serialize(new { address, value }), ct);
    public Task<(int Code, string Body)> HmiWhitelist(CancellationToken ct = default) => Get("hmi/whitelist", ct);
    /// <summary>POST /data/read: read-only data table values (B: bits, N: words) for read-only station indicators. Never writes.</summary>
    public Task<(int Code, string Body)> DataRead(IEnumerable<string> addresses, CancellationToken ct = default) =>
        Post("data/read", JsonSerializer.Serialize(new { addresses = addresses.ToArray() }), ct);

    public void Dispose() => _http.Dispose();
}
