// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.11.0: real-window branch check. Builds a test rung (XIC, XIC, OTE) in rung edit, then uses the real
// right-click menus, the Branch icon path, the right-leg and leg drags and the Target Letter dialog: Append / Insert New
// Branch, Move Branch End Point (drag and letter), Extend Branch Leg Up / Down, nested branches up to four, the 75-leg
// limit, Move branch leg (parallel and series), Copy / Paste, Delete leg and Delete structure, then Accept Rung, Save As
// and reopen. Message boxes are answered through Ui.OpenDialogs.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Studio500.Ladder;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    public async Task RunBranchCheckAsync(IClassicDesktopStyleApplicationLifetime desktop, string? shotDir, string? savePath)
    {
        var fails = new List<string>();
        void Ok(string name, bool pass, string? detail = null)
        {
            Console.WriteLine((pass ? "PASS: " : "FAIL: ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : "  (" + detail + ")"));
            if (!pass) fails.Add(name);
        }
        var seen = new List<string>();
        string? letter = null;
        void OnDialog(Ui.OpenDialog d)
        {
            seen.Add(d.Title + ": " + d.Text);
            Console.WriteLine("INFO: dialog '" + d.Title + "': " + d.Text.Replace("\n", " "));
            Dispatcher.UIThread.Post(() =>
            {
                if (d.Title == BranchEdit.TargetLetterTitle && letter is not null)
                {
                    var tb = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(d.Window).OfType<TextBox>().FirstOrDefault();
                    if (tb is not null) tb.Text = letter;
                    d.Press("OK");
                }
                else if (!d.Press("OK")) d.Press(d.Buttons.FirstOrDefault() ?? "OK");
            }, DispatcherPriority.Background);
        }
        Ui.DialogOpened += OnDialog;
        string C(Rung r) => string.Join(",", r.Elements.Select(Canon.Element));
        Rung R() => _edit!.Work.File(_file).Rungs[_edit.Index];
        int idx = -1;
        ContextMenu? Menu() => OpenMenuForCheck;
        MenuItem? Item(ContextMenu? m, string text) => m?.Items.OfType<MenuItem>().FirstOrDefault(i => (i.Header?.ToString() ?? "").Replace("_", "").Split('\t')[0] == text);
        async Task<bool> Click(ContextMenu? m, string text)
        {
            var it = Item(m, text);
            m?.Close();
            if (it is null || !it.IsEnabled) return false;
            it.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Task.Delay(150);
            return true;
        }
        async Task<ContextMenu?> RightClick(Point? at)
        {
            if (at is null) return null;
            _openRungMenu = null;
            _view.RightClickAt(at.Value);
            await Task.Delay(150);
            return Menu();
        }
        Point? InsAt(Instruction i) => _view.ElementBounds(idx, i) is { } rc ? new Point(rc.X + rc.Width / 2, rc.Y + rc.Height * 0.55) : null;
        try
        {
            await Task.Delay(400);
            Ok("project is open", _doc is not null);
            if (_doc is null) { desktop.Shutdown(2); return; }
            var f = _doc.Program.FindFile(_file)!;
            _view.Select(f.Rungs.Count - 1, null);
            await InsertEmptyRung(true);
            idx = _edit!.Index;
            _edit.Change("check setup", (_, r) => r.Elements.AddRange(SlcFormat.ParseRungText("SOR XIC B3:0/0 XIC B3:0/1 OTE B3:0/2 EOR")));
            RefreshCanvas(true); ScrollToRung(idx); await Task.Delay(300);
            var a = (Instruction)R().Elements[0];
            Ok("test rung XIC, XIC, OTE in rung edit", C(R()) == "XIC[B3:0/0],XIC[B3:0/1],OTE[B3:0/2]", C(R()));

            // Insert / Append New Branch on an instruction (operand menu captured 11/24, rung menu)
            var m = await RightClick(InsAt(a));
            Ok("instruction menu has Insert New Branch and Append New Branch", Item(m, BranchEdit.InsertNewBranch) is { IsEnabled: true } && Item(m, BranchEdit.AppendNewBranch) is { IsEnabled: true },
                string.Join(" | ", m?.Items.OfType<MenuItem>().Select(i => i.Header?.ToString()) ?? Array.Empty<string>()));
            await Click(m, BranchEdit.AppendNewBranch);
            Ok("Append New Branch: an empty branch to the right of the XIC", C(R()) == "XIC[B3:0/0],BR(|),XIC[B3:0/1],OTE[B3:0/2]", C(R()));
            Ok("the new branch's lower leg is selected", _view.SelectedElement is Branch && _view.SelectedLeg == 1);
            _edit.Undo(); RefreshCanvas(true); await Task.Delay(150);
            a = (Instruction)R().Elements[0];
            m = await RightClick(InsAt(a));
            await Click(m, BranchEdit.InsertNewBranch);
            Ok("Insert New Branch: an empty branch to the left of the XIC", C(R()) == "BR(|),XIC[B3:0/0],XIC[B3:0/1],OTE[B3:0/2]", C(R()));
            _edit.Undo(); RefreshCanvas(true); await Task.Delay(150);
            // the Branch icon (help 199367): to the right of the highlighted instruction
            a = (Instruction)R().Elements[0];
            _view.Select(idx, a);
            BranchFromIcon(); await Task.Delay(150);
            Ok("Branch icon: an empty branch to the right of the highlighted instruction", C(R()) == "XIC[B3:0/0],BR(|),XIC[B3:0/1],OTE[B3:0/2]", C(R()));
            var br = (Branch)R().Elements[1];

            // right leg menu, then drag the right leg to take in XIC B3:0/1
            m = await RightClick(_view.BranchHandle(idx, br, null));
            Ok("right leg menu: Cut, Copy, Paste, Delete, Move Branch End Point", new[] { "Cut", "Copy", "Paste", "Delete", BranchEdit.MoveEndPoint }.All(t => Item(m, t) is not null)
                && Item(m, BranchEdit.ExtendDown) is null, string.Join(" | ", m?.Items.OfType<MenuItem>().Select(i => i.Header?.ToString()) ?? Array.Empty<string>()));
            m?.Close();
            var tg = _view.BranchTargetsForCheck(idx, br, null);
            Ok("dragging the right leg shows targets (red boxes)", tg.Count >= 1, tg.Count + " target(s)");
            var take1 = tg.FirstOrDefault(t => t.Target.EndPoint is { Take: 1 });
            if (shotDir is not null && take1.Target is not null)
            {
                _view.SimulateBranchDrag(idx, br, null, take1.At, finish: false);
                await Task.Delay(200); await ShotSelf(Path.Combine(shotDir, "pl4-drag-right-leg.png"));
                _view.CancelDrag();
            }
            Ok("drop on the box after XIC B3:0/1", take1.Target is not null && _view.SimulateBranchDrag(idx, br, null, take1.At));
            await Task.Delay(150);
            Ok("branch now encloses XIC B3:0/1", C(R()) == "XIC[B3:0/0],BR(XIC[B3:0/1]|),OTE[B3:0/2]", C(R()));
            br = (Branch)R().Elements[1];

            // Move Branch End Point (letters + Target Letter dialog): back to the empty branch (letter A)
            _view.Select(idx, br, null);
            var eps = BranchEdit.EndPoints(R(), br);
            Ok("Move Branch End Point letters A, B ... from left to right", eps.Select(e => e.Letter).SequenceEqual(new[] { "A", "B", "C" }), string.Join(",", eps.Select(e => e.Letter)));
            letter = "C";
            m = await RightClick(_view.BranchHandle(idx, br, null));
            if (shotDir is not null) { _view.ShowBranchLetters(idx, br); await Task.Delay(200); await ShotSelf(Path.Combine(shotDir, "pl4-target-letters.png")); _view.ShowBranchLetters(idx, null); }
            await Click(m, BranchEdit.MoveEndPoint); await Task.Delay(500);
            Ok("Target Letter dialog opened and letter C moved the end past OTE", seen.Any(s => s.StartsWith(BranchEdit.TargetLetterTitle)) && C(R()) == "XIC[B3:0/0],BR(XIC[B3:0/1],OTE[B3:0/2]|)", C(R()));
            br = (Branch)R().Elements[1]; _view.Select(idx, br, null);
            letter = "B";
            m = await RightClick(_view.BranchHandle(idx, br, null));
            await Click(m, BranchEdit.MoveEndPoint); await Task.Delay(500);
            Ok("letter B moves it back (OTE outside again)", C(R()) == "XIC[B3:0/0],BR(XIC[B3:0/1]|),OTE[B3:0/2]", C(R()));
            letter = null;
            br = (Branch)R().Elements[1];

            // leg menu: Extend Branch Leg Up greyed on the top leg; Extend Down adds a parallel leg
            m = await RightClick(_view.BranchHandle(idx, br, 0));
            Ok("top leg: Extend Branch Leg Up greyed (the top leg is the rung)", Item(m, BranchEdit.ExtendUp) is { IsEnabled: false } && Item(m, BranchEdit.ExtendDown) is { IsEnabled: true });
            m?.Close();
            m = await RightClick(_view.BranchHandle(idx, br, 1));
            Ok("lower leg menu: Cut, Copy, Paste, Delete, Append Instruction, Append New Branch, Extend Up, Extend Down",
                new[] { "Cut", "Copy", "Paste", "Delete", BranchEdit.AppendInstruction, BranchEdit.AppendNewBranch, BranchEdit.ExtendUp, BranchEdit.ExtendDown }.All(t => Item(m, t) is not null));
            await Click(m, BranchEdit.ExtendDown);
            Ok("Extend Branch Leg Down: a third leg below", C(R()) == "XIC[B3:0/0],BR(XIC[B3:0/1]||),OTE[B3:0/2]" && _view.SelectedLeg == 2, C(R()));
            _view.Select(idx, R().Elements[1], 2);
            m = await RightClick(_view.BranchHandle(idx, (Branch)R().Elements[1], 2));
            await Click(m, BranchEdit.ExtendUp);
            Ok("Extend Branch Leg Up: a leg above the selected one", ((Branch)R().Elements[1]).Legs.Count == 4 && _view.SelectedLeg == 2, C(R()));
            br = (Branch)R().Elements[1];
            _edit.Change("check legs", (_, r) =>
            {
                var b = (Branch)r.Elements[1];
                b.Legs[1].Add(SlcFormat.ParseRungText("SOR XIC B3:0/3 EOR")[0]);
                b.Legs[2].Add(SlcFormat.ParseRungText("SOR XIC B3:0/4 EOR")[0]);
                b.Legs[3].Add(SlcFormat.ParseRungText("SOR XIC B3:0/5 EOR")[0]);
            });
            RefreshCanvas(true); await Task.Delay(200);
            br = (Branch)R().Elements[1];
            Ok("instructions on legs 1 to 3", C(R()) == "XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/3]|XIC[B3:0/4]|XIC[B3:0/5]),OTE[B3:0/2]", C(R()));

            // Move branch leg: small box (parallel) then big box (series)
            var lt = _view.BranchTargetsForCheck(idx, br, 3);
            var up1 = lt.FirstOrDefault(t => t.Target.ToLeg == 1);
            Ok("leg drag: small boxes on the other legs, big boxes for series", up1.Target is not null && lt.Any(t => t.Target.Big));
            if (shotDir is not null && up1.Target is not null) { _view.SimulateBranchDrag(idx, br, 3, up1.At, finish: false); await Task.Delay(200); await ShotSelf(Path.Combine(shotDir, "pl4-drag-leg.png")); _view.CancelDrag(); }
            _view.Select(idx, br, 3);
            _view.SimulateBranchDrag(idx, br, 3, up1.At); await Task.Delay(150);
            Ok("leg 3 moved up to leg 1 (parallel)", C(R()) == "XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/5]|XIC[B3:0/3]|XIC[B3:0/4]),OTE[B3:0/2]", C(R()));
            br = (Branch)R().Elements[1];
            var ser = _view.BranchTargetsForCheck(idx, br, 3).FirstOrDefault(t => t.Target.Big && ReferenceEquals(t.Target.Owner, R().Elements) && t.Target.Index == 0);
            _view.Select(idx, br, 3);
            Ok("series target before the first XIC", ser.Target is not null);
            if (ser.Target is not null) { _view.SimulateBranchDrag(idx, br, 3, ser.At); await Task.Delay(150); }
            Ok("leg 3 moved into series at the start of the rung", C(R()) == "XIC[B3:0/4],XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/5]|XIC[B3:0/3]),OTE[B3:0/2]", C(R()));
            br = (Branch)R().Elements[2];

            // nested: Append New Branch on a leg, up to four levels
            _view.Select(idx, br, 1);
            m = await RightClick(_view.BranchHandle(idx, br, 1));
            await Click(m, BranchEdit.AppendNewBranch);
            Ok("Append New Branch on a leg: a nested branch inside it", C(R()) == "XIC[B3:0/4],XIC[B3:0/0],BR(XIC[B3:0/1]|BR(|),XIC[B3:0/5]|XIC[B3:0/3]),OTE[B3:0/2]", C(R()));
            int before = seen.Count;
            for (int n = 0; n < 3; n++) { NewBranch(append: true); await Task.Delay(120); }
            Ok("four nested levels allowed, the fifth refused with the help text", BranchEdit.Height(R().Elements[2]) == 4 && seen.Skip(before).Any(s => s.Contains(BranchEdit.NestedLimit)),
                "height " + BranchEdit.Height(R().Elements[2]));
            if (shotDir is not null) { await Task.Delay(200); await ShotSelf(Path.Combine(shotDir, "pl4-nested.png")); }
            // delete the whole nested structure from its right leg
            br = (Branch)R().Elements[2];
            var nested = (Branch)br.Legs[1][0];
            _view.Select(idx, nested, null);
            m = await RightClick(_view.BranchHandle(idx, nested, null));
            await Click(m, "Delete");
            Ok("Delete on the right leg removes the entire nested structure", C(R()) == "XIC[B3:0/4],XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/5]|XIC[B3:0/3]),OTE[B3:0/2]", C(R()));

            // Copy a leg, Paste in front of an instruction; Copy the structure, Paste
            br = (Branch)R().Elements[2];
            _view.Select(idx, br, 1);
            m = await RightClick(_view.BranchHandle(idx, br, 1));
            await Click(m, "Copy");
            a = (Instruction)R().Elements[0];
            _view.Select(idx, a);
            PasteBranch(); await Task.Delay(150);
            Ok("Paste a copied leg in front of an instruction: its instructions in line", C(R()) == "XIC[B3:0/5],XIC[B3:0/4],XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/5]|XIC[B3:0/3]),OTE[B3:0/2]", C(R()));
            _edit.Undo(); RefreshCanvas(true); await Task.Delay(150);
            br = (Branch)R().Elements[2];
            _view.Select(idx, br, null);
            m = await RightClick(_view.BranchHandle(idx, br, null));
            await Click(m, "Copy");
            m = await RightClick(InsAt((Instruction)R().Elements[0]));
            Ok("instruction menu offers Paste once a branch is copied", Item(m, "Paste") is { IsEnabled: true });
            await Click(m, "Paste");
            Ok("Paste a copied structure in front of an instruction", C(R()) == "BR(XIC[B3:0/1]|XIC[B3:0/5]|XIC[B3:0/3]),XIC[B3:0/4],XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/5]|XIC[B3:0/3]),OTE[B3:0/2]", C(R()));
            _edit.Undo(); RefreshCanvas(true); await Task.Delay(150);

            // Delete a leg (Del key path) and the 75-leg limit
            br = (Branch)R().Elements[2];
            _view.Select(idx, br, 2);
            DeleteInstruction(); await Task.Delay(150);
            Ok("Delete on a leg's left corner removes the leg and its instructions", C(R()) == "XIC[B3:0/4],XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/5]),OTE[B3:0/2]", C(R()));
            br = (Branch)R().Elements[2];
            before = seen.Count;
            for (int n = 0; n < 74; n++) { _view.Select(idx, R().Elements[2], 1); ExtendLeg(up: false); }
            await Task.Delay(200);
            Ok("parallel legs stop at 75 with the help text", ((Branch)R().Elements[2]).Legs.Count == 75 && seen.Skip(before).Any(s => s.Contains(BranchEdit.ParallelLimit)), ((Branch)R().Elements[2]).Legs.Count + " legs");
            for (int n = 0; n < 73; n++) _edit.Undo();
            RefreshCanvas(true); await Task.Delay(150);
            Ok("undo back to two legs", C(R()) == "XIC[B3:0/4],XIC[B3:0/0],BR(XIC[B3:0/1]|XIC[B3:0/5]),OTE[B3:0/2]", C(R()));
            if (shotDir is not null) { await ShotSelf(Path.Combine(shotDir, "pl4-final-rung.png")); }

            // Accept, Save As, reopen
            string want = C(R());
            await AcceptEditAsync(); await Task.Delay(300);
            Ok("Accept Rung keeps the branch", _edit is null && C(_doc.Program.FindFile(_file)!.Rungs[idx]) == want, _edit is null ? C(_doc.Program.FindFile(_file)!.Rungs[idx]) : "still in edit");
            if (savePath is not null && _edit is null)
            {
                bool saved = await SaveProjectTo(savePath, "Saved As");
                var back = LogicProject.Open(savePath).Program;
                Ok("Save As and reopen keeps the branch", saved && back.FindFile(_file) is { } bf && idx < bf.Rungs.Count && C(bf.Rungs[idx]) == want);
            }
        }
        catch (Exception ex) { Ok("branch check ran without an exception", false, ex.ToString()); }
        finally { Ui.DialogOpened -= OnDialog; }
        Console.WriteLine(fails.Count == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + fails.Count + ")");
        desktop.Shutdown(fails.Count == 0 ? 0 : 1);
    }
}
