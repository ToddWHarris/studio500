using System.Text.Json;

namespace Studio500Emulator.MachineSim;

/// <summary>
/// Placeholder until the suite's Studio500.Sim exists. It checks only the envelope (schema "studio500.sim",
/// major version &lt;= 1, processor present) and returns a model that does nothing. It does NOT
/// validate devices, rules or addresses; that is the Studio500.Sim validator's job.
/// </summary>
public sealed class StubSimModelLoader : ISimModelLoader
{
    public const int MaxMajorVersion = 1;

    public SimLoadResult Load(SimLoadContext ctx)
    {
        var errors = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(ctx.Path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return SimLoadResult.Fail("top level must be a JSON object");
            if (!root.TryGetProperty("schema", out var s) || s.GetString() != "studio500.sim")
                errors.Add("schema must be \"studio500.sim\"");
            if (!root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number)
                errors.Add("version is required");
            else if (v.GetInt32() > MaxMajorVersion)
                errors.Add($"version {v.GetInt32()} is newer than this reader ({MaxMajorVersion})");
            if (root.TryGetProperty("processor", out var p) && p.GetString() is string proc && proc.Length > 0)
            {
                if (proc.StartsWith("1766", StringComparison.OrdinalIgnoreCase))
                    errors.Add("processor " + proc + ": MicroLogix 1400 needs the 1766 emulator model; Sim v1 is 1100 only");
                else if (!proc.StartsWith("1763", StringComparison.OrdinalIgnoreCase))
                    errors.Add("processor " + proc + " is not a MicroLogix 1100 (1763) catalog");
            }
            else errors.Add("processor is required");
        }
        catch (JsonException ex) { errors.Add("JSON: " + ex.Message); }
        catch (IOException ex) { errors.Add("read: " + ex.Message); }
        return errors.Count > 0 ? new SimLoadResult(null, errors) : SimLoadResult.Ok(new NoOpSimModel());
    }
}

/// <summary>Does nothing each tick. Lets the host, /sim endpoints and timing be tested without Studio500.Sim.</summary>
public sealed class NoOpSimModel : ISimModel
{
    public long Ticks { get; private set; }
    public void AfterScan(in ScanHookContext ctx) => Ticks++;
    public void Reset(IFieldInputs field) => Ticks = 0;
    public SimModelStatus GetStatus() => new(Array.Empty<SimDeviceState>(), Array.Empty<SimFaultState>());
    public string Describe(in SimEvent e) => e.Kind + " " + e.Source + ":" + e.Code + "=" + e.Value;
}
