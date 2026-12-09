// Copyright (c) Bartlow Enterprises. All rights reserved.
// MicroLogix 1100 / 1400 data-file address parsing and validation.
// Address forms accepted:
//   Words and bits:   N7:0, B3:0, F8:0, S2:1, B3:0/5, N7:10/15.
//   Timer words:      T4:0.PRE, T4:0.ACC, T4:0.CTL          (INT16)
//   Timer bits:       T4:0.EN, T4:0.TT, T4:0.DN              (BOOL)
//   Counter words:    C5:0.PRE, C5:0.ACC, C5:0.CTL          (INT16)
//   Counter bits:     C5:0.CU, C5:0.CD, C5:0.DN, C5:0.OV, C5:0.UN (BOOL)
//   Embedded/expansion I/O, RSLogix 500 display forms (read-only):
//                     I:0, I:0.0, I:0/n, I:0.0/n, same for O, plus I1:..., O0:...
//                     I:s means slot s word 0; I:s.w is slot s word w; n is 0 to 15.
// I/O mapping to libplctag (plc=micrologix), from libplctag v2.7.2 pccc.c:
//   - parse_pccc_file_type: 'I' sets file 1 and 'O' sets file 0 "in case it is
//     omitted"; parse_pccc_file_num skips the number for I and O when absent.
//   - parse_pccc_subelem / parse_pccc_subelem_num: ".w" is a numeric sub-element.
//   - slc_encode_address: sends file, file type, element, sub-element.
//   - parse_pccc_bit_num: a /bit is accepted only on B, N, L and S files, so
//     "I:0/3" fails with PLCTAG_ERR_BAD_PARAM (confirmed on the box).
//   So the name given to libplctag is always the word, "I:s.w" (or "O:s.w"),
//   and bits are masked from that word in the reader, like B3:0/0.
//   Encodings seen on the box (libplctag ab_server log, PCCC 0xA2 read: size,
//   file, type, element, sub): I:0 and I:0.0 -> 02 01 83 00 00; I:0.4 ->
//   02 01 83 00 04; I:1.2 -> 02 01 83 01 02; O:0 -> 02 00 82 00 00.
// I and O are never writable (MicroLogixWriter.CheckWritable).
// Mnemonics, word offsets and bit numbers are libplctag's own (plc=micrologix),
// from libplctag v2.7.2 src/libplctag/protocols/ab/pccc.c: the address comment
// (timer/counter offset 0 con, 1 pre, 2 acc) and table sub_element_lookup
// (timer en/15, tt/14, dn/13; counter cu/15, cd/14, dn/13, ov/12, un/11).
// Only the subset above is allowed. Counter UA is not. .CTL (added 23 Nov 2026)
// is the raw control word 0 (libplctag "con"), READ-ONLY like every T/C
// sub-element (MicroLogixWriter refuses sub-elements). Timer CTL bits 8 and 9
// mirror the TON time-base opcode (bit 8 = 0.001 s, bit 9 = 1.0 s; the team r2 to r4
// uploads) and are not status bits.
// HOW IT IS READ: libplctag 2.6.3 to 2.7.2 rejects named fields such as
// T4:0.PRE at tag create with PLCTAG_ERR_BAD_PARAM (pccc.c parse_pccc_subelem
// consumes the '.', then parse_pccc_subelem_mnemonic expects it again; open
// issue libplctag/libplctag#688, confirmed on the box against core 2.7.2).
// So the reader asks libplctag for the whole element (T4:0, 6 bytes, which
// libplctag supports) and takes the word or bit at the offsets above.
// File numbers follow 1766-RM001J p. 35 Table 11: O0, I1, S2 fixed; B, T, C,
// N, F, L and others at 3 to 255. Elements 0 to 255 (RM001J p. 34; a file may
// not actually reach 256 elements because of the 10K-word data-memory limit).

using System.Globalization;
using System.Text.RegularExpressions;
using Studio500.Core.Config;

namespace Studio500.Core.Plc;

public sealed partial record PcccAddress(string FileType, int FileNumber, int Element, int? Bit, string? SubElement = null, int? IoWord = null)
{
    /// <summary>Largest block read allowed by validation. Conservative: at or under 103 words (plan section 2).</summary>
    public const int MaxArrayCount = 103;

    private static readonly HashSet<string> WordFiles = new(StringComparer.Ordinal) { "N", "B", "S", "I", "O" };

    /// <summary>Timer (T) sub-elements: mnemonic to true when it is a status bit, false for a word.</summary>
    private static readonly Dictionary<string, bool> TimerSubElements = new(StringComparer.Ordinal)
    {
        ["PRE"] = false, ["ACC"] = false, ["CTL"] = false, ["EN"] = true, ["TT"] = true, ["DN"] = true,
    };

    /// <summary>Counter (C) sub-elements: mnemonic to true when it is a status bit, false for a word.</summary>
    private static readonly Dictionary<string, bool> CounterSubElements = new(StringComparer.Ordinal)
    {
        ["PRE"] = false, ["ACC"] = false, ["CTL"] = false, ["CU"] = true, ["CD"] = true, ["DN"] = true, ["OV"] = true, ["UN"] = true,
    };

    [GeneratedRegex(@"^([A-Z]{1,2})(\d{1,3}):(\d{1,3})(?:/(\d{1,2})|\.([A-Z]{2,3}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex AddressRegex();

    [GeneratedRegex(@"^([IO])(\d{1,3})?:(\d{1,3})(?:\.(\d{1,3}))?(?:/(\d{1,2}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex IoAddressRegex();

    /// <summary>True for an I (input) or O (output) image address.</summary>
    public bool IsIo => FileType is "I" or "O";

    /// <summary>
    /// The word address without the bit or sub-element, for example B3:0 for B3:0/5.
    /// I/O addresses use the RSLogix 500 slot.word form, for example I:0.0 for I:0/3.
    /// </summary>
    public string WordAddress => IsIo ? $"{FileType}:{Element}.{IoWord ?? 0}" : $"{FileType}{FileNumber}:{Element}";

    /// <summary>True for a timer or counter sub-element such as T4:0.PRE.</summary>
    public bool HasSubElement => SubElement is not null;

    /// <summary>True when the sub-element is a status bit (T .EN/.TT/.DN, C .CU/.CD/.DN/.OV/.UN).</summary>
    public bool IsSubElementBit => SubElement is not null && (FileType == "T" ? TimerSubElements[SubElement] : CounterSubElements[SubElement]);

    /// <summary>
    /// The name handed to libplctag. Word and bit addresses read the whole word
    /// (bits are masked in the reader). Timer and counter sub-elements read the
    /// whole 3-word element, for example T4:0 for T4:0.PRE (see header note).
    /// </summary>
    public string LibPlcTagName => WordAddress;

    /// <summary>Byte offset of the sub-element word in the element: 0 control (.CTL), 2 PRE, 4 ACC.</summary>
    public int SubElementByteOffset => SubElement switch { "PRE" => 2, "ACC" => 4, _ => 0 };

    /// <summary>Bit number in the control word for a status-bit sub-element.</summary>
    public int SubElementBit => SubElement switch
    {
        "EN" or "CU" => 15, "TT" or "CD" => 14, "DN" => 13, "OV" => 12, "UN" => 11,
        _ => throw new InvalidOperationException($"{SubElement} is not a status bit."),
    };

    public override string ToString() => SubElement is not null ? $"{WordAddress}.{SubElement}" : Bit is null ? WordAddress : $"{WordAddress}/{Bit}";

    public static bool TryParse(string? text, out PcccAddress? address, out string? error)
    {
        address = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "address is required.";
            return false;
        }
        string upper = text.Trim().ToUpperInvariant();
        if (upper.StartsWith('I') || upper.StartsWith('O'))
        {
            return TryParseIo(text, upper, out address, out error);
        }
        Match m = AddressRegex().Match(upper);
        if (!m.Success)
        {
            error = $"address '{text}' is not in MicroLogix form like N7:0, F8:0, B3:0/0, T4:0.PRE or C5:0.ACC.";
            return false;
        }
        string type = m.Groups[1].Value;
        int file = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        int element = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        int? bit = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : null;
        string? sub = m.Groups[5].Success ? m.Groups[5].Value : null;

        if (type is "T" or "C")
        {
            if (bit != null)
            {
                error = $"{type} file addresses take a named sub-element, not a /bit. Use for example {type}{file}:{element}.DN.";
                return false;
            }
            if (sub == null)
            {
                error = type == "T"
                    ? "a timer address needs a sub-element: .PRE, .ACC, .CTL, .EN, .TT or .DN, for example T4:0.PRE."
                    : "a counter address needs a sub-element: .PRE, .ACC, .CTL, .CU, .CD, .DN, .OV or .UN, for example C5:0.ACC.";
                return false;
            }
            Dictionary<string, bool> allowed = type == "T" ? TimerSubElements : CounterSubElements;
            if (!allowed.ContainsKey(sub))
            {
                error = $"'.{sub}' is not a supported {(type == "T" ? "timer" : "counter")} sub-element. Allowed: {string.Join(", ", allowed.Keys.Select(k => "." + k))}.";
                return false;
            }
        }
        else if (sub != null)
        {
            error = $"named sub-elements like .{sub} are only supported on T (timer) and C (counter) files.";
            return false;
        }

        if (file > 255)
        {
            error = $"file number {file} is out of range 0 to 255.";
            return false;
        }
        if (element > 255)
        {
            error = $"element {element} is out of range 0 to 255.";
            return false;
        }
        if (bit is > 15)
        {
            error = $"bit {bit} is out of range 0 to 15.";
            return false;
        }
        if ((type == "O" && file != 0) || (type == "I" && file != 1) || (type == "S" && file != 2))
        {
            error = "on the MicroLogix 1100 and 1400 the Output file is O0, Input is I1 and Status is S2.";
            return false;
        }
        if (type is not ("O" or "I" or "S") && file < 3)
        {
            error = $"file {type}{file}: data files other than O0, I1 and S2 are numbered 3 to 255.";
            return false;
        }
        address = new PcccAddress(type, file, element, bit, sub);
        return true;
    }

    private static bool TryParseIo(string text, string upper, out PcccAddress? address, out string? error)
    {
        address = null;
        error = null;
        Match m = IoAddressRegex().Match(upper);
        if (!m.Success)
        {
            error = $"address '{text}' is not in RSLogix 500 I/O form like I:0, I:0.0, I:0/3, I:0.0/3 or O:0.0/1.";
            return false;
        }
        string type = m.Groups[1].Value;
        int file = type == "I" ? 1 : 0;
        if (m.Groups[2].Success && int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) != file)
        {
            error = "on the MicroLogix 1100 and 1400 the Output file is O0 and Input is I1.";
            return false;
        }
        int slot = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        int word = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
        int? bit = m.Groups[5].Success ? int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) : null;
        if (slot > 255 || word > 255)
        {
            error = "I/O slot and word must be 0 to 255.";
            return false;
        }
        if (bit is > 15)
        {
            error = $"bit {bit} is out of range 0 to 15. For higher bits name the word, for example {type}:{slot}.{word + bit / 16}/{bit % 16}.";
            return false;
        }
        address = new PcccAddress(type, file, slot, bit, null, word);
        return true;
    }

    /// <summary>Checks one tag map entry. Returns null when valid, otherwise a message.</summary>
    public static string? ValidateTag(TagConfig tag)
    {
        if (!TryParse(tag.Address, out PcccAddress? a, out string? error))
        {
            return error;
        }
        if (a!.HasSubElement)
        {
            bool isBit = a.IsSubElementBit;
            return tag.DataType switch
            {
                TagDataType.INT16 when !isBit => null,
                TagDataType.BOOL when isBit => null,
                TagDataType.INT16 => $"{a} is a status bit. Use dataType BOOL.",
                TagDataType.BOOL => $"{a} is a word. Use dataType INT16.",
                _ => $"{a} must use dataType {(isBit ? "BOOL" : "INT16")}, not {tag.DataType}.",
            };
        }
        if (a!.IsIo && tag.DataType is not (TagDataType.INT16 or TagDataType.BOOL))
        {
            return $"{a} is an I/O address: use INT16 for the word or BOOL for a bit, not {tag.DataType}.";
        }
        switch (tag.DataType)
        {
            case TagDataType.INT16:
                if (!WordFiles.Contains(a!.FileType)) return $"INT16 needs an N, B, S, I or O address, not {a.FileType}.";
                if (a.Bit != null) return "INT16 address must not have a /bit. Use dataType BOOL for bits.";
                return null;
            case TagDataType.FLOAT32:
                if (a!.FileType != "F") return "FLOAT32 needs an F file address, for example F8:0.";
                if (a.Bit != null) return "FLOAT32 address must not have a /bit.";
                return null;
            case TagDataType.BOOL:
                if (!WordFiles.Contains(a!.FileType)) return $"BOOL needs an N, B, S, I or O address, not {a.FileType}.";
                if (a.Bit == null) return "BOOL needs a bit, for example B3:0/0.";
                return null;
            case TagDataType.INT16_ARRAY:
                if (!WordFiles.Contains(a!.FileType)) return $"INT16_ARRAY needs an N, B, S, I or O address, not {a.FileType}.";
                if (a.Bit != null) return "INT16_ARRAY address must not have a /bit.";
                if (tag.Count < 1 || tag.Count > MaxArrayCount) return $"count must be 1 to {MaxArrayCount}.";
                if (a.Element + tag.Count > 256) return "element plus count runs past element 255.";
                return null;
            default:
                return $"unsupported dataType {tag.DataType}.";
        }
    }
}
