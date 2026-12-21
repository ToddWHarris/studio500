using System.Text.Json;
using Studio500.Ladder;

namespace Studio500Emulator;

/// <summary>
/// (Emulator 1.3.0): the processor side of online editing, for both the 1763 and the 1766 model.
///
/// The emulator runs the program it was given through the loopback admin API (POST /program/load, the same path Logic's
/// Comms &gt; Download uses for the emulator). It has no compiled processor image for such a program, so the PCCC 0xA9
/// type 0x65 burst (OnlineEditController, proven only as a handshake on the bench 1763-L16BWA) can never carry a rung
/// into it. Online edits to the emulator therefore use the admin API too, carrying the rung as .SLC rung text, and the
/// emulator really edits and executes the program (Studio500.Ladder.OnlineEditZones). Behavior sources are in
/// OnlineEditZones.cs (RSLogix 500 help 199371-199381, 1766-UM001P ch. 7). The 1766 PCCC online-edit frames were never
/// captured from a real MicroLogix 1400; nothing here claims to emulate them.
///
/// Routes (loopback admin only):
///   GET  /online-edit                    state: editsPresent, testing, owner, zones per file, mode, editing type
///   GET  /program/slc                    the processor program as .SLC text plus zones (Logic's upload compare)
///   POST /online-edit/accept             {client, kind: modify|insert|delete, file, rung, text, comment}
///   POST /online-edit/test|untest|assemble|cancel   {client}
///   POST /power-cycle                    power off / on: program memory kept, scan restarts at first scan
/// </summary>
public sealed partial class EmulatorHost
{
    OnlineEditZones? _edits;
    string? _editOwner;
    public int OnlineEditRevision { get; private set; }

    /// <summary>Processor edit image for the current program (created on first use).</summary>
    public OnlineEditZones Edits
    {
        get
        {
            if (_edits is null)
            {
                _edits = new OnlineEditZones(Program) { DataCheck = LiveDataCheck };
            }
            return _edits;
        }
    }

    void ResetOnlineEdits() { _edits = null; _editOwner = null; OnlineEditRevision++; }

    /// <summary>Operand check against the live data table: the file must exist and be big enough (no resizing online).</summary>
    string? LiveDataCheck(Operand op)
    {
        if (!ProgramLoader.TryPcccType(op.FileType, out int type)) return null;
        int len = Data.FileLength(op.FileNumber, type);
        string name = op.FileType is 'O' or 'I' or 'S' ? $"{op.FileType}{op.FileNumber}" : op.DataKey;
        if (len <= 0) return $"data file {name} does not exist in the processor.";
        int wpe = FileTypes.WordsPerElement.TryGetValue(op.FileType, out var w) && w > 0 ? w : 1;
        int word = op.FileType is 'O' or 'I' ? op.Word : op.Element * wpe + (op.FileType is 'T' or 'C' or 'R' ? 0 : op.Word);
        if (op.FileType is 'O' or 'I' && op.Element != 0) return null; // expansion slots live in the slot image, not I1/O0
        if ((word + 1) * 2 > len) return $"{name} has {len / 2 / wpe} elements in the processor.";
        return null;
    }

    int ModeLow => Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x1F;

    /// <summary>1766-UM001P p.125 table: REM Run / REM Test = runtime online editing; PROG / REM Program = program online
    /// editing; RUN (switch) = not available. The 1763 model uses the same table (RSLogix help 199373 covers the ML1100).</summary>
    string EditingType(out string? refusal)
    {
        refusal = null;
        bool fault = (Data.GetWord(2, BenchFiles.TypeS, 1, 0) & 0x2000) != 0;
        if (fault) { refusal = "The processor has a major fault. Clear the fault before online editing."; return "none"; }
        switch (ModeLow)
        {
            case ProcessorModes.RemoteRun or ProcessorModes.RemoteTestContinuous or ProcessorModes.RemoteTestSingleScan:
                return "runtime";
            case ProcessorModes.RemoteProgram or ProcessorModes.Program:
                return "program";
            case ProcessorModes.Run:
                refusal = "Online editing is not available when the mode switch in LCD screen is in the RUN position.";
                return "none";
            default:
                refusal = "Online editing is not available in processor mode " + ModeName(Data.GetWord(2, BenchFiles.TypeS, 1, 0)) + ".";
                return "none";
        }
    }

    void ApplyEditedProgram()
    {
        var exec = Edits.Executing();
        Engine.Program = exec;
        ProgramLoader.ApplyTimerOpcodeCtl(exec, Data);
        Program = Edits.HasEdits ? Edits.Program : Edits.Program.Clone();
        OnlineEditRevision++;
    }

    public string OnlineEditStateJson()
    {
        lock (Gate) return JsonSerializer.Serialize(OnlineEditState(true));
    }

    object OnlineEditState(bool ok, string? message = null, string? error = null)
    {
        var e = Edits;
        string type = EditingType(out var refusal);
        return new
        {
            ok,
            message,
            error,
            editsPresent = e.HasEdits,
            status = e.HasEdits ? "Edits Present" : "No Edits",
            testing = e.Testing,
            owner = _editOwner,
            revision = OnlineEditRevision,
            editing = type,
            notAvailable = refusal,
            programCleared = ProgramCleared,
            model1400 = Is1400Model,
            zones = e.ZoneLetters().ToDictionary(kv => kv.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), kv => kv.Value),
            rungs = Program.Files.Sum(f => f.Rungs.Count),
            executingRungs = Engine.Program.Files.Sum(f => f.Rungs.Count),
            source = "emulator admin API; the processor edits and executes these rungs",
        };
    }

    public string ProgramSlcJson()
    {
        lock (Gate)
        {
            string? text = null, error = null;
            try { text = SlcFormat.Write(Edits.Program); }
            catch (Exception ex) { error = ex.Message; }
            return JsonSerializer.Serialize(new
            {
                ok = text is not null,
                error,
                name = Edits.Program.Name,
                processor = Edits.Program.Processor,
                text,
                zones = Edits.ZoneLetters().ToDictionary(kv => kv.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), kv => kv.Value),
                testing = Edits.Testing,
                editsPresent = Edits.HasEdits,
            });
        }
    }

    static string? Str(JsonElement r, string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static int? Int(JsonElement r, string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    /// <summary>One programming device at a time (help 199372, 1766-UM001P p.123).</summary>
    string? ClaimSession(string? client)
    {
        client = string.IsNullOrWhiteSpace(client) ? "unnamed programming device" : client.Trim();
        if (_editOwner is not null && _editOwner != client && Edits.HasEdits)
            return "Another programming device (" + _editOwner + ") has an online edit session with this processor. Only one programming device at a time can perform online edits of the program.";
        _editOwner = client;
        return null;
    }

    void ReleaseSessionIfDone() { if (!Edits.HasEdits) _editOwner = null; }

    public (bool Ok, string Json) OnlineEditCommand(string action, string body)
    {
        lock (Gate)
        {
            try
            {
                JsonElement root = default;
                JsonDocument? doc = null;
                if (!string.IsNullOrWhiteSpace(body)) { doc = JsonDocument.Parse(body); root = doc.RootElement; }
                using var _ = doc;
                string? client = doc is null ? null : Str(root, "client");
                if (ProgramCleared)
                    throw new OnlineEditRefused("A download is required before starting online editing (1766-UM001P p.124): the processor memory was cleared.");
                string type = EditingType(out var refusal);
                if (refusal is not null) throw new OnlineEditRefused(refusal);
                if (ClaimSession(client) is { } busy) throw new OnlineEditRefused(busy);
                string msg;
                switch (action)
                {
                    case "accept":
                    {
                        if (doc is null) throw new OnlineEditRefused("JSON body required");
                        var kindText = (Str(root, "kind") ?? "").ToLowerInvariant();
                        var kind = kindText switch
                        {
                            "modify" or "replace" => OnlineAcceptKind.Modify,
                            "insert" => OnlineAcceptKind.Insert,
                            "delete" => OnlineAcceptKind.Delete,
                            _ => throw new OnlineEditRefused("kind must be modify, insert or delete"),
                        };
                        int file = Int(root, "file") ?? throw new OnlineEditRefused("file is required");
                        int rung = Int(root, "rung") ?? throw new OnlineEditRefused("rung is required");
                        List<LadderElement>? els = null;
                        List<SlcFormat.InlineParams> ps = new();
                        if (kind != OnlineAcceptKind.Delete)
                        {
                            var text = Str(root, "text") ?? throw new OnlineEditRefused("text (SOR ... EOR) is required");
                            try { ps = OnlineEditZones.ParseRung(text, out els); }
                            catch (FormatException fx) { throw new OnlineEditRefused("rung text: " + fx.Message); }
                            var gaps = els.SelectMany(x => LadderApi.Walk(new List<LadderElement> { x })).Select(w => w.Ins.Mnemonic)
                                .Where(m => !ProgramLoader.SupportedMnemonics.Contains(m)).Distinct().ToList();
                            if (gaps.Count > 0) throw new OnlineEditRefused("The emulator does not execute " + string.Join(", ", gaps) + " (not emulated yet); the rung was not accepted.");
                        }
                        var usedBefore = UsedElements(Engine.Program);
                        msg = Edits.Accept(kind, file, rung, els, Str(root, "comment"), runtime: type == "runtime", ml1400: Is1400Model);
                        Edits.ApplyInlineParams(ps);
                        ApplyAcceptedData(ps, usedBefore);
                        break;
                    }
                    case "test": msg = Edits.Test(); break;
                    case "untest": msg = Edits.Untest(); break;
                    case "assemble": msg = Edits.Assemble(); break;
                    case "cancel": msg = Edits.Cancel(); break;
                    default: throw new OnlineEditRefused("unknown online edit action " + action);
                }
                ApplyEditedProgram();
                ReleaseSessionIfDone();
                EmulatorLog.Write("online edit " + action + ": " + msg);
                return (true, JsonSerializer.Serialize(OnlineEditState(true, msg)));
            }
            catch (Exception ex) when (ex is OnlineEditRefused or InvalidOperationException or JsonException or InvalidDataException)
            {
                EmulatorLog.Write("online edit " + action + " refused: " + ex.Message);
                return (false, JsonSerializer.Serialize(OnlineEditState(false, null, ex.Message)));
            }
        }
    }

    static HashSet<string> UsedElements(LadderProgram p)
    {
        var o = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in p.Files) foreach (var r in f.Rungs) foreach (var (ins, _) in LadderApi.Walk(r.Elements))
            foreach (var op in ins.Operands) if (op.IsAddress && !op.IsIndirect) o.Add(op.ElementKey());
        return o;
    }

    /// <summary>1766-UM001P p.124: timer and counter instructions programmed online change data table values. A T/C element
    /// that no executing rung used gets the rung's PRE and ACC; one already in use gets PRE only, so a running timer or
    /// counter keeps its accumulated value.</summary>
    void ApplyAcceptedData(List<SlcFormat.InlineParams> ps, HashSet<string> usedBefore)
    {
        foreach (var ip in ps)
        {
            var t = ip.Target;
            if (!t.IsAddress || t.IsIndirect || t.FileType is not ('T' or 'C')) continue;
            int type = t.FileType == 'T' ? BenchFiles.TypeT : BenchFiles.TypeC;
            if (Data.ElementCount(t.FileNumber, type) <= t.Element) continue;
            Data.SetWord(t.FileNumber, type, t.Element, 1, unchecked((ushort)ip.Preset));
            if (!usedBefore.Contains(t.ElementKey())) Data.SetWord(t.FileNumber, type, t.Element, 2, unchecked((ushort)ip.Accum));
        }
    }

    /// <summary>
    /// Power off and on. Program memory (the user program, edits and data table) is kept, as battery-backed RAM keeps it;
    /// the scan restarts with the first-scan bit (ScanEngine.ResetRuntime, as on entry to Run), forces and the mode are unchanged.
    /// 1766-UM001P p.124 says a power cycle DURING an online edit session may impact program integrity, and then the
    /// controller faults 1F and loads the default program. When that happens on a real 1400 is not documented, so the
    /// emulator does not invent it: it keeps the edit zones and reports editsPresent so Logic shows them after reconnect.
    /// </summary>
    public string PowerCycle()
    {
        lock (Gate)
        {
            bool wasRun = Engine.RunEnabled;
            // Same runtime reset as a mode change into Run (first scan, TON accumulators), ScanEngine.ResetRuntime.
            Engine.ResetRuntime();
            Engine.RunEnabled = wasRun;
            EmulatorLog.Write("power cycle: program memory kept (" + Program.Files.Sum(f => f.Rungs.Count) + " rungs, edits present: " + Edits.HasEdits + ")");
            return JsonSerializer.Serialize(new { ok = true, powerCycled = true, editsPresent = Edits.HasEdits, testing = Edits.Testing, rungs = Program.Files.Sum(f => f.Rungs.Count) });
        }
    }
}
