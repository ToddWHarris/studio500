// Copyright (c) Bartlow Enterprises. All rights reserved.
// In-memory rung and bit-change breakpoints, plus the current step rung for highlighting.
// The session does not send PLC frames. Pushing the set to the emulator goes through IEmulatorTestModeApi.

namespace Studio500.Ladder;

public sealed class StepThroughSession
{
    readonly HashSet<(int File, int Rung)> _rungs = new();
    readonly HashSet<string> _bits = new(StringComparer.OrdinalIgnoreCase);

    public int? CurrentFile { get; set; }
    public int? CurrentRung { get; set; }

    public IReadOnlyCollection<(int File, int Rung)> RungBreakpoints => _rungs;
    public IReadOnlyCollection<string> BitBreakpoints => _bits;

    public bool HasRungBreakpoint(int file, int rung) => _rungs.Contains((file, rung));
    public bool HasBitBreakpoint(string address) => _bits.Contains(address.Trim());

    public bool ToggleRungBreakpoint(int file, int rung)
    {
        var key = (file, rung);
        if (!_rungs.Remove(key)) _rungs.Add(key);
        return _rungs.Contains(key);
    }

    public bool ToggleBitBreakpoint(string address)
    {
        address = address.Trim();
        if (address.Length == 0) return false;
        if (!_bits.Remove(address)) _bits.Add(address);
        return _bits.Contains(address);
    }

    public void Clear()
    {
        _rungs.Clear();
        _bits.Clear();
        CurrentFile = null;
        CurrentRung = null;
    }
}
