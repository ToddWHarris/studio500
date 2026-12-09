// Copyright (c) Bartlow Enterprises. All rights reserved.
// Read-only decode of the S2 status file for the Data File S2 STATUS window (the owner's RSLogix screenshots,
// 2026-11-23 1:17-1:19 PM ET). Addresses and the mode table are from 1763-RM001D "System Status File"
// (pp. 468-489). Values that the manual does not define a text form for are shown raw (decimal and hex).
// Offline New Project / missing-S2 programs get documented 1766-RM001J power-up defaults
// (word file 0..65, bits the manual says are cleared). Values the manual does not state
// are left 0 and labeled default (offline). This class never writes the S file to a PLC.
namespace Studio500.Ladder;

public sealed record StatusItem(string Label, string Address, string Value);
public sealed record StatusTab(string Name, List<StatusItem> Items);

public static class StatusFile
{
    /// <summary>S:1/0-S:1/4 controller mode, 1763-RM001D p.468-469 (ML1100 valid modes).</summary>
    public static readonly IReadOnlyDictionary<int, string> Modes = new Dictionary<int, string>
    {
        [0] = "Remote Download In Progress", [1] = "Remote Program", [3] = "Remote Suspend", [6] = "Remote Run",
        [7] = "Remote Test Continuous", [8] = "Remote Test Single Scan", [16] = "Download In Progress",
        [17] = "Program", [27] = "Suspend", [30] = "Run",
    };

    /// <summary>
    /// S2 STATUS dialog Processor Mode names where the RSLogix 500 help states the exact text
    /// ("Processor Mode S:1/0-S:1/4 ... may be any of the following: Remote Download in Progress, Remote Program Mode,
    /// Suspend Idle, Remote Run, Remote Test Continuous, or Remote Test Single Scan", help topics RSLX500 199473 and 199499;
    /// "Remote program mode", 215044). Codes the help does not name keep the 1763-RM001D name from <see cref="Modes"/>.
    /// Code 3 is not mapped to "Suspend Idle": the help does not give the S:1 code for it. The online bar readout
    /// (<see cref="Modes"/> via LiveTable.ModeText) is not changed: the help does not show its exact strings.
    /// </summary>
    public static readonly IReadOnlyDictionary<int, string> S2DialogModes = new Dictionary<int, string>
    {
        [0] = "Remote Download in Progress", [1] = "Remote Program Mode", [6] = "Remote Run",
        [7] = "Remote Test Continuous", [8] = "Remote Test Single Scan",
    };

    public static string S2DialogModeName(int code)
        => S2DialogModes.TryGetValue(code, out var h) ? h : Modes.TryGetValue(code, out var m) ? m : code + " (not a listed mode)";

    public static readonly string[] TabNames = { "Main", "Proc", "Scan Times", "Math", "Chan 0", "Debug", "Errors", "Protection", "Mem Module", "Forces" };

    /// <summary>Logic 1.7.4: an 11th tab after the 10 RSLogix tabs. Studio 500 only (not an RSLogix 500 tab).</summary>
    public const string ClockTabName = "Clock";

    /// <summary>The 10 RSLogix tabs, then Clock.</summary>
    public static readonly string[] AllTabNames = [.. TabNames, ClockTabName];

    /// <summary>Clock tab note. 1766-RM001J Appendix B pp. 397-399 (1763-RM001D pp. 485-487): S:37-S:42 and S:53
    /// "can only be accessed via ladder logic" and "cannot be accessed via communications"; RTC:0 holds the same values.</summary>
    public const string ClockNote =
        "S:37 to S:42 and S:53 duplicate RTC:0 (YR, MON, DAY, HR, MIN, SEC, DOW). Online, these values come from the Studio 500 Emulator only: on a real MicroLogix 1400 (and 1100) these words cannot be accessed over communications (1766-RM001J pp. 397-399), so a real controller may refuse them or show other values. On real hardware use the RTC:0 function file. Offline values are whatever the loaded file holds.";

    /// <summary>S:53 / RTC:0.DOW 0 to 6 = Sunday to Saturday (1766-RM001J p. 46 Table 12).</summary>
    public static readonly string[] DayNames = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

    /// <summary>1766-RM001J-EN-P Table 209: Status (S) file 2, words 0 to 65.</summary>
    public const int WordCount = 66;

    /// <summary>
    /// Documented offline defaults only: a 66-word S2 of zeros. 1766-RM001J p.389, the default of S:2/14
    /// is cleared (0); arithmetic flags remain cleared until a math instruction (p.384); S:4 is cleared
    /// when not in an executing mode (p.389). S:1 mode and S:3H watchdog are not given a factory value
    /// (power-up mode depends on the mode switch, p.386; watchdog range is 2 to 255 with no default).
    /// Those words stay 0 and are labeled default (offline). S:57 catalog number is not stated numerically
    /// in 1766-RM001J, so it is also left 0.
    /// </summary>
    public static DataFile CreateOfflineDefaults() => new("S", 2, new int[WordCount]);

    public static void EnsureOfflineDefaults(LadderProgram program)
    {
        if (program.Data.TryGetValue("S2", out var s2) && s2.Words.Count >= WordCount)
            return;
        program.Data["S2"] = CreateOfflineDefaults();
        program.S2IsOfflineDefault = true;
    }

    public static List<StatusTab> Decode(DataFile? s2, bool offlineDefaults = false)
        => Decode(w => s2 is not null && w >= 0 && w < s2.Words.Count ? s2.Words[w] : null, offlineDefaults, "not in the file");

    /// <summary>Online decode: every value comes from the live 0xA2 read of S2. A word that was not read
    /// shows "not read from the PLC", never a file or default value.</summary>
    public static List<StatusTab> DecodeLive(LiveTable live)
        => Decode(w => live.GetWord("S2", w), false, "not read from the PLC");

    static List<StatusTab> Decode(Func<int, int?> word, bool offlineDefaults, string missText)
    {
        string Miss() => missText;
        string Tag(string v) => !offlineDefaults || v == Miss() ? v : v + "  default (offline)";
        int? W(int w) => word(w);
        string Bit(int w, int b) => W(w) is int v ? Tag(((v >> b) & 1) == 1 ? "1" : "0") : Miss();
        string YesNo(int w, int b) => W(w) is int v ? Tag(((v >> b) & 1) == 1 ? "Yes" : "No") : Miss();
        string Raw(int w) => W(w) is int v ? Tag($"{v} (0x{v:X4})") : Miss();
        string Hex(int w) => W(w) is int v ? Tag($"{v:X4}h") : Miss();
        string Lo(int w) => W(w) is int v ? Tag($"{v & 0xFF}") : Miss();
        string Hi(int w) => W(w) is int v ? Tag($"{(v >> 8) & 0xFF}") : Miss();
        string Bin(int w) => W(w) is int v ? Tag(Convert.ToString(v, 2).PadLeft(16, '0')) : Miss();
        string Ascii(int w) => W(w) is int v ? Tag($"{v} (0x{v:X4}){AsciiOf(v)}") : Miss();
        string Mode()
        {
            if (offlineDefaults && (W(1) is 0 or null))
                return "default (offline); 1766-RM001J does not state a factory mode (power-up depends on the mode switch)";
            return W(1) is int v ? (Modes.ContainsKey(v & 0x1F) ? $"{S2DialogModeName(v & 0x1F)} ({v & 0x1F})" : $"{v & 0x1F} (not a listed mode)") : Miss();
        }
        string Long() => W(13) is int lo && W(14) is int hi ? Tag($"{(int)((uint)hi << 16 | (uint)lo)}") : Miss();
        string Dec(int w) => W(w) is int v ? Tag(v.ToString(System.Globalization.CultureInfo.InvariantCulture)) : Miss();
        string Dow() => W(53) is int v ? Tag(v is >= 0 and <= 6 ? $"{v} ({DayNames[v]})" : $"{v} (outside 0 to 6)") : Miss();
        string DateTimeText()
        {
            if (W(37) is not int y || W(38) is not int mo || W(39) is not int d || W(40) is not int h || W(41) is not int mi || W(42) is not int se) return Miss();
            return Tag($"{y:D4}-{mo:D2}-{d:D2} {h:D2}:{mi:D2}:{se:D2}");
        }
        string Bits2(int w, int b1, int b2) => W(w) is int v ? Tag($"{(v >> b2) & 1}{(v >> b1) & 1} (S:{w}/{b2} S:{w}/{b1})") : Miss();
        return new()
        {
            new("Main", new() {
                new("Processor Mode", "S:1/0 - S:1/4", Mode()), new("On Powerup Go To Run", "S:1/12", Bit(1, 12)),
                new("First Pass", "S:1/15", YesNo(1, 15)), new("Free Running Clock", "S:4", Bin(4)),
                new("Online Edits", "S:33/11 - S:33/12", Bits2(33, 11, 12)) }),
            new("Proc", new() {
                new("OS Catalog Number", "S:57", Raw(57)), new("OS Series", "S:58", Ascii(58)), new("OS FRN", "S:59", Raw(59)),
                new("Processor Catalog Number", "S:60", Ascii(60)), new("Processor Series", "S:61", Ascii(61)),
                new("Processor Revision", "S:62", Raw(62)), new("User Program Type", "S:63", Hex(63)),
                new("Compiler Revision - Build Number", "S:64 low byte", Lo(64)), new("Compiler Revision - Release", "S:64 high byte", Hi(64)) }),
            new("Scan Times", new() {
                new("Maximum [x100 uSec]", "S:22", Raw(22)), new("Watchdog [x10 ms]", "S:3 high byte", Hi(3)),
                new("Last 100 uSec Scan Time", "S:35", Raw(35)), new("Scan Toggle Bit", "S:33/9", Bit(33, 9)) }),
            new("Math", new() {
                new("Math Overflow Selected", "S:2/14", Bit(2, 14)), new("Overflow Trap", "S:5/0", Bit(5, 0)),
                new("Carry", "S:0/0", Bit(0, 0)), new("Overflow", "S:0/1", Bit(0, 1)), new("Zero Bit", "S:0/2", Bit(0, 2)), new("Sign Bit", "S:0/3", Bit(0, 3)),
                new("Math Register lo word", "S:13", Raw(13)), new("Math Register hi word", "S:14", Raw(14)), new("Math Register 32 bit", "S:14 - S:13", Long()) }),
            new("Chan 0", new() {
                new("Processor Mode", "S:1/0 - S:1/4", Mode()), new("Node Address", "S:15 low byte", Lo(15)), new("Baud Rate", "S:15 high byte", Hi(15)),
                new("Channel Mode", "S:33/3", Bit(33, 3)), new("Comms Active", "S:33/4", Bit(33, 4)), new("Incoming Cmd Pending", "S:33/0", Bit(33, 0)),
                new("Msg Reply Pending", "S:33/1", Bit(33, 1)), new("Outgoing Msg Cmd Pending", "S:33/2", Bit(33, 2)) }),
            new("Debug", new() { new("Suspend Code", "S:7", Raw(7)), new("Suspend File", "S:8", Raw(8)) }),
            new("Errors", new() {
                new("Fault Override At Powerup", "S:1/8", Bit(1, 8)), new("Startup Protection Fault", "S:1/9", Bit(1, 9)),
                new("Major Error Halt", "S:1/13", Bit(1, 13)), new("Math Overflow Trap", "S:5/0", Bit(5, 0)),
                new("Control Register Error", "S:5/2", Bit(5, 2)), new("Major Error Executing User Fault Rtn", "S:5/3", Bit(5, 3)),
                new("Battery Low", "S:5/11", Bit(5, 11)), new("Input Filter Modified", "S:5/13", Bit(5, 13)),
                new("ASCII String Manipulation Error", "S:5/15", Bit(5, 15)), new("Fault Routine", "S:29", Raw(29)), new("Major Error", "S:6", Hex(6)) }),
            new("Protection", new() { new("Deny Future Access", "S:1/14", YesNo(1, 14)), new("Data File Overwrite Protection Lost", "S:36/10", Bit(36, 10)) }),
            new("Mem Module", new() {
                new("Memory Module Loaded on Boot", "S:5/8", Bit(5, 8)), new("Password Mismatch", "S:5/9", Bit(5, 9)),
                new("Load Memory Module On Memory Error", "S:1/10", Bit(1, 10)), new("Load Memory Module Always", "S:1/11", Bit(1, 11)),
                new("On Powerup Go To Run", "S:1/12", Bit(1, 12)), new("Program Compare", "S:2/9", Bit(2, 9)),
                new("Data File Overwrite Protection Lost", "S:36/10", Bit(36, 10)) }),
            new("Forces", new() { new("Forces Enabled", "S:1/5", YesNo(1, 5)), new("Forces Installed", "S:1/6", YesNo(1, 6)) }),
            new(ClockTabName, new() {
                new("RTC Year", "S:37", Dec(37)), new("RTC Month", "S:38", Dec(38)), new("RTC Day of Month", "S:39", Dec(39)),
                new("RTC Hours", "S:40", Dec(40)), new("RTC Minutes", "S:41", Dec(41)), new("RTC Seconds", "S:42", Dec(42)),
                new("RTC Day of Week", "S:53", Dow()), new("Date and time", "S:37 - S:42", DateTimeText()) }),
        };
    }

    static string AsciiOf(int v)
    {
        char hi = (char)((v >> 8) & 0xFF), lo = (char)(v & 0xFF);
        static bool P(char c) => c >= ' ' && c <= '~';
        var s = (P(hi) ? hi.ToString() : "") + (P(lo) ? lo.ToString() : "");
        return s.Length == 0 ? "" : $"  bytes as text: \"{s}\"";
    }
}
