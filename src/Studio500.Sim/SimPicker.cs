// Copyright (c) Bartlow Enterprises. All rights reserved.
// Address dropdown contents: only points the project controller and its ioConfig slots offer,
// grouped by slot, I: and O: in separate lists, filtered by what the field expects. Reserved words are never offered.
// Points another follow writer already owns are listed greyed with the owner (one-writer rule). No free typing.
using Studio500.Sim.Contracts;

namespace Studio500.Sim;

/// <summary>What a field expects.</summary>
public enum SimPickKind
{
    InputBit,       // device feedback / sensor, rule THEN, generic state bit, discrete fault target
    OutputBit,      // device coil (what the PLC drives)
    InputWord,      // analog device input, stuckAt target
    OutputWord,     // analog follow source
    ConditionBit,   // WHEN on/off/rising/falling: O:, I: or documented data-table bits
    ConditionWord,  // WHEN above/below/between: analog I:/O: words or documented data-table words
}

/// <summary>Which list of the dropdown. A field offers one or more of these; each is shown on its own.</summary>
public enum SimPickList { Inputs, Outputs, DataTable }

public sealed record SimPickOption(
    string Address, SimPickList List, string Group, int Slot, bool Selectable, string? Owner, string? Symbol, string? Description, string Label,
    string? Note = null)
{
    /// <summary>Shown beside an analog word whose raw range is unknown (IoWord.RangeKnown false).</summary>
    public const string RangeUnknown = "range unknown";

    /// <summary>Text the type-to-filter matches: address, symbol, description, slot heading.</summary>
    public string SearchText => $"{Address} {Symbol} {Description} {Group}";
}

/// <summary>The field asking. Self = "device id" / "rule id" of the item being edited. IsWriter = the field makes the sim write that input.</summary>
public readonly record struct SimPickContext(string? Self, bool IsWriter, bool SelfIsLatch = false);

public static class SimPicker
{
    public static IReadOnlyList<SimPickList> ListsFor(SimPickKind kind) => kind switch
    {
        SimPickKind.InputBit or SimPickKind.InputWord => new[] { SimPickList.Inputs },
        SimPickKind.OutputBit or SimPickKind.OutputWord => new[] { SimPickList.Outputs },
        _ => new[] { SimPickList.Outputs, SimPickList.Inputs, SimPickList.DataTable },
    };

    /// <param name="docs">Address to (symbol, description) from the project .EAS; null when there is none.</param>
    /// <param name="documentedTable">Documented data-table addresses (B, N, T, C) from the .EAS, for WHEN conditions.</param>
    public static List<SimPickOption> Options(SimIoLayout layout, SimPickKind kind, SimPickList list, SimPickContext ctx,
        SimDocument? doc, ISimTable? table, Func<string, (string? Symbol, string? Description)>? docs, IEnumerable<string>? documentedTable = null)
    {
        var result = new List<SimPickOption>();
        if (!ListsFor(kind).Contains(list)) return result;
        bool wantWord = kind is SimPickKind.InputWord or SimPickKind.OutputWord or SimPickKind.ConditionWord;
        var owners = doc is not null && ctx.IsWriter ? SimValidator.InputWriters(doc, layout, table) : null;

        if (list == SimPickList.DataTable)
        {
            foreach (var a in (documentedTable ?? Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal))
            {
                if (!SimAddress.TryResolve(a, layout, table, out var r, out _)) continue;
                if (r.Kind is not (SimAddrKind.TableBit or SimAddrKind.TableWord) || r.IsWord != wantWord) continue;
                var (sym, desc) = docs?.Invoke(r.Text) ?? (null, null);
                result.Add(new SimPickOption(r.Text, list, "Data table (documented in the project)", -1, true, null, sym, desc, "data table"));
            }
            return result;
        }

        bool inputs = list == SimPickList.Inputs;
        foreach (var pt in layout.Points())
        {
            if (pt.IsInput != inputs) continue;
            if (wantWord != (pt.Kind == SimWordKind.Analog)) continue;
            var (sym, desc) = docs?.Invoke(pt.Address) ?? (null, null);
            string? owner = null;
            if (owners is not null && inputs && owners.TryGetValue(pt.Address, out var ws))
            {
                var others = ws.Where(w => !string.Equals(w.Who, ctx.Self, StringComparison.Ordinal)).ToList();
                bool clash = others.Count > 0 && (!ctx.SelfIsLatch || others.Any(w => !w.Latch));
                if (clash) owner = string.Join(", ", others.Select(w => OwnerName(doc!, w.Who) + (w.Latch ? " (latch/unlatch)" : "")));
            }
            // An analog word with an unknown range is listed as "range unknown"; a field that would drive it cannot pick it.
            string? note = pt.Kind == SimWordKind.Analog && !pt.RangeKnown ? SimPickOption.RangeUnknown : null;
            bool canPick = owner is null && !(note is not null && ctx.IsWriter && inputs);
            result.Add(new SimPickOption(pt.Address, list, layout.SlotTitle(pt.Slot), pt.Slot, canPick, owner, sym, desc, pt.Label, note));
        }
        return result;
    }

    /// <summary>"Clamp cylinder (device cyl1)".</summary>
    public static string OwnerName(SimDocument doc, string who)
    {
        var parts = who.Split(' ', 2);
        if (parts.Length < 2) return who;
        string? name = parts[0] == "device" ? doc.Devices.FirstOrDefault(d => d.Id == parts[1])?.Name
            : parts[0] == "rule" ? doc.Rules.FirstOrDefault(r => r.Id == parts[1])?.Name : null;
        return string.IsNullOrWhiteSpace(name) ? who : $"{name} ({who})";
    }

    /// <summary>Type-to-filter: every word of the filter must appear (address, symbol, description or slot heading).</summary>
    public static IEnumerable<SimPickOption> Filter(IEnumerable<SimPickOption> options, string? filter)
    {
        var words = (filter ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return options.Where(o => words.All(w => o.SearchText.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }
}
