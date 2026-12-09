// Copyright (c) Bartlow Enterprises. All rights reserved.
// (Logic 1.12.0): Logic's side of online editing against a processor that keeps edit zones (the Studio 500
// Emulator, both the 1763 and the 1766 model). Logic keeps a mirror of the processor program (OnlineEditZones), shows
// lowercase e/i/r/d markers for the rung under edit (computer memory only, help 199378) and upper-case I/R/D for the
// processor's zones. Accept Rung, Test / Untest / Assemble / Cancel Edits go to the processor first; Logic changes its
// mirror only after the processor said yes, then compares zone letters and re-reads the processor if they differ.
//
// Root cause this replaces: online edits in Logic were a single-rung dry-run session that sent PCCC 0xA9 bursts
// whose body needs a compiled binary address map, which only a binary upload has. A program downloaded to the emulator
// (admin load of the .SLC) has none, so Accept sent a "NOBINMAP" placeholder and the emulator refused it (STS 0x10); the
// 1400 identity was refused before that (ProofLabels.Unverified1400Emulator); and Assemble never changed the project.
using System.Text.Json;
using Studio500.Core.Plc;

namespace Studio500.Ladder;

public sealed record OnlineTargetReply(bool Ok, string? Message, string? Error, bool EditsPresent, bool Testing, string Editing,
    IReadOnlyDictionary<int, string> Zones, string? NotAvailable, int Revision, string? Owner)
{
    public static OnlineTargetReply Parse(string json)
    {
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        string? S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        var z = new Dictionary<int, string>();
        if (r.TryGetProperty("zones", out var zs) && zs.ValueKind == JsonValueKind.Object)
            foreach (var p in zs.EnumerateObject()) z[int.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture)] = p.Value.GetString() ?? "";
        int rev = r.TryGetProperty("revision", out var rv) && rv.ValueKind == JsonValueKind.Number ? rv.GetInt32() : -1;
        return new OnlineTargetReply(B("ok"), S("message"), S("error"), B("editsPresent"), B("testing"), S("editing") ?? "none", z, S("notAvailable"), rev, S("owner"));
    }
}

/// <summary>A processor that takes online edits.</summary>
public interface IOnlineEditTarget
{
    string Name { get; }
    OnlineTargetReply State();
    OnlineTargetReply Accept(OnlineAcceptKind kind, int file, int rung, string? text, string? comment, string client);
    OnlineTargetReply Command(string action, string client);
    /// <summary>Upload: the processor program (all rungs, I and R included) with zone letters per file.</summary>
    (LadderProgram Program, Dictionary<int, string> Zones, bool Testing) Upload();
}

/// <summary>The loopback Studio 500 Emulator's admin API (EmulatorHost.OnlineEdits.cs). Never a real PLC.</summary>
public sealed class EmulatorOnlineEditTarget : IOnlineEditTarget
{
    readonly string _host; readonly int _port;
    public EmulatorOnlineEditTarget(string host, int enipPort)
    {
        if (!EmulatorProgramLoad.IsLoopbackHost(host)) throw new InvalidOperationException("online edits through the emulator admin API are loopback only; " + host + " was not contacted");
        _host = host; _port = enipPort;
    }
    public string Name => "emulator " + _host + ":" + _port;
    public OnlineTargetReply State() => OnlineTargetReply.Parse(EmulatorProgramLoad.AdminGet(_host, _port, "/online-edit"));
    public OnlineTargetReply Accept(OnlineAcceptKind kind, int file, int rung, string? text, string? comment, string client)
        => OnlineTargetReply.Parse(EmulatorProgramLoad.AdminPost(_host, _port, "/online-edit/accept", JsonSerializer.Serialize(new
        {
            client, kind = kind switch { OnlineAcceptKind.Modify => "modify", OnlineAcceptKind.Insert => "insert", _ => "delete" },
            file, rung, text, comment,
        })));
    public OnlineTargetReply Command(string action, string client)
        => OnlineTargetReply.Parse(EmulatorProgramLoad.AdminPost(_host, _port, "/online-edit/" + action, JsonSerializer.Serialize(new { client })));
    public (LadderProgram Program, Dictionary<int, string> Zones, bool Testing) Upload()
    {
        var json = EmulatorProgramLoad.AdminGet(_host, _port, "/program/slc", TimeSpan.FromSeconds(20));
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        if (!(r.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True))
            throw new InvalidOperationException("upload from the emulator failed: " + (r.TryGetProperty("error", out var e) ? e.GetString() : json));
        var program = SlcFormat.Parse(r.GetProperty("text").GetString()!, "emulator upload");
        var z = new Dictionary<int, string>();
        foreach (var p in r.GetProperty("zones").EnumerateObject()) z[int.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture)] = p.Value.GetString() ?? "";
        bool testing = r.TryGetProperty("testing", out var t) && t.ValueKind == JsonValueKind.True;
        return (program, z, testing);
    }

    /// <summary>True when the loopback emulator answers the online edit route (Emulator 1.3.0 or later).</summary>
    public static bool Answers(string host, int enipPort)
    {
        try { return EmulatorProgramLoad.IsLoopbackHost(host) && OnlineTargetReply.Parse(EmulatorProgramLoad.AdminGet(host, enipPort, "/online-edit", TimeSpan.FromSeconds(3))).Zones.Count > 0; }
        catch { return false; }
    }
}

public sealed class OnlineEditor
{
    public IOnlineEditTarget Target { get; }
    public string Client { get; }
    public OnlineEditZones Proc { get; private set; }
    public bool Ml1400 { get; }
    public int Revision { get; private set; }
    public string Status { get; private set; } = "";
    public string Editing { get; private set; } = "none";
    /// <summary>The processor's reason online editing is not available now (mode or fault), or null.</summary>
    public string? NotAvailable { get; private set; }
    public OnlineEditLog Log { get; set; } = OnlineEditLog.Shared;
    /// <summary>Result of the last upload compare after Assemble or Cancel: null = matched, else the difference.</summary>
    public string? LastUploadCompare { get; private set; }
    public int UploadCompares { get; private set; }

    // The rung under edit (computer memory only until Accept Rung).
    public OnlineAcceptKind? LocalKind { get; private set; }
    public int LocalFile { get; private set; }
    public int LocalIndex { get; private set; }
    public RungEditSession? Local { get; private set; }
    readonly List<SlcFormat.InlineParams> _acceptedParams = new();

    OnlineEditor(IOnlineEditTarget target, string client, OnlineEditZones proc, bool ml1400, int revision)
    { Target = target; Client = client; Proc = proc; Ml1400 = ml1400; Revision = revision; }

    /// <summary>Upload the processor program and its zones. mismatch: why the open project does not match the processor
    /// (online editing needs them to match: 1766-UM001P p.124 "At least one download is required before you can start online editing").</summary>
    public static OnlineEditor Connect(IOnlineEditTarget target, LadderProgram project, string client, out string? mismatch, OnlineEditLog? log = null)
    {
        var st = target.State();
        var (prog, zones, testing) = target.Upload();
        var proc = OnlineEditZones.FromProcessor(prog, zones, testing);
        bool ml1400 = ControllerIdentityCheck.ProjectBulletin(prog) == "1766";
        var ed = new OnlineEditor(target, client, proc, ml1400, st.Revision) { Editing = st.Editing, NotAvailable = st.NotAvailable };
        if (log is not null) ed.Log = log;
        mismatch = ed.Mismatch(project);
        ed.Status = proc.HasEdits ? "Edits Present (read from the processor)" : "No Edits";
        ed.Log.Write(target.Name, "connect", "revision " + st.Revision + ", editing " + st.Editing + (st.NotAvailable is null ? "" : ", not available: " + st.NotAvailable)
            + ", " + ed.EditsText + (mismatch is null ? ", project matches the processor" : ", MISMATCH (online editing blocked): " + mismatch));
        return ed;
    }

    /// <summary>Null when the project's ladder equals the processor's (pending edits cancelled out), else the first difference.</summary>
    public string? Mismatch(LadderProgram project)
    {
        var baseLine = OnlineEditZones.FromProcessor(Proc.Program, Proc.ZoneLetters(), Proc.Testing);
        if (baseLine.HasEdits) baseLine.Cancel();
        return Difference(project, baseLine.Program);
    }

    public static string? Difference(LadderProgram a, LadderProgram b)
    {
        var fa = a.Files.Select(f => f.Number).OrderBy(x => x).ToList();
        var fb = b.Files.Select(f => f.Number).OrderBy(x => x).ToList();
        if (!fa.SequenceEqual(fb)) return "program files differ (project LAD " + string.Join(", ", fa) + "; processor LAD " + string.Join(", ", fb) + ")";
        foreach (var n in fa)
        {
            var ra = a.File(n).Rungs; var rb = b.File(n).Rungs;
            for (int i = 0; i < Math.Min(ra.Count, rb.Count); i++)
                if (OnlineEditZones.Signature(ra[i]) != OnlineEditZones.Signature(rb[i])) return $"LAD {n} rung {i:0000} differs";
            if (ra.Count != rb.Count) return $"LAD {n} has {ra.Count} rungs in the project and {rb.Count} in the processor";
        }
        return null;
    }

    public bool HasLocalEdit => LocalKind is not null;

    void NeedNoLocal() { if (HasLocalEdit) throw Refuse("start", "Accept or Cancel the current rung edit first."); }

    /// <summary>Log and return a refusal.</summary>
    OnlineEditRefused Refuse(string op, string why)
    {
        Log.Write(Target.Name, op + " REFUSED", why);
        return new OnlineEditRefused(why);
    }

    /// <summary>Mode and fault rules (1766-UM001P ch. 7 p.125 table, RSLogix help 199372), read from the processor now:
    /// REM Run / REM Test = runtime online editing, PROG / REM Program = program online editing, RUN (LCD mode switch) and
    /// a major fault = not available. The processor applies the same table again on Accept.</summary>
    void NeedEditableMode(string op)
    {
        NeedSameRevision();
        var st = Target.State();
        Editing = st.Editing; NotAvailable = st.NotAvailable;
        if (st.NotAvailable is { } why || st.Editing == "none")
            throw Refuse(op, (NotAvailable ?? "Online editing is not available in the current processor mode.") + " Nothing was sent.");
    }

    void CheckZoneEditable(int file, int idx)
    {
        var z = Proc.ZoneAt(file, idx);
        if (z is EditZone.Replace or EditZone.Delete)
            throw new OnlineEditRefused($"Rung {idx:0000} is marked {OnlineEditZones.Letter(z)} in the processor. Test, Assemble or Cancel Edits first.");
    }

    /// <summary>Start Rung Edits (help 199379): an e copy above the r original, in computer memory only.</summary>
    public RungEditSession StartModify(int file, int idx)
    {
        NeedNoLocal();
        NeedEditableMode("Start Rung Edits");
        var f = Proc.Program.FindFile(file) ?? throw new OnlineEditRefused("no program file " + file);
        if (idx < 0 || idx >= f.Rungs.Count) throw new OnlineEditRefused("Select a rung first (the END rung cannot be edited).");
        CheckZoneEditable(file, idx);
        Local = RungEditSession.Start(new LadderDocument(Proc.Program.Clone()), file, idx);
        LocalKind = OnlineAcceptKind.Modify; LocalFile = file; LocalIndex = idx;
        Status = $"Start Rung Edits: rung {idx:0000} (e, r) in computer memory. Accept Rung sends it.";
        Log.Write(Target.Name, "Start Rung Edits", $"LAD {file} rung {idx:0000} (e/r, computer memory only, nothing sent)");
        return Local;
    }

    /// <summary>Insert a rung online: an i rung, computer memory only until Accept Rung.</summary>
    public RungEditSession StartInsert(int file, int idx)
    {
        NeedNoLocal();
        NeedEditableMode("Insert Rung");
        var f = Proc.Program.FindFile(file) ?? throw new OnlineEditRefused("no program file " + file);
        idx = Math.Clamp(idx, 0, f.Rungs.Count);
        Local = RungEditSession.StartNew(new LadderDocument(Proc.Program.Clone()), file, idx);
        LocalKind = OnlineAcceptKind.Insert; LocalFile = file; LocalIndex = idx;
        Status = $"New rung {idx:0000} (i) in computer memory. Place instructions, then Accept Rung.";
        Log.Write(Target.Name, "Insert Rung", $"LAD {file} rung {idx:0000} (i, computer memory only, nothing sent)");
        return Local;
    }

    /// <summary>Delete a rung online: d marker, computer memory only until Accept Rung.</summary>
    public void StartDelete(int file, int idx)
    {
        NeedNoLocal();
        NeedEditableMode("Delete Rung");
        var f = Proc.Program.FindFile(file) ?? throw new OnlineEditRefused("no program file " + file);
        if (idx < 0 || idx >= f.Rungs.Count) throw new OnlineEditRefused("Select a rung first (the END rung cannot be deleted).");
        CheckZoneEditable(file, idx);
        if (Proc.ZoneAt(file, idx) == EditZone.Insert) throw new OnlineEditRefused($"Rung {idx:0000} is an I rung that is not assembled. Use Cancel Edits to remove it.");
        Local = null; LocalKind = OnlineAcceptKind.Delete; LocalFile = file; LocalIndex = idx;
        Status = $"Rung {idx:0000} marked d in computer memory. Accept Rung sends the delete.";
        Log.Write(Target.Name, "Delete Rung", $"LAD {file} rung {idx:0000} (d, computer memory only, nothing sent)");
    }

    /// <summary>Program shown in the ladder: the processor program plus the rung under edit.</summary>
    public LadderProgram ViewProgram()
    {
        if (LocalKind == OnlineAcceptKind.Insert) return Local!.Work;
        var p = Proc.Program.Clone();
        if (LocalKind == OnlineAcceptKind.Modify)
        {
            var ed = Local!.Work.File(LocalFile).Rungs[Local.Index];
            LadderDocument.InsertRung(p, LocalFile, LocalIndex, ed.Elements.Select(e => e.Clone()), ed.Comment);
        }
        return p;
    }

    /// <summary>Index in the view of a processor rung (the e or i copy pushes later rungs down by one).</summary>
    public int ViewIndex(int file, int procIndex) =>
        file == LocalFile && LocalKind is OnlineAcceptKind.Modify or OnlineAcceptKind.Insert && procIndex >= LocalIndex ? procIndex + 1 : procIndex;

    /// <summary>Processor rung index for a view index, or -1 for the e / i copy.</summary>
    public int ProcIndex(int file, int viewIndex)
    {
        if (file != LocalFile || LocalKind is not (OnlineAcceptKind.Modify or OnlineAcceptKind.Insert)) return viewIndex;
        if (viewIndex == LocalIndex) return -1;
        return viewIndex > LocalIndex ? viewIndex - 1 : viewIndex;
    }

    /// <summary>Edit zone letters for the ladder margin: lowercase for the rung under edit, upper case from the processor.</summary>
    public Dictionary<int, char> Markers(int file)
    {
        var o = new Dictionary<int, char>();
        foreach (var (i, c) in Proc.Markers(file)) o[ViewIndex(file, i)] = c;
        if (file != LocalFile || LocalKind is null) return o;
        switch (LocalKind)
        {
            case OnlineAcceptKind.Modify:
                o[LocalIndex] = 'e';
                if (Proc.ZoneAt(file, LocalIndex) == EditZone.None) o[LocalIndex + 1] = 'r';
                break;
            case OnlineAcceptKind.Insert: o[LocalIndex] = 'i'; break;
            case OnlineAcceptKind.Delete: o[LocalIndex] = 'd'; break;
        }
        return o;
    }

    /// <summary>"Edits Present" / "No Edits" (help 199372: the online toolbar list box).</summary>
    public string EditsText => Proc.HasEdits ? (Proc.Testing ? "Edits Present (testing)" : "Edits Present") : "No Edits";

    OnlineTargetReply Check(OnlineTargetReply rep)
    {
        if (!rep.Ok) throw new OnlineEditRefused(rep.Error ?? rep.NotAvailable ?? "refused by the processor");
        Revision = rep.Revision; Editing = rep.Editing;
        return rep;
    }

    /// <summary>Refuse when the processor program changed under Logic (another download or programming device).</summary>
    void NeedSameRevision()
    {
        var st = Target.State();
        if (st.Revision != Revision)
        {
            Resync();
            throw Refuse("revision check", "The processor program changed since Logic read it (download or another programming device). Logic read it again; check the ladder and try again.");
        }
    }

    /// <summary>Re-read the processor (upload) and drop the rung under edit.</summary>
    public void Resync()
    {
        var (prog, zones, testing) = Target.Upload();
        Proc = OnlineEditZones.FromProcessor(prog, zones, testing);
        var st = Target.State(); Revision = st.Revision; Editing = st.Editing;
        LocalKind = null; Local = null;
    }

    void AfterCommand(OnlineTargetReply rep)
    {
        var mine = Proc.ZoneLetters();
        bool same = mine.Count == rep.Zones.Count && mine.All(kv => rep.Zones.TryGetValue(kv.Key, out var v) && v == kv.Value) && Proc.Testing == rep.Testing;
        if (!same) { Resync(); Status += " (Logic re-read the processor: its zones differed from Logic's copy)"; }
    }

    /// <summary>Accept Rung (help 199375): the processor first, then Logic's copy. Returns the status line.</summary>
    public string AcceptRung()
    {
        if (LocalKind is not { } kind) throw Refuse("Accept Rung", "No rung edit to accept.");
        NeedSameRevision();
        string? text = null, comment = null;
        List<LadderElement>? els = null;
        if (kind != OnlineAcceptKind.Delete)
        {
            var probs = Local!.Problems();
            // Verify must pass (RSLogix 500 verifies the rung on Accept): no new Verify error anywhere in the program either.
            probs.AddRange(NewVerifyErrors(Local.Work).Where(m => !probs.Contains(m)));
            if (probs.Count > 0) throw Refuse("Accept Rung", $"Rung {LocalIndex:0000} not accepted (Verify):\n- " + string.Join("\n- ", probs));
            var r = Local.Rung;
            els = r.Elements.Select(e => e.Clone()).ToList();
            text = "SOR " + string.Join(" ", Canon.Tokens(r.Elements, Local.Work)) + " EOR";
            comment = r.Comment;
        }
        OnlineTargetReply rep;
        try { rep = Check(Target.Accept(kind, LocalFile, LocalIndex, text, comment, Client)); }
        catch (OnlineEditRefused ex) { Log.Write(Target.Name, "Accept Rung REFUSED by the processor", $"{kind} LAD {LocalFile} rung {LocalIndex:0000}: {ex.Message}"); throw; }
        var msg = Proc.Accept(kind, LocalFile, LocalIndex, els, comment, runtime: rep.Editing == "runtime", ml1400: Ml1400);
        if (text is not null) { var ps = OnlineEditZones.ParseRung(text, out _); Proc.ApplyInlineParams(ps); _acceptedParams.AddRange(ps); }
        LocalKind = null; Local = null;
        Status = "Accept Rung: " + (rep.Message ?? msg);
        Log.Write(Target.Name, "Accept Rung", $"{kind} LAD {LocalFile} rung {LocalIndex:0000}" + (text is null ? "" : " " + text) + " -> " + Status + " zones " + ZoneSummary());
        AfterCommand(rep);
        return Status;
    }

    /// <summary>Cancel Rung Edits: computer memory only, nothing is sent (help 199373).</summary>
    public string CancelRungEdits()
    {
        if (LocalKind is null) throw Refuse("Cancel Rung Edits", "No rung edit to cancel.");
        Log.Write(Target.Name, "Cancel Rung Edits", $"{LocalKind} LAD {LocalFile} rung {LocalIndex:0000} discarded (computer memory only, nothing sent)");
        LocalKind = null; Local = null;
        Status = "Cancel Rung Edits: the lowercase edit was discarded. Nothing was sent to the processor.";
        return Status;
    }

    public string Test() => Run("test", "Test Edits", () => Proc.Test());
    public string Untest() => Run("untest", "Untest Edits", () => Proc.Untest());
    public string Assemble() => Run("assemble", "Assemble Edits", () => Proc.Assemble());
    public string CancelEdits() => Run("cancel", "Cancel Edits", () => Proc.Cancel());

    string Run(string action, string title, Func<string> local)
    {
        NeedNoLocal();
        // Local pre-check with the same rules, so an empty Test/Assemble is refused without a round trip.
        var probe = OnlineEditZones.FromProcessor(Proc.Program, Proc.ZoneLetters(), Proc.Testing);
        try { switch (action) { case "test": probe.Test(); break; case "untest": probe.Untest(); break; case "assemble": probe.Assemble(); break; case "cancel": probe.Cancel(); break; } }
        catch (OnlineEditRefused ex) { Log.Write(Target.Name, title + " REFUSED", ex.Message + " (nothing sent)"); throw; }
        NeedSameRevision();
        OnlineTargetReply rep;
        try { rep = Check(Target.Command(action, Client)); }
        catch (OnlineEditRefused ex) { Log.Write(Target.Name, title + " REFUSED by the processor", ex.Message); throw; }
        var msg = local();
        Status = title + ": " + (rep.Message ?? msg);
        Log.Write(Target.Name, title, Status + " zones " + ZoneSummary());
        AfterCommand(rep);
        if (action is "assemble" or "cancel")
        {
            LastUploadCompare = UploadCompare();
            Status += LastUploadCompare is null ? " Upload matches." : " Upload differs: " + LastUploadCompare;
        }
        return Status;
    }

    /// <summary>Upload the processor program and compare it, rung by rung with zone letters, to Logic's copy.
    /// Null when they match. Logged either way; on a difference Logic re-reads the processor.</summary>
    public string? UploadCompare()
    {
        UploadCompares++;
        var (prog, zones, testing) = Target.Upload();
        var up = OnlineEditZones.FromProcessor(prog, zones, testing);
        string? diff = Difference(Proc.Program, up.Program);
        if (diff is null)
        {
            var a = Proc.ZoneLetters(); var b = up.ZoneLetters();
            foreach (var kv in a)
                if (!b.TryGetValue(kv.Key, out var v) || v != kv.Value) { diff = $"LAD {kv.Key} zone letters differ"; break; }
            if (diff is null && Proc.Testing != up.Testing) diff = "testing state differs";
        }
        Log.Write(Target.Name, "upload compare", diff is null ? "MATCH (" + prog.Files.Sum(f => f.Rungs.Count) + " rungs, zones " + ZoneSummary() + ")" : "DIFFERS: " + diff);
        if (diff is not null) Resync();
        return diff;
    }

    /// <summary>"No Edits" or the files with zone letters, e.g. "LAD 2: IR".</summary>
    public string ZoneSummary()
    {
        var parts = Proc.ZoneLetters().Where(kv => kv.Value.Any(c => c != '-'))
            .Select(kv => "LAD " + kv.Key + ": " + new string(kv.Value.Where(c => c != '-').ToArray()));
        var t = string.Join(", ", parts);
        return t.Length == 0 ? "none" : t + (Proc.Testing ? " (testing)" : "");
    }

    /// <summary>Verify errors in the edited program that the processor program does not already have.</summary>
    List<string> NewVerifyErrors(LadderProgram edited)
    {
        static string Key(VerifyIssue v) => v.Message;
        var before = ProgramVerifier.Verify(Proc.Program).Where(v => v.Severity == Severity.Error).Select(Key).ToHashSet();
        return ProgramVerifier.Verify(edited).Where(v => v.Severity == Severity.Error).Select(Key).Where(m => !before.Contains(m)).Distinct().ToList();
    }

    /// <summary>Copy the processor's ladder into the project once no edits are pending (after Assemble, Cancel or a program
    /// mode edit). Rungs of every file come from the processor; timer/counter PRE/ACC words set by accepted rungs too.
    /// Returns false when edits are still pending or nothing differs.</summary>
    public bool ApplyToProject(LadderProgram project)
    {
        if (Proc.HasEdits) return false;
        bool changed = false;
        foreach (var pf in Proc.Program.Files)
        {
            var f = project.FindFile(pf.Number);
            if (f is null) continue;
            var a = f.Rungs.Select(OnlineEditZones.Signature).ToList();
            var b = pf.Rungs.Select(OnlineEditZones.Signature).ToList();
            bool commentsSame = f.Rungs.Count == pf.Rungs.Count && f.Rungs.Zip(pf.Rungs).All(x => (x.First.Comment ?? "") == (x.Second.Comment ?? ""));
            if (a.SequenceEqual(b) && commentsSame) continue;
            f.Rungs.Clear();
            f.Rungs.AddRange(pf.Rungs.Select(r => r.Clone()));
            LadderDocument.SyncComments(project, f);
            changed = true;
        }
        foreach (var ip in _acceptedParams)
        {
            if (!project.Data.TryGetValue(ip.Target.DataKey, out var df) || df.WordsPerElement < 3) continue;
            int b = ip.Target.Element * df.WordsPerElement;
            if (b + 2 >= df.Words.Count) continue;
            if (df.Words[b + 1] != (ip.Preset & 0xFFFF)) { df.Words[b + 1] = ip.Preset & 0xFFFF; changed = true; }
        }
        _acceptedParams.Clear();
        return changed;
    }
}
