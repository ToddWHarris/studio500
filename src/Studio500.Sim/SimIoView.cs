// Copyright (c) Bartlow Enterprises. All rights reserved.
// The I/O module view of the Machine Sim and the Operator Station: each slot (0 = embedded, then the expansion
// modules of the project I/O config) with its discrete points, who drives each input, and what a live reading says.
// Layout only from the project I/O config and the module catalog; nothing here is guessed.
using Studio500.Sim.Contracts;

namespace Studio500.Sim;

/// <summary>One lamp: a discrete I: or O: point.</summary>
public sealed record SimIoLamp(string Address, bool IsInput, int Slot, int Word, int Bit, string Label, string? Driver, string? DriverDeviceId, bool DriverInverted);

/// <summary>One slot: its catalog, description, the discrete lamps (inputs then outputs) and a count of words the view does not draw.</summary>
public sealed record SimIoSlotView(int Slot, string Catalog, string Description, IReadOnlyList<SimIoLamp> Inputs, IReadOnlyList<SimIoLamp> Outputs, int OtherWords)
{
    public string Title => Slot == 0 ? $"Embedded I/O ({Catalog})" : $"Slot {Slot}: {Catalog} {Description}".TrimEnd();
}

public static class SimIoView
{
    public static IReadOnlyList<SimIoSlotView> Build(SimDocument doc, SimIoLayout layout, ISimTable? table)
    {
        var writers = SimValidator.InputWriters(doc, layout, table);
        var devices = doc.Devices.ToDictionary(d => d.Id, StringComparer.Ordinal);
        var rules = doc.Rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var points = layout.Points().ToList();
        var result = new List<SimIoSlotView>();
        foreach (var s in layout.Slots)
        {
            var ins = new List<SimIoLamp>(); var outs = new List<SimIoLamp>();
            int other = 0;
            foreach (var p in points.Where(p => p.Slot == s.Slot))
            {
                if (p.Kind != SimWordKind.Discrete) { if (!p.IsBit) other++; continue; }
                if (!p.IsBit) continue;
                string? who = null, devId = null; bool inv = false;
                if (p.IsInput && writers.TryGetValue(p.Address, out var w) && w.Count > 0)
                {
                    var id = w[0].Who;
                    if (id.StartsWith("device ", StringComparison.Ordinal)) id = id[7..];
                    else if (id.StartsWith("rule ", StringComparison.Ordinal)) id = id[5..];
                    if (devices.TryGetValue(id, out var d)) { who = string.IsNullOrWhiteSpace(d.Name) ? d.Id : d.Name; devId = d.Id; inv = d is PushbuttonDevice { NormallyClosed: true }; }
                    else if (rules.TryGetValue(id, out var r)) who = "rule " + (string.IsNullOrWhiteSpace(r.Name) ? r.Id : r.Name);
                    else who = id;
                    if (w.Count > 1) who += $" (+{w.Count - 1} more)";
                }
                (p.IsInput ? ins : outs).Add(new SimIoLamp(p.Address, p.IsInput, p.Slot, p.SlotWord, p.Bit, p.Label, who, devId, inv));
            }
            result.Add(new SimIoSlotView(s.Slot, s.Catalog, s.Slot == 0 ? "" : s.Description, ins, outs, other));
        }
        return result;
    }

    /// <summary>Live value of an input lamp where the sim itself knows it (a pushbutton or switch device): true or false, else null.
    /// The emulator does not publish the input image, so rule driven inputs have no live value here.</summary>
    public static bool? InputValue(SimIoLamp lamp, IReadOnlyDictionary<string, string>? deviceStates)
    {
        if (lamp.DriverDeviceId is null || deviceStates is null || !deviceStates.TryGetValue(lamp.DriverDeviceId, out var st)) return null;
        bool pressed = st == "Pressed";
        if (st is not ("Pressed" or "Released")) return null;
        return lamp.DriverInverted ? !pressed : pressed;
    }

    /// <summary>Live value of any lamp from GET /io (Emulator 1.4.0): the I: or O: data table bit, plus whether it is forced. Null when the host did not list the word.</summary>
    public static bool? IoValue(SimIoLamp lamp, SimHostIo? io, out bool forced)
    {
        forced = false;
        return io?.Bit(lamp.IsInput, lamp.Slot, lamp.Word, lamp.Bit, out forced);
    }

    /// <summary>Live value of an output lamp from GET /sim/outputs, or null when the host did not report that word.</summary>
    public static bool? OutputValue(SimIoLamp lamp, SimHostOutputs? outputs)
    {
        var slot = outputs?.Slots.FirstOrDefault(x => x.Slot == lamp.Slot);
        var word = slot?.Words.FirstOrDefault(x => x.Word == lamp.Word);
        if (word is null) return null;
        return ((word.Value >> lamp.Bit) & 1) != 0;
    }
}
