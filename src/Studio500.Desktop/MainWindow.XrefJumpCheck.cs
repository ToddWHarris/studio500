// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// Logic 1.7.12: real-window check that a Cross Reference "Go to Rung" lands on the exact instruction
// (file, rung, mnemonic, address) with a visible selection border, including a cross-routine jump
// and a jump into a branch when the project has one.
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    /// <summary>Logic 1.7.12 box check: open this project, jump from Cross Reference, assert the selected instruction and its border, then shut down.</summary>
    public async Task RunXrefJumpCheckAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name + (string.IsNullOrWhiteSpace(detail) ? "" : ": " + detail));
        }
        try
        {
            await Settle(400);
            if (_doc is null)
            {
                Ok("project is open", false, "no program");
                desktop.Shutdown(2);
                return;
            }
            var program = VisibleProgram;
            Ok("program is loaded", program.Files.Count > 0, program.Files.Count + " files");

            XrefHit? Pick(IReadOnlyList<XrefHit> hits, Func<XrefHit, bool> want) => hits.FirstOrDefault(want);

            // Prefer the owner's examples (B3:0/15, B3:0/0). If those live in only one file, use any address
            // that has exact hits in two or more program files so the cross-routine jump is real.
            var preferred = new[] { "B3:0/15", "B3:0/0" };
            XrefResult? local = null;
            foreach (var a in preferred)
            {
                var r = CrossReference.Find(program, a);
                if (r.Exact.Count > 0) { local = r; break; }
            }
            Ok("Cross Reference has exact hits for B3:0/15 or B3:0/0", local is not null && local.Exact.Count > 0,
                local is null ? "none" : local.Address + " x " + local.Exact.Count);
            if (local is null || local.Exact.Count == 0)
            {
                desktop.Shutdown(1);
                return;
            }

            int startFile = _file;
            XrefResult? crossResult = local.Exact.Any(h => h.File != startFile) ? local : FirstCrossFileAddress(program, startFile);
            var cross = crossResult is null ? null : Pick(crossResult.Exact, h => h.File != startFile);
            var same = Pick(local.Exact, h => h.File == startFile);
            var branch = Pick(local.Exact, h => InBranch(program, h))
                ?? (crossResult is null ? null : Pick(crossResult.Exact, h => InBranch(program, h)));

            if (cross is { } c && crossResult is not null)
                await JumpAndAssert("cross-routine " + crossResult.Address, c, Ok);
            else
                Ok("cross-routine occurrence exists in this project", false, "no address has exact hits outside file " + startFile);

            if (same is { } s)
                await JumpAndAssert("same-routine " + local.Address, s, Ok);

            if (branch is { } b)
                await JumpAndAssert("inside a branch " + b.Address + " " + b.Mnemonic, b, Ok);
            else
                Console.WriteLine("INFO: no occurrence inside a branch in this project; branch jump not exercised");
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL: check threw  (" + ex.Message + ")");
            fails.Add(ex.Message);
        }
        Console.WriteLine(fails.Count == 0 ? "xref-jump-check: PASS" : "xref-jump-check: " + fails.Count + " FAIL");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }

    async Task JumpAndAssert(string label, XrefHit hit, Action<string, bool, string?> Ok)
    {
        var w = ShowCrossReference(hit.Address);
        if (w is null) { Ok(label + ": Cross Reference window opened", false, null); return; }
        int row = w.RowHits.ToList().FindIndex(h => h.File == hit.File && h.Rung == hit.Rung && h.Instruction == hit.Instruction && string.Equals(h.Mnemonic, hit.Mnemonic, StringComparison.OrdinalIgnoreCase));
        if (row < 0) row = w.RowHits.ToList().FindIndex(h => h.File == hit.File && h.Rung == hit.Rung && string.Equals(h.Address, hit.Address, StringComparison.OrdinalIgnoreCase) && string.Equals(h.Mnemonic, hit.Mnemonic, StringComparison.OrdinalIgnoreCase));
        Ok(label + ": Go to Rung row is in the window", row >= 0, "file " + hit.File + " rung " + hit.Rung + " " + hit.Mnemonic + " " + hit.Address);
        if (row < 0) return;
        w.GoTo(row);
        await Settle(250);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Settle(150);

        Ok(label + ": active file/routine matches the target", _file == hit.File, "file=" + _file + " want " + hit.File);
        Ok(label + ": selected rung matches the target", _view.SelectedRung == hit.Rung, "rung=" + _view.SelectedRung + " want " + hit.Rung);
        var el = _view.SelectedElement as Instruction;
        bool match = el is not null
            && string.Equals(el.Mnemonic, hit.Mnemonic, StringComparison.OrdinalIgnoreCase)
            && CrossReference.AddressMatches(el, hit.Address);
        Ok(label + ": selected instruction is the exact target mnemonic + address", match,
            el is null ? "SelectedElement is " + (_view.SelectedElement?.GetType().Name ?? "null")
                : el.Mnemonic + " " + string.Join(",", el.Operands.Select(o => o.Text())) + " want " + hit.Mnemonic + " " + hit.Address);
        Ok(label + ": selected instruction has a visible selection border",
            match && _view.InstructionSelectionBorderVisible,
            "border=" + _view.InstructionSelectionBorderVisible + " selected=" + (_view.SelectedElement is Instruction));
        Ok(label + ": ladder has keyboard focus",
            ReferenceEquals(FocusManager?.GetFocusedElement(), _view) || ReferenceEquals(FocusManager?.GetFocusedElement(), _scroll),
            "focus=" + (FocusManager?.GetFocusedElement()?.GetType().Name ?? "null"));
    }

    static XrefResult? FirstCrossFileAddress(LadderProgram program, int startFile)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in program.Files)
        {
            foreach (var rung in f.Rungs)
            {
                foreach (var (ins, _) in ProgramVerifier.Walk(rung.Elements))
                {
                    foreach (var op in ins.Operands.SelectMany(CrossReference.Uses))
                    {
                        var text = op.Text();
                        if (string.IsNullOrWhiteSpace(text) || !seen.Add(text)) continue;
                        var r = CrossReference.Find(program, text);
                        if (r.Exact.Select(h => h.File).Distinct().Count() >= 2 && r.Exact.Any(h => h.File != startFile))
                            return r;
                    }
                }
            }
        }
        return null;
    }

    static bool InBranch(LadderProgram program, XrefHit hit)
    {
        var f = program.FindFile(hit.File);
        if (f is null || hit.Rung < 0 || hit.Rung >= f.Rungs.Count) return false;
        var rung = f.Rungs[hit.Rung];
        var walk = ProgramVerifier.Walk(rung.Elements).ToList();
        if (hit.Instruction < 0 || hit.Instruction >= walk.Count) return false;
        return !ReferenceEquals(walk[hit.Instruction].Owner, rung.Elements);
    }

    static Task Settle(int ms) => Task.Delay(ms);
}
