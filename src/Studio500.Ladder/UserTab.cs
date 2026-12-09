// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.14.0 (weekend, scope item 4): edit the User instruction category. In RSLogix 500 the
// User tab of the instruction toolbar holds the instructions a person uses most. In Logic a person can add any
// instruction from another tab (right-click > Add to User tab), remove one, move it left or right, or reset the
// tab to the shipped list. The exact RSLogix 500 gestures for customizing the User tab are not verified; Logic's
// gestures are its own and are listed in the tab's right-click menu.
// The list is a per-user setting (%APPDATA%\studio500\user-tab.json), not part of any project, and holds only
// mnemonics that are in this editor's instruction table (never an invented one). Processor support is still
// checked when an instruction is placed: an instruction the open program's processor lacks shows greyed.
using System.Text.Json;

namespace Studio500.Ladder;

public static class UserTab
{
    public const int MaxCount = 32;

    /// <summary>Optional override for tests and screenshots. Null uses the user file.</summary>
    public static string? PathOverride { get; set; }

    public static string FilePath =>
        PathOverride
        ?? Studio500.Core.SuiteDataFolder.PathFor("user-tab.json");

    public static IReadOnlyList<string> Current => InstructionSets.Tabs[0].Mnemonics;

    public static bool IsDefault => Current.SequenceEqual(InstructionSets.DefaultUser);

    /// <summary>Why a mnemonic cannot go on the User tab, or null when it can.</summary>
    public static string? CannotAdd(IReadOnlyList<string> list, string mnemonic)
    {
        var m = (mnemonic ?? "").Trim().ToUpperInvariant();
        if (m.Length == 0) return "type an instruction mnemonic, for example ONS";
        if (!InstructionTable.All.TryGetValue(m, out var spec)) return $"{m} is not in this editor's instruction table, so it cannot go on the User tab.";
        if (!spec.InPalette) return $"{m} is not placed from the instruction bar in Logic.";
        if (list.Contains(m)) return $"{m} is already on the User tab.";
        if (list.Count >= MaxCount) return $"The User tab holds at most {MaxCount} instructions in Logic.";
        return null;
    }

    public static List<string> Add(IReadOnlyList<string> list, string mnemonic, int at = -1)
    {
        var why = CannotAdd(list, mnemonic);
        if (why is not null) throw new InvalidOperationException(why);
        var o = list.ToList();
        var m = mnemonic.Trim().ToUpperInvariant();
        if (at < 0 || at > o.Count) o.Add(m); else o.Insert(at, m);
        return o;
    }

    public static List<string> Remove(IReadOnlyList<string> list, string mnemonic)
    {
        var o = list.ToList();
        if (!o.Remove(mnemonic)) throw new InvalidOperationException($"{mnemonic} is not on the User tab.");
        return o;
    }

    /// <summary>Move one place left (delta -1) or right (+1). Ends do not wrap.</summary>
    public static List<string> Move(IReadOnlyList<string> list, string mnemonic, int delta)
    {
        var o = list.ToList();
        int i = o.IndexOf(mnemonic);
        if (i < 0) throw new InvalidOperationException($"{mnemonic} is not on the User tab.");
        int j = Math.Clamp(i + delta, 0, o.Count - 1);
        if (j == i) return o;
        o.RemoveAt(i); o.Insert(j, mnemonic);
        return o;
    }

    /// <summary>Parse a typed list ("XIC XIO, OTE ONS"). Returns the list and the problems; nothing is changed.</summary>
    public static (List<string> List, List<string> Problems) Parse(string text)
    {
        var o = new List<string>(); var probs = new List<string>();
        foreach (var tok in (text ?? "").Split(new[] { ' ', ',', ';', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var why = CannotAdd(o, tok);
            if (why is null) o.Add(tok.ToUpperInvariant()); else probs.Add(why);
        }
        if (o.Count == 0 && probs.Count == 0) probs.Add("The User tab needs at least one instruction (Reset puts back the shipped list).");
        return (o, probs);
    }

    /// <summary>Make <paramref name="list"/> the User tab now (instruction bar rebuilds from InstructionSets.Tabs).</summary>
    public static void Apply(IReadOnlyList<string> list)
    {
        var clean = list.Where(m => InstructionTable.All.ContainsKey(m)).Distinct().Take(MaxCount).ToArray();
        if (clean.Length == 0) clean = (string[])InstructionSets.DefaultUser.Clone();
        InstructionSets.Tabs[0] = new PaletteTab("User", clean);
    }

    public static void Reset() => Apply(InstructionSets.DefaultUser);

    /// <summary>Load the saved list (if any) and apply it. A missing or bad file leaves the shipped list. Returns a note
    /// for the log when entries were dropped (for example a mnemonic a later Logic no longer has).</summary>
    public static string? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) { Reset(); return null; }
            var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? new();
            var kept = list.Select(m => (m ?? "").Trim().ToUpperInvariant()).Where(m => InstructionTable.All.ContainsKey(m)).Distinct().ToList();
            Apply(kept);
            int lost = list.Count - kept.Count;
            return lost == 0 ? null : $"User tab: {lost} saved {(lost == 1 ? "entry" : "entries")} not in this Logic's instruction table {(lost == 1 ? "was" : "were")} left out.";
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Reset();
            return "User tab settings could not be read (" + ex.Message + "); using the shipped list.";
        }
    }

    /// <summary>Save the current User tab. When it equals the shipped list the file is removed, so a later Logic's
    /// shipped list applies.</summary>
    public static void Save()
    {
        var path = FilePath;
        if (IsDefault) { if (File.Exists(path)) File.Delete(path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Current.ToList(), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Change, apply and save in one step (what the UI calls).</summary>
    public static void Set(IReadOnlyList<string> list) { Apply(list); Save(); }
}
