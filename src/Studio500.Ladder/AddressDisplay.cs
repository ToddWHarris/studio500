// Copyright (c) Bartlow Enterprises. All rights reserved.
// Indirect and indexed (#) address display, resolution, and tooltips.
// Forms and limits are from 1763-RM001D-EN-P (September 2011) pp. 84-87
// (N7:[N10:1], N[N50:100]:10, B3/[B25:0], N[N10:0]:[N25:0], I1:[N7:0].0).
// The # prefix and S:24 offset are from RSLogix 500 help "Indexed addressing" (RSLX500/199356).
// Display option wording is from RSLogix 500 help "Address Display Options dialog box properties"
// (RSLX500/224320): View > Properties, Address Display tab, "Display Value for Indirect Address".
// Resolved-address and resolved-value modes are additional editor choices.
using System.Globalization;
using System.Text.Json;

namespace Studio500.Ladder;

/// <summary>How indirect and indexed addresses are drawn on the ladder (View > Properties > Address Display).</summary>
public enum IndirectDisplayMode
{
    /// <summary>As written, e.g. B3/[C5:0.ACC].</summary>
    AsWritten,
    /// <summary>Official RSLogix option "Display Value for Indirect Address": B3/[55] when C5:0.ACC is 55.</summary>
    DisplayValueForIndirectAddress,
    /// <summary>The formed logical address, e.g. B3/55.</summary>
    ResolvedAddress,
    /// <summary>When online (or when a data value is known), the value at the resolved address.</summary>
    ResolvedValue,
}

public sealed record PointerValue(string Pointer, string? Value);
public sealed record AddressResolution(
    bool Ok,
    Operand Written,
    Operand? Target,
    string? Error,
    IReadOnlyList<PointerValue> Pointers);

/// <summary>Format, resolve, and persist View > Properties > Address Display options.</summary>
public static class AddressDisplay
{
    /// <summary>File types that 1763-RM001D p.84 says cannot be used with indirect addressing (as the target file).</summary>
    public static readonly string[] IndirectForbiddenTargets =
        ["S", "ST", "MG", "PD", "RTC", "HSC", "PTO", "PWM", "STI", "EII", "BHI", "MMI", "CS", "IOS", "DLS"];

    public static IndirectDisplayMode Mode { get; set; } = IndirectDisplayMode.AsWritten;

    static string StatePath =>
        Studio500.Core.SuiteDataFolder.PathFor("address-display.json");

    public static void Load()
    {
        try
        {
            var path = StatePath;
            if (!File.Exists(path)) return;
            var s = File.ReadAllText(path);
            var mode = JsonSerializer.Deserialize<IndirectDisplayMode>(s);
            if (Enum.IsDefined(mode)) Mode = mode;
        }
        catch { /* keep default */ }
    }

    public static void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(StatePath);
            if (dir is not null) Directory.CreateDirectory(dir);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(Mode));
        }
        catch { /* local UI state only */ }
    }

    public static string ModeLabel(IndirectDisplayMode mode) => mode switch
    {
        IndirectDisplayMode.AsWritten => "As written",
        IndirectDisplayMode.DisplayValueForIndirectAddress => "Display Value for Indirect Address",
        IndirectDisplayMode.ResolvedAddress => "Resolved address",
        IndirectDisplayMode.ResolvedValue => "Resolved value (when online)",
        _ => mode.ToString()
    };

    /// <summary>Official help text for the RSLogix "Display Value for Indirect Address" option (RSLX500/224320).</summary>
    public const string DisplayValueHelp =
        "Select to include the value of the substitute address used in the indirect address in the ladder logic, instead of the indirect address. For example: instead of displaying the following indirect address B3/[C5:0.ACC] you might see instead B3/[55].";

    public static string FormatWritten(Operand op)
    {
        if (op.Kind != OperandKind.Address) return op.Value ?? "";
        var t = op.FileType;
        string filePart;
        if (op.FilePtr is not null) filePart = $"{t}[{op.FilePtr.Text()}]";
        else if (t is 'O' or 'I')
            // Direct I/O stays I:0 (existing SLC form). Indirect slot forms keep the file number as in 1763-RM001D (I1:[N7:0].0).
            filePart = (op.IsIndirect || op.HashPrefix) ? $"{t}{op.FileNumber}" : $"{t}";
        else if (t == 'S') filePart = "S";
        else filePart = $"{t}{op.FileNumber}";

        string s;
        if (op.BitOnly)
        {
            s = filePart + "/" + BitText(op, written: true);
        }
        else
        {
            string elem = op.ElementPtr is not null ? "[" + op.ElementPtr.Text() + "]" : op.Element.ToString(CultureInfo.InvariantCulture);
            if (t is 'O' or 'I')
            {
                s = $"{filePart}:{elem}";
                if (!op.IsBit || op.Word != 0) s += $".{op.Word}";
            }
            else if (t == 'S') s = $"S:{elem}";
            else
            {
                s = $"{filePart}:{elem}";
                if (FileTypes.SubWord.TryGetValue(t, out var sw) && op.Word != 0)
                    s += "." + sw.First(kv => kv.Value == op.Word).Key;
            }
            if (op.BitPtr is not null || op.Bit.HasValue)
                s += "/" + BitText(op, written: true);
        }
        if (op.HashPrefix) s = "#" + s;
        return s;
    }

    static string BitText(Operand op, bool written)
    {
        if (written && op.BitPtr is not null) return "[" + op.BitPtr.Text() + "]";
        if (op.Bit is int b)
        {
            if (FileTypes.BitNames.TryGetValue(op.FileType, out var bn) && op.Word == 0 && bn.TryGetValue(b, out var name))
                return name;
            return b.ToString(CultureInfo.InvariantCulture);
        }
        return "";
    }

    public static string Format(Operand op, LadderProgram? program, LiveTable? live = null, IndirectDisplayMode? mode = null)
    {
        var m = mode ?? Mode;
        if (op.Kind != OperandKind.Address || (!op.IsIndirect && !op.HashPrefix) || m == IndirectDisplayMode.AsWritten)
            return op.Text();
        var r = Resolve(op, program, live);
        if (m == IndirectDisplayMode.DisplayValueForIndirectAddress)
            return FormatWithPointerValues(op, r);
        if (!r.Ok || r.Target is null)
            return op.Text() + (r.Error is string e ? "  [" + e + "]" : "");
        if (m == IndirectDisplayMode.ResolvedAddress)
            return FormatWritten(r.Target);
        // Resolved value
        var v = ReadDisplayValue(r.Target, program, live);
        return v ?? FormatWritten(r.Target);
    }

    static string FormatWithPointerValues(Operand op, AddressResolution r)
    {
        // Official example: B3/[C5:0.ACC] becomes B3/[55].
        string Sub(Operand? ptr, string fallback)
        {
            if (ptr is null) return fallback;
            var hit = r.Pointers.FirstOrDefault(p => p.Pointer == ptr.Text());
            return hit?.Value is string v ? v : fallback;
        }
        var shown = op with
        {
            FilePtr = op.FilePtr is null ? null : Operand.Immediate(Sub(op.FilePtr, op.FilePtr.Text())),
            ElementPtr = op.ElementPtr is null ? null : Operand.Immediate(Sub(op.ElementPtr, op.ElementPtr.Text())),
            BitPtr = op.BitPtr is null ? null : Operand.Immediate(Sub(op.BitPtr, op.BitPtr.Text())),
        };
        // FormatWritten uses ptr.Text() inside brackets; Immediate Text is the value.
        return FormatWritten(shown);
    }

    public static AddressResolution Resolve(Operand op, LadderProgram? program, LiveTable? live = null)
    {
        var ptrs = new List<PointerValue>();
        if (op.Kind != OperandKind.Address)
            return new(false, op, null, "not an address", ptrs);
        if (!op.IsIndirect && !op.HashPrefix)
            return new(true, op, DirectCopy(op), null, ptrs);

        string? err = null;
        int file = op.FileNumber;
        int elem = op.Element;
        int word = op.Word;
        int? bit = op.Bit;

        int? ReadPtr(Operand ptr)
        {
            var v = ReadSigned(ptr, program, live);
            ptrs.Add(new PointerValue(ptr.Text(), v is int n ? n.ToString(CultureInfo.InvariantCulture) : null));
            if (v is null) err ??= "pointer " + ptr.Text() + " has no value";
            return v;
        }

        if (op.FilePtr is not null)
        {
            var v = ReadPtr(op.FilePtr);
            if (v is int n) file = n;
        }
        if (op.ElementPtr is not null)
        {
            var v = ReadPtr(op.ElementPtr);
            if (v is int n) elem = n;
        }
        if (op.HashPrefix)
        {
            var s24 = new Operand(OperandKind.Address, 'S', 2, 24, 0, null);
            var s24v = ReadSigned(s24, program, live);
            ptrs.Add(new PointerValue("S:24", s24v?.ToString(CultureInfo.InvariantCulture)));
            if (s24v is int) elem += s24v.Value;
            else err ??= "S:24 has no value";
        }
        if (op.BitPtr is not null)
        {
            var v = ReadPtr(op.BitPtr);
            if (v is int n)
            {
                if (op.BitOnly && op.FileType == 'B')
                {
                    // 1763-RM001D p.86: B3/[B25:0] with 1017 is processed as B3/1017.
                    if (n < 0) err ??= "resolved bit " + n + " is out of range";
                    else { elem = n / 16; bit = n % 16; word = 0; }
                }
                else
                {
                    bit = n;
                    if (n is < 0 or > 15) err ??= "resolved bit " + n + " is not 0 to 15";
                }
            }
        }

        if (IndirectForbiddenTargets.Contains(op.FileType.ToString(CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase))
            err ??= "indirect addressing cannot be used with " + op.FileType + " files (1763-RM001D p.84)";

        if (op.FilePtr is not null && (file < 0 || file > 255))
            err ??= "resolved file number " + file + " is outside 0 to 255 (1763-RM001D p.85)";

        var target = new Operand(OperandKind.Address, op.FileType, file, elem, word, bit);
        if (err is null && program is not null)
            err = RangeError(target, program);
        if (err is not null)
            return new(false, op, target, err, ptrs);
        return new(true, op, target, null, ptrs);
    }

    public static string? RangeError(Operand target, LadderProgram program)
    {
        if (!program.Data.TryGetValue(target.DataKey, out var df))
            return "data file " + (target.FileType is 'O' or 'I' or 'S' ? target.FileType.ToString() : target.DataKey) + " does not exist";
        if (target.FileType is 'O' or 'I')
        {
            if (target.Word >= df.Words.Count)
                return "word " + target.Word + " is beyond " + target.FileType + " file size (" + df.Words.Count + " words)";
        }
        else if (target.Element < 0 || target.Element >= df.ElementCount)
            return "element " + target.Element + " is beyond " + target.DataKey + " size (" + df.ElementCount + " elements)";
        if (target.Bit is int b && b is < 0 or > 15)
            return "bit " + b + " is not 0 to 15";
        return null;
    }

    public static int? ReadSigned(Operand op, LadderProgram? program, LiveTable? live)
    {
        if (op.Kind == OperandKind.Immediate && int.TryParse(op.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var imm))
            return imm;
        if (!op.IsAddress || op.IsIndirect) return null;
        var raw = live?.Value(op) ?? program?.DataValue(op);
        return raw is int w ? FileTypes.S16(w) : null;
    }

    public static string? ReadDisplayValue(Operand op, LadderProgram? program, LiveTable? live)
    {
        if (op.IsBit)
        {
            var word = live?.Value(op) ?? program?.DataValue(op);
            if (word is null || op.Bit is not int b) return null;
            return ((word.Value >> b) & 1).ToString(CultureInfo.InvariantCulture);
        }
        var v = ReadSigned(op, program, live);
        return v?.ToString(CultureInfo.InvariantCulture);
    }

    static Operand DirectCopy(Operand op)
        => new(OperandKind.Address, op.FileType, op.FileNumber, op.Element, op.Word, op.Bit);

    /// <summary>Hover text: pointer, pointer value, resolved address, live value. Never invents an address.</summary>
    public static string Tip(Operand op, LadderProgram? program, LiveTable? live = null)
    {
        if (op.Kind != OperandKind.Address) return op.Text();
        if (!op.IsIndirect && !op.HashPrefix)
            return DirectTip(op, program, live);
        var r = Resolve(op, program, live);
        var lines = new List<string> { "Pointer: " + op.Text() };
        foreach (var p in r.Pointers)
            lines.Add(p.Pointer + " = " + (p.Value ?? "(no value)"));
        if (r.Target is not null)
            lines.Add("Resolved address: " + FormatWritten(r.Target));
        if (r.Error is not null)
            lines.Add("Out of range: " + r.Error);
        else if (r.Target is not null)
        {
            var v = ReadDisplayValue(r.Target, program, live);
            if (v is not null) lines.Add("Live: " + v);
        }
        return string.Join("\n", lines);
    }

    public static string DirectTip(Operand op, LadderProgram? program, LiveTable? live = null)
    {
        var lines = new List<string> { op.Text() };
        if (program is not null)
        {
            var info = LadderLayout.ModelLookup(program, live?.Online == true ? live : null)(op.Text());
            if (info is not null)
            {
                if (!string.IsNullOrWhiteSpace(info.Symbol))
                    lines.Add("Symbol: " + info.Symbol);
                foreach (var d in info.Descriptions)
                    if (!string.IsNullOrWhiteSpace(d)) lines.Add("Description: " + d);
            }
        }
        var v = ReadDisplayValue(op, program, live);
        if (v is not null)
            lines.Add((live?.Online == true ? "Live: " : "Value: ") + v);
        return string.Join("\n", lines);
    }
}
