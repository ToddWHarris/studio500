using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>
/// ST (string) file operands, indirect addressing and COP (19 Dec 2026, alarm manager).
/// Indirect addressing: 1766-RM001J pp. 71 and 382 (the 1400 has no indexed addressing; the # prefix on
/// COP / FLL operands marks a file address). ST layout: 1766-RM001J p. 241. COP: p. 180, length in elements.
/// </summary>
public sealed partial class ScanEngine
{
    /// <summary>Words per element for an operand's file type.</summary>
    static int WordsPerElementOf(char fileType) => fileType switch
    {
        StFiles.StChar => StFiles.WordsPerElement,
        'T' or 'C' or 'R' => 3,
        'F' or 'L' => 2,
        _ => 1,
    };

    static short PointerValue(DataTableImage data, Operand ptr)
    {
        if (ptr.Kind != OperandKind.Address || ptr.IsIndirect || StFiles.IsSt(ptr))
            throw new InvalidOperationException("indirect pointer must be a direct word address: " + ptr.Text());
        return data.GetInt(ptr.FileNumber, ProgramLoader.PcccType(ptr.FileType), ptr.Element, ptr.Word);
    }

    /// <summary>Resolve file number, element and bit of an operand, following indirect pointers.</summary>
    (int File, int Element, int? Bit) ResolveAddress(Operand a)
    {
        int file = a.FilePtr is null ? a.FileNumber : PointerValue(Data, a.FilePtr);
        int elem = a.Element;
        int? bit = a.Bit;
        if (a.BitOnly && a.BitPtr is not null)
        {
            // Bit-only indirect, e.g. B11/[N12:4]: the pointer is the bit number across the whole file.
            int b = PointerValue(Data, a.BitPtr);
            if (b < 0) throw new InvalidOperationException("negative indirect bit " + b + " in " + a.Text());
            elem = b / 16;
            bit = b % 16;
        }
        else
        {
            if (a.ElementPtr is not null) elem = PointerValue(Data, a.ElementPtr);
            if (a.BitPtr is not null) bit = PointerValue(Data, a.BitPtr);
        }
        if (elem < 0) throw new InvalidOperationException("negative indirect element " + elem + " in " + a.Text());
        if (bit is < 0 or > 15) throw new InvalidOperationException("indirect bit out of range in " + a.Text());
        return (file, elem, bit);
    }

    bool ReadsBitIndirect(Operand a) => a.IsIndirect;

    void DoCop(Instruction inst)
    {
        if (inst.Operands.Count < 3) throw new InvalidOperationException("COP needs Source, Dest and Length");
        var s = inst.Operands[0];
        var d = inst.Operands[1];
        if (!s.IsAddress || !d.IsAddress) throw new InvalidOperationException("COP source and dest must be addresses");
        int len = ReadInt(inst.Operands[2]);
        if (len <= 0) return;
        int sw = WordsPerElementOf(s.FileType), dw = WordsPerElementOf(d.FileType);
        // p. 180: types must match except B and N; length counts elements of the addressed type.
        bool same = s.FileType == d.FileType || (s.FileType is 'B' or 'N' && d.FileType is 'B' or 'N');
        if (!same) throw new InvalidOperationException($"COP {s.Text()} {d.Text()}: source and destination file types must be the same (1766-RM001J p. 180)");
        int maxLen = dw switch { 42 => 3, 3 => 42, 2 => 64, _ => 128 };
        if (len > maxLen) throw new InvalidOperationException($"COP length {len} exceeds {maxLen} (1766-RM001J p. 180 Table 114)");
        var (sf, se, _) = ResolveAddress(s);
        var (df, de, _) = ResolveAddress(d);
        int st = ProgramLoader.PcccType(s.FileType), dt = ProgramLoader.PcccType(d.FileType);
        int words = len * sw;
        if (s.Word + words > WordsLeft(s) ) throw new InvalidOperationException("COP source crosses the element boundary: " + s.Text());
        var buf = new ushort[words];
        for (int i = 0; i < words; i++)
        {
            int w = s.Word + i;
            buf[i] = Data.GetWord(sf, st, se + w / sw, w % sw);
        }
        for (int i = 0; i < words; i++)
        {
            int w = d.Word + i;
            Data.SetWord(df, dt, de + w / dw, w % dw, buf[i]);
        }
    }

    static int WordsLeft(Operand o) => WordsPerElementOf(o.FileType) - o.Word;
}

