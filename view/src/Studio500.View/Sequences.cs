using System.Text.Json.Nodes;
using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>One line of the "Waiting on" list: a PLC condition from a real rung that is not met right now.</summary>
public sealed record WaitItem(string Text, string? Address, string? Rung, string? Unclear, JsonObject? Point, bool Info = false);

/// <summary>
/// Cycle-start permissives and verification ("redRabbit") prompts from the project's sequences.json, built from the
/// station's own SLC export. Evaluates the verbatim rungs live over PCCC; adds no conditions. Job codes, job latch bits,
/// the job-select rungs and the hint texts all come from sequences.json (jobCodes, jobLatches, jobSelectRungs,
/// redRabbit.completeHint); nothing station-specific is built in.
/// </summary>
public sealed class Sequences
{
    public JsonObject Doc { get; }
    public Dictionary<string, Rung> Rungs { get; } = new();
    public string Start { get; }
    public string Estop { get; }
    public HashSet<string> StepOutputs { get; } = new();
    public JsonObject? Rr => Doc["redRabbit"] as JsonObject;
    readonly string _folder;

    Sequences(JsonObject doc, string folder)
    {
        Doc = doc; _folder = folder;
        foreach (var (k, v) in (JsonObject)doc["rungs"]!) Rungs[k] = new Rung(k, (string)v!);
        Start = (string)doc["startInput"]!; Estop = (string)doc["estopInput"]!;
        foreach (var r in StepRefs) if (Rungs[r].Output is string o) { StepOutputs.Add(o); _stepOrder.TryAdd(o, Key(r)); }
    }

    readonly Dictionary<string, int> _stepOrder = new();   // step output -> position of its rung (LAD * 1000 + rung)
    static int Key(string rref) { var p = rref.Split(':'); return int.Parse(p[0]) * 1000 + int.Parse(p[1]); }
    IEnumerable<string> OutputRefs => (Doc["outputRungs"] as JsonArray)?.Select(x => (string)x!) ?? [];

    public static Sequences? Load(string folder)
    {
        var p = Path.Combine(folder, "sequences.json");
        return File.Exists(p) ? new Sequences((JsonObject)JsonNode.Parse(File.ReadAllText(p))!, folder) : null;
    }

    IEnumerable<string> StepRefs => ((JsonArray)Doc["stepRungs"]!).Select(x => (string)x!);
    IEnumerable<string> MainRefs => ((JsonArray)Doc["main"]!).Select(x => (string)x!);
    public JsonObject? Point(string a) => (Doc["points"] as JsonObject)?[a] as JsonObject;
    public string Desc(string a) => (string?)Point(a)?["desc"] ?? (string?)Point(a)?["symbol"] ?? "(no RSS description)";
    public string? PhotoPath(JsonObject? p)
    {
        if ((string?)p?["image"] is not { Length: > 0 } img) return null;
        return ImageLibrary.Resolve(_folder, img)
            ?? Path.Combine(_folder, img.Replace('/', Path.DirectorySeparatorChar));
    }

    public IEnumerable<string> Addresses()
    {
        var s = new HashSet<string>();
        foreach (var r in Rungs.Values) foreach (var a in r.Addresses) s.Add(a);
        foreach (var r in Rungs.Values) if (r.Output is string o) s.Add(o);
        s.Add(Start); s.Add(Estop);
        if (Rr is { } rr)
        {
            s.Add((string)rr["enter"]!); s.Add((string)rr["complete"]!); s.Add((string)rr["promptWord"]!);
            foreach (var p in (JsonArray)rr["prompts"]!) s.Add((string)p!["bit"]!);
            if (rr["failBits"] is JsonArray fb) foreach (var f in fb) s.Add((string)f!["bit"]!);
            if (rr["clearSensorFault"]?["bit"] is JsonNode cb) s.Add((string)cb!);
        }
        // Job latches: the rungs only mention jobs that have a JSR, so every sequences.json jobLatches bit is added too.
        // WaitingOn needs all of them, or it reports "no job is selected" while one of them is latched.
        foreach (var j in JobLatches) s.Add(j);
        return s;
    }

    public List<int> ActiveLadders(Func<string, bool?> bit)
    {
        var on = new List<int>();
        foreach (var m in MainRefs) Rungs[m].Eval(bit, on);
        return on.Where(l => l != 10).Distinct().ToList();   // LAD 10 (DST) is always called by 2:1; not a job
    }

    /// <summary>sequences.json redRabbit.promptWord: the word the PLC MOVs the prompt code into (default N7:11).</summary>
    public string PromptWord => (string?)Rr?["promptWord"] ?? "N7:11";
    /// <summary>sequences.json "faultWord": a station fault code word (nonzero = faulted), or null when the project has none.</summary>
    public string? FaultWord => (string?)Doc["faultWord"];

    /// <summary>Prompt word reader (PromptWord), set by Runtime from the poller.</summary>
    public Func<string, object?>? Word { get; set; }

    /// <summary>
    /// The prompt the PLC is showing. Several prompt bits can be ON in the same scan (an earlier prompt bit can stay ON
    /// while a later rung sets the next one), and each prompt rung also MOVs its code into N7:11, so the last MOV in scan
    /// order wins. We follow the PLC: the ON prompt whose code equals N7:11; without N7:11, the ON prompt on the
    /// latest rung (same result as the last MOV).
    /// </summary>
    public JsonObject? ActivePrompt(Func<string, bool?> bit)
    {
        if (Rr is null || !ActiveLadders(bit).Contains((int)Rr["ladder"]!)) return null;
        var on = ((JsonArray)Rr["prompts"]!).OfType<JsonObject>().Where(p => bit((string)p["bit"]!) == true).ToList();
        if (on.Count == 0) return null;
        object? w = Word?.Invoke((string)Rr["promptWord"]!);
        if (w is not null && int.TryParse(Convert.ToString(w, System.Globalization.CultureInfo.InvariantCulture), out int n)
            && on.FirstOrDefault(p => (int)p["n"]! == n) is JsonObject match) return match;
        static int Key(JsonObject p) { var r = ((string)p["rung"]!).Split(':'); return int.Parse(r[0]) * 1000 + int.Parse(r[1]); }
        return on.OrderBy(Key).Last();
    }

    public string Ladder(int l) => ((JsonObject)Doc["ladders"]!)[l.ToString()]?.ToString() ?? l.ToString();

    string? _job;   // job code of the running program (one of sequences.json jobCodes found in the ladder name), for multi-job RSS descriptions

    /// <summary>sequences.json "jobCodes": job codes looked for in the running ladder's name. Empty when not set.</summary>
    public IReadOnlyList<string> JobCodes => (Doc["jobCodes"] as JsonArray)?.Select(x => (string?)x ?? "").Where(x => x.Length > 0).ToList() ?? [];
    /// <summary>sequences.json "jobLatches": the PLC bits that say which job is selected. Empty when not set.</summary>
    public IReadOnlyList<string> JobLatches => (Doc["jobLatches"] as JsonArray)?.Select(x => (string?)x ?? "").Where(x => x.Length > 0).ToList() ?? [];
    /// <summary>sequences.json "jobSelectRungs": the rungs that call a job program, for the "no job" message.</summary>
    public string? JobSelectRungs => (string?)Doc["jobSelectRungs"];

    WaitItem Item(Rung.Need n, string rung)
    {
        var p = Point(n.Address);
        string d = Desc(n.Address);
        // Multi-job descriptions: show the running job's part of the RSS text (points[].byJob); full text stays in the faceplate.
        string? unclear = (string?)p?["unclear"];
        if (_job is not null && p?["byJob"] is JsonObject bj && (string?)bj[_job] is string part) { d = part; unclear = null; }
        string text = n.WantOn && n.Address.StartsWith("B3:") && StepOutputs.Contains(n.Address)
            ? $"Step not reached yet: {d}"
            : $"{d} must be {(n.WantOn ? "ON" : "OFF")} (now {(n.Now is null ? "?" : n.Now.Value ? "ON" : "OFF")})";
        // The verification "complete" bit as a start condition: production cannot start until the verification sets it.
        if (Rr is not null && n.Address == (string?)Rr["complete"] && n.WantOn)
            text += ". " + ((string?)Rr["completeHint"] ?? "Run the verification first");
        return new WaitItem(text, n.Address, rung, unclear, p);
    }

    /// <summary>What the machine is waiting on, from live values. Empty list = nothing found unmet.</summary>
    public List<WaitItem> WaitingOn(Func<string, bool?> bit, out string header)
    {
        var items = new List<WaitItem>();
        header = "";
        if (bit(Estop) == false)
            items.Add(new WaitItem($"E-stop: {Desc(Estop)} must be ON. Check the emergency stop button and press MASTER START.", Estop,
                string.Join(", ", ((JsonArray)Doc["estopRungs"]!).Select(x => (string)x!)), null, Point(Estop)));
        var lad = ActiveLadders(bit);
        if (lad.Count == 0)
        {
            header = "No job program is running.";
            var latches = JobLatches;
            var jobs = latches.Where(a => bit(a) == true).ToList();
            var rungs = JobSelectRungs;
            if (latches.Count == 0)
                items.Add(new WaitItem("No job program is running.", null, rungs, null, null));
            else
                items.Add(jobs.Count == 0
                    ? new WaitItem($"No job is selected ({string.Join(", ", latches)} all OFF). Select a job.", latches[0], rungs, null, null)
                    : new WaitItem($"Job {string.Join(", ", jobs.Select(Desc))} is selected, but MAIN calls no program for it" + (rungs is null ? "." : $" (no JSR in rungs {rungs})."),
                        jobs[0], rungs, null, null));
            return items;
        }
        header = "Running program: " + string.Join(", ", lad.Select(l => $"LAD {l} {Ladder(l)}"));
        _job = JobCodes.FirstOrDefault(c => Ladder(lad[0]).Contains(c));
        var skip = new HashSet<string> { Start };

        // Verification: the current prompt's own advance rungs, in order; the first one not done is the wait.
        if (Rr is { } rr && lad.Contains((int)rr["ladder"]!))
        {
            if (rr["clearSensorFault"] is JsonObject csf && csf["bit"] is JsonNode csfBit && bit((string)csfBit!) == true
                && (string?)csf["rung"] is string csfRung && Rungs.TryGetValue(csfRung, out var r59))
            {
                foreach (var x in Rung.Walk(r59.Nodes).Where(x => x.Op == "XIC" && x.Args[0].StartsWith("I:") && bit(x.Args[0]) == true).Select(x => x.Args[0]).Distinct())
                    items.Add(Item(new Rung.Need(x, false, true), r59.Ref));
                return items;
            }
            var pr = ActivePrompt(bit);
            if (pr is not null)
            {
                header += $"   Prompt {(int)pr["n"]!} ({PromptWord}), rung {(string)pr["rung"]!}";
                if ((string)pr["bit"]! == "B3:18/8")
                    foreach (var f in ((JsonArray)rr["failBits"]!).OfType<JsonObject>())
                        if (bit((string)f["bit"]!) == true) items.Add(new WaitItem("Failed check: " + (string?)f["desc"], (string)f["bit"]!, "6:44-6:56", null, null));
                foreach (var a in ((JsonArray)pr["advance"]!).Select(x => (string)x!))
                {
                    var r = Rungs[a];
                    if (r.Output is null || bit(r.Output) == true) continue;
                    var u = r.Unmet(bit, skip);
                    if (u.Count == 0)
                        items.Add(new WaitItem(r.Needs(Start) ? "Ready: press START." : $"Conditions met, waiting for the PLC (timer or next scan): {Desc(r.Output)}", r.Needs(Start) ? Start : r.Output, a, null, Point(Start), true));
                    else foreach (var n in u) items.Add(Item(n, a));
                    return items;
                }
                return items;
            }
        }

        // Production / other jobs: step rungs of the running program whose output is OFF and that follow a step
        // that is ON (an XIC on another step output that is ON). Of those, the ones that follow the LATEST step that is ON
        // (the furthest the cycle got), then the fewest unmet conditions. A rung that needs a later step OFF while it is
        // ON is behind the cycle and is skipped (seen in the 0.2.1 session: 3:12 and 3:17 listed at 3:29).
        var cands = new List<(Rung r, List<Rung.Need> u, int anchor)>();
        foreach (var k in StepRefs)
        {
            var r = Rungs[k];
            if (!lad.Contains(int.Parse(k.Split(':')[0])) || !r.Supported || r.Output is null || bit(r.Output) != false) continue;
            bool gate = Desc(r.Output).Contains("CYCLE START");
            int anchor = Rung.Walk(r.Prefix).Where(x => x.Op == "XIC" && x.Args[0] != r.Output && StepOutputs.Contains(x.Args[0]) && bit(x.Args[0]) == true)
                .Select(x => _stepOrder.GetValueOrDefault(x.Args[0], -1)).DefaultIfEmpty(-1).Max();
            if (!gate && anchor < 0) continue;
            var u = r.Unmet(bit, skip);
            if (!gate && u.Any(n => !n.WantOn && n.Now == true && StepOutputs.Contains(n.Address))) continue;
            cands.Add((r, u, anchor));
            if (gate) { cands = [(r, u, anchor)]; break; }
        }
        // A step rung gated only by a counter or timer (for example a counter done bit after two tool OK pulses) has no step anchor. The
        // first such OFF step rung after the latest ON step counts as following that step.
        int latest = _stepOrder.Where(kv => lad.Contains(kv.Value / 1000) && bit(kv.Key) == true).Select(kv => kv.Value).DefaultIfEmpty(-1).Max();
        if (latest >= 0 && !cands.Any(c => c.anchor == -1 && Desc(c.r.Output!).Contains("CYCLE START")))
            foreach (var k in StepRefs.Where(k => Key(k) > latest && Key(k) / 1000 == latest / 1000).OrderBy(Key))
            {
                var r = Rungs[k];
                if (!r.Supported || r.Output is null || bit(r.Output) != false) continue;
                var u = r.Unmet(bit, skip);
                if (u.Any(n => !n.WantOn && n.Now == true && StepOutputs.Contains(n.Address))) continue;
                // The rung may already be a candidate through an earlier branch that is off for this job, with an
                // earlier first-pass anchor, so a later rung would win. Raise that existing row to the latest ON step so
                // the counter-gated step ranks ahead of later rungs.
                int i = cands.FindIndex(c => c.r == r);
                if (i >= 0) cands[i] = (r, u, latest);
                else cands.Add((r, u, latest));
                break;
            }
        if (cands.Count == 0) { items.Add(new WaitItem("No waiting step found in the running program.", null, null, null, null, true)); return items; }
        int top = cands.Max(c => c.anchor);
        var best = cands.Where(c => c.anchor == top).ToList();
        int min = best.Min(c => c.u.Count);
        // Outputs the cycle is commanding but that are held off by an input (for example a light
        // curtain input that holds a cylinder output off). Listed first: that input is why the feedback never comes.
        foreach (var k in OutputRefs)
        {
            var r = Rungs[k];
            if (!lad.Contains(int.Parse(k.Split(':')[0])) || !r.Supported || r.Output is null || bit(r.Output) != false) continue;
            if (!Rung.Walk(r.Prefix).Any(x => x.Op == "XIC" && StepOutputs.Contains(x.Args[0]) && bit(x.Args[0]) == true)) continue;
            var u = r.Unmet(bit, skip);
            if (u.Count == 0 || !u.All(n => n.Address.StartsWith("I:"))) continue;
            foreach (var n in u)
                items.Add(new WaitItem($"Output {Desc(r.Output)} ({r.Output}) is held off: {Desc(n.Address)} must be {(n.WantOn ? "ON" : "OFF")} (now {(n.Now is null ? "?" : n.Now.Value ? "ON" : "OFF")})",
                    n.Address, r.Ref, null, Point(n.Address)));
        }
        foreach (var (r, u, _) in best.Where(c => c.u.Count == min).Take(3))
        {
            if (u.Count == 0)
                items.Add(new WaitItem(r.Needs(Start) ? $"Ready: press START ({Desc(r.Output!)})." : $"Conditions met, waiting for the PLC: {Desc(r.Output!)}", r.Needs(Start) ? Start : r.Output, r.Ref, null, Point(Start), true));
            foreach (var n in u) items.Add(Item(n, r.Ref));
        }
        return items;
    }
}
