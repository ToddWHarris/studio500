namespace Studio500Emulator.MachineSim;

/// <summary>
/// What the output terminals drive (spec sections 3 and 7.1). The O: data file is never changed here.
/// - Run: O: with output forces applied. "The value in the output file is unaffected by the force ...
///   the state of the physical output ... will be set to the forced state" (1763-RM001D lines 1247-1253).
/// - Program: all 0. "program mode ... all outputs are de-energized" (1763-UM001G line 9395, glossary).
/// - Fault (Program w/Fault, Run w/Fault): all 0. "Under error conditions, physical outputs are turned off"
///   (1763-RM001D line 7552); Run w/Fault "outputs are reset" (1763-RM001D line 26670 footnote);
///   analog outputs reset to zero on a fault (1763-UM001G line 7349, 1762 analog modules).
/// - Suspend: all 0. SUS "causing all outputs to be de-energized" (1763-RM001D lines 14654-14656).
///   Reported to the hook as ProcessorMode.Program (the spec enum has no Suspend).
/// - Test modes (7, 8): terminals 0. RSLogix 500 help 215781: Test Single Scan "is available with all
///   controllers" and "updating all data without energizing output circuits." 1747-UM011G pp. 129-130:
///   Single-Scan is "without energizing the output circuits"; Continuous Scan "simulates the controller
///   Run mode without energizing the external outputs." 1763-UM001G Table 21 / 1766-UM001P Table 13 and
///   the 1763-RM001D / 1766-RM001J S:1 tables list the modes but do not themselves state terminal behavior.
/// Forces do not override Program / Fault / Suspend: the glossary says all outputs are de-energized.
/// No allocation.
/// </summary>
public sealed class PhysicalOutputs : IPhysicalOutputs
{
    private readonly Func<DataTableImage> _data;
    private readonly IoImage _io;

    public PhysicalOutputs(Func<DataTableImage> data, IoImage io)
    {
        _data = data;
        _io = io;
    }

    public const string TestModeNote = "Physical outputs are off in Remote Test Continuous and Remote Test Single Scan (RSLogix 500 help 215781; 1747-UM011G pp. 129-130). 1763 and 1766 manuals list the modes but do not state terminal behavior. The O: file still updates.";
    [Obsolete("Renamed to TestModeNote; outputs are now de-energized.")]
    public const string TestModeTodo = TestModeNote;

    public int WordCount => _io.Layout.OutputWordCount;

    public ushort Get(int word)
    {
        if ((uint)word >= (uint)_io.Layout.OutputWordCount) return 0;
        var data = _data();
        var mode = ModeOf(data, out bool suspend);
        if (mode is ProcessorMode.Program or ProcessorMode.Fault or ProcessorMode.Test || suspend) return 0;
        if (_io.Layout.Outputs[word].Kind == IoWordKind.Reserved) return 0;
        var (slot, sw) = _io.Layout.OutputMap[word];
        if (!data.TryGetWord(0, BenchFiles.TypeO, slot, sw, out ushort o)) o = 0;
        ushort m = _io.OutputForceMask(word);
        return (ushort)((o & ~m) | (_io.OutputForceValue(word) & m));
    }

    public bool GetBit(int word, int bit) => (uint)bit <= 15 && (Get(word) & (1 << bit)) != 0;

    /// <summary>
    /// Mode from S2:1 (low 5 bits, Studio500.Ladder StatusFile.Modes) and the major fault bit S2:1/13 or a
    /// non-zero S2:6 fault code (same test as EmulatorHost.TakeSnapshot).
    /// Run = 6, 30. Test = 7, 8. Suspend = 3, 27. Everything else (0, 1, 16, 17, unknown) = Program.
    /// </summary>
    public static ProcessorMode ModeOf(DataTableImage data, out bool suspend)
    {
        suspend = false;
        if (data.FileLength(2, BenchFiles.TypeS) < 14) return ProcessorMode.Program;
        ushort s21 = data.GetWord(2, BenchFiles.TypeS, 1, 0);
        ushort s6 = data.GetWord(2, BenchFiles.TypeS, 6, 0);
        if ((s21 & 0x2000) != 0 || s6 != 0) return ProcessorMode.Fault;
        int low = s21 & 0x1F;
        switch (low)
        {
            case 6: case 30: return ProcessorMode.Run;
            case 7: case 8: return ProcessorMode.Test;
            case 3: case 27: suspend = true; return ProcessorMode.Program;
            default: return ProcessorMode.Program;
        }
    }
}

/// <summary>Read-only IDataTableView over the live DataTableImage. No allocation.</summary>
public sealed class DataTableView : IDataTableView
{
    private readonly Func<DataTableImage> _data;
    public DataTableView(Func<DataTableImage> data) => _data = data;

    public bool TryGetWord(int file, int type, int element, int sub, out ushort value)
    {
        return _data().TryGetWord(file, type, element, sub, out value);
    }

    public bool TryGetBit(int file, int type, int element, int sub, int bit, out bool value)
    {
        value = false;
        if ((uint)bit > 15 || !TryGetWord(file, type, element, sub, out ushort w)) return false;
        value = (w & (1 << bit)) != 0;
        return true;
    }

    public int ElementCount(int file, int type) => _data().ElementCount(file, type);
}
