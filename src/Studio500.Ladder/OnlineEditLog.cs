// Copyright (c) Bartlow Enterprises. All rights reserved.
// Logic 1.17.0: every online edit operation (connect, Start Rung Edits, Accept, Test, Untest, Assemble, Cancel, refusals,
// upload compares) is written to studio500-online-edit.log next to the PLC write log. Plain text, one line per operation.
namespace Studio500.Ladder;

public sealed class OnlineEditLog
{
    public const string FileName = "studio500-online-edit.log";
    static readonly object Gate = new();
    public string Path { get; }
    public OnlineEditLog(string? path = null)
    {
        Path = path ?? System.IO.Path.Combine(DefaultDir(), FileName);
    }

    static string DefaultDir()
    {
        try
        {
            var w = Studio500.Core.Plc.WriteCommandLog.Current.Path;
            if (!string.IsNullOrEmpty(w)) return System.IO.Path.GetDirectoryName(w)!;
        }
        catch { }
        return System.IO.Path.GetTempPath();
    }

    /// <summary>Shared log for Logic (tests may replace it).</summary>
    public static OnlineEditLog Shared { get; set; } = new();

    public void Write(string target, string op, string detail)
    {
        var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", System.Globalization.CultureInfo.InvariantCulture)
            + " | " + target + " | " + op + " | " + detail.Replace('\n', ' ').Replace('\r', ' ') + "\n";
        lock (Gate)
        {
            try { File.AppendAllText(Path, line); } catch { }
        }
    }
}
