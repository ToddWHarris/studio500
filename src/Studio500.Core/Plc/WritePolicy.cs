// Copyright (c) Bartlow Enterprises. All rights reserved.
// Hard whitelist for OPC UA server writes (the owner 2026-11-22 9:52 PM ET, bench
// ladder BENCH_R0 on the MicroLogix 1100 at FRN 9).
//
// A node is writable through the server only when ALL of these hold:
//   1. server.writesEnabled is true in the config.
//   2. The tag is marked "writable": true and passes MicroLogixWriter.CheckWritable.
//   3. The tag's address and type are on the list below. This list is code, not
//      config, so a config edit alone can never open S, B3, B12, N7, T4, C5,
//      I/O or B11:0/1 to writes.
//   4. The session user has the Operator role (users file, hashed passwords).
//   5. The PLC permissive B11:0/1 reads 1 right before the write.
// Bits are written with libplctag's native masked write (PCCC 0xAB), never a
// read-modify-write of the word.

using Studio500.Core.Config;

namespace Studio500.Core.Plc;

public static class WritePolicy
{
    /// <summary>The only PLC addresses the OPC UA server may write, with their required type.</summary>
    /// Empty since 25 Nov 2026: the owner's writable set (5:56 PM ET) is T and C .PRE only, and the server does not write
    /// T or C .PRE yet, so the former SIM_Inputs B10:0 and SIM_MODE B11:0/0 entries are closed. Every server write is refused.
    public static readonly IReadOnlyList<(string Address, TagDataType Type)> HardWhitelist = [];

    /// <summary>PLC-side write permissive (the owner's). Must read 1 before every server write.</summary>
    public const string PermissiveAddress = "B11:0/1";

    /// <summary>Returns null when the server may write this tag, otherwise the reason.</summary>
    public static string? CheckServerWritable(TagConfig tag)
    {
        if (MicroLogixWriter.CheckWritable(tag) is string reason)
        {
            return reason;
        }
        if (!PcccAddress.TryParse(tag.Address, out PcccAddress? a, out string? err))
        {
            return err;
        }
        foreach ((string address, TagDataType type) in HardWhitelist)
        {
            PcccAddress.TryParse(address, out PcccAddress? allowed, out _);
            if (a == allowed && tag.DataType == type)
            {
                return null;
            }
        }
        return $"tag '{tag.BrowseName}' ({tag.Address} {tag.DataType}) is not on the server write whitelist (empty: {PlcWriteSwitch.WritableSetText} The server does not write T or C .PRE yet).";
    }

    /// <summary>Synthetic tag used to read the permissive bit.</summary>
    public static TagConfig PermissiveTag { get; } = new()
    {
        BrowseName = "WritePermissive",
        Address = PermissiveAddress,
        DataType = TagDataType.BOOL,
        Description = "PLC write permissive, read by the server before each write.",
    };

    /// <summary>Lowest and highest value an INT16 write may set for this tag.</summary>
    public static (int Min, int Max) Int16Range(TagConfig tag) => (tag.MinValue ?? short.MinValue, tag.MaxValue ?? short.MaxValue);
}
