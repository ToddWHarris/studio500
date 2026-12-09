// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix 500 Comms menu and online-bar drop-downs, named from the RSLogix 500
// help (LG500-GR002J-EN-E and "Online toolbar - Program/Processor Status",
// "Go Offline", "Clear a processor fault", "Test Single Step", "Force Table").
// Write items stay gated; this file lists labels only and never sends a PLC command.
namespace Studio500.Ladder;

public static class RsLogixMenus
{
    public const string WriteGate = "asks for confirmation and is recorded in the write log";

    public sealed record Item(string Name, bool Write = false, string? Header = null, Item[]? Children = null, bool NotSupported = false, string? Shortcut = null)
    {
        public string Label => (Header ?? Name) + (Write ? " (" + WriteGate + ")" : "");
        /// <summary>The exact RSLogix text (no access keys, no gate suffix).</summary>
        public string Text => Header ?? Name;
        public bool IsSeparator => Name == "-";
    }

    public static readonly Item Separator = new("-");
    public const string NotYetSupported = "Not yet supported";
    public const string Cite = "the owner RSLogix capture 2026-11-24";

    /// <summary>Logic-only Comms items, after a separator at the end (not in the RSLogix capture).</summary>
    public static readonly Item[] CommsExtras =
    {
        new("Go Online"),
        new("Configure Drivers..."),
        new("PLC List..."),
    };

    /// <summary>Comms &gt; Mode submenu, exact order and text (RSLogix capture 2026-11-24). Note the space
    /// before the ellipsis in "Test Single ..." here, unlike the readout drop-down's "Test Single...".</summary>
    public static readonly Item[] ModeChanges =
    {
        new("Program", Write: true),
        new("Run", Write: true),
        new("Test Single ...", Write: true),
        new("Test Continuous", Write: true),
    };

    /// <summary>Test Continuous and Test Single Scan are processor modes (S:1). Test Single opens the Single Step dialog (SLC 5/02 and higher, not MicroLogix).</summary>
    public static readonly Item[] TestModes =
    {
        new("Test Continuous", Write: true),
        new("Test Single Scan", Write: true),
        new("Test Single", Write: true),
    };

    /// <summary>Comms &gt; EEPROM... submenu (RSLogix capture 2026-11-24). Greyed "Not yet supported" until the dialogs are captured.</summary>
    public static readonly Item[] Eeprom =
    {
        new("Store to EEPROM", Write: true, NotSupported: true),
        new("Load from EEPROM", Write: true, NotSupported: true),
    };

    /// <summary>Comms menu, top level, exact order and text (the owner RSLogix capture 2026-11-24 3:45 PM, ML1100 online,
    /// REMOTE PROG); separators after Download... and after Clear Processor Memory confirmed at 4:05 PM (REMOTE RUN), where
    /// RSLogix shows every item enabled. Logic keeps the four not-built items greyed until their dialogs are captured. Logic's extra items (Go Online to the configured target, Configure Drivers...) follow a separator
    /// at the end; RSLogix does not have them there. NotSupported items show disabled with "Not yet supported".</summary>
    public static readonly Item[] Comms =
    {
        new("System Comms..."),
        new("Who Active Go Online"),
        new("Go Offline"),
        new("Upload..."),
        new("Download...", Write: true),
        Separator,
        new("Mode", Write: true, Children: ModeChanges),
        new("Clear Fault", Write: true),
        new("Clear Processor Memory", Write: true),
        Separator,
        new("EEPROM...", Write: true, Children: Eeprom, NotSupported: true),
        new("Histogram", NotSupported: true),
    };

    /// <summary>Online-bar Operational mode drop-down: go online/offline, upload/download, then processor modes. Goto Error appears when the processor is faulted.</summary>
    public static readonly Item[] ModeDrop =
    {
        new("Go Online"),
        new("Go Offline"),
        new("Upload"),
        new("Download", Write: true),
        new("Program", Write: true),
        new("Run", Write: true),
        new("Test Continuous", Write: true),
        new("Test Single Scan", Write: true),
        new("Test Single", Write: true),
        new("Goto Error"),
    };

    /// <summary>Online-bar Forces drop-down (the field that shows "No Forces" or "Forces Installed").</summary>
    public static readonly Item[] ForcesDrop =
    {
        new("Enable Forces", Write: true),
        new("Disable Forces", Write: true),
        new("Remove All Forces", Write: true),
    };

    /// <summary>Logic 1.8.1: the RSLogix shortcut text ("Del", "Ins", "Ctrl+Del") stays the
    /// label, but the key name handed to the UI key parser must be the full key name ("Delete", "Insert"). Unknown words pass
    /// through unchanged; the caller must still treat a parse failure as "no shortcut shown", never as a menu failure.</summary>
    public static string GestureKeyText(string shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut)) return "";
        var parts = shortcut.Split('+');
        for (int i = 0; i < parts.Length; i++)
        {
            var t = parts[i].Trim();
            parts[i] = t.ToUpperInvariant() switch
            {
                "DEL" => "Delete",
                "INS" => "Insert",
                "ESC" => "Escape",
                "PGUP" => "PageUp",
                "PGDN" => "PageDown",
                "CTL" => "Ctrl",
                _ => t
            };
        }
        return string.Join("+", parts);
    }

    /// <summary>Right-click on an instruction operand address, exact order, text and shortcuts (the owner RSLogix capture
    /// 2026-11-24 4:01 PM, ADD N7:0, online REMOTE RUN, No Edits). Write = an edit item (greyed online without edits).</summary>
    public static Item[] OperandMenu(string addr) => new[]
    {
        new Item("Cut", Write: true, Shortcut: "Ctrl+X"),
        new Item("Copy", Shortcut: "Ctrl+C"),
        new Item("Paste", Write: true, Shortcut: "Ctrl+V"),
        new Item("Delete", Write: true, Shortcut: "Del"),
        new Item("Insert", Write: true, Shortcut: "Ins"),
        Separator,
        new Item("Insert New Branch", Write: true),
        new Item("Append", Write: true),
        new Item("Append New Branch", Write: true),
        Separator,
        new Item("Find All"),
        new Item("Change Instruction Type"),
        new Item("Edit Symbol - " + addr),
        new Item("Edit Description - " + addr),
        new Item("Cross Reference - " + addr),
        new Item("Goto DataTable - " + addr),
    };

    /// <summary>Logic 1.7.9: the instruction (rung body) right-click menu also has Cross Reference, offline and
    /// online, right after Edit Description. The addresses it offers: every direct data table address operand of the
    /// instruction (XIC, XIO, OTE, OTL, OTU, TON, CTU, MOV, EQU, ...), the clicked operand first, no duplicates.
    /// Indirect and immediate operands are left out (Cross Reference cannot search them).</summary>
    public static IReadOnlyList<string> InstructionXrefAddresses(Instruction? ins, string? clicked = null)
    {
        var list = new List<string>();
        void Add(string? a)
        {
            if (string.IsNullOrWhiteSpace(a)) return;
            a = a.Trim();
            if (!CrossReference.TryKey(a, out _, out _)) return;
            if (!list.Any(x => string.Equals(x, a, StringComparison.OrdinalIgnoreCase))) list.Add(a);
        }
        Add(clicked);
        if (ins is not null)
            foreach (var o in ins.Operands)
                if (o.IsAddress && CrossReference.TryKey(o, out _)) Add(o.Text());
        return list;
    }

    /// <summary>Menu text for one address, as in the operand menu: "Cross Reference - B3:0/15".</summary>
    public static string XrefItemText(string addr) => "Cross Reference - " + addr;

    /// <summary>Items enabled online with no online edits in the capture: Copy, Find All, Change Instruction Type,
    /// Edit Symbol, Edit Description, Cross Reference, Goto DataTable. Cut, Paste, Delete, Insert, Insert New Branch,
    /// Append, Append New Branch are greyed. Offline states are UNCONFIRMED (Logic uses its edit rules).</summary>
    public static bool OperandEnabledOnlineNoEdits(Item it) => !it.IsSeparator && !it.Write;

    /// <summary>Data file key for Goto DataTable: "N7:0" -> "N7", "O:0/1" -> "O0", "I:0.1" -> "I1", "S:1/5" -> "S2",
    /// "B3:0/5" -> "B3". Null when the operand is not a data table address (function files, literals).</summary>
    public static string? DataFileKey(string addr)
    {
        var m = System.Text.RegularExpressions.Regex.Match(addr.Trim().ToUpperInvariant(), @"^([A-Z]{1,2})(\d*)[:/]");
        if (!m.Success) return null;
        string t = m.Groups[1].Value, n = m.Groups[2].Value;
        if (n.Length > 0) return t + n;
        return t switch { "O" => "O0", "I" => "I1", "S" => "S2", _ => null };
    }

    /// <summary>Status bar text when an operand address is selected (same capture).</summary>
    public const string EntryIsValid = "Entry is Valid";

    public static IEnumerable<Item> Flatten(IEnumerable<Item> items)
    {
        foreach (var it in items)
        {
            if (it.IsSeparator) continue;
            yield return it;
            if (it.Children is { Length: > 0 } ch)
            {
                foreach (var c in Flatten(ch)) yield return c;
            }
        }
    }
}

/// <summary>
/// Online toolbar (mode readout, drop-downs, Driver / Node) and status bar text from the owner's RSLogix 500 captures
/// (ML1100 bench, online, 11/24/2026 3:43 to 3:46 PM). Anything not captured keeps the old text and is UNCONFIRMED;
/// the dictionaries below are the hooks, so a later capture is a one-line change.
/// </summary>
public static class OnlineBar
{
    public enum BoxColor { Default, Cyan, Green }
    public sealed record Readout(string Text, BoxColor Color, bool Confirmed);

    /// <summary>S:1/0-4 mode code to readout. 1 REMOTE PROG (cyan box), 6 REMOTE RUN (green box): the owner RSLogix capture 2026-11-24.</summary>
    public static readonly IReadOnlyDictionary<int, Readout> Readouts = new Dictionary<int, Readout>
    {
        [1] = new("REMOTE PROG", BoxColor.Cyan, true),
        [6] = new("REMOTE RUN", BoxColor.Green, true),
    };

    public static Readout For(int? code)
    {
        if (code is int c && Readouts.TryGetValue(c, out var r)) return r;
        if (code is int u) return new((StatusFile.Modes.TryGetValue(u, out var m) ? m : "Mode") + " (" + u + ")", IsRun(u) ? BoxColor.Green : BoxColor.Default, false);
        return new("ONLINE", BoxColor.Default, false);
    }

    /// <summary>Run modes (Remote Run 6, Run 30, 1763-RM001D p.468-469): ladder rails and rung numbers are drawn green.</summary>
    public static bool IsRun(int? code) => code is 6 or 30;

    /// <summary>Readout drop-down in REMOTE PROG, exact order and text (RSLogix capture 2026-11-24).</summary>
    public static readonly RsLogixMenus.Item[] RemoteProgDrop =
    {
        new("Go Offline"),
        new("Download...", Write: true),
        new("Upload..."),
        new("Run", Write: true),
        new("Test Continuous", Write: true),
        new("Test Single...", Write: true),
    };

    /// <summary>Drop-down per mode code. REMOTE PROG is captured (3:43 PM). REMOTE RUN uses the same items by the owner's
    /// decision (2026-11-24 3:59 PM), UNCONFIRMED against RSLogix; item states (Run greyed while in Run) follow Logic's
    /// existing enable logic (UNCONFIRMED). Other modes use the older list.</summary>
    public static readonly IReadOnlyDictionary<int, RsLogixMenus.Item[]> Drops = new Dictionary<int, RsLogixMenus.Item[]>
    {
        [1] = RemoteProgDrop,
        [6] = RemoteProgDrop,
    };

    /// <summary>Mode codes whose drop-down list was captured from RSLogix.</summary>
    public static readonly IReadOnlySet<int> CapturedDrops = new HashSet<int> { 1 };

    public static RsLogixMenus.Item[] DropFor(int? code) => code is int c && Drops.TryGetValue(c, out var d) ? d : RsLogixMenus.ModeDrop;
    public static bool DropConfirmed(int? code) => code is int c && CapturedDrops.Contains(c);

    /// <summary>"Node: 0d" (space before the colon, decimal with a trailing d), the owner RSLogix capture 2026-11-24.</summary>
    public static string NodeText(int node) => "Node : " + node + "d";

    /// <summary>"Driver: AB_ETHIP-4" in RSLogix is the RSLinx driver name; Logic shows its own connection name.</summary>
    public static string DriverText(string driver) => "Driver: " + driver;

    /// <summary>Status bar File:Rung (help 199290: "The file and rung location of your cursor within the ladder program").
    /// Offline capture (3:47 PM) shows "2:0000" (file, then 4-digit rung). Online (3:43 PM) the first field read
    /// "000:0000" and a second "2:00"; their meaning online is UNCONFIRMED, so Logic shows the offline form in both.</summary>
    public static string FileRung(int file, int rung) => file + ":" + Math.Max(0, rung).ToString("0000");

    /// <summary>Second status field: "APP" offline before saving, "2:00" after Save As and online (captures 3:43, 3:47,
    /// 3:48 PM). Help 199290 lists an Append/Insert field, but the value changes with saving, so its meaning is
    /// UNCONFIRMED and Logic does not show it.</summary>
    public static readonly string[] SecondFieldSeen = { "APP", "2:00" };

    /// <summary>Status bar Read only indicator (help 199290 "Indicates if the project is Read Only"), "READ" in both captures.
    /// Why RSLogix showed READ for this project is UNCONFIRMED. "Disabled" (both captures) and online "2:00" are UNCONFIRMED; not shown.</summary>
    public const string ReadIndicator = "READ";

    /// <summary>Comms &gt; Download while online, REMOTE RUN (RSLogix capture 2026-11-24): warning icon, one OK
    /// button, nothing downloads, mode unchanged. Applied to every online mode; REMOTE PROG online is UNCONFIRMED.</summary>
    public const string MustBeOfflineToDownload = "You must be offline to download";
}
