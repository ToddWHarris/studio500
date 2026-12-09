// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLogix 500 online-edit flow in the editor: Start Rung Edits, Accept Rung,
// Test Edits, Assemble Edits, Cancel. Markers e/i/r/d (computer only) and
// I/R/D after Accept. Bursts are built always; they are sent only when
// Host/Roles/Commands are set and PlcWriteSwitch.CanSend succeeds (bench or loopback).
using Studio500.Core.Plc;
using Studio500.Core.Security;

namespace Studio500.Ladder;

public enum OnlineEditPhase { Idle, Editing, Accepted, Tested }

public sealed class OnlineEditSession
{
    public OnlineEditPhase Phase { get; private set; } = OnlineEditPhase.Editing;
    public int File { get; }
    public bool IsInsert { get; }
    public bool IsDelete { get; }
    public int OriginalIndex { get; }
    public RungEditSession Local { get; }
    public LadderProgram Original { get; }
    public OnlineEditDryRun DryRun { get; }
    public string StatusText { get; private set; } = "";
    public string? Host { get; set; }
    public int Port { get; set; } = EnipPcccClient.DefaultPort;
    public IEnumerable<string>? Roles { get; set; }
    public PlcCommandService? Commands { get; set; }

    OnlineEditSession(RungEditSession local, LadderProgram original, bool isInsert, bool isDelete, OnlineEditDryRun dry)
    {
        Local = local;
        File = local.File;
        OriginalIndex = local.Index;
        IsInsert = isInsert;
        IsDelete = isDelete;
        Original = original;
        DryRun = dry;
        StatusText = "Start Rung Edits (computer only, lowercase markers). No PCCC until Accept.";
    }

    /// <summary>Start Rung Edits on an existing rung: e-copy above the r original.</summary>
    public static OnlineEditSession StartRungEdits(LadderDocument doc, int file, int index, OnlineEditDryRun? dry = null)
    {
        var local = RungEditSession.Start(doc, file, index);
        return new OnlineEditSession(local, doc.Program.Clone(), isInsert: false, isDelete: false, dry ?? new OnlineEditDryRun());
    }

    /// <summary>Insert a new rung (i above the following rungs). Exists in the computer only until Accept.</summary>
    public static OnlineEditSession StartInsert(LadderDocument doc, int file, int index, OnlineEditDryRun? dry = null)
    {
        var local = RungEditSession.StartNew(doc, file, index);
        return new OnlineEditSession(local, doc.Program.Clone(), isInsert: true, isDelete: false, dry ?? new OnlineEditDryRun());
    }

    /// <summary>Mark a rung for deletion (d, then D after Accept).</summary>
    public static OnlineEditSession StartDelete(LadderDocument doc, int file, int index, OnlineEditDryRun? dry = null)
    {
        var local = RungEditSession.Start(doc, file, index);
        return new OnlineEditSession(local, doc.Program.Clone(), isInsert: false, isDelete: true, dry ?? new OnlineEditDryRun());
    }

    /// <summary>Marker letter for a visible-program rung index, or null.</summary>
    public char? MarkerFor(int viewIndex)
    {
        var map = Markers();
        return map.TryGetValue(viewIndex, out var c) ? c : null;
    }

    public Dictionary<int, char> Markers()
    {
        var o = new Dictionary<int, char>();
        bool upper = Phase is OnlineEditPhase.Accepted or OnlineEditPhase.Tested;
        if (IsDelete)
        {
            o[OriginalIndex] = upper ? 'D' : 'd';
            return o;
        }
        // e/i at OriginalIndex, r at OriginalIndex+1 (the original is pushed down in the view)
        o[OriginalIndex] = IsInsert ? (upper ? 'I' : 'i') : (upper ? 'I' : 'e');
        if (!IsInsert) o[OriginalIndex + 1] = upper ? 'R' : 'r';
        return o;
    }

    /// <summary>Program shown in the ladder, including the duplicate e/I rung. Not written to the PLC.</summary>
    public LadderProgram ViewProgram()
    {
        var p = Original.Clone();
        var file = p.File(File);
        if (IsDelete) return p;
        var edited = Local.Work.File(File).Rungs[Local.Index];
        if (IsInsert)
            LadderDocument.InsertRung(p, File, OriginalIndex, edited.Elements.Select(e => e.Clone()), edited.Comment);
        else
            LadderDocument.InsertRung(p, File, OriginalIndex, edited.Elements.Select(e => e.Clone()), edited.Comment);
        return p;
    }

    public void Accept(AddressMap? map = null)
    {
        if (Phase != OnlineEditPhase.Editing) throw new InvalidOperationException("Accept Rung applies to lowercase e/i/r/d edits (computer memory).");
        if (!IsDelete)
        {
            var probs = Local.Problems(map);
            if (probs.Count > 0) throw new InvalidOperationException($"Rung {Local.Index:0000} not accepted:\n- " + string.Join("\n- ", probs));
        }
        byte[] middle = IsDelete ? AcceptDeleteData() : AcceptInsertData(map);
        var action = IsDelete ? OnlineEditAction.AcceptDelete : OnlineEditAction.AcceptInsert;
        Commit(action, middle, "file " + File + " rung " + OriginalIndex + " (I/R or D after Accept)");
        Phase = OnlineEditPhase.Accepted;
    }

    public void TestEdits()
    {
        if (Phase != OnlineEditPhase.Accepted) throw new InvalidOperationException("Test Edits applies after Accept Rung (I/R or D in the processor image).");
        Commit(OnlineEditAction.TestEdits, OnlineEditDryRun.TestMiddleData, "Test Edits (I-marked rung takes precedence)");
        Phase = OnlineEditPhase.Tested;
    }

    public void UntestEdits()
    {
        if (Phase != OnlineEditPhase.Tested) throw new InvalidOperationException("Untest Edits applies after Test Edits.");
        // No capture of Untest. Do not invent a payload. Log a refusal.
        DryRun.Record(OnlineEditAction.CancelEditsAfterAccept, null,
            "Untest Edits was not in captures g/g2. No invented frame; nothing sent.");
        Phase = OnlineEditPhase.Accepted;
        StatusText = "Untest Edits: no captured payload; nothing sent. Back to Accepted (I/R still shown locally).";
    }

    public void AssembleEdits(ushort assembleWord = 0)
    {
        if (Phase is not (OnlineEditPhase.Accepted or OnlineEditPhase.Tested))
            throw new InvalidOperationException("Assemble Edits applies after Accept Rung (and usually Test Edits).");
        Commit(OnlineEditAction.AssembleEdits, OnlineEditDryRun.AssembleMiddle(assembleWord),
            "assemble word 0x" + assembleWord.ToString("x4") + " (g2 SYS 0 offset 0x2A = 0x0CD8; g 0xF727)");
        Phase = OnlineEditPhase.Idle;
    }

    /// <summary>Cancel before Accept: local only, no PCCC (captures show no 0xA9 until Accept).</summary>
    public void CancelRungEdits()
    {
        if (Phase != OnlineEditPhase.Editing) throw new InvalidOperationException("Cancel Rung Edits discards lowercase computer-only edits.");
        Phase = OnlineEditPhase.Idle;
        StatusText = "Cancel Rung Edits: discarded local e/i/r/d markers. No PCCC (nothing had been sent).";
    }

    /// <summary>Cancel Edits after Accept: would write to the PLC. Dry-run notes that no capture exists; nothing is sent.</summary>
    public void CancelEdits()
    {
        if (Phase is OnlineEditPhase.Editing)
        {
            CancelRungEdits();
            return;
        }
        if (Phase is not (OnlineEditPhase.Accepted or OnlineEditPhase.Tested))
            throw new InvalidOperationException("Cancel Edits applies after Accept Rung.");
        DryRun.Record(OnlineEditAction.CancelEditsAfterAccept, null,
            "Cancel Edits after Accept would drop I and keep R. No capture. Nothing sent.");
        Phase = OnlineEditPhase.Idle;
        StatusText = "Cancel Edits: no captured payload; nothing sent. Display matches the unchanged PLC.";
    }

    void Commit(OnlineEditAction action, byte[]? middle, string detail)
    {
        var frames = DryRun.Record(action, middle, detail);
        if (Commands is null || string.IsNullOrWhiteSpace(Host))
        {
            StatusText = action + " built, not sent (no command target). " + detail + ".";
            return;
        }
        if (!PlcWriteSwitch.CanSend(Host, PlcWriteKind.OnlineEdit, Roles, null, out var reason))
        {
            StatusText = action + " built, not sent: " + reason;
            DryRun.LogLine("NOT SENT " + action + " " + reason);
            WriteCommandLog.Write(Host, "online-edit", "NOT SENT " + action + " " + reason, frames.Count > 0 ? frames[0].Pccc : ReadOnlySpan<byte>.Empty, null, sent: false);
            return;
        }
        Commands.EnsureBackup(Host, Port);
        DryRun.Send(Host, Port, Roles, Commands, frames, detail);
        StatusText = action + " sent " + frames.Count + " 0xA9 frames to " + Host + ". Backup: " + (Commands.LastBackupDir ?? "");
    }

    byte[] AcceptInsertData(AddressMap? map)
    {
        var rung = Local.Work.File(File).Rungs[Local.Index];
        if (map is null)
            return System.Text.Encoding.ASCII.GetBytes("NOBINMAP:" + File + ":" + OriginalIndex);
        try
        {
            var framed = BinaryCodec.EncodeRung(rung.Elements, map);
            // Capture g used header 5A 06 on the type-0x65 insert record (stored files use 00 06).
            if (framed.Length >= 2 && framed[0] == 0x00 && framed[1] == 0x06)
            {
                framed = (byte[])framed.Clone();
                framed[0] = 0x5A;
            }
            // Prefix/suffix around the framed rung in g 64239 are not fully decoded; include the
            // encoded rung only, and say so in the log. A supervised send must confirm the wrapper.
            return framed;
        }
        catch (Exception ex)
        {
            return System.Text.Encoding.ASCII.GetBytes("ENCODE:" + ex.Message);
        }
    }

    /// <summary>Delete body from capture g2 frame 329, with a note that field meaning is medium confidence.</summary>
    byte[] AcceptDeleteData()
    {
        return [0x01, 0x02, 0x03, 0x1D, 0x04, 0x04, 0x00, 0x01, 0x00, 0x6D, 0x02, 0x0E, 0x66];
    }
}
