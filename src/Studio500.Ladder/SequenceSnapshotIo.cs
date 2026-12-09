// Copyright (c) Bartlow Enterprises. All rights reserved.
// Load a recorded data-table snapshot (JSON { "files": { "B3": [1], "I1": [0] } }) into a LiveTable.
using System.Text.Json;

namespace Studio500.Ladder;

public static class SequenceSnapshotIo
{
    public static void Apply(LiveTable live, string json)
    {
        using var d = JsonDocument.Parse(json);
        if (!d.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("snapshot has no files object");
        foreach (var p in files.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("snapshot file " + p.Name + " is not an array");
            var words = new int[p.Value.GetArrayLength()];
            int i = 0;
            foreach (var v in p.Value.EnumerateArray())
                words[i++] = v.GetInt32();
            live.SetFile(p.Name, words);
        }
        live.Online = true;
    }
}
