using System.Text.Json;
using Studio500Emulator.MachineSim;

namespace Studio500Emulator;

/// <summary>One I/O word as the faceplate and GET /io show it (Emulator 1.4.0).</summary>
public sealed record IoWordView(string Dir, string Address, int Slot, int WordInSlot, int FlatWord, string Kind, ushort PointMask,
    ushort Value, ushort ForceMask, ushort ForceValue, int RawMin, int RawMax, string Label);

/// <summary>One slot of the configured I/O: slot 0 = the embedded I/O of the controller, 1.. = the expansion modules of the loaded program.</summary>
public sealed record IoSlotView(int Slot, string Catalog, bool Embedded, IReadOnlyList<IoWordView> Inputs, IReadOnlyList<IoWordView> Outputs);

public sealed partial class EmulatorHost
{
    /// <summary>Where the I/O layout came from ("SLC SLOT lines", "ioConfig JSON", ...). Set by <see cref="ModelLoader"/>.</summary>
    public string LayoutSource { get; set; } = "";

    /// <summary>
    /// Every configured slot with its catalog and I/O words, exactly as the loaded program's I/O configuration lists them
    /// (nothing is added). Values are the I: and O: data tables, forces are overlaid per word.
    /// </summary>
    public IReadOnlyList<IoSlotView> IoSlots()
    {
        lock (Gate)
        {
            var lay = Io.Layout;
            var slots = new SortedDictionary<int, (string Cat, List<IoWordView> In, List<IoWordView> Out)>();
            slots[0] = (lay.Catalog, new(), new());
            foreach (var m in lay.Expansion) slots[m.Slot] = (m.Catalog, new(), new());
            for (int w = 0; w < lay.InputWordCount; w++)
            {
                var (slot, sw) = lay.InputMap[w]; var info = lay.Inputs[w];
                if (!slots.TryGetValue(slot, out var s)) continue;
                Data.TryGetWord(1, BenchFiles.TypeI, slot, sw, out ushort v);
                s.In.Add(new IoWordView("I", $"I:{slot}.{sw}", slot, sw, w, info.Kind.ToString(), info.PointMask, v,
                    info.Kind == IoWordKind.Discrete ? Io.InputForceMask(w) : (ushort)0, info.Kind == IoWordKind.Discrete ? Io.InputForceValue(w) : (ushort)0,
                    info.RawMin, info.RawMax, info.Label));
            }
            for (int w = 0; w < lay.OutputWordCount; w++)
            {
                var (slot, sw) = lay.OutputMap[w]; var info = lay.Outputs[w];
                if (!slots.TryGetValue(slot, out var s)) continue;
                Data.TryGetWord(0, BenchFiles.TypeO, slot, sw, out ushort v);
                s.Out.Add(new IoWordView("O", $"O:{slot}.{sw}", slot, sw, w, info.Kind.ToString(), info.PointMask, v,
                    info.Kind == IoWordKind.Discrete ? Io.OutputForceMask(w) : (ushort)0, info.Kind == IoWordKind.Discrete ? Io.OutputForceValue(w) : (ushort)0,
                    info.RawMin, info.RawMax, info.Label));
            }
            return slots.Select(kv => new IoSlotView(kv.Key, kv.Value.Cat, kv.Key == 0, kv.Value.In, kv.Value.Out)).ToList();
        }
    }

    public string IoJson()
    {
        var slots = IoSlots();
        return JsonSerializer.Serialize(new
        {
            ok = true,
            catalog = Io.Layout.Catalog,
            layoutSource = LayoutSource,
            simLoaded = Io.FieldActive,
            // Honest labelling: the slot list and catalogs come from the program file; the per-word meaning of the embedded
            // 1766 words beyond I:0.0/0.1 and O:0.0 is not verified (Ml1400Model.Unknowns).
            slots,
        });
    }

    /// <summary>
    /// Set one simulated field input. With a Machine Sim loaded it writes the field image (the sim owns it); without one it writes the I: data
    /// table directly, which the input scan then keeps (forces still win). Discrete words take bit + value, analog words take raw.
    /// Reserved words and bits outside the module's point mask are refused.
    /// </summary>
    public string SetSimInput(int slot, int word, int? bit, bool on, int? raw)
    {
        lock (Gate)
        {
            var lay = Io.Layout;
            int flat = -1;
            for (int w = 0; w < lay.InputWordCount; w++) if (lay.InputMap[w] == (slot, word)) { flat = w; break; }
            if (flat < 0) throw new InvalidDataException($"no input word I:{slot}.{word} in this I/O configuration");
            var info = lay.Inputs[flat];
            if (info.Kind == IoWordKind.Reserved) throw new InvalidDataException($"I:{slot}.{word} is reserved (its meaning is not documented); it is not written");
            if (!Data.TryGetWord(1, BenchFiles.TypeI, slot, word, out ushort cur)) throw new InvalidDataException($"I:{slot}.{word} is not in the data table");
            ushort next;
            if (info.Kind == IoWordKind.Discrete)
            {
                if (bit is not int b || b < 0 || b > 15) throw new InvalidDataException("bit 0..15 is required for a discrete input word");
                if ((info.PointMask & (1 << b)) == 0) throw new InvalidDataException($"I:{slot}.{word}/{b} is not a terminal of this module");
                if (Io.FieldActive) { Io.Field.SetBit(flat, b, on); next = (ushort)Io.GetField(flat); }
                else next = on ? (ushort)(cur | (1 << b)) : (ushort)(cur & ~(1 << b));
            }
            else
            {
                if (raw is not int r) throw new InvalidDataException("raw is required for an analog input word");
                if (info.RangeKnown && (r < info.RawMin || r > info.RawMax)) throw new InvalidDataException($"raw {r} outside {info.RawMin}..{info.RawMax}");
                if (r < short.MinValue || r > ushort.MaxValue) throw new InvalidDataException("raw does not fit a 16 bit word");
                next = unchecked((ushort)r);
                if (Io.FieldActive) Io.Field.SetWord(flat, next, 0xFFFF);
            }
            if (!Io.FieldActive) Data.TrySetIoWord(1, BenchFiles.TypeI, slot, word, next);
            return JsonSerializer.Serialize(new { ok = true, address = $"I:{slot}.{word}", value = next, simLoaded = Io.FieldActive });
        }
    }

    /// <summary>Body: {"slot":1,"word":0,"bit":3,"value":true} or {"slot":4,"word":0,"raw":512}. Slot defaults to 0.</summary>
    public string SetSimInputJson(string body)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var r = doc.RootElement;
        int Int(string n, int d) => r.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : d;
        int slot = Int("slot", 0);
        if (!r.TryGetProperty("word", out _)) throw new InvalidDataException("{\"slot\":n,\"word\":n,\"bit\":n,\"value\":true|false} or {\"slot\":n,\"word\":n,\"raw\":n}");
        int word = Int("word", 0);
        int? bit = r.TryGetProperty("bit", out var bp) && bp.ValueKind == JsonValueKind.Number ? bp.GetInt32() : null;
        int? raw = r.TryGetProperty("raw", out var rp) && rp.ValueKind == JsonValueKind.Number ? rp.GetInt32() : null;
        bool on = !r.TryGetProperty("value", out var vp) || vp.ValueKind switch { JsonValueKind.False => false, JsonValueKind.Number => vp.GetInt32() != 0, JsonValueKind.String => vp.GetString() is "1" or "true" or "on", _ => true };
        return SetSimInput(slot, word, bit, on, raw);
    }
}
