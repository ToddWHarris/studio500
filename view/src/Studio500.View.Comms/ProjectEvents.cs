using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio500.View.Comms;

/// <summary>One command of a project event (VD command names; parity doc 3.5 and 5.3).</summary>
public sealed class ProjectEventCommand
{
    /// <summary>screenNavigate | write | toggle | increment | logoff | ackAll.</summary>
    public string Type { get; set; } = "screenNavigate";
    public string? Screen { get; set; }
    /// <summary>Write, Toggle, Increment: the target (::PLC.X, ::Tags.NAME, or a writable ::Local:HMIDevice tag).</summary>
    public string? Target { get; set; }
    /// <summary>Write: the value, an expression.</summary>
    public string? Value { get; set; }
    /// <summary>Increment: the step (may be negative).</summary>
    public double? By { get; set; }

    public ProjectEventCommand Clone() => new() { Type = Type, Screen = Screen, Target = Target, Value = Value, By = By };

    public static readonly string[] Types = ["screenNavigate", "write", "toggle", "increment", "logoff", "ackAll"];
    public static string Label(string type) => type switch
    {
        "screenNavigate" => "Screen Navigate", "write" => "Write", "toggle" => "Toggle", "increment" => "Increment",
        "logoff" => "Logoff", "ackAll" => "Acknowledge all alarms", _ => type,
    };

    public string Describe() => Type switch
    {
        "screenNavigate" => $"Screen Navigate to {Screen}",
        "write" => $"Write {Value} to {Target}",
        "toggle" => $"Toggle {Target}",
        "increment" => $"Increment {Target} by {By ?? 1}",
        _ => Label(Type),
    };
}

/// <summary>A View Designer project event: when ExecuteWhen goes from false to true (and Enabled is true), the commands run,
/// whatever screen is shown (VDH: What is a project event?).</summary>
public sealed class ProjectEventDef
{
    public string Name { get; set; } = "";
    public string ExecuteWhen { get; set; } = "";
    /// <summary>Blank = enabled. Otherwise an expression (bindable, as in VD).</summary>
    public string? Enabled { get; set; }
    public string? Note { get; set; }
    public List<ProjectEventCommand> Commands { get; set; } = [];

    public ProjectEventDef Clone() => new() { Name = Name, ExecuteWhen = ExecuteWhen, Enabled = Enabled, Note = Note, Commands = Commands.Select(c => c.Clone()).ToList() };
}

/// <summary>projectevents.json. Missing for a project with no events (every 0.3.x project).</summary>
public sealed class ProjectEventFile
{
    public const string FileName = "projectevents.json";
    public int Version { get; set; } = 1;
    public List<ProjectEventDef> Events { get; set; } = [];

    public static ProjectEventFile? Load(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<ProjectEventFile>(File.ReadAllText(path), StationProject.Json) ?? new ProjectEventFile();
    }

    public void Save(string folder) =>
        File.WriteAllText(Path.Combine(folder, FileName), JsonSerializer.Serialize(this, StationProject.Json) + "\n");

    public ProjectEventFile Clone() => new() { Version = Version, Events = Events.Select(e => e.Clone()).ToList() };
}

/// <summary>Project event checks, references and rewrites. Installs the snapshot, rename and use-count hooks at load.</summary>
public static class ProjectEvents
{
    [ModuleInitializer]
    internal static void Install()
    {
        ProjectSnapshotHooks.Capture = p => p.Events is null ? null : JsonSerializer.SerializeToNode(p.Events, StationProject.Json);
        ProjectSnapshotHooks.Restore = (p, node) => p.Events = node?.Deserialize<ProjectEventFile>(StationProject.Json);
        TagRefactor.ExtraTagUses = (p, name) => Texts(p.Events).Sum(x => Binding.LooksLikeAddress(x.Text) ? 0 : Binding.FindRefs(x.Text).Count(r => IsTag(r.Ref, name)));
        TagDbOps.ExtraReferences = (p, name) => Texts(p.Events)
            .Where(x => !Binding.LooksLikeAddress(x.Text) && Binding.FindRefs(x.Text).Any(r => IsTag(r.Ref, name)))
            .Select(x => $"project event {x.Event.Name} {x.Where}: {x.Text}");
        TagDbOps.ExtraRewrite = (p, map) => Rewrite(p.Events, map);
    }

    static bool IsTag(RefToken r, string name) => r.Kind == RefKind.Tag && r.Path.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Every binding text in the events: (event, "Execute when" / "Enabled" / "command N target" / "command N value", text).</summary>
    public static IEnumerable<(ProjectEventDef Event, string Where, string Text)> Texts(ProjectEventFile? f)
    {
        if (f is null) yield break;
        foreach (var e in f.Events)
        {
            if (!string.IsNullOrWhiteSpace(e.ExecuteWhen)) yield return (e, "Execute when", e.ExecuteWhen);
            if (!string.IsNullOrWhiteSpace(e.Enabled)) yield return (e, "Enabled", e.Enabled!);
            for (int i = 0; i < e.Commands.Count; i++)
            {
                var c = e.Commands[i];
                if (!string.IsNullOrWhiteSpace(c.Target)) yield return (e, $"command {i + 1} target", c.Target!);
                if (!string.IsNullOrWhiteSpace(c.Value)) yield return (e, $"command {i + 1} value", c.Value!);
            }
        }
    }

    public static int Rewrite(ProjectEventFile? f, Func<string, string> map)
    {
        if (f is null) return 0;
        int n = 0;
        string M(string? t) { if (string.IsNullOrWhiteSpace(t)) return t ?? ""; var x = map(t); if (x != t) n++; return x; }
        foreach (var e in f.Events)
        {
            e.ExecuteWhen = M(e.ExecuteWhen);
            if (!string.IsNullOrWhiteSpace(e.Enabled)) e.Enabled = M(e.Enabled);
            foreach (var c in e.Commands)
            {
                if (!string.IsNullOrWhiteSpace(c.Target)) c.Target = M(c.Target);
                if (!string.IsNullOrWhiteSpace(c.Value)) c.Value = M(c.Value);
            }
        }
        return n;
    }

    /// <summary>Every PLC address the events read (for the poll list; they run on every screen).</summary>
    public static IEnumerable<string> PlcAddresses(ProjectEventFile? f, BindingContext ctx)
    {
        if (f is null) yield break;
        foreach (var e in f.Events)
        {
            foreach (var a in ctx.PlcAddresses(e.ExecuteWhen)) yield return a;
            if (!string.IsNullOrWhiteSpace(e.Enabled)) foreach (var a in ctx.PlcAddresses(e.Enabled)) yield return a;
            foreach (var c in e.Commands)
                if (!string.IsNullOrWhiteSpace(c.Value)) foreach (var a in ctx.PlcAddresses(c.Value)) yield return a;
        }
    }

    /// <summary>Validate (parity doc 3.6 rules): a bad expression is an error, an unresolved read is a warning, and a write
    /// target that cannot be resolved or that the write check would refuse is an error.</summary>
    public static void Validate(StationProject p, ProjectEventFile? f, BindingContext ctx, WritePolicy policy, List<string> errs, List<string> warns)
    {
        if (f is null) return;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in f.Events)
        {
            var w = $"project event {(string.IsNullOrWhiteSpace(e.Name) ? "(no name)" : e.Name)}";
            if (string.IsNullOrWhiteSpace(e.Name)) errs.Add($"{w}: needs a name");
            else if (!names.Add(e.Name)) errs.Add($"{w}: the name is used twice");
            if (string.IsNullOrWhiteSpace(e.ExecuteWhen)) errs.Add($"{w}: Execute when is empty");
            else Read(w + " Execute when", e.ExecuteWhen);
            if (!string.IsNullOrWhiteSpace(e.Enabled)) Read(w + " Enabled", e.Enabled!);
            if (e.Commands.Count == 0) warns.Add($"{w}: no commands");
            for (int i = 0; i < e.Commands.Count; i++)
            {
                var c = e.Commands[i];
                var cw = $"{w} command {i + 1} ({ProjectEventCommand.Label(c.Type)})";
                switch (c.Type)
                {
                    case "screenNavigate":
                        if (string.IsNullOrWhiteSpace(c.Screen) || !p.Screens.TryGetValue(c.Screen!, out var s) || s.Kind != "screen") errs.Add($"{cw}: no screen {c.Screen}");
                        break;
                    case "write": case "toggle": case "increment":
                        if (string.IsNullOrWhiteSpace(c.Target)) { errs.Add($"{cw}: no target"); break; }
                        var t = ctx.ResolveWrite(c.Target!);
                        if (ctx.CheckWrite(t, int.MaxValue, policy) is string why) errs.Add($"{cw}: write {c.Target} refused: {why}");
                        if (c.Type == "write") { if (string.IsNullOrWhiteSpace(c.Value)) errs.Add($"{cw}: no value"); else Read(cw + " value", c.Value!); }
                        if (c.Type == "toggle" && t.PlcAddress is not null && !SlcAddress.Parse(t.PlcAddress).IsBit) errs.Add($"{cw}: {t.PlcAddress} is not a bit");
                        break;
                    case "logoff": case "ackAll": break;
                    default: errs.Add($"{cw}: unknown command {c.Type}"); break;
                }
            }
        }

        void Read(string where, string text)
        {
            var b = ctx.Analyze(text);
            if (b.Kind == BindingKind.Invalid) { errs.Add($"{where}: {b.Error}"); return; }
            foreach (var r in b.Refs)
            {
                var res = ctx.Resolve(r);
                if (!res.Ok) warns.Add($"{where}: {res.Error}");
                else if (res.PlcAddress is not null && !p.Tags.ContainsKey(res.PlcAddress)) warns.Add($"{where}: {res.PlcAddress} is not in tags.json (no description row)");
            }
        }
    }
}

/// <summary>Runs project events: each poll, ExecuteWhen is read; a change from false to true while Enabled runs the commands.
/// The first value read only sets the starting point (nothing runs at start-up), and a read with no data keeps the last
/// value, so a comms drop does not run anything. Commands go to Execute, which the window wires to its own write and
/// navigate paths (every PLC write ends in the write check).</summary>
public sealed class ProjectEventRunner
{
    readonly List<ProjectEventDef> _events;
    readonly BindingContext _ctx;
    readonly Dictionary<ProjectEventDef, bool> _last = new();
    public Func<ProjectEventDef, ProjectEventCommand, string?> Execute { get; set; } = (_, _) => "not wired";
    public List<string> Log { get; } = [];
    public int Fired { get; private set; }
    /// <summary>Clock for the log stamps (the runtime gives the HMI clock, 0.3.11).</summary>
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public ProjectEventRunner(ProjectEventFile? f, BindingContext ctx) { _events = f?.Events ?? []; _ctx = ctx; }

    bool? Truth(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { var v = _ctx.Read(text); return v is null ? null : Expr.Truth(v); }
        catch (ExprNoDataException) { return null; }
        catch (Exception) { return null; }
    }

    bool _busy;

    /// <summary>Not re-entrant: a command that navigates refreshes the window, which calls Evaluate again; that inner call
    /// returns at once and the next poll picks up any new edge.</summary>
    public void Evaluate()
    {
        if (_busy) return;
        _busy = true;
        try { EvaluateOnce(); } finally { _busy = false; }
    }

    void EvaluateOnce()
    {
        foreach (var e in _events)
        {
            var now = Truth(e.ExecuteWhen);
            if (now is null) continue;
            bool had = _last.TryGetValue(e, out var before);
            _last[e] = now.Value;
            if (!had || before || !now.Value) continue;
            bool enabled = string.IsNullOrWhiteSpace(e.Enabled) || Truth(e.Enabled) == true;
            if (!enabled) { Add($"{e.Name}: Execute when went true while Enabled is false; nothing run"); continue; }
            Fired++;
            foreach (var c in e.Commands)
            {
                string? err;
                try { err = Execute(e, c); } catch (Exception x) { err = x.Message; }
                Add($"{e.Name}: {c.Describe()} {(err is null ? "OK" : err)}");
            }
        }
    }

    void Add(string s) { lock (Log) { Log.Add($"{Now():HH:mm:ss} {s}"); if (Log.Count > 200) Log.RemoveAt(0); } }
}
