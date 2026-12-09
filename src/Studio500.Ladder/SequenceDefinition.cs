// Copyright (c) Bartlow Enterprises. All rights reserved.
// Generic station sequence definition (JSON). One file can describe a main sequence,
// sub-sequences, and Red Rabbit checks. Flags INFERRED and UNKNOWN are preserved and shown.
// No PLC contact.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Studio500.Ladder;

public sealed class SequenceDefinition
{
    public const string FormatId = "studio500-sequence/v1";

    [JsonPropertyName("format")] public string Format { get; set; } = FormatId;
    [JsonPropertyName("station")] public string Station { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("draft")] public bool Draft { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
    [JsonPropertyName("sequences")] public List<SequenceEntry> Sequences { get; set; } = new();

    public static SequenceDefinition? Load(string path, out string? error)
    {
        error = null;
        try
        {
            var text = File.ReadAllText(path);
            var d = JsonSerializer.Deserialize<SequenceDefinition>(text, JsonOpt());
            if (d is null) { error = "file was empty"; return null; }
            if (!string.IsNullOrWhiteSpace(d.Format) && d.Format != FormatId)
            {
                error = "unsupported format '" + d.Format + "' (expected " + FormatId + ")";
                return null;
            }
            return d;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>Prefer &lt;stem&gt;.seq.json beside the program or sim, then any *.seq.json in that folder.</summary>
    public static string? FindBeside(string? programOrSimPath)
    {
        if (string.IsNullOrWhiteSpace(programOrSimPath)) return null;
        var dir = Path.GetDirectoryName(programOrSimPath);
        var stem = Path.GetFileNameWithoutExtension(programOrSimPath);
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem)) return null;
        foreach (var name in new[] { stem + ".seq.json", StripSimSuffix(stem) + ".seq.json" })
        {
            var p = Path.Combine(dir, name);
            if (File.Exists(p)) return p;
        }
        var listed = Directory.GetFiles(dir, "*.seq.json");
        return listed.Length == 1 ? listed[0] : listed.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    static string StripSimSuffix(string stem)
    {
        foreach (var s in new[] { "-faults", "-fault", ".sim" })
        {
            if (stem.EndsWith(s, StringComparison.OrdinalIgnoreCase))
                return stem[..^s.Length];
        }
        return stem;
    }

    static JsonSerializerOptions JsonOpt() => new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}

public sealed class SequenceEntry
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>main, sub, red-rabbit, or other.</summary>
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("file")] public int? File { get; set; }
    [JsonPropertyName("flag")] public string? Flag { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
    [JsonPropertyName("steps")] public List<SequenceStep> Steps { get; set; } = new();
}

public sealed class SequenceStep
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>INFERRED or UNKNOWN, when the ladder or comments do not make the step certain.</summary>
    [JsonPropertyName("flag")] public string? Flag { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
    /// <summary>Bits that must be true for this step to be considered active. Empty means the step is never auto-selected from the data table.</summary>
    [JsonPropertyName("activeWhen")] public List<string> ActiveWhen { get; set; } = new();
    /// <summary>"all" (default) or "any".</summary>
    [JsonPropertyName("activeWhenMode")] public string? ActiveWhenMode { get; set; }
    [JsonPropertyName("doneWhen")] public List<string> DoneWhen { get; set; } = new();
    [JsonPropertyName("advanceFile")] public int? AdvanceFile { get; set; }
    [JsonPropertyName("advanceRung")] public int? AdvanceRung { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }

    public bool HasFlag => !string.IsNullOrWhiteSpace(Flag);
    public bool IsInferred => string.Equals(Flag, "INFERRED", StringComparison.OrdinalIgnoreCase);
    public bool IsUnknown => string.Equals(Flag, "UNKNOWN", StringComparison.OrdinalIgnoreCase);
}
