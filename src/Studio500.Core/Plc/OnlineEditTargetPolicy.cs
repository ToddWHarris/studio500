// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.17.0 (ET, "Get it done!"): which connected targets may take online edits.
// - The local loopback Studio 500 Emulator (ConfirmPolicy.IsLocalEmulator): yes. Its edits go through the emulator
//   admin API (OnlineEditor / EmulatorOnlineEditTarget); no PCCC 0xA9 frame is sent.
// - A real PLC: only when its catalog and CIP serial pair is on the explicit allow list, which is EMPTY by default.
//   Reason: the PCCC 0xA9 online edit bodies are only partly decoded from the 1763 captures g/g2, and the 1766 (MicroLogix
// 1400) online edit frames were never captured (emulator Ml1400Model.Unknowns). the owner decides whether to add a PLC.
// The allow list is a plain text file (one "CATALOG SERIAL" pair per line, # comments) at
// <users folder>/online-edit-allow.txt, or STUDIO500_ONLINE_EDIT_ALLOW="1766-L32BWA 404F03C6;..." for one process.
// Neither exists by default, so the list is empty.
using System.Globalization;

namespace Studio500.Core.Plc;

public readonly record struct OnlineEditAllowEntry(string Catalog, uint Serial)
{
    public override string ToString() => Catalog + " " + Serial.ToString("X8", CultureInfo.InvariantCulture);
}

public static class OnlineEditTargetPolicy
{
    public const string RealPlcNotVerified =
        "Online editing to a real PLC is not yet bench verified. Studio 500 allows online edits on the Studio 500 Emulator, "
        + "or on a PLC whose catalog and serial are on the online edit allow list (empty by default; decides). Nothing was sent.";
    public const string IdentityNotRead =
        "Online editing needs the PLC identity (catalog and serial) and it was not read. Go Online again. Nothing was sent.";
    public const string FileName = "online-edit-allow.txt";
    public const string EnvName = "STUDIO500_ONLINE_EDIT_ALLOW";

    /// <summary>Test hook: when set, replaces the file and environment lists.</summary>
    public static IReadOnlyList<OnlineEditAllowEntry>? Override { get; set; }

    public static string DefaultFilePath()
    {
        try { return Path.Combine(Path.GetDirectoryName(Security.UsersLocation.DefaultPath()) ?? Path.GetTempPath(), FileName); }
        catch { return Path.Combine(Path.GetTempPath(), FileName); }
    }

    /// <summary>Parse "CATALOG SERIAL" pairs separated by newlines or ';'. Bad lines are skipped and reported.</summary>
    public static List<OnlineEditAllowEntry> Parse(string text, List<string>? problems = null)
    {
        var o = new List<OnlineEditAllowEntry>();
        foreach (var raw in text.Split(['\n', ';']))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !parts[0].Contains('-', StringComparison.Ordinal)
                || !uint.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var s) || parts[1].Length != 8)
            { problems?.Add("not a \"CATALOG SERIAL\" pair (serial = 8 hex digits): " + line); continue; }
            o.Add(new OnlineEditAllowEntry(parts[0].ToUpperInvariant(), s));
        }
        return o;
    }

    public static IReadOnlyList<OnlineEditAllowEntry> Load(string? filePath = null)
    {
        if (Override is { } ov) return ov;
        var o = new List<OnlineEditAllowEntry>();
        var env = Environment.GetEnvironmentVariable(EnvName);
        if (!string.IsNullOrWhiteSpace(env)) o.AddRange(Parse(env));
        try
        {
            var p = filePath ?? DefaultFilePath();
            if (File.Exists(p)) o.AddRange(Parse(File.ReadAllText(p)));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return o;
    }

    public static bool IsAllowed(PlcIdentityInfo? id, IReadOnlyList<OnlineEditAllowEntry>? allow = null)
    {
        if (id is not { Serial: uint s }) return false;
        var cat = ProofLabels.Catalog(id);
        if (string.IsNullOrWhiteSpace(cat)) return false;
        return (allow ?? Load()).Any(e => e.Serial == s && string.Equals(e.Catalog, cat, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Emulator 1.4.1 (fccbc67, API-NOTES "Serial"): a generated 1766 instance serial starts with the bytes "EM",
    /// the same convention as "EMU1". PlcIdentityProbe.SerialIsEmulator still knows only "EMU1" (left unchanged here so
    /// download and upload rules on other branches do not move); online editing accepts both.</summary>
    public static bool SerialIsGeneratedEmulator(uint serial)
    {
        var b = BitConverter.GetBytes(serial);
        return b[0] == (byte)'E' && b[1] == (byte)'M';
    }

    /// <summary>The local loopback Studio 500 Emulator: ConfirmPolicy.IsLocalEmulator, or the same loopback/port rules with a
    /// 1.4.1 generated serial. An emulator instance that carries the bench serial (bench image) counts as a real PLC here.</summary>
    public static bool IsEmulatorTarget(string? host, int enipPort, PlcIdentityInfo? id)
    {
        if (ConfirmPolicy.IsLocalEmulator(host, enipPort, id)) return true;
        if (!EmulatorProgramLoad.IsLoopbackHost(host) || id is not { Serial: uint s }) return false;
        if (enipPort is EmulatorProgramLoad.ForbiddenEnipPort or EmulatorProgramLoad.ForbiddenAdminPort) return false;
        if (EmulatorProgramLoad.AdminPortForEnip(enipPort) is null) return false;
        return SerialIsGeneratedEmulator(s);
    }

    /// <summary>What kind of online edit path the target gets, or a refusal.</summary>
    public static OnlineEditRoute Route(string? host, int enipPort, PlcIdentityInfo? id, out string? refusal, IReadOnlyList<OnlineEditAllowEntry>? allow = null)
    {
        refusal = null;
        if (IsEmulatorTarget(host, enipPort, id)) return OnlineEditRoute.Emulator;
        if (id is null || id.Serial is null) { refusal = IdentityNotRead; return OnlineEditRoute.None; }
        if (IsAllowed(id, allow)) return OnlineEditRoute.AllowListedPlc;
        refusal = RealPlcNotVerified + " (target " + (host ?? "?") + ":" + enipPort + ", " + (ProofLabels.Catalog(id) ?? "catalog not read")
            + ", serial " + id.Serial.Value.ToString("X8", CultureInfo.InvariantCulture) + ")";
        return OnlineEditRoute.None;
    }

    public static string? Refuse(string? host, int enipPort, PlcIdentityInfo? id, IReadOnlyList<OnlineEditAllowEntry>? allow = null)
    {
        Route(host, enipPort, id, out var why, allow);
        return why;
    }
}

public enum OnlineEditRoute { None, Emulator, AllowListedPlc }
