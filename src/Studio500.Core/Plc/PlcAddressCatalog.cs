// Copyright (c) Bartlow Enterprises. All rights reserved.
// "All PLC data for addressing": the RSLinx-style addresses a PLC program can have, listed from the
// data files the program really has. The Topics editor offers these so nobody has to type N7:0 from memory.
// Nothing here talks to a PLC and nothing here invents a file: callers pass the data files of the open project.
using Studio500.Core.Config;

namespace Studio500.Core.Plc;

/// <summary>One data file of a program: type letters ("N", "B", "T", "C", "F", "ST", ...), file number, element count.</summary>
public sealed record DataFileSpec(string Type, int FileNumber, int Elements);

/// <summary>One address a person can pick.</summary>
public sealed record AddressChoice(string Address, TagDataType DataType, string File, string Detail);

public static class PlcAddressCatalog
{
    /// <summary>Largest list one file makes (the PLC limit is 256 elements, 16 bits each).</summary>
    public const int MaxChoicesPerFile = 4096;

    /// <summary>File types the Server can read. ST, MG, PD, SC, L, BT, PLS and others are not published yet.</summary>
    public static bool IsSupported(string type) => type is "N" or "B" or "T" or "C" or "F" or "S" or "I" or "O";

    /// <summary>Display name of a data file, for example N7 or T4.</summary>
    public static string FileName(DataFileSpec f) => f.Type + f.FileNumber;

    /// <summary>
    /// Every address in one data file. N, B, S: each word, then each bit. T: PRE, ACC, CTL words and EN, TT, DN bits per
    /// element. C: PRE, ACC, CTL and CU, CD, DN, OV, UN. F: each element. I and O are not listed (their addresses are
    /// slot and word, set by the I/O configuration); type them as I:0/3 or O:0.0/1.
    /// </summary>
    public static IEnumerable<AddressChoice> For(DataFileSpec f, bool includeBits = true)
    {
        int made = 0;
        string name = FileName(f);
        int n = Math.Clamp(f.Elements, 0, 256);
        for (int e = 0; e < n && made < MaxChoicesPerFile; e++)
        {
            switch (f.Type)
            {
                case "N" or "B" or "S":
                    made++; yield return new AddressChoice($"{name}:{e}", TagDataType.INT16, name, "word");
                    if (includeBits)
                        for (int b = 0; b < 16; b++) { made++; yield return new AddressChoice($"{name}:{e}/{b}", TagDataType.BOOL, name, "bit"); }
                    break;
                case "F":
                    made++; yield return new AddressChoice($"{name}:{e}", TagDataType.FLOAT32, name, "float");
                    break;
                case "T":
                    foreach (string w in new[] { "PRE", "ACC", "CTL" }) { made++; yield return new AddressChoice($"{name}:{e}.{w}", TagDataType.INT16, name, "timer " + w); }
                    if (includeBits) foreach (string b in new[] { "EN", "TT", "DN" }) { made++; yield return new AddressChoice($"{name}:{e}.{b}", TagDataType.BOOL, name, "timer " + b); }
                    break;
                case "C":
                    foreach (string w in new[] { "PRE", "ACC", "CTL" }) { made++; yield return new AddressChoice($"{name}:{e}.{w}", TagDataType.INT16, name, "counter " + w); }
                    if (includeBits) foreach (string b in new[] { "CU", "CD", "DN", "OV", "UN" }) { made++; yield return new AddressChoice($"{name}:{e}.{b}", TagDataType.BOOL, name, "counter " + b); }
                    break;
                default:
                    yield break;
            }
        }
    }

    /// <summary>Addresses matching the typed text (case-insensitive prefix or contains), at most <paramref name="max"/>.</summary>
    public static List<AddressChoice> Search(IEnumerable<DataFileSpec> files, string? text, int max = 200)
    {
        string q = (text ?? "").Trim();
        var list = new List<AddressChoice>();
        foreach (DataFileSpec f in files)
        {
            if (!IsSupported(f.Type)) continue;
            foreach (AddressChoice c in For(f))
            {
                if (q.Length == 0 || c.Address.Contains(q, StringComparison.OrdinalIgnoreCase)) list.Add(c);
                if (list.Count >= max) return list;
            }
        }
        return list;
    }

    /// <summary>True when the address belongs to one of the files (or is an I/O address, which the I/O configuration decides).</summary>
    public static bool InFiles(IEnumerable<DataFileSpec> files, string address)
    {
        if (!PcccAddress.TryParse(address, out PcccAddress? a, out _) || a is null) return false;
        if (a.IsIo) return true;
        return files.Any(f => f.Type == a.FileType && f.FileNumber == a.FileNumber && a.Element < f.Elements);
    }
}
