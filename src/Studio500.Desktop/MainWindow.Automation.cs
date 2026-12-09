// Copyright (c) Bartlow Enterprises Ltd. All rights reserved.
// (Logic 1.10.0): Logic commands on the local automation port. They drive the same code
// the menus and mouse do (palette insert + the instruction dialog, Verify, Save, Go Online, Download, mode, forces).
// Safety: commands that write to a processor (Download, mode, forces) go only to the loopback emulator, and while Logic
// is online to a real PLC the whole port is read-only (state, windows, dialogs, screenshot). Prompts are never answered
// by the port on its own: a script reads them with "dialogs" and answers with "dialog/press".
using System.Text.Json.Nodes;
using Studio500.Core.Automation;
using Studio500.Core.Plc;
using Studio500.Core.Studio;
using Studio500.Ladder;
using static Studio500.Core.Automation.AutomationServer;

namespace Studio500.Desktop;

public sealed partial class MainWindow
{
    string? TargetHost => _monitor.IsOnline ? _writes.TargetIp(_monitor) : null;
    bool OnlineToLoopback => _monitor.IsOnline && PlcWriteSwitch.IsLoopback(TargetHost);

    string? AutomationReadOnly()
        => _monitor.IsOnline && !OnlineToLoopback ? "Logic is online to a real PLC (" + TargetHost + "); the automation port only reads until you go offline" : null;

    JsonObject? NeedLoopback(string what)
        => !_monitor.IsOnline ? Fail(what + ": go online to the emulator first (online {\"host\":\"127.0.0.1\",\"port\":44818})")
            : !OnlineToLoopback ? Fail(what + " from the automation port goes to the loopback emulator only") : null;

    JsonObject StateJson()
    {
        var o = new JsonObject
        {
            ["app"] = "Studio 500 Logic",
            ["version"] = LogicRevision.Version,
            ["project"] = _doc?.CurrentPath,
            ["unsaved"] = HasUnsaved,
            ["file"] = _doc is null ? null : _file,
            ["selectedRung"] = _view.SelectedRung,
            ["rungEdit"] = _edit is null ? null : _edit.Index,
            ["onlineEdit"] = System.Text.Json.JsonSerializer.SerializeToNode(OeAutomationState()),
            ["online"] = _monitor.IsOnline,
            ["target"] = _monitor.IsOnline ? TargetHost + ":" + _writes.TargetPort(_monitor) : null,
            ["emulator"] = _monitor.IsOnline && ClearProcessorMemory.IsEmu1(_monitor.Identity),
            ["mode"] = _monitor.IsOnline ? _monitor.Live.ModeText : "OFFLINE",
            ["forces"] = _chrome.ForcesReadout,
            ["status"] = _status.Text,
            ["readOnly"] = AutomationReadOnly(),
            ["dialogs"] = AutomationDialogs.DialogsJson(),
        };
        if (_doc is not null)
        {
            var files = new JsonArray();
            foreach (var f in VisibleProgram.Files) files.Add(new JsonObject { ["number"] = f.Number, ["name"] = f.Name, ["rungs"] = f.Rungs.Count });
            o["files"] = files;
        }
        return o;
    }

    bool SelectRung(int file, int rung, out string? why)
    {
        why = null;
        if (_doc is null) { why = "no project open"; return false; }
        var f = VisibleProgram.FindFile(file);
        if (f is null) { why = "no program file " + file; return false; }
        if (rung < 0 || rung >= f.Rungs.Count) { why = "file " + file + " has rungs 0 to " + (f.Rungs.Count - 1); return false; }
        if (_file != file) { _file = file; BuildTree(); RefreshCanvas(false); }
        _view.Select(rung, null);
        ScrollToRung(rung);
        return true;
    }

    static async Task<T?> WaitFor<T>(Func<T?> probe, int ms = 3000) where T : class
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { if (probe() is { } v) return v; await Task.Delay(40); }
        return probe();
    }

    internal void RegisterAutomation(AutomationServer s)
    {
        AutomationUi.ReadOnlyReason = AutomationReadOnly;
        s.Add("state", "Logic state: project, file, rungs, selection, online target, mode, forces, status line, open message boxes.", _ => Task.FromResult(Ok(StateJson())));
        s.Add("open", "Open a project (.s5l) or import an .SLC. {\"path\":\"...\", \"discard\":false}", a =>
        {
            if (AutomationUi.Refused() is { } no) return Task.FromResult(no);
            var p = Str(a, "path");
            if (string.IsNullOrWhiteSpace(p) || !(File.Exists(p) || Directory.Exists(p))) return Task.FromResult(Fail("no such file: " + p));
            if (HasUnsaved && !Bool(a, "discard", false)) return Task.FromResult(Fail("the open project has unsaved changes: save first, or pass \"discard\":true"));
            OpenPath(p);
            return Task.FromResult(_doc is null ? Fail(_status.Text ?? "not opened") : Ok(StateJson()));
        });
        s.Add("select", "Select a rung. {\"file\":2, \"rung\":0}", a =>
        {
            if (!SelectRung(Int(a, "file") ?? _file, Int(a, "rung") ?? 0, out var why)) return Task.FromResult(Fail(why!));
            return Task.FromResult(Ok(new JsonObject { ["file"] = _file, ["rung"] = _view.SelectedRung }));
        });
        s.Add("rung/insert", "Insert an empty rung below (or above) a rung, like Edit > Insert. {\"file\":2, \"rung\":0, \"above\":false}", async a =>
        {
            if (AutomationUi.Refused() is { } no) return no;
            if (!SelectRung(Int(a, "file") ?? _file, Int(a, "rung") ?? Math.Max(0, _view.SelectedRung), out var why)) return Fail(why!);
            int before = VisibleProgram.FindFile(_file)!.Rungs.Count;
            if (await RunUntilDialog(() => InsertEmptyRung(!Bool(a, "above", false))) is { } stuck) return stuck;
            int after = VisibleProgram.FindFile(_file)!.Rungs.Count;
            return after > before ? Ok(new JsonObject { ["file"] = _file, ["rung"] = _view.SelectedRung, ["rungs"] = after }) : Fail(LastDialogText() ?? "no rung added");
        });
        s.Add("place", "Place an instruction through the palette and its dialog, then Accept Rung. {\"file\":2, \"rung\":0, \"mnemonic\":\"XIC\", \"addresses\":[\"B3:0/1\"], \"accept\":true}", async a =>
        {
            if (AutomationUi.Refused() is { } no) return no;
            if (_monitor.IsOnline && !EmulatorEdits) return Fail("place online works on the Studio 500 Emulator only (online edits to the bench PLC are not driven by the automation port)");
            var mn = (Str(a, "mnemonic") ?? "").Trim().ToUpperInvariant();
            if (!InstructionTable.All.ContainsKey(mn)) return Fail("unknown instruction '" + mn + "'");
            if (!SelectRung(Int(a, "file") ?? _file, Int(a, "rung") ?? Math.Max(0, _view.SelectedRung), out var why)) return Fail(why!);
            var addrs = a["addresses"] is JsonArray arr ? arr.Select(x => x?.ToString() ?? "").ToList() : (Str(a, "address") is string one ? new List<string> { one } : new List<string>());
            int dialogsBefore = Ui.OpenDialogs.Count;
            InsertFromPalette(mn);
            var dlg = await WaitFor(() => OwnedWindows.OfType<InstructionEditWindow>().FirstOrDefault(w => w.IsVisible));
            if (dlg is null) return Fail(LastDialogText() ?? "the instruction dialog did not open");
            var boxes = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dlg).OfType<Avalonia.Controls.TextBox>().ToList();
            for (int i = 0; i < addrs.Count && i < boxes.Count; i++) boxes[i].Text = addrs[i];
            var ok = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dlg).OfType<Avalonia.Controls.Button>().First(b => b.Content as string == "OK");
            ok.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await Task.Delay(150);
            if (dlg.IsVisible)
            {
                var errs = string.Join("; ", Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(dlg).OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t) && (t!.Contains("not", StringComparison.OrdinalIgnoreCase) || t.Contains("invalid", StringComparison.OrdinalIgnoreCase))));
                dlg.Close(false);
                return Fail("the instruction dialog refused the entry" + (errs.Length > 0 ? ": " + errs : ""));
            }
            await Task.Delay(100);
            if (Ui.OpenDialogs.Count > dialogsBefore) return Fail(LastDialogText() ?? "a message box opened");
            // Online Accept Rung asks Send / Cancel: default accept=false; use online-edit/accept and dialog/press.
            if (Bool(a, "accept", !_monitor.IsOnline) && _edit is not null)
            {
                if (await RunUntilDialog(AcceptEditAsync) is { } stuck) return stuck;
                if (_edit is not null) return Fail(LastDialogText() ?? "Accept Rung refused");
            }
            var r = VisibleProgram.FindFile(_file)!.Rungs[_view.SelectedRung];
            return Ok(new JsonObject { ["file"] = _file, ["rung"] = _view.SelectedRung, ["text"] = string.Join(" ", Canon.Tokens(r.Elements, VisibleProgram)) });
        });
        s.Add("rung/accept", "Accept the open rung edit (Edit > Accept Rung).", async _ =>
        {
            if (AutomationUi.Refused() is { } no) return no;
            if (_edit is null) return Fail("no rung edit open");
            if (await RunUntilDialog(AcceptEditAsync) is { } stuck) return stuck;
            return _edit is null ? Ok() : Fail(LastDialogText() ?? "Accept Rung refused");
        });
        // online edits on the emulator. Commands that send ask Send / Cancel: answer with dialog/press, then read online-edit/state.
        s.Add("online-edit/state", "Online edit state: zones, markers, Edits Present / No Edits, the rung under edit.", _ =>
            Task.FromResult(Ok(new JsonObject { ["onlineEdit"] = System.Text.Json.JsonSerializer.SerializeToNode(OeAutomationState()), ["status"] = _status.Text, ["editStatus"] = _editStatus.Text })));
        s.Add("online-edit/start", "Edit > Start Rung Edits on a rung while online. {\"file\":2, \"rung\":0}", a =>
        {
            if (AutomationUi.Refused() is { } no) return Task.FromResult(no);
            if (!SelectRung(Int(a, "file") ?? _file, Int(a, "rung") ?? Math.Max(0, _view.SelectedRung), out var why)) return Task.FromResult(Fail(why!));
            int before = Ui.OpenDialogs.Count;
            StartRungEdit();
            if (Ui.OpenDialogs.Count > before) return Task.FromResult(Fail(LastDialogText() ?? "refused"));
            return Task.FromResult(_edit is null ? Fail("no rung edit opened") : Ok(new JsonObject { ["rung"] = _edit.Index, ["onlineEdit"] = System.Text.Json.JsonSerializer.SerializeToNode(OeAutomationState()) }));
        });
        s.Add("online-edit/delete", "Delete rung while online (d until Accept Rung). {\"file\":2, \"rung\":0}", async a =>
        {
            if (AutomationUi.Refused() is { } no) return no;
            if (!SelectRung(Int(a, "file") ?? _file, Int(a, "rung") ?? Math.Max(0, _view.SelectedRung), out var why)) return Fail(why!);
            if (await RunUntilDialog(DeleteRung) is { } stuck) return stuck;
            return Ok(new JsonObject { ["onlineEdit"] = System.Text.Json.JsonSerializer.SerializeToNode(OeAutomationState()) });
        });
        s.Add("online-edit/accept", "Edit > Accept Rung (asks Send / Cancel).", async _ =>
        {
            if (AutomationUi.Refused() is { } no) return no;
            if (await RunUntilDialog(AcceptEditAsync) is { } stuck) return stuck;
            return Ok(new JsonObject { ["onlineEdit"] = System.Text.Json.JsonSerializer.SerializeToNode(OeAutomationState()) });
        });
        foreach (var (route, title) in new[] { ("test", "Test Edits"), ("untest", "Untest Edits"), ("assemble", "Assemble Edits"), ("cancel", "Cancel Edits") })
            s.Add("online-edit/" + route, "Edit > " + title + " (asks Send / Cancel).", async _ =>
            {
                if (AutomationUi.Refused() is { } no) return no;
                Func<Task> act = route switch { "test" => TestEditsAsync, "untest" => UntestEditsAsync, "assemble" => AssembleEditsAsync, _ => CancelEditsAsync };
                if (await RunUntilDialog(act) is { } stuck) return stuck;
                return Ok(new JsonObject { ["onlineEdit"] = System.Text.Json.JsonSerializer.SerializeToNode(OeAutomationState()) });
            });
        s.Add("online-edit/cancel-rung", "Cancel Rung Edits (computer memory only, nothing is sent).", _ => { CancelEdit(); RefreshCanvas(true); return Task.FromResult(Ok(new JsonObject { ["onlineEdit"] = System.Text.Json.JsonSerializer.SerializeToNode(OeAutomationState()) })); });
        s.Add("rung/cancel", "Cancel the open rung edit.", _ => { CancelEdit(); RefreshCanvas(true); return Task.FromResult(Ok()); });
        s.Add("verify", "Run Verify (as the Verify button) and return the results list.", _ =>
        {
            if (_doc is null) return Task.FromResult(Fail("no project open"));
            FillIssues(true);
            var list = new JsonArray();
            foreach (var i in ProgramVerifier.Verify(VisibleProgram, _doc.BinaryMap))
                list.Add(new JsonObject { ["severity"] = i.Severity.ToString(), ["file"] = i.File, ["rung"] = i.Rung, ["message"] = i.Message });
            return Task.FromResult(Ok(new JsonObject { ["errors"] = list.Count(x => x!["severity"]!.ToString() == "Error"), ["status"] = _status.Text, ["issues"] = list }));
        });
        s.Add("save", "File > Save, or Save As to a new path. {\"path\":\"/.../name.s5l\"} (optional)", async a =>
        {
            if (AutomationUi.Refused() is { } no) return no;
            if (_doc is null) return Fail("no project open");
            if (_edit is not null) return Fail("accept or cancel the rung edit first");
            bool ok = false;
            JsonObject? stuck;
            if (Str(a, "path") is string p && p.Length > 0)
            {
                if (!LogicProjectArchive.IsProjectPath(p)) p += LogicProjectArchive.Extension;
                stuck = await RunUntilDialog(async () => ok = await SaveProjectTo(p, "Saved As"));
            }
            else if (string.IsNullOrEmpty(_doc.CurrentPath) || !_doc.IsProjectFile) return Fail("not saved yet: give \"path\" for Save As");
            else stuck = await RunUntilDialog(async () => ok = await SaveNow());
            if (stuck is not null) return stuck;
            return ok ? Ok(new JsonObject { ["path"] = _doc.CurrentPath, ["status"] = _status.Text }) : Fail(LastDialogText() ?? "save failed");
        });
        s.Add("online", "Go online (no form). {\"host\":\"127.0.0.1\", \"port\":44818}", async a =>
        {
            if (_doc is null) return Fail("no project open");
            if (_monitor.IsOnline) return Ok(StateJson());
            var host = Str(a, "host") ?? "127.0.0.1"; int port = Int(a, "port") ?? OnlineMonitor.DefaultPort;
            await GoOnlineQuiet(host, port);
            return _monitor.IsOnline ? Ok(StateJson()) : Fail(_status.Text ?? "not online");
        });
        s.Add("offline", "Go offline.", _ => { GoOffline(); return Task.FromResult(Ok(StateJson())); });
        s.Add("download", "Comms > Download to the loopback emulator (RSLogix downloads from offline, so Logic goes offline first). {\"host\":\"127.0.0.1\", \"port\":44818} Starts it and returns; answer its prompts with dialogs / dialog/press.", async a =>
        {
            if (AutomationUi.Refused() is { } no) return no;
            if (_doc is null) return Fail("no project open");
            if (HasUnsaved) return Fail("save the project first (save {\"path\":...}); Download would open a file picker");
            var host = Str(a, "host") ?? (string.IsNullOrWhiteSpace(_monitor.Live.PlcIp) ? "127.0.0.1" : _monitor.Live.PlcIp);
            int port = Int(a, "port") ?? (_monitor.Live.Port != 0 ? _monitor.Live.Port : OnlineMonitor.DefaultPort);
            if (!PlcWriteSwitch.IsLoopback(host)) return Fail("download from the automation port goes to the loopback emulator only");
            if (_monitor.IsOnline) GoOffline();
            if (_monitor.Live.PlcIp != host || _monitor.Live.Port != port)
            {
                await GoOnlineQuiet(host, port);   // sets the target the Download prompts use, then back offline as RSLogix requires
                if (!_monitor.IsOnline) return Fail(_status.Text ?? "emulator not reachable");
                GoOffline();
            }
            FillIssues(true);
            OeBeforeDownload(); _ = _writes.DownloadNotAuto(this, _monitor, _doc);
            await Task.Delay(500);
            return Ok(new JsonObject { ["started"] = true, ["target"] = host + ":" + port, ["dialogs"] = AutomationDialogs.DialogsJson() });
        });
        s.Add("mode", "Change processor mode on the loopback emulator. {\"mode\":\"run\" | \"program\"}", async a =>
        {
            var m = (Str(a, "mode") ?? "").Trim().ToLowerInvariant();
            if (NeedLoopback("mode") is { } no) return no;
            Task t = m switch
            {
                "run" => OnlineToEmulator ? SetEmulatorTestMode(EmulatorTestModeKind.Run, "Run") : _writes.ChangeMode(this, _monitor, PcccCommands.OperandRun),
                "program" or "prog" => OnlineToEmulator ? SetEmulatorTestMode(EmulatorTestModeKind.Program, "Program") : _writes.ChangeMode(this, _monitor, PcccCommands.OperandProgram),
                _ => Task.FromException(new ArgumentException("mode must be run or program")),
            };
            if (await Task.WhenAny(t, Task.Delay(5000)) == t) await t;
            await Task.Delay(600);
            ApplyLive(); UpdateChrome();
            return Ok(new JsonObject { ["mode"] = _monitor.Live.ModeText, ["status"] = _status.Text, ["dialogs"] = AutomationDialogs.DialogsJson() });
        });
        s.Add("force", "Force an I/O bit on the loopback emulator (or offline in the project). {\"address\":\"O:0/0\", \"value\":\"1\" | \"0\" | \".\"} Starts it; online, answer the caution with dialog/press OK.", async a =>
        {
            if (AutomationUi.Refused() is { } no) return no;
            if (_monitor.IsOnline && NeedLoopback("force") is { } nl) return nl;
            var addr = Str(a, "address"); var v = Str(a, "value") ?? "1";
            if (addr is null || v.Length != 1 || v[0] is not ('1' or '0' or '.')) return Fail("give \"address\" and \"value\" 1, 0 or .");
            _ = ForceFromLadder(addr, v[0]);
            await Task.Delay(300);
            return Ok(new JsonObject { ["started"] = true, ["dialogs"] = AutomationDialogs.DialogsJson() });
        });
        s.Add("read", "Read an address: live value online, project value offline. {\"address\":\"N7:0\"}", a =>
        {
            if (_doc is null) return Task.FromResult(Fail("no project open"));
            Operand op;
            try { op = SlcFormat.ParseOperand(Str(a, "address") ?? ""); } catch (FormatException ex) { return Task.FromResult(Fail(ex.Message)); }
            var o = new JsonObject { ["address"] = op.Text(), ["online"] = _monitor.IsOnline };
            if (_monitor.IsOnline && _monitor.Live.Online)
            {
                o["value"] = op.IsBit ? (_monitor.Live.Bit(op) is bool b ? (b ? 1 : 0) : null) : _monitor.Live.Signed(op);
                if (ForceTable.IoBit(op) is { } io && PlcForceTable is { } t) o["force"] = t.Cell(io.Io, io.Word, io.Bit).ToString();
            }
            else if (VisibleProgram.Data.TryGetValue(op.DataKey, out var df) && op.IsAddress && !op.IsIndirect)
            {
                int idx = op.Element * FileTypes.WordsPerElement[op.FileType] + op.Word;
                int? w = idx >= 0 && idx < df.Words.Count ? df.Words[idx] : null;
                o["value"] = w is int x ? (op.IsBit ? (x >> op.Bit!.Value) & 1 : FileTypes.S16(x)) : null;
            }
            return Task.FromResult(Ok(o));
        });
    }

    /// <summary>Run a UI action that may stop on a message box. Returns null when it finished, else a failure naming the
    /// open message box (left open for the script to read and answer with dialog/press).</summary>
    static async Task<JsonObject?> RunUntilDialog(Func<Task> act, int ms = 4000)
    {
        int before = Ui.OpenDialogs.Count;
        var t = act();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!t.IsCompleted && sw.ElapsedMilliseconds < ms)
        {
            if (Ui.OpenDialogs.Count > before) { await Task.Delay(100); if (!t.IsCompleted) return Fail("waiting on a message box: " + LastDialogText() + " (answer with dialog/press)"); }
            await Task.Delay(40);
        }
        if (!t.IsCompleted) return Fail("still running after " + ms + " ms");
        await t;
        return null;
    }

    static string? LastDialogText() => Ui.OpenDialogs.LastOrDefault() is { } d ? d.Title + ": " + d.Text : null;
}
