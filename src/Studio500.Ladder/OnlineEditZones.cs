// Copyright (c) Bartlow Enterprises. All rights reserved.
// the processor side of RSLogix 500 online editing, as one program-level model of edit zones.
// Shared by the Studio 500 Emulator (it executes this model) and Studio 500 Logic (it shows the same model).
//
// Behavior is taken from the reference library, nothing invented:
// - RSLogix 500 help 199373 "Online editing example": Start Rung Edits makes an e copy above the r original; Accept Rung
//   turns them into I (inserted into the online program) and R (to be replaced); "At this time the R rung is still
//   operating in the program." Test Edits "causes the I marked rung to take precedence. The program will operate with the
//   inserted rung, and the R marked rung will be ignored." Cancel Edits cancels the accepted I-marked rung and retains the
//   R-marked rung. Assemble Edits: "All edit zone markers disappear and the edits are incorporated into the online
//   program. There is not an Undo option after online edits have been assembled." Deleted rungs are marked D.
// - Help 199378 "Edit zones": R and D rungs "continue to function in the program until you select Edit > Test Edits".
// - Help 199381 "Test/Untest edits": Untest Edits returns "to the way it was before the edited rung was tested."
// - Help 199372 "Online editing": only one programming device at a time can perform online edits; during a session you
//   cannot resize data table files or create or delete program files.
// - 1766-UM001P-EN-P (March 2024) ch. 7 p.123-126 (MicroLogix 1400): Assemble deletes rungs marked D or R, inserted or
//   modified rungs remain; Cancel deletes inserted or modified rungs, D and R rungs remain; "Online editing cannot change
//   the size of existing data tables nor can new ones be created"; Program online editing (PROG / REM Program): "once you
//   accept or delete the rung, the edits take effect immediately"; Runtime online editing (REM Run / REM Test): edits are
//   not executed until you test the edits; MSG, PTO and PWM are not accepted in RUN mode on the ML1400 with the message
//   "Online editing of PTO, PWM, and MSG are not allowed on ML1400 RUN mode."
using System.Text;

namespace Studio500.Ladder;

/// <summary>Upper-case edit zone of a rung in the processor (help 199378). None = an ordinary rung.</summary>
public enum EditZone { None, Insert, Replace, Delete }

/// <summary>What Accept Rung does to the processor program.</summary>
public enum OnlineAcceptKind { Modify, Insert, Delete }

public sealed class OnlineEditRefused(string message) : InvalidOperationException(message);

/// <summary>
/// The program in processor memory during an online edit session: every rung (I and R rungs both present, as in RSLogix),
/// one zone per rung, and whether the edits are being tested. Not thread-safe; callers hold their own lock.
/// </summary>
public sealed class OnlineEditZones
{
    public const string RunModeMsgPtoPwm = "Online editing of PTO, PWM, and MSG are not allowed on ML1400 RUN mode.";
    public const string DataTableResize = "Online editing cannot change the size of existing data tables nor can new ones be created.";
    public const string ProgramFileCreate = "Program file creation and deletion are not permitted.";

    /// <summary>All rungs, including I and R rungs, in processor order.</summary>
    public LadderProgram Program { get; private set; }
    readonly Dictionary<int, List<EditZone>> _zones = new();
    public bool Testing { get; private set; }
    public int Accepts { get; private set; }
    /// <summary>Optional data table check (operand -&gt; refusal text or null). The emulator checks its live data table;
    /// when null, Program.Data (the program's DATA sections) is used.</summary>
    public Func<Operand, string?>? DataCheck { get; set; }

    public OnlineEditZones(LadderProgram program)
    {
        Program = program.Clone();
        foreach (var f in Program.Files) _zones[f.Number] = Enumerable.Repeat(EditZone.None, f.Rungs.Count).ToList();
    }

    /// <summary>True when the processor holds accepted edits that are not assembled or cancelled ("Edits Present").</summary>
    public bool HasEdits => _zones.Values.Any(z => z.Any(x => x != EditZone.None));

    public IReadOnlyList<EditZone> Zones(int file) => _zones.TryGetValue(file, out var z) ? z : Array.Empty<EditZone>();

    public EditZone ZoneAt(int file, int rung) => _zones.TryGetValue(file, out var z) && rung >= 0 && rung < z.Count ? z[rung] : EditZone.None;

    public static char? Letter(EditZone z) => z switch { EditZone.Insert => 'I', EditZone.Replace => 'R', EditZone.Delete => 'D', _ => null };
    public static EditZone FromLetter(char? c) => c switch { 'I' => EditZone.Insert, 'R' => EditZone.Replace, 'D' => EditZone.Delete, _ => EditZone.None };

    /// <summary>Upper-case markers for one file, keyed by rung index (for the ladder view).</summary>
    public Dictionary<int, char> Markers(int file)
    {
        var o = new Dictionary<int, char>();
        var z = Zones(file);
        for (int i = 0; i < z.Count; i++) if (Letter(z[i]) is { } c) o[i] = c;
        return o;
    }

    /// <summary>
    /// Accept Rung. runtime = REM Run / REM Test (runtime online editing: zones); false = PROG / REM Program (program online
    /// editing: the edit takes effect at once, no zones). rung is the index in the processor file (I/R rungs counted).
    /// For Insert, rung is where the new rung goes (rung == count appends above END). Returns a short status line.
    /// </summary>
    public string Accept(OnlineAcceptKind kind, int file, int rung, IReadOnlyList<LadderElement>? elements, string? comment, bool runtime, bool ml1400)
    {
        var f = Program.FindFile(file) ?? throw new OnlineEditRefused($"LAD {file} is not in the processor. " + ProgramFileCreate);
        var z = _zones[file];
        if (kind != OnlineAcceptKind.Insert && (rung < 0 || rung >= f.Rungs.Count))
            throw new OnlineEditRefused($"LAD {file} has no rung {rung:0000} in the processor.");
        if (kind == OnlineAcceptKind.Insert && (rung < 0 || rung > f.Rungs.Count))
            throw new OnlineEditRefused($"LAD {file}: rung {rung:0000} is past the END rung.");
        if (kind != OnlineAcceptKind.Delete)
        {
            if (elements is null || elements.Count == 0) throw new OnlineEditRefused($"Rung {rung:0000} not accepted: the rung is empty.");
            CheckRung(elements, runtime, ml1400);
        }
        if (kind != OnlineAcceptKind.Insert)
        {
            var cur = z[rung];
            if (cur is EditZone.Replace or EditZone.Delete)
                throw new OnlineEditRefused($"Rung {rung:0000} is marked {Letter(cur)} in the processor. Test, Assemble or Cancel Edits first.");
            if (kind == OnlineAcceptKind.Delete && cur == EditZone.Insert)
                throw new OnlineEditRefused($"Rung {rung:0000} is an I rung that is not assembled. Use Cancel Edits to remove it.");
        }
        Accepts++;
        if (!runtime)
        {
            // Program online editing (1766-UM001P p.126): takes effect immediately, markers removed when accepted.
            switch (kind)
            {
                case OnlineAcceptKind.Modify:
                    Replace(f, rung, elements!, comment); z[rung] = EditZone.None; break;
                case OnlineAcceptKind.Insert:
                    LadderDocument.InsertRung(Program, file, rung, elements!.Select(e => e.Clone()), comment); z.Insert(rung, EditZone.None); break;
                case OnlineAcceptKind.Delete:
                    LadderDocument.DeleteRung(Program, file, rung); z.RemoveAt(rung); break;
            }
            return $"{kind} LAD {file} rung {rung:0000}: program online edit, in effect now (no zone markers).";
        }
        switch (kind)
        {
            case OnlineAcceptKind.Modify when z[rung] == EditZone.Insert:
                // Editing an accepted I rung again changes that I rung in place (it is still not assembled).
                Replace(f, rung, elements!, comment);
                return $"LAD {file} rung {rung:0000}: I rung changed in the processor.";
            case OnlineAcceptKind.Modify:
                LadderDocument.InsertRung(Program, file, rung, elements!.Select(e => e.Clone()), comment ?? f.Rungs[rung].Comment);
                z.Insert(rung, EditZone.Insert);
                z[rung + 1] = EditZone.Replace;
                return $"LAD {file} rung {rung:0000}: I rung inserted, rung {rung + 1:0000} marked R (still operating until Test Edits).";
            case OnlineAcceptKind.Insert:
                LadderDocument.InsertRung(Program, file, rung, elements!.Select(e => e.Clone()), comment);
                z.Insert(rung, EditZone.Insert);
                return $"LAD {file} rung {rung:0000}: I rung inserted (not executed until Test Edits).";
            default:
                z[rung] = EditZone.Delete;
                return $"LAD {file} rung {rung:0000}: marked D (still operating until Test Edits).";
        }
    }

    static void Replace(ProgramFile f, int rung, IReadOnlyList<LadderElement> elements, string? comment)
    {
        var old = f.Rungs[rung];
        var r = new Rung(rung, elements.Select(e => e.Clone()), comment ?? old.Comment) { Title = old.Title };
        f.Rungs[rung] = r;
    }

    /// <summary>Rung checks the processor applies on Accept: data tables exist and are big enough, ML1400 RUN-mode MSG/PTO/PWM.</summary>
    void CheckRung(IReadOnlyList<LadderElement> elements, bool runtime, bool ml1400)
    {
        foreach (var (ins, _) in ProgramVerifier.Walk(elements.ToList()))
        {
            if (runtime && ml1400 && ins.Mnemonic is "MSG" or "PTO" or "PWM")
                throw new OnlineEditRefused(RunModeMsgPtoPwm + " The rung with MSG, PTO, and PWM instruction is not accepted.");
            if (ins.Mnemonic == "JSR" && ins.Operands.Count > 0 && JsrFile(ins.Operands[0]) is int jf && Program.FindFile(jf) is null)
                throw new OnlineEditRefused($"JSR {jf}: LAD {jf} is not in the processor. " + ProgramFileCreate);
            foreach (var op in ins.Operands)
            {
                if (op.Kind != OperandKind.Address || op.IsIndirect || op.FileType is '\0' or 'U' or 'O' or 'I' or 'S') continue;
                if (DataCheck is not null)
                {
                    if (DataCheck(op) is { } why) throw new OnlineEditRefused($"{op.Text()}: {why} " + DataTableResize);
                    continue;
                }
                if (!FileTypes.WordsPerElement.TryGetValue(op.FileType, out int wpe) || wpe == 0) continue;
                if (!Program.Data.TryGetValue(op.DataKey, out var df))
                    throw new OnlineEditRefused($"{op.Text()}: data file {op.DataKey} does not exist in the processor. " + DataTableResize);
                int need = op.Element * wpe + (op.FileType is 'T' or 'C' or 'R' ? 0 : op.Word);
                if (need >= df.Words.Count)
                    throw new OnlineEditRefused($"{op.Text()}: {op.DataKey} has {df.Words.Count / wpe} elements in the processor. " + DataTableResize);
            }
        }
    }

    /// <summary>JSR program file number: .SLC text writes it as a number (JSR 10), the instruction dialog as U:10.</summary>
    static int? JsrFile(Operand o) =>
        o.Kind == OperandKind.Address && o.FileType == 'U' ? o.FileNumber
        : int.TryParse(o.Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    public string Test()
    {
        if (!HasEdits) throw new OnlineEditRefused("Test Edits: there are no accepted edits (I, R or D rungs) in the processor.");
        if (Testing) throw new OnlineEditRefused("Test Edits: the edits are already being tested.");
        Testing = true;
        return "Test Edits: I rungs operate; R and D rungs are ignored.";
    }

    public string Untest()
    {
        if (!Testing) throw new OnlineEditRefused("Untest Edits applies after Test Edits.");
        Testing = false;
        return "Untest Edits: R and D rungs operate again; I rungs are not executed.";
    }

    /// <summary>Assemble Edits: delete R and D rungs, I rungs remain, all markers removed (1766-UM001P p.123).</summary>
    public string Assemble()
    {
        if (!HasEdits) throw new OnlineEditRefused("Assemble Edits: there are no accepted edits in the processor.");
        int removed = 0, kept = 0;
        foreach (var f in Program.Files)
        {
            var z = _zones[f.Number];
            for (int i = f.Rungs.Count - 1; i >= 0; i--)
            {
                if (z[i] is EditZone.Replace or EditZone.Delete) { f.Rungs.RemoveAt(i); z.RemoveAt(i); removed++; }
                else if (z[i] == EditZone.Insert) { z[i] = EditZone.None; kept++; }
            }
            LadderDocument.SyncComments(Program, f);
        }
        Testing = false;
        return $"Assemble Edits: {kept} I rung(s) kept, {removed} R/D rung(s) removed, zone markers cleared.";
    }

    /// <summary>Cancel Edits: delete I rungs, R and D rungs remain, all markers removed (1766-UM001P p.123).</summary>
    public string Cancel()
    {
        if (!HasEdits) throw new OnlineEditRefused("Cancel Edits: there are no accepted edits in the processor.");
        int removed = 0, kept = 0;
        foreach (var f in Program.Files)
        {
            var z = _zones[f.Number];
            for (int i = f.Rungs.Count - 1; i >= 0; i--)
            {
                if (z[i] == EditZone.Insert) { f.Rungs.RemoveAt(i); z.RemoveAt(i); removed++; }
                else if (z[i] != EditZone.None) { z[i] = EditZone.None; kept++; }
            }
            LadderDocument.SyncComments(Program, f);
        }
        Testing = false;
        return $"Cancel Edits: {removed} I rung(s) removed, {kept} R/D rung(s) kept, zone markers cleared.";
    }

    /// <summary>Should this rung execute? Not testing: ordinary, R and D rungs. Testing: ordinary and I rungs (help 199373 / 199378).</summary>
    public bool Executes(EditZone z) => Testing ? z is EditZone.None or EditZone.Insert : z != EditZone.Insert;

    /// <summary>The program the processor scans right now.</summary>
    public LadderProgram Executing()
    {
        var p = Program.Clone();
        foreach (var f in p.Files)
        {
            var z = _zones[f.Number];
            for (int i = f.Rungs.Count - 1; i >= 0; i--) if (!Executes(z[i])) f.Rungs.RemoveAt(i);
            // Rung numbers are left as in the processor (I/R counted) so scan debug, breakpoints and the editor agree.
        }
        return p;
    }

    /// <summary>Signature of one rung's logic (no presets): Canon.Element of each element.</summary>
    public static string Signature(Rung r) => string.Join(",", r.Elements.Select(Canon.Element));

    /// <summary>One line per rung, "zone|signature", per file: what Logic and the processor compare after a reconnect.</summary>
    public Dictionary<int, List<string>> Lines()
    {
        var o = new Dictionary<int, List<string>>();
        foreach (var f in Program.Files)
        {
            var z = _zones[f.Number];
            o[f.Number] = f.Rungs.Select((r, i) => (Letter(z[i])?.ToString() ?? "-") + "|" + Signature(r)).ToList();
        }
        return o;
    }

    /// <summary>Rebuild from a processor program and its zone letters (Logic after Go Online / reconnect).</summary>
    public static OnlineEditZones FromProcessor(LadderProgram program, IReadOnlyDictionary<int, string> zoneLetters, bool testing)
    {
        var z = new OnlineEditZones(program);
        foreach (var f in z.Program.Files)
        {
            if (!zoneLetters.TryGetValue(f.Number, out var s)) continue;
            if (s.Length != f.Rungs.Count) throw new InvalidDataException($"LAD {f.Number}: {s.Length} zone letters for {f.Rungs.Count} rungs");
            for (int i = 0; i < s.Length; i++) z._zones[f.Number][i] = FromLetter(s[i] == '-' ? null : s[i]);
        }
        z.Testing = testing && z.HasEdits;
        return z;
    }

    /// <summary>Zone letters per file ('-' for an ordinary rung), the wire form used by the emulator admin API.</summary>
    public Dictionary<int, string> ZoneLetters()
    {
        var o = new Dictionary<int, string>();
        foreach (var f in Program.Files)
        {
            var sb = new StringBuilder();
            foreach (var x in _zones[f.Number]) sb.Append(Letter(x) ?? '-');
            o[f.Number] = sb.ToString();
        }
        return o;
    }

    /// <summary>Data table values the accepted rung programs (1766-UM001P p.124: timer, counter and control instructions
    /// change data table values when programmed online). Returns (operand, preset, accum) for T/C operands in the rung.</summary>
    public static List<SlcFormat.InlineParams> ParseRung(string rungText, out List<LadderElement> elements)
    {
        var extra = new List<SlcFormat.InlineParams>();
        elements = SlcFormat.ParseRungText(rungText, extra);
        return extra;
    }

    /// <summary>Set PRE / ACC words in Program.Data for timer/counter instructions in an accepted rung.</summary>
    public void ApplyInlineParams(IEnumerable<SlcFormat.InlineParams> ps)
    {
        foreach (var ip in ps)
        {
            if (!Program.Data.TryGetValue(ip.Target.DataKey, out var df)) continue;
            int wpe = df.WordsPerElement; if (wpe < 3) continue;
            int b = ip.Target.Element * wpe;
            if (b + 2 >= df.Words.Count) continue;
            df.Words[b + 1] = ip.Preset & 0xFFFF;
            df.Words[b + 2] = ip.Accum & 0xFFFF;
        }
    }
}
