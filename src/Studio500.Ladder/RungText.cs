// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.14.0 (weekend, "as mature and capable as possible"): type a rung as text.
// "Edit rung as text..." and "Insert rung from text..." on the rung menu use this. The text is the RSLogix 500
// .SLC rung form ("XIC B3:0/0 BST XIO I:0/1 NXB XIC B3:1/2 BND OTE O:0/0", SOR and EOR optional), the same form
// every RSLogix 500 .SLC export uses, so a person can copy a rung out of an .SLC or a report and type it back.
// Typed text may be lowercase. Timers are "TON T4:0 1.0 5 0" (timer, time base, preset, accum) and counters
// "CTU C5:0 10 0" (counter, preset, accum), exactly as in the .SLC. Nothing here invents an address or a file:
// every operand is checked by the same rung-level Verify the Accept Rung step uses, against this program's
// processor instruction list (InstructionSets). Branch limits are help 199352 (BranchEdit.MaxNested / MaxParallel).
// Offline only. Nothing here talks to a PLC.
using System.Globalization;

namespace Studio500.Ladder;

public sealed record RungTextProblem(Severity Severity, string Message);

/// <summary>Result of checking typed rung text against a program. <see cref="Ok"/> when there are no errors.</summary>
public sealed class RungTextResult
{
    public string Text { get; init; } = "";
    public List<LadderElement> Elements { get; init; } = new();
    public List<SlcFormat.InlineParams> Params { get; init; } = new();
    public List<RungTextProblem> Problems { get; } = new();
    public bool Ok => Problems.All(p => p.Severity != Severity.Error);
    public IEnumerable<string> Errors => Problems.Where(p => p.Severity == Severity.Error).Select(p => p.Message);
    /// <summary>One line for a status bar or a dialog: the first error, or a short OK.</summary>
    public string Summary => Ok
        ? (Problems.Count == 0 ? "OK: the rung checks clean." : "OK with " + Problems.Count + " warning(s): " + Problems[0].Message)
        : Errors.First();
}

public static class RungText
{
    public const string EditTitle = "Edit rung as text";
    public const string InsertTitle = "Insert rung from text";
    public const string Help =
        "Type instructions left to right, as in an RSLogix 500 .SLC export. Branches: BST starts a branch, NXB starts the next leg, BND ends it. "
        + "Timer: TON T4:0 1.0 5 0 (time base 0.001, 0.01 or 1.0, then preset and accum). Counter: CTU C5:0 10 0 (preset, accum). "
        + "Example: XIC I:0/0 BST XIC B3:0/1 NXB XIO B3:0/2 BND OTE O:0/0";

    /// <summary>The editable text of a rung (no SOR/EOR). A timer whose time base is not known shows "None",
    /// which the checker refuses until a real time base is typed (it is never guessed).</summary>
    public static string ToText(Rung r, LadderProgram p) => string.Join(" ", Canon.Tokens(r.Elements, p));

    /// <summary>Parse and check typed text for rung <paramref name="index"/> of file <paramref name="file"/>.
    /// For an insert, <paramref name="index"/> is where the new rung would go and <paramref name="insert"/> is true.
    /// The program is not changed.</summary>
    public static RungTextResult Check(LadderProgram p, int file, int index, string text, bool insert)
    {
        var norm = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        var extra = new List<SlcFormat.InlineParams>();
        List<LadderElement> els;
        try
        {
            if (norm.Length == 0) throw new FormatException("type at least one instruction (for example XIC B3:0/0 OTE O:0/0)");
            els = SlcFormat.ParseRungText(norm, extra, typed: true);
        }
        catch (Exception ex) when (ex is FormatException or KeyError or InvalidOperationException or OverflowException)
        {
            var bad = new RungTextResult { Text = norm };
            bad.Problems.Add(new(Severity.Error, Friendly(ex.Message)));
            return bad;
        }
        var res = new RungTextResult { Text = norm, Elements = els, Params = extra };
        if (p.FindFile(file) is null) { res.Problems.Add(new(Severity.Error, $"program file {file} is not in this project")); return res; }

        // Processor instruction list (never assume support).
        foreach (var (ins, _) in ProgramVerifier.Walk(els))
            if (!InstructionSets.Supports(p, ins.Mnemonic, out var why)) Add(res, Severity.Error, why);
        // Timer time base and preset/accum range.
        foreach (var (ins, _) in ProgramVerifier.Walk(els))
            if (InstructionTable.All.TryGetValue(ins.Mnemonic, out var spec) && spec.IsTimer)
            {
                var tb = ins.Params.TryGetValue("time_base", out var t) ? t : null;
                if (tb is null || !FileTypes.TimeBases.Contains(tb))
                    Add(res, Severity.Error, $"{ins.Mnemonic} {ins.Operands[0].Text()}: time base must be 0.001, 0.01 or 1.0 (typed {tb ?? "nothing"})");
            }
        foreach (var x in extra)
        {
            if (x.Preset is < -32768 or > 32767) Add(res, Severity.Error, $"{x.Target.Text()}: preset {x.Preset} is outside -32768..32767");
            if (x.Accum is < -32768 or > 32767) Add(res, Severity.Error, $"{x.Target.Text()}: accum {x.Accum} is outside -32768..32767");
        }
        // Branch limits (help 199352).
        CheckBranches(els, 0, res);

        // Rung-level Verify on a copy, exactly as Accept Rung does (output rule, operands, data file ranges, round trip).
        var work = p.Clone();
        try
        {
            var f = work.File(file);
            if (insert) LadderDocument.InsertRung(work, file, Math.Clamp(index, 0, f.Rungs.Count), els.Select(e => e.Clone()));
            else
            {
                if (index < 0 || index >= f.Rungs.Count) { Add(res, Severity.Error, "select a rung first (the END rung cannot be edited)"); return res; }
                f.Rungs[index].Elements.Clear();
                f.Rungs[index].Elements.AddRange(els.Select(e => e.Clone()));
            }
            if (res.Ok) ApplyParams(work, res);
            int at = Math.Clamp(index, 0, work.File(file).Rungs.Count - 1);
            var rung = work.File(file).Rungs[at];
            var rule = RungRules.CheckOutputs(rung.Elements);
            if (!rule.Ok) Add(res, Severity.Error, rule.Problem == OutputRuleProblem.NoOutput ? "the rung needs an output instruction (for example OTE O:0/0)" : rule.Message);
            foreach (var v in ProgramVerifier.Verify(work).Where(v => v.File == file && v.Rung == rung.Number))
                if (v.Severity != Severity.Info) Add(res, v.Severity, v.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyError)
        {
            Add(res, Severity.Error, ex.Message);
        }
        return res;
    }

    /// <summary>Apply checked text as ONE undo step: replace rung <paramref name="index"/>, or insert a new rung there.
    /// The rung keeps its comment and page title. Timer and counter preset/accum go to the data table (where the
    /// processor keeps them); the element must already exist or be inside an existing B/N/T/C/R file
    /// (LadderDocument.EnsureElement never creates a file). Throws when the text does not check clean.</summary>
    public static void Apply(LadderDocument doc, int file, int index, string text, bool insert)
    {
        var r = Check(doc.Program, file, index, text, insert);
        if (!r.Ok) throw new InvalidOperationException((insert ? "Rung not inserted" : $"Rung {index:0000} not changed") + ":\n- " + string.Join("\n- ", r.Errors));
        doc.Edit(insert ? $"Insert rung {index:0000} from text" : $"Rung {index:0000} edit as text", p =>
        {
            var f = p.File(file);
            if (insert) LadderDocument.InsertRung(p, file, Math.Clamp(index, 0, f.Rungs.Count), r.Elements.Select(e => e.Clone()));
            else
            {
                f.Rungs[index].Elements.Clear();
                f.Rungs[index].Elements.AddRange(r.Elements.Select(e => e.Clone()));
            }
            ApplyParams(p, r);
        });
    }

    /// <summary>Write preset/accum and the timer CTL time-base bits for the instructions in a checked rung.</summary>
    public static void ApplyParams(LadderProgram p, RungTextResult r)
    {
        foreach (var x in r.Params)
        {
            LadderDocument.EnsureElement(p, x.Target);
            if (!p.Data.ContainsKey(x.Target.DataKey))
                throw new InvalidOperationException($"{x.Target.Text()}: data file {x.Target.DataKey} is not in this project (Logic never creates a data file from rung text)");
            LadderDocument.SetPresetAccum(p, x.Target, x.Preset, x.Accum);
        }
        foreach (var (ins, _) in ProgramVerifier.Walk(r.Elements))
            if (InstructionTable.All.TryGetValue(ins.Mnemonic, out var spec) && spec.IsTimer && ins.Operands.Count > 0)
                LadderDocument.SetTimerCtlTimeBase(p, ins.Operands[0], ins.Params.TryGetValue("time_base", out var tb) ? tb : null);
    }

    static void CheckBranches(List<LadderElement> els, int depth, RungTextResult res)
    {
        foreach (var b in els.OfType<Branch>())
        {
            if (depth + 1 > BranchEdit.MaxNested) Add(res, Severity.Error, BranchEdit.NestedLimit);
            if (b.Legs.Count > BranchEdit.MaxParallel) Add(res, Severity.Error, BranchEdit.ParallelLimit);
            if (b.Legs.Count < 2) Add(res, Severity.Error, "a branch needs at least two legs: BST ... NXB ... BND");
            foreach (var leg in b.Legs) CheckBranches(leg, depth + 1, res);
        }
    }

    static void Add(RungTextResult r, Severity s, string m)
    {
        if (!r.Problems.Any(x => x.Message == m)) r.Problems.Add(new(s, m));
    }

    static string Friendly(string m) =>
        m.Contains("is not in the instruction table", StringComparison.Ordinal) ? m + " (check the spelling; Logic only offers instructions it can draw and check)"
        : m.StartsWith("BST without BND", StringComparison.Ordinal) ? "a branch was started with BST but not closed with BND"
        : m;

    /// <summary>Invariant parse of an int, for callers that read preset/accum from a field.</summary>
    public static bool TryInt(string s, out int v) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);
}
