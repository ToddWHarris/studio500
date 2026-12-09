using Studio500.View.Comms;

namespace Studio500.View;

/// <summary>Fixed, deterministic values for every address a project knows (no PLC). Used by the offline render tests
/// and, since 0.4.4, by the Designer canvas preview that shares the runtime renderer.</summary>
static class PreviewSeed
{
    public static Dictionary<string, object> Values(StationProject project)
    {
        var vals = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        int k = 0;
        foreach (var t in project.Tags.Values.OrderBy(t => t.Address, StringComparer.Ordinal))
        {
            k++;
            SlcAddress a;
            try { a = SlcAddress.Parse(t.Address, project.Io); } catch { continue; }
            vals[a.Canonical] = a.IsBit ? (k % 3 == 0) : a.IsFloat ? (object)(float)(k * 1.25) : (short)(k % 17);
        }
        foreach (var w in new[] { "N7:10", "N7:11", "N7:8" }) vals.TryAdd(w, (short)0);
        return vals;
    }
}
