// Copyright (c) Bartlow Enterprises. All rights reserved.
// .sim.json schema v1 (spec sections 6, 7.3, 8, 9). JSON is storage only: there is no DSL.
using System.Text.Json;
using System.Text.Json.Serialization;

using Studio500.IO;

namespace Studio500.Sim;

public sealed class SimDocument
{
    public const string SchemaName = "studio500.sim";
    public const int CurrentVersion = 1;

    public string Schema { get; set; } = SchemaName;
    public int Version { get; set; } = CurrentVersion;
    /// <summary>Full catalog number from the project, for example 1763-L16BWA (spec 9). Never typed by the user.</summary>
    public string Processor { get; set; } = "";
    /// <summary>Reference to the project I/O config (spec 7.5). Expansion layout comes from the project, not from here.</summary>
    public string? IoConfig { get; set; }
    public List<SimDevice> Devices { get; set; } = new();
    public List<SimRule> Rules { get; set; } = new();
    public List<SimFault> Faults { get; set; } = new();
    /// <summary>Reserved for v2; v1 keeps whatever is there and ignores it (spec 6).</summary>
    public JsonElement? Scenarios { get; set; }
    /// <summary>Operator Station layout. Storage only: each control points at a pushbutton or
    /// selector device that owns its I: point, or is a read-only pilot light on an O: bit. Null when not used.</summary>
    public SimOperatorStation? OperatorStation { get; set; }
    /// <summary>HMI simulation whitelist. Top-level array of data-file addresses the Operator Station
    /// may write through POST /hmi/write. An empty list refuses every write. A missing list is also empty
    /// until a session POST /hmi/whitelist. Not I: or O: points (those stay on devices).</summary>
    public List<string>? HmiWhitelist { get; set; }
    /// <summary>Buttons shown in the Operator Station "HMI simulation" group. Each writes one whitelisted
    /// address through POST /hmi/write, never through /sim/device.</summary>
    public List<SimHmiButton>? HmiButtons { get; set; }
    /// <summary>Input behaviors built with the Machine Sim "Add input behavior" wizard (Dec 2026). Each one remembers what the person
    /// picked and the ids of the devices and rules it generated, so it can be reopened, changed and removed. Null when none. Older
    /// readers ignore it and still run the generated devices and rules.</summary>
    public List<SimBehavior>? Behaviors { get; set; }
}

/// <summary>One HMI simulation button. Label is shown as written (include the address and INFERRED when needed).
/// Value is the bit or word written on press (default 1). Flag is display-only (INFERRED / UNKNOWN).</summary>
public sealed class SimHmiButton
{
    public string Label { get; set; } = "";
    public string Address { get; set; } = "";
    public int Value { get; set; } = 1;
    public string? Flag { get; set; }
}

/// <summary>Operator Station: the controls in layout order (left to right, then the next row).</summary>
public sealed class SimOperatorStation
{
    public string Title { get; set; } = "Operator Station";
    public List<SimOperatorItem> Items { get; set; } = new();
    /// <summary>Optional layout per named group (25 Dec 2026). Key is the group name as written on the items; value "row" draws
    /// that group as one full-width box below the balanced station columns, with its cards in a wrapping horizontal row.
    /// Missing, or "column", keeps the existing column box. Display only; older readers ignore it.</summary>
    public Dictionary<string, string>? GroupLayouts { get; set; }
    /// <summary>Optional freeform Operator Console layout (25 Dec 2026): mode "auto" or "freeform", snap grid size, and
    /// saved (x, y) per item key. Null keeps the automatic layout. Display only; older readers ignore it.</summary>
    public SimOperatorLayout? Layout { get; set; }
}

/// <summary>
/// One control on the Operator Station. Kind is momentary, maintained, estop, selector2, selector3 or pilot.
/// Device is the id of the pushbutton or selector device that writes the I: point (one writer per input);
/// Output is the O: bit a pilot light shows. Label overrides the caption; Color is for a pilot light.
/// </summary>
public sealed class SimOperatorItem
{
    public string Kind { get; set; } = "momentary";
    public string? Device { get; set; }
    public string? Output { get; set; }
    public string? Label { get; set; }
    public string? Color { get; set; }
    /// <summary>Logic 1.7.11: momentary only. Minimum hold time in ms (SimOperator.HoldTimeChoices, 0 to 500,
    /// like the View Designer "Minimum Hold Time" of a 1 on press / 0 on release button). Null = SimOperator.DefaultHoldTimeMs.</summary>
    public int? HoldTimeMs { get; set; }
    /// <summary>(station A example only): optional station heading, for example "Station 3". Items with the same
    /// Group show together in one box on the Operator Station, in order of first appearance (left to right). Null = the
    /// ungrouped operator controls at the top. Display only; older readers ignore it.</summary>
    public string? Group { get; set; }
    /// <summary>Operator panel (17 Dec 2026): optional look of the control on the runtime panel.
    /// "optotouch" on a momentary control draws the single Banner OptoTouch START pad (press and hold, same /sim/device
    /// momentary bodies). "control_power", "label" or "safety_module" on a cosmetic item picks the drawing. Display only;
    /// null = the standard look. Older readers ignore it.</summary>
    public string? Style { get; set; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", IgnoreUnrecognizedTypeDiscriminators = false)]
[JsonDerivedType(typeof(CylinderDevice), "cylinder")]
[JsonDerivedType(typeof(MotorDevice), "motor")]
[JsonDerivedType(typeof(ConveyorDevice), "conveyor")]
[JsonDerivedType(typeof(PushbuttonDevice), "pushbutton")]
[JsonDerivedType(typeof(SelectorDevice), "selector")]
[JsonDerivedType(typeof(GenericDevice), "generic")]
[JsonDerivedType(typeof(AnalogDevice), "analog")]
public abstract class SimDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    [JsonIgnore] public abstract string TypeName { get; }
}

public sealed class CylinderDevice : SimDevice
{
    public override string TypeName => "cylinder";
    /// <summary>single (spring return) or double.</summary>
    public string Solenoid { get; set; } = "single";
    public string ExtendOutput { get; set; } = "";
    public string? RetractOutput { get; set; }
    public string? ExtendedSensor { get; set; }
    public string? RetractedSensor { get; set; }
    public int ExtendMs { get; set; } = 500;
    public int RetractMs { get; set; } = 500;
    /// <summary>Double solenoid with both coils on: hold, extend or retract.</summary>
    public string BothOutputsOn { get; set; } = "hold";
    /// <summary>retracted or extended.</summary>
    public string Initial { get; set; } = "retracted";
}

public sealed class MotorDevice : SimDevice
{
    public override string TypeName => "motor";
    public string RunOutput { get; set; } = "";
    public string AuxInput { get; set; } = "";
    public int StartMs { get; set; } = 100;
    public int StopMs { get; set; } = 100;
}

public sealed class ConveyorDevice : SimDevice
{
    public override string TypeName => "conveyor";
    public string RunOutput { get; set; } = "";
    public string PartPresentInput { get; set; } = "";
    public int TravelMs { get; set; } = 2000;
    /// <summary>v1: manual only (parts are placed from the sim window).</summary>
    public string PartSource { get; set; } = "manual";
}

public sealed class PushbuttonDevice : SimDevice
{
    public override string TypeName => "pushbutton";
    public string Input { get; set; } = "";
    /// <summary>momentary or maintained.</summary>
    public string Kind { get; set; } = "momentary";
    public bool NormallyClosed { get; set; }
    public int PulseMs { get; set; } = 200;
}

public sealed class SelectorPosition
{
    public string Name { get; set; } = "";
    public Dictionary<string, bool> Inputs { get; set; } = new();
}

public sealed class SelectorDevice : SimDevice
{
    public override string TypeName => "selector";
    public List<SelectorPosition> Positions { get; set; } = new();
    public string Initial { get; set; } = "";
}

public sealed class GenericSet
{
    public string Address { get; set; } = "";
    public int Value { get; set; }
}

public sealed class GenericState
{
    public string Name { get; set; } = "";
    public List<GenericSet> Set { get; set; } = new();
}

public sealed class GenericTransition
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public SimCondition When { get; set; } = new();
    public int DelayMs { get; set; }
}

public sealed class GenericDevice : SimDevice
{
    public override string TypeName => "generic";
    public string InitialState { get; set; } = "";
    public List<GenericState> States { get; set; } = new();
    public List<GenericTransition> Transitions { get; set; } = new();
}

public sealed class AnalogDevice : SimDevice
{
    public override string TypeName => "analog";
    /// <summary>The analog input word this device drives, for example I:0.4.</summary>
    public string Input { get; set; } = "";
    /// <summary>constant, ramp, follow or sensor.</summary>
    public string Mode { get; set; } = "constant";
    /// <summary>constant: the raw value. ramp: the start value.</summary>
    public double Value { get; set; }
    /// <summary>ramp: raw target, reached after RampMs.</summary>
    public double Target { get; set; }
    public int RampMs { get; set; } = 1000;
    /// <summary>follow: the analog output word that drives this input.</summary>
    public string? Source { get; set; }
    public double Scale { get; set; } = 1.0;
    public double Offset { get; set; }
    /// <summary>follow: first-order lag time constant in ms (0 = none).</summary>
    public int LagMs { get; set; }
    /// <summary>sensor: engineering range mapped onto the channel raw range, and the current value.</summary>
    public double EuMin { get; set; }
    public double EuMax { get; set; } = 100;
    public double Eu { get; set; }
    public string? Units { get; set; }
}

/// <summary>
/// One condition. is: on, off, rising, falling (bits) or above, below, between (words, with deadband).
/// Generic transitions in spec section 8 spell the key "cond"; both are read, "is" wins.
/// </summary>
public sealed class SimCondition
{
    public string Address { get; set; } = "";
    [JsonPropertyName("is")] public string? Is { get; set; }
    [JsonPropertyName("cond")] public string? Cond { get; set; }
    public int? ForMs { get; set; }
    public double? Value { get; set; }
    public double? High { get; set; }
    public double? Deadband { get; set; }
    [JsonIgnore] public string Op { get => (Is ?? Cond ?? "").Trim().ToLowerInvariant(); }
}

public sealed class SimAction
{
    public string Address { get; set; } = "";
    /// <summary>follow (default), latch or unlatch (spec 7.3).</summary>
    public string Action { get; set; } = "follow";
}

public sealed class SimRule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>all or any.</summary>
    public string Combine { get; set; } = "all";
    public List<SimCondition> When { get; set; } = new();
    public List<SimAction> Then { get; set; } = new();
}

public sealed class SimFault
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    /// <summary>stuckOn, stuckOff, chatter, deviceJam, stuckAt (analog). overRange and openWire are reserved until the manual says how the controller reports them.</summary>
    public string Mode { get; set; } = "stuckOff";
    /// <summary>An I: bit (stuckOn, stuckOff, chatter), an analog I: word (stuckAt), or a device id (deviceJam).</summary>
    public string Target { get; set; } = "";
    public int? PeriodMs { get; set; }
    public double? Value { get; set; }
    /// <summary>optional heading for the Machine Sim "Part missing" page ("Station 1", "Machine"). Display only; older readers ignore it.</summary>
    public string? Group { get; set; }
}

public static class SimJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        AllowOutOfOrderMetadataProperties = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string Serialize(SimDocument doc) => JsonSerializer.Serialize(doc, Options);

    /// <summary>Parse text. Errors are user-facing (bad JSON, wrong schema, newer version, unknown device type).</summary>
    public static SimDocument? TryParse(string json, out List<string> errors)
    {
        errors = new List<string>();
        // Envelope first, so a newer file gets a version message rather than a type error (spec 6: reject higher major).
        try
        {
            using var env = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = env.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { errors.Add("top level must be a JSON object"); return null; }
            if (!root.TryGetProperty("schema", out var s) || s.ValueKind != JsonValueKind.String || s.GetString() != SimDocument.SchemaName)
                errors.Add($"schema must be \"{SimDocument.SchemaName}\"");
            // D04 follow-up: a version written as text ("1") said "version is required", which read as if it was missing.
            if (!root.TryGetProperty("version", out var v))
                errors.Add("version is required");
            else if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int ver))
                errors.Add("version must be a whole number such as 1, not " + (v.ValueKind == JsonValueKind.String ? "the text \"" + v.GetString() + "\"" : v.GetRawText()));
            else if (ver > SimDocument.CurrentVersion)
                errors.Add($"version {ver} is newer than this reader ({SimDocument.CurrentVersion})");
            else if (ver < 1)
                errors.Add("version must be 1");
            if (errors.Count > 0) return null;
        }
        catch (JsonException ex) { errors.Add("JSON: " + ex.Message); return null; }
        try
        {
            var doc = JsonSerializer.Deserialize<SimDocument>(json, Options);
            if (doc is null) { errors.Add("empty document"); return null; }
            doc.Devices ??= new(); doc.Rules ??= new(); doc.Faults ??= new(); doc.HmiWhitelist ??= new(); doc.HmiButtons ??= new();
            return doc;
        }
        catch (JsonException ex) { errors.Add("JSON: " + ex.Message); return null; }
        catch (NotSupportedException ex) { errors.Add("JSON: " + ex.Message); return null; }
    }

    /// <summary>.s5s (native Machine Sim file) or .sim.json (emulator / older files).</summary>
    public static bool IsSimName(string path) =>
        path.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".sim.json", StringComparison.OrdinalIgnoreCase);

    /// <summary>S5BIN v1 entry names inside a .s5s (spec 5.2).</summary>
    public const string S5SimEntry = "sim.json", S5IoConfigEntry = "io-config.json";

    /// <summary>True for a .s5s that is still the pre-1.7.6 plaintext JSON (import only; Save writes S5BIN v1).</summary>
    public static bool IsLegacyPlainS5s(string path) =>
        path.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase) && File.Exists(path) && !S5Bin.HasMagic(path);

    /// <summary>The studio500.sim JSON bytes of a sim file: sim.json from an S5BIN v1 .s5s (kind 2, authenticated), or the
    /// file bytes of a .sim.json or a legacy plaintext .s5s. Throws InvalidDataException for a damaged or wrong-kind file.</summary>
    public static byte[] ReadJsonBytes(string path)
    {
        if (path.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase) && S5Bin.HasMagic(path))
        {
            var p = S5Bin.Read(path, S5Kind.Sim);
            return p.Get(S5SimEntry) ?? throw new InvalidDataException(Path.GetFileName(path) + ": the Machine Sim file has no sim.json entry.");
        }
        return File.ReadAllBytes(path);
    }

    public static SimDocument? Load(string path, out List<string> errors)
    {
        if (!IsSimName(path)) { errors = new() { $"{path}: a sim file name ends in .s5s or .sim.json" }; return null; }
        string text;
        try { text = System.Text.Encoding.UTF8.GetString(ReadJsonBytes(path)); if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..]; }
        catch (IOException ex) { errors = new() { "read: " + ex.Message }; return null; }
        catch (UnauthorizedAccessException ex) { errors = new() { "read: " + ex.Message }; return null; }
        catch (InvalidDataException ex) { errors = new() { ex.Message }; return null; }
        return TryParse(text, out errors);
    }

    /// <summary>Save. A .s5s is written as S5BIN v1 kind 2 (sim.json entry; an io-config.json entry already in the file is
    /// kept) via NAME.s5s.tmp, fsync, rename. A .sim.json is an explicit emulator export: plain JSON, atomic.</summary>
    public static void Save(SimDocument doc, string path)
    {
        if (!IsSimName(path)) throw new ArgumentException("a sim file name ends in .s5s or .sim.json", nameof(path));
        var json = System.Text.Encoding.UTF8.GetBytes(Serialize(doc) + "\n");
        if (path.EndsWith(".s5s", StringComparison.OrdinalIgnoreCase))
        {
            var entries = new List<(string, byte[])> { (S5SimEntry, json) };
            if (File.Exists(path) && S5Bin.HasMagic(path))
            {
                try { if (S5Bin.Read(path, S5Kind.Sim).Get(S5IoConfigEntry) is { } io) entries.Add((S5IoConfigEntry, io)); }
                catch (InvalidDataException) { /* a damaged file is replaced; its backup was taken by the caller */ }
            }
            S5Bin.Write(path, S5Kind.Sim, entries);
            return;
        }
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(json);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    public static SimDocument Clone(SimDocument doc) => TryParse(Serialize(doc), out _) ?? throw new InvalidOperationException("clone failed");
}

/// <summary>
/// Dirty = the document differs from what was last opened, created or saved (the owner 11/24: the editor must not
/// show * with no edits). Compares the saved JSON form, so a UI event that writes back the same value is not an edit.
/// </summary>
public sealed class SimDirtyTracker
{
    string _clean = "";
    public void MarkClean(SimDocument doc) => _clean = SimJson.Serialize(doc);
    public bool IsDirty(SimDocument doc) => !string.Equals(SimJson.Serialize(doc), _clean, StringComparison.Ordinal);
}
