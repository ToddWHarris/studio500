// Copyright (c) Bartlow Enterprises. All rights reserved.
// Search > Goto (Ctrl+G) for Studio 500 Logic, 5 Dec 2026. Pure text-to-target logic; the window lives in Studio500.Desktop.
//
// What RSLogix 500 does (cited): Search > Goto or Ctrl+G opens the Goto dialog; it navigates to a program file, rung,
// data table file, cross reference report, or an address or symbol in the Address/Symbol Editor; the person enters a
// program file and rung number, address, or symbol in one entry field; "an appropriate Go to What button is selected
// automatically as you type in the field. Make sure the correct item is selected."; then Go To (help 199716;
// LG500-GR002J-EN-E p. 31 and p. 36). A rung can be in the current program file or another file of the same project.
//
// Studio 500 choices that are NOT cited from RSLogix 500 (our design, unverified against the real dialog):
//   - Typing "2:15", "LAD 2:15" or "2 15" means program file 2 rung 15; a bare "15" means rung 15 of the open file.
//     (RSLogix numbers rungs from 0; so does Logic.)
//   - "Address in ladder" goes to the instruction that uses the address; going again with the same text steps to the
//     next use. RSLogix 500's Goto address lands in the Address/Symbol Editor, not on a rung; Logic's Cross Reference
//     "Go to Rung" is the nearest Logic behavior, so that is what this does.
//   - "Data table element" opens the data file window on that element (N7:3, B3:1, T4:0). Only addresses of files that are
//     in the project resolve; nothing is invented, and an element past the end of the file is refused with the valid range.
//   - A symbol is looked up in the project's documentation (case-insensitive, one match only).
using System.Text.RegularExpressions;

namespace Studio500.Ladder;

public enum GotoKind { Rung, Address, DataElement, Error }

public enum GotoMode { Auto, Rung, Address, DataFile }

public sealed record GotoTarget(GotoKind Kind, string Message, GotoMode Mode = GotoMode.Auto, int File = 0, int Rung = 0, int Instruction = 0,
                                string? Address = null, string? Mnemonic = null, string? DataKey = null, IReadOnlyList<string>? CellCandidates = null,
                                int Uses = 0, int UseIndex = 0, string? Symbol = null)
{
    public bool Ok => Kind != GotoKind.Error;
}

public static class GotoResolver
{
    public const string Cite = "RSLogix 500 help 199716 (Use Goto); LG500-GR002J-EN-E p. 31 and p. 36 (Ctrl+G)";

    static readonly Regex FileRung = new(@"^(?:LAD\s*)?(\d+)\s*[:.,;\s]\s*(?:R\s*)?(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex JustRung = new(@"^(?:R\s*)?(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Which Go to What the text looks like (the dialog selects it as the person types). Never throws.</summary>
    public static GotoMode Guess(LadderProgram p, string text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return GotoMode.Rung;
        if (FileRung.IsMatch(t) || JustRung.IsMatch(t)) return GotoMode.Rung;
        if (Regex.IsMatch(t.ToUpperInvariant(), @"^([A-Z]{1,2})(\d+):?$") && p.Data.ContainsKey(t.TrimEnd(':').ToUpperInvariant())) return GotoMode.DataFile;
        var addr = ResolveAddressText(p, t, out _);
        if (addr is null) return GotoMode.Address;
        return CrossReference.Find(p, addr).Exact.Count > 0 ? GotoMode.Address : GotoMode.DataFile;
    }

    /// <summary>The text as an address: itself when it parses, else the address of a symbol with that name. Null when neither.</summary>
    static string? ResolveAddressText(LadderProgram p, string t, out string? symbol)
    {
        symbol = null;
        if (t.StartsWith("#", StringComparison.Ordinal)) return null;
        if (CrossReference.TryKey(t, out _, out _)) return t.ToUpperInvariant();
        // File only ("N7", "N7:") is a data file, handled by the caller.
        var bySym = AddressAssist.ResolveSymbol(p, t);
        if (bySym is not null) { symbol = t.ToUpperInvariant(); return bySym; }
        return null;
    }

    /// <summary>Resolve what the person typed. <paramref name="occurrence"/> picks the nth use of an address (0 first); it wraps.</summary>
    public static GotoTarget Resolve(LadderProgram p, string text, GotoMode mode, int currentFile, int occurrence = 0)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return Err(mode, "Type a program file and rung (2:15), an address (B3:0/1), a data file (N7) or a symbol.");
        if (mode == GotoMode.Auto) mode = Guess(p, t);
        return mode switch
        {
            GotoMode.Rung => ResolveRung(p, t, currentFile),
            GotoMode.Address => ResolveAddress(p, t, occurrence),
            _ => ResolveData(p, t),
        };
    }

    static GotoTarget Err(GotoMode m, string msg) => new(GotoKind.Error, msg, m);

    static GotoTarget ResolveRung(LadderProgram p, string t, int currentFile)
    {
        int file, rung;
        var m = FileRung.Match(t);
        if (m.Success) { file = int.Parse(m.Groups[1].Value); rung = int.Parse(m.Groups[2].Value); }
        else if (JustRung.Match(t) is { Success: true } j) { file = currentFile; rung = int.Parse(j.Groups[1].Value); }
        else return Err(GotoMode.Rung, "\"" + t + "\" is not a rung. Type file:rung, for example 2:15, or just a rung number for the open file.");
        var pf = p.FindFile(file);
        if (pf is null) return Err(GotoMode.Rung, "Program file " + file + " is not in this project (files: " + string.Join(", ", p.Files.OrderBy(f => f.Number).Select(f => f.Number)) + ").");
        if (pf.Rungs.Count == 0) return Err(GotoMode.Rung, "Program file " + file + " has no rungs.");
        if (rung < 0 || rung >= pf.Rungs.Count)
            return Err(GotoMode.Rung, "Program file " + file + " has rungs 0 to " + (pf.Rungs.Count - 1) + "; rung " + rung + " is not there.");
        return new GotoTarget(GotoKind.Rung, "Go to " + CrossReference.GoToRungLabel(file, rung).Replace("Go to ", ""), GotoMode.Rung, file, rung);
    }

    static GotoTarget ResolveAddress(LadderProgram p, string t, int occurrence)
    {
        var addr = ResolveAddressText(p, t, out var sym);
        if (addr is null) return Err(GotoMode.Address, "\"" + t + "\" is not an address or a symbol of this project.");
        var x = CrossReference.Find(p, addr);
        if (x.Error is not null) return Err(GotoMode.Address, x.Error);
        if (x.Exact.Count == 0)
            return Err(GotoMode.Address, addr + " is not used in any ladder rung. Use Data table element to open it in the data file.");
        int i = ((occurrence % x.Exact.Count) + x.Exact.Count) % x.Exact.Count;
        var h = x.Exact[i];
        return new GotoTarget(GotoKind.Address, addr + (sym is null ? "" : " (" + sym + ")") + ": use " + (i + 1) + " of " + x.Exact.Count + " at " + h.File + ":" + h.Rung + " (" + h.Mnemonic + ")",
            GotoMode.Address, h.File, h.Rung, h.Instruction, addr, h.Mnemonic, Uses: x.Exact.Count, UseIndex: i, Symbol: sym);
    }

    static GotoTarget ResolveData(LadderProgram p, string t)
    {
        // A data file by itself: "N7", "N7:", "B3".
        var fm = Regex.Match(t.ToUpperInvariant(), @"^([A-Z]{1,2})(\d+):?$");
        if (fm.Success && FileTypes.IsKnownType(fm.Groups[1].Value))
        {
            string key = fm.Groups[1].Value + fm.Groups[2].Value;
            if (!p.Data.ContainsKey(key)) return Err(GotoMode.DataFile, "Data file " + key + " is not in this project (files: " + string.Join(", ", p.Data.Keys) + ").");
            return new GotoTarget(GotoKind.DataElement, "Data file " + key, GotoMode.DataFile, DataKey: key, CellCandidates: Array.Empty<string>());
        }
        var addr = ResolveAddressText(p, t, out var sym);
        if (addr is null) return Err(GotoMode.DataFile, "\"" + t + "\" is not a data table address, a data file (N7) or a symbol of this project.");
        if (!CrossReference.TryKey(addr, out var k, out var err)) return Err(GotoMode.DataFile, err ?? (addr + " is not a data table address"));
        string dk = k.Type + k.FileNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!p.Data.TryGetValue(dk, out var df)) return Err(GotoMode.DataFile, "Data file " + dk + " is not in this project (files: " + string.Join(", ", p.Data.Keys) + ").");
        int words = df.WordsPerElement;
        int elements = df.ElementCount;
        // O, I and S files address a word of the slot or status file; others address an element.
        int elem = k.Element;
        if (elem < 0 || elem >= elements)
            return Err(GotoMode.DataFile, dk + " has elements 0 to " + (elements - 1) + "; element " + elem + " is not there.");
        var cands = new List<string> { addr };
        string baseEl = k.Type is 'O' or 'I' or 'S' ? $"{k.Type}:{k.Element}" : $"{k.Type}{k.FileNumber}:{k.Element}";
        if (!cands.Contains(baseEl)) cands.Add(baseEl);
        if (k.Word != 0 || k.Bit is not null)
        {
            string w = k.Type is 'O' or 'I' ? $"{k.Type}:{k.Element}.{k.Word}" : baseEl;
            if (!cands.Contains(w)) cands.Add(w);
        }
        return new GotoTarget(GotoKind.DataElement, "Data table " + dk + ", element " + elem + (sym is null ? "" : " (" + sym + ")"),
            GotoMode.DataFile, Address: addr, DataKey: dk, CellCandidates: cands, Symbol: sym);
    }
}
