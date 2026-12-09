// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic I/O Configuration: slot table, Current Cards Available, SLC SLOT header
// round-trip, and I:/O: file sizes per slot. Catalog data comes only from
// Studio500.Expansion.ExpansionCatalog (the team's cited JSON/markdown).
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Studio500.Expansion;

namespace Studio500.Ladder;

/// <summary>One slot in the project's I/O Configuration (slot 0 is embedded I/O).</summary>
public sealed class IoSlot
{
    public int Number { get; set; }
    public string Catalog { get; set; } = "";
    public string Description { get; set; } = "";
    public int InWords { get; set; }
    public int OutWords { get; set; }
    /// <summary>G_FILE size as stored in the project, or the catalog size for a newly added card. Null if no G_FILE.</summary>
    public int? ConfigWords { get; set; }
    public bool IsEmbedded { get; set; }
    /// <summary>True when an imported G_FILE size differs from the module manual (the 1762-IT4 8 vs 5 conflict).</summary>
    public bool ConfigConflict { get; set; }
    public string? ConfigConflictNote { get; set; }
    public string? Trailing { get; set; }
    public string? ConfigDataLine { get; set; }
    public string? OriginalLine { get; set; }
}

/// <summary>Editable I/O Configuration for a Logic program. Slots 1..N stay contiguous, like RSLogix 500.</summary>
public sealed class IoConfiguration
{
    static readonly Regex SlotRx = new(
        @"^SLOT\s+(\d+)\s+(\S+)\s*(?:%\s*(.*?)\s*%)?\s*(.*)$",
        RegexOptions.Compiled);

    public string Bulletin { get; private set; }
    public string FamilyName { get; private set; }
    public int MaxModules { get; private set; }
    public ExpansionCatalog Catalog { get; }
    public List<IoSlot> Slots { get; } = new();
    public List<string> Warnings { get; } = new();

    IoConfiguration(ExpansionCatalog catalog, string bulletin)
    {
        Catalog = catalog;
        Bulletin = ExpansionCatalog.NormalizeBulletin(bulletin);
        var c = catalog.Controller(Bulletin) ?? throw new InvalidDataException("catalog has no controller " + Bulletin);
        MaxModules = c.MaxModules;
        FamilyName = c.Name;
    }

    public IoSlot Slot0 => Slots.First(s => s.Number == 0);
    public IEnumerable<IoSlot> ExpansionSlots => Slots.Where(s => s.Number > 0).OrderBy(s => s.Number);
    public int ExpansionCount => Slots.Count(s => s.Number > 0);
    public bool CanAdd => ExpansionCount < MaxModules;

    public static IoConfiguration FromProgram(LadderProgram program, ExpansionCatalog? catalog = null)
    {
        catalog ??= ExpansionCatalog.Load();
        string bulletin = BulletinOf(program);
        var cfg = FromHeader(program.SlcHeaderText, bulletin, catalog);
        return cfg;
    }

    public static IoConfiguration FromHeader(string? header, string bulletin, ExpansionCatalog? catalog = null)
    {
        catalog ??= ExpansionCatalog.Load();
        var cfg = new IoConfiguration(catalog, bulletin);
        cfg.ParseHeader(header);
        return cfg;
    }

    public static string BulletinOf(LadderProgram p)
    {
        var t = (p.Processor ?? "") + " " + (p.SlcHeaderText ?? "") + " " + (p.ProcessorOverride ?? "");
        if (t.Contains("1766", StringComparison.OrdinalIgnoreCase) || t.Contains("1400", StringComparison.OrdinalIgnoreCase))
            return "1766";
        if (InstructionSets.ProcessorOf(p) == "ML1400") return "1766";
        return "1763";
    }

    /// <summary>Current Cards Available: every catalog module this controller accepts. Never includes Other.</summary>
    public IReadOnlyList<ExpansionModule> CardsAvailable()
        => Catalog.CardsAvailable(Bulletin).Where(m => !ExpansionCatalog.IsOtherOption(m.Catalog)).ToList();

    public string? Add(string catalogNumber)
    {
        if (ExpansionCatalog.IsOtherOption(catalogNumber))
            return "Other - Requires I/O Card Type ID is not a module catalog and is not offered.";
        if (!CanAdd)
            return $"{FamilyName} takes at most {MaxModules} expansion module(s). Remove or replace a card first.";
        var mod = Catalog.Module(catalogNumber);
        if (mod is null) return $"'{catalogNumber}' is not in the expansion catalog.";
        if (mod.SupportedOn.Count > 0 && !mod.SupportedOn.Contains(Bulletin))
            return $"{mod.Catalog} is not listed for bulletin {Bulletin}.";
        int next = ExpansionCount + 1;
        Slots.Add(NewCard(next, mod, preserveUpload: null));
        return null;
    }

    public string? Remove(int slot)
    {
        if (slot <= 0) return "Slot 0 is embedded I/O and cannot be removed.";
        var hit = Slots.FirstOrDefault(s => s.Number == slot);
        if (hit is null) return $"There is no card in slot {slot}.";
        Slots.Remove(hit);
        int n = 1;
        foreach (var s in Slots.Where(s => s.Number > 0).OrderBy(s => s.Number).ToList())
            s.Number = n++;
        return null;
    }

    public string? Replace(int slot, string catalogNumber)
    {
        if (slot <= 0) return "Slot 0 is embedded I/O and cannot be replaced from the card list.";
        if (ExpansionCatalog.IsOtherOption(catalogNumber))
            return "Other - Requires I/O Card Type ID is not a module catalog and is not offered.";
        var hit = Slots.FirstOrDefault(s => s.Number == slot);
        if (hit is null) return $"There is no card in slot {slot}.";
        var mod = Catalog.Module(catalogNumber);
        if (mod is null) return $"'{catalogNumber}' is not in the expansion catalog.";
        var built = NewCard(slot, mod, preserveUpload: string.Equals(hit.Catalog, mod.Catalog, StringComparison.OrdinalIgnoreCase) ? hit : null);
        hit.Catalog = built.Catalog;
        hit.Description = built.Description;
        hit.InWords = built.InWords;
        hit.OutWords = built.OutWords;
        hit.ConfigWords = built.ConfigWords;
        hit.ConfigConflict = built.ConfigConflict;
        hit.ConfigConflictNote = built.ConfigConflictNote;
        hit.ConfigDataLine = built.ConfigDataLine;
        hit.Trailing = built.Trailing;
        hit.OriginalLine = null;
        return null;
    }

    /// <summary>Write the SLOT header back and resize per-slot I: and O: data files. Never shrinks an uploaded IT4 G_FILE of 8 to the catalog 5.</summary>
    public void ApplyTo(LadderProgram program)
    {
        RenumberExpansion();
        program.SlcHeaderText = WriteHeader(program.SlcHeaderText);
        SyncDataFiles(program);
    }

    public string WriteHeader(string? existing)
    {
        RenumberExpansion();
        string nl = existing is not null && existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var prefix = new StringBuilder();
        bool wroteSlots = false;
        if (!string.IsNullOrEmpty(existing))
        {
            var lines = SplitKeep(existing);
            int i = 0;
            while (i < lines.Count)
            {
                var raw = lines[i];
                var t = raw.TrimStart();
                if (t.StartsWith("SLOT ", StringComparison.Ordinal))
                {
                    // Drop original SLOT lines and their continuation lines; rewrite from Slots.
                    i++;
                    while (i < lines.Count && IsContinuation(lines[i])) i++;
                    if (!wroteSlots)
                    {
                        foreach (var s in Slots.OrderBy(s => s.Number))
                            WriteSlot(prefix, s, nl);
                        wroteSlots = true;
                    }
                    continue;
                }
                prefix.Append(raw);
                if (i < lines.Count - 1) prefix.Append(nl);
                i++;
            }
        }
        if (!wroteSlots)
        {
            if (prefix.Length > 0 && !prefix.ToString().EndsWith(nl, StringComparison.Ordinal)) prefix.Append(nl);
            if (!prefix.ToString().Contains("SLOT CONFIGURATION", StringComparison.OrdinalIgnoreCase))
            {
                prefix.Append("% PROCESSOR RACK CONFIGURATION INFORMATION %").Append(nl);
                prefix.Append("% SLOT CONFIGURATION INFORMATION %").Append(nl);
            }
            foreach (var s in Slots.OrderBy(s => s.Number))
                WriteSlot(prefix, s, nl);
        }
        var text = prefix.ToString();
        if (!text.EndsWith(nl, StringComparison.Ordinal)) text += nl;
        return text;
    }

    /// <summary>Sim ioConfig JSON (catalog + modules). Slot 0 is omitted; expansion only.</summary>
    public string ToSimIoConfigJson(string processorCatalog)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("catalog", processorCatalog);
            w.WritePropertyName("modules");
            w.WriteStartArray();
            foreach (var s in ExpansionSlots)
            {
                w.WriteStartObject();
                w.WriteNumber("slot", s.Number);
                w.WriteString("catalog", s.Catalog);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    /// <summary>Power and heat note for the UI. Sums current only when the catalog lists it. Does not invent watts or currents.</summary>
    public string PowerBudgetNote()
    {
        var c = Catalog.Controller(Bulletin);
        var sb = new StringBuilder();
        sb.Append("Load is drawn from the controller power supply. Calculated 5V DC and 24V DC current, and system loading in watts, must be less than the maximum allowable values (");
        sb.Append(Catalog.PowerBudgetCitation ?? "the controller user manuals");
        sb.Append("). ");
        if (c is not null)
        {
            if (c.MaxCurrent5V_mA is int m5 && c.MaxCurrent24V_mA is int m24)
                sb.Append($"Maximum accessory/expansion current named in the validation tables: {m5} mA at 5V DC, {m24} mA at 24V DC. ");
            if (c.MaxSystemLoading_W.Count > 0)
            {
                sb.Append("Maximum system loading: ");
                sb.Append(string.Join("; ", c.MaxSystemLoading_W.Select(kv => $"{kv.Value} W ({kv.Key.Replace('_', ' ')})")));
                sb.Append(". ");
            }
            if (!string.IsNullOrWhiteSpace(c.MaxCurrentNote))
                sb.Append(c.MaxCurrentNote).Append(' ');
        }
        if (!string.IsNullOrWhiteSpace(Catalog.PlacementSlotRestrictions))
            sb.Append(Catalog.PlacementSlotRestrictions).Append(' ');
        sb.Append("Ventilation: allow 50 mm (2 in.) of space on all sides (1763-UM001G line 1094; 1766-UM001P line 1254). ");
        sb.Append("Mount expansion horizontally (1763-UM001G line 1287; 1766-UM001P line 1450).");

        int? sum5 = 0, sum24Lo = 0, sum24Hi = 0;
        bool anyCurrent = false, missingCurrent = false, if4Conflict = false;
        var missing = new List<string>();
        foreach (var s in ExpansionSlots)
        {
            var mod = Catalog.Module(s.Catalog);
            if (mod is null) { missingCurrent = true; missing.Add(s.Catalog); continue; }
            if (mod.Current5V_mA is int v5 && mod.Current24V_mA is int v24)
            {
                anyCurrent = true;
                sum5 += v5;
                int lo = v24, hi = v24;
                if (mod.Current24VConflict_mA is int alt)
                {
                    lo = Math.Min(lo, alt);
                    hi = Math.Max(hi, alt);
                    if4Conflict = true;
                }
                sum24Lo += lo;
                sum24Hi += hi;
            }
            else
            {
                missingCurrent = true;
                missing.Add(s.Catalog);
            }
        }
        sb.Append('\n');
        if (!anyCurrent && ExpansionCount == 0)
            sb.Append("No expansion modules are installed, so there is no current sum to show.");
        else if (!anyCurrent)
            sb.Append("The catalog does not list a current draw for the installed modules, so a budget sum cannot be shown. No figures were invented.");
        else
        {
            sb.Append("Installed expansion current from the controller user-manual worksheets: ");
            sb.Append(sum5).Append(" mA at 5V DC, ");
            if (sum24Lo == sum24Hi) sb.Append(sum24Lo).Append(" mA at 24V DC.");
            else sb.Append(sum24Lo).Append(" to ").Append(sum24Hi).Append(" mA at 24V DC.");
            if (if4Conflict)
                sb.Append(" The 1762-IF4 24V figure is a conflict: 50 mA in 1763-UM001G line 9033 and 1766-UM001P line 14218, and 80 mA in 1762-IN012D lines 780-781. Both are shown; neither was chosen.");
            if (missingCurrent)
                sb.Append(" No current is listed for ").Append(string.Join(", ", missing)).Append(", so those cards are omitted from the sum.");
        }
        sb.Append(" The catalog does not give per-module watts, so a system-loading (heat) sum cannot be calculated.");
        return sb.ToString();
    }

    public string? It4ConflictNote()
    {
        var notes = ExpansionSlots
            .Where(s => s.ConfigConflict && !string.IsNullOrWhiteSpace(s.ConfigConflictNote))
            .Select(s => $"Slot {s.Number} ({s.Catalog}): {s.ConfigConflictNote}")
            .ToList();
        return notes.Count == 0 ? null : string.Join("\n", notes);
    }

    void ParseHeader(string? header)
    {
        Slots.Clear();
        Warnings.Clear();
        if (string.IsNullOrEmpty(header))
        {
            Slots.Add(DefaultEmbedded());
            return;
        }
        var lines = SplitKeep(header);
        for (int i = 0; i < lines.Count; i++)
        {
            var t = lines[i].TrimEnd('\r');
            var m = SlotRx.Match(t.TrimEnd());
            if (!m.Success) continue;
            int num = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            string cat = m.Groups[2].Value.Trim();
            string desc = m.Groups[3].Success ? m.Groups[3].Value.Trim() : "";
            string rest = m.Groups[4].Value.Trim();
            int inW = IntField(rest, "SCAN_IN") ?? 0;
            int outW = IntField(rest, "SCAN_OUT") ?? 0;
            int? g = IntField(rest, "G_FILE");
            string? trailing = TrailingAfter(rest);
            string? dataLine = null;
            int j = i + 1;
            if (j < lines.Count && IsContinuation(lines[j]))
            {
                dataLine = lines[j].TrimEnd('\r');
                i = j;
            }
            var slot = new IoSlot
            {
                Number = num,
                Catalog = cat,
                Description = desc,
                InWords = inW,
                OutWords = outW,
                ConfigWords = g,
                IsEmbedded = num == 0,
                Trailing = trailing,
                ConfigDataLine = dataLine,
                OriginalLine = t,
            };
            FlagConflict(slot, uploaded: true);
            Slots.Add(slot);
        }
        if (Slots.All(s => s.Number != 0))
            Slots.Insert(0, DefaultEmbedded());
        RenumberExpansion();
    }

    void FlagConflict(IoSlot slot, bool uploaded)
    {
        slot.ConfigConflict = false;
        slot.ConfigConflictNote = null;
        if (slot.IsEmbedded) return;
        var mod = Catalog.Module(slot.Catalog);
        if (mod is null) return;
        if (mod.ConfigWords is int cited && slot.ConfigWords is int have && have != cited)
        {
            slot.ConfigConflict = true;
            slot.ConfigConflictNote =
                $"{mod.Catalog}: this project has G_FILE {have}, but the module manual lists {cited} configuration word(s)"
                + (string.IsNullOrWhiteSpace(mod.ConfigWordsNote) ? "." : " (" + OneLine(mod.ConfigWordsNote) + ").")
                + " The uploaded G_FILE was not changed.";
        }
        else if (uploaded && string.Equals(slot.Catalog, "1762-IT4", StringComparison.OrdinalIgnoreCase)
                 && slot.ConfigWords is int g && g != 5)
        {
            // The catalog flags this even if the module record was already applied.
            slot.ConfigConflict = true;
            slot.ConfigConflictNote =
                "1762-IT4: this project has G_FILE " + g + ", but 1762-UM002A states five configuration words (words 0-4). "
                + "The reason for the extra words is UNVERIFIED. The uploaded G_FILE was not changed.";
        }
    }

    IoSlot NewCard(int slot, ExpansionModule mod, IoSlot? preserveUpload)
    {
        var s = new IoSlot
        {
            Number = slot,
            Catalog = mod.Catalog,
            Description = mod.Description,
            InWords = mod.InWords,
            OutWords = mod.OutWords,
            ConfigWords = preserveUpload?.ConfigWords ?? (mod.ConfigWords is int cw && cw > 0 ? cw : null),
            IsEmbedded = false,
            Trailing = preserveUpload?.Trailing,
            ConfigDataLine = preserveUpload is not null && preserveUpload.ConfigWords == (preserveUpload.ConfigWords)
                ? preserveUpload.ConfigDataLine
                : null,
        };
        if (preserveUpload is null && s.ConfigWords is int n && n > 0)
            s.ConfigDataLine = "     " + string.Join(' ', Enumerable.Repeat("0", n));
        FlagConflict(s, uploaded: preserveUpload?.ConfigConflict == true || (preserveUpload?.ConfigWords is int pg && mod.ConfigWords is int mg && pg != mg));
        if (s.ConfigConflict && preserveUpload is not null)
            FlagConflict(s, uploaded: true);
        return s;
    }

    IoSlot DefaultEmbedded()
    {
        // Header template sizes from BlankProgram (verbatim RSLogix exports). Totals remain capture-only in the catalog.
        bool ml1400 = Bulletin == "1766";
        return new IoSlot
        {
            Number = 0,
            Catalog = ml1400 ? "Bul.1766" : "Bul.1763",
            Description = ml1400 ? "Bul.1766     MicroLogix 1400 Series B" : "Bul.1763     MicroLogix 1100 Series B",
            InWords = 8,
            OutWords = 6,
            ConfigWords = 17,
            IsEmbedded = true,
        };
    }

    void RenumberExpansion()
    {
        int n = 1;
        foreach (var s in Slots.Where(s => s.Number > 0).OrderBy(s => s.Number).ToList())
            s.Number = n++;
    }

    void WriteSlot(StringBuilder sb, IoSlot s, string nl)
    {
        if (!string.IsNullOrEmpty(s.OriginalLine) && s.Number == 0)
        {
            sb.Append(s.OriginalLine.TrimEnd('\r')).Append(nl);
            if (!string.IsNullOrEmpty(s.ConfigDataLine))
                sb.Append(s.ConfigDataLine.TrimEnd('\r')).Append(nl);
            return;
        }
        sb.Append("SLOT ").Append(s.Number).Append(' ').Append(s.Catalog);
        if (s.Catalog.Length < 14) sb.Append(' ', 14 - s.Catalog.Length);
        if (!string.IsNullOrEmpty(s.Description))
            sb.Append(" % ").Append(s.Description).Append(" %  ");
        else sb.Append("  ");
        sb.Append("SCAN_IN ").Append(s.InWords).Append(" SCAN_OUT ").Append(s.OutWords);
        if (s.ConfigWords is int g)
            sb.Append("  G_FILE ").Append(g);
        if (!string.IsNullOrWhiteSpace(s.Trailing) && s.ConfigWords is null)
        {
            if (!s.Trailing!.TrimStart().StartsWith("IOCARD", StringComparison.Ordinal))
                sb.Append(' ');
            else sb.Append(' ');
            sb.Append(s.Trailing.Trim());
        }
        sb.Append(nl);
        if (s.ConfigWords is int && !string.IsNullOrEmpty(s.ConfigDataLine))
            sb.Append(s.ConfigDataLine.TrimEnd('\r')).Append(nl);
        else if (s.ConfigWords is int n && n > 0 && string.IsNullOrEmpty(s.ConfigDataLine))
            sb.Append("     ").Append(string.Join(' ', Enumerable.Repeat("0", n))).Append(nl);
        else if (!string.IsNullOrEmpty(s.ConfigDataLine) && s.ConfigWords is null)
            sb.Append(s.ConfigDataLine.TrimEnd('\r')).Append(nl);
    }

    void SyncDataFiles(LadderProgram program)
    {
        bool hadIo = program.Data.ContainsKey("I1") || program.Data.ContainsKey("O0")
            || program.IoSlotImages.Count > 0
            || program.DataOrder.Any(n => n.StartsWith("I:", StringComparison.Ordinal) || n.StartsWith("O:", StringComparison.Ordinal));
        bool needIo = hadIo || ExpansionCount > 0;
        if (!needIo) return;

        foreach (var s in Slots.OrderBy(s => s.Number))
        {
            SetImage(program, 'I', s.Number, s.InWords);
            SetImage(program, 'O', s.Number, s.OutWords);
        }
        // Drop images for slots that no longer exist (after a remove).
        int max = Slots.Max(s => s.Number);
        foreach (var key in program.IoSlotImages.Keys.ToList())
        {
            if (!TryParseIoName(key, out var dir, out var slot)) continue;
            if (slot > max || !Slots.Any(s => s.Number == slot && (dir == 'I' ? s.InWords : s.OutWords) > 0))
            {
                program.IoSlotImages.Remove(key);
                program.DataRaw.Remove(key);
                program.DataOrder.Remove(key);
            }
        }
    }

    static void SetImage(LadderProgram program, char dir, int slot, int words)
    {
        string name = dir + ":" + slot.ToString(CultureInfo.InvariantCulture);
        if (words <= 0)
        {
            program.IoSlotImages.Remove(name);
            program.DataRaw.Remove(name);
            program.DataOrder.Remove(name);
            if (slot == 0)
            {
                string key = dir == 'I' ? "I1" : "O0";
                program.Data.Remove(key);
            }
            return;
        }
        var existing = program.GetIoImage(dir, slot);
        var list = existing is { Count: > 0 } ? existing.ToList() : new List<int>();
        if (list.Count < words) list.AddRange(Enumerable.Repeat(0, words - list.Count));
        else if (list.Count > words) list.RemoveRange(words, list.Count - words);
        program.SetIoImage(dir, slot, list);
        if (!program.DataOrder.Contains(name, StringComparer.Ordinal))
        {
            int at = program.DataOrder.FindLastIndex(n => n.StartsWith(dir + ":", StringComparison.Ordinal));
            if (at >= 0) program.DataOrder.Insert(at + 1, name);
            else
            {
                int firstData = program.DataOrder.FindIndex(n => n.StartsWith("DATA", StringComparison.Ordinal) || n.Length > 0);
                if (dir == 'O') program.DataOrder.Insert(0, name);
                else
                {
                    int afterO = program.DataOrder.FindLastIndex(n => n.StartsWith("O:", StringComparison.Ordinal));
                    program.DataOrder.Insert(afterO >= 0 ? afterO + 1 : 0, name);
                }
            }
        }
        program.DataRaw.Remove(name);
    }

    public static bool TryParseIoName(string name, out char dir, out int slot)
    {
        dir = '\0'; slot = -1;
        var t = name.Trim();
        if (t.Length < 3 || t[1] != ':') return false;
        if (t[0] is not ('I' or 'O')) return false;
        if (!int.TryParse(t.AsSpan(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out slot)) return false;
        dir = t[0];
        return slot >= 0;
    }

    static int? IntField(string rest, string name)
    {
        var m = Regex.Match(rest, @"\b" + Regex.Escape(name) + @"\s+(\d+)", RegexOptions.IgnoreCase);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    static string? TrailingAfter(string rest)
    {
        var m = Regex.Match(rest, @"\bIOCARD\b.*$", RegexOptions.IgnoreCase);
        return m.Success ? m.Value.Trim() : null;
    }

    static bool IsContinuation(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        var t = line.TrimStart();
        if (t.StartsWith("SLOT ", StringComparison.Ordinal)) return false;
        if (t.StartsWith("START ", StringComparison.Ordinal)) return false;
        if (t.StartsWith("PROJECT", StringComparison.Ordinal)) return false;
        if (t.StartsWith("%", StringComparison.Ordinal) && t.IndexOf("SLOT CONFIGURATION", StringComparison.OrdinalIgnoreCase) < 0)
        {
            // "% PROCESSOR..." banners are not continuation. A G_FILE data line is indented numbers.
        }
        if (t.StartsWith("%", StringComparison.Ordinal)) return false;
        return line.StartsWith(' ') || line.StartsWith('\t') || Regex.IsMatch(t, @"^\d") || t.StartsWith("IOCARD", StringComparison.Ordinal);
    }

    static List<string> SplitKeep(string text)
        => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();

    static string OneLine(string s)
        => s.Replace("\r\n", " ").Replace('\n', ' ').Trim();
}

/// <summary>Helpers for per-slot I: / O: image words (DATA I:n and DATA O:n in an .SLC).</summary>
public static class IoSlotImages
{
    public static List<int>? GetIoImage(this LadderProgram p, char dir, int slot)
    {
        string name = dir + ":" + slot.ToString(CultureInfo.InvariantCulture);
        if (p.IoSlotImages.TryGetValue(name, out var w) && w.Count > 0) return w;
        if (slot == 0)
        {
            string key = dir == 'I' ? "I1" : "O0";
            if (p.Data.TryGetValue(key, out var df)) return df.Words;
        }
        return null;
    }

    public static void SetIoImage(this LadderProgram p, char dir, int slot, List<int> words)
    {
        string name = dir + ":" + slot.ToString(CultureInfo.InvariantCulture);
        p.IoSlotImages[name] = words;
        if (slot == 0)
        {
            string key = dir == 'I' ? "I1" : "O0";
            char type = dir;
            int fn = dir == 'I' ? 1 : 0;
            p.Data[key] = new DataFile(type.ToString(), fn, words);
        }
    }
}
