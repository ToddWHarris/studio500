// Copyright (c) Bartlow Enterprises. All rights reserved.
// HMI simulation: whitelist matching and labels. Writes go through POST /hmi/write
// on 127.0.0.1 only, never through /sim/device and never as a PLC / RSLogix action.

using System.Text.RegularExpressions;

namespace Studio500.Sim;

public static class HmiSimulation
{
    public const string GroupLabel = "HMI simulation";
    public const string WriteNote = "HMI simulation: POST /hmi/write, whitelist only. Not a PLC or RSLogix write.";

    // SLC data-file addresses: B3:70/0, B3:70/0-7, N7:0, S:1. File token is letters plus the file number (B3, N7, S).
    static readonly Regex Entry = new(
        @"^([A-Za-z]+[0-9]*):(\d+)(?:\/(\d+)(?:-(\d+))?)?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool TryParse(string? text, out string file, out int element, out int? bitLo, out int? bitHi)
    {
        file = ""; element = 0; bitLo = bitHi = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = Entry.Match(text.Trim());
        if (!m.Success) return false;
        file = m.Groups[1].Value.ToUpperInvariant();
        if (!int.TryParse(m.Groups[2].Value, out element)) return false;
        if (m.Groups[3].Success)
        {
            if (!int.TryParse(m.Groups[3].Value, out var lo)) return false;
            bitLo = lo;
            if (m.Groups[4].Success)
            {
                if (!int.TryParse(m.Groups[4].Value, out var hi)) return false;
                bitHi = hi;
            }
            else bitHi = lo;
        }
        return file.Length > 0;
    }

    /// <summary>True when address is covered by a whitelist entry (word, bit, or bit range on one word).
    /// A word write against a range entry is allowed only when the range is 0-15 (host rule).</summary>
    public static bool Allows(IReadOnlyList<string>? whitelist, string? address, bool wordWrite = false)
    {
        if (whitelist is null || whitelist.Count == 0) return false;
        if (!TryParse(address, out var af, out var ae, out var aLo, out var aHi)) return false;
        foreach (var raw in whitelist)
        {
            if (!TryParse(raw, out var wf, out var we, out var wLo, out var wHi)) continue;
            if (!string.Equals(af, wf, StringComparison.OrdinalIgnoreCase) || ae != we) continue;
            if (wLo is null)
            {
                // word entry covers the word and every bit on it
                return true;
            }
            if (aLo is null)
            {
                // word write: only when the entry is a full 0-15 range
                if (wordWrite && wLo == 0 && wHi == 15) return true;
                continue;
            }
            int lo = aLo.Value, hi = aHi ?? aLo.Value;
            int wlo = wLo.Value, whi = wHi ?? wLo.Value;
            if (lo >= wlo && hi <= whi) return true;
        }
        return false;
    }

    public static bool LooksLikeFieldIo(string? address) =>
        TryParse(address, out var file, out _, out _, out _) && (file is "I" or "O");
}
