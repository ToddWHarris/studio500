// Copyright (c) Bartlow Enterprises. All rights reserved.
// Rolling log of PLC writes and commands only (not reads or polling).
// About 1 MB per file, a few rollovers. Disabled when WriteLogEnabled is false
// (config or STUDIO500_WRITE_LOG=0).
using System.Text;

namespace Studio500.Core.Plc;

public sealed class WriteCommandLog
{
    public const int DefaultMaxBytes = 1_000_000;
    public const int DefaultMaxFiles = 4;
    public const string FileName = "studio500-plc-writes.log";

    static readonly object Gate = new();
    static WriteCommandLog? _current;
    static bool? _overrideEnabled;

    public string Path { get; }
    public bool Enabled { get; }
    public int MaxBytes { get; }
    public int MaxFiles { get; }

    public WriteCommandLog(string path, bool enabled, int maxBytes = DefaultMaxBytes, int maxFiles = DefaultMaxFiles)
    {
        Path = path;
        Enabled = enabled;
        MaxBytes = Math.Max(16_384, maxBytes);
        MaxFiles = Math.Clamp(maxFiles, 1, 8);
    }

    public static void Configure(string? directory, bool? enabled, int? maxBytes, int? maxFiles)
    {
        lock (Gate)
        {
            var on = _overrideEnabled ?? enabled ?? EnvEnabled() ?? true;
            var dir = directory ?? System.IO.Path.GetTempPath();
            Directory.CreateDirectory(dir);
            _current = new WriteCommandLog(System.IO.Path.Combine(dir, FileName), on,
                maxBytes ?? DefaultMaxBytes, maxFiles ?? DefaultMaxFiles);
        }
    }

    /// <summary>Set from a later setting, or STUDIO500_WRITE_LOG=0 to turn off.</summary>
    public static void SetEnabled(bool enabled)
    {
        lock (Gate)
        {
            _overrideEnabled = enabled;
            var cur = _current;
            _current = cur is null
                ? new WriteCommandLog(System.IO.Path.Combine(System.IO.Path.GetTempPath(), FileName), enabled)
                : new WriteCommandLog(cur.Path, enabled, cur.MaxBytes, cur.MaxFiles);
        }
    }

    static bool? EnvEnabled()
    {
        var v = Studio500.Core.LegacyNames.GetEnv("STUDIO500_WRITE_LOG");
        if (string.IsNullOrWhiteSpace(v)) return null;
        if (v is "0" or "false" or "off" or "no" or "False" or "OFF") return false;
        if (v is "1" or "true" or "on" or "yes" or "True" or "ON") return true;
        return null;
    }

    /// <summary>OS account recorded on each line (Environment.UserName; no login prompt).</summary>
    public static string User { get; set; } = SafeUser();

    static string SafeUser()
    {
        try { var u = Environment.UserName; return string.IsNullOrWhiteSpace(u) ? "unknown" : u.Replace(' ', '_'); }
        catch { return "unknown"; }
    }

    public static WriteCommandLog Current
    {
        get
        {
            lock (Gate)
            {
                if (_current is null) Configure(null, null, null, null);
                return _current!;
            }
        }
    }

    public static void Write(string host, string kind, string detail, ReadOnlySpan<byte> frame, string? replyHex = null, bool sent = true)
    {
        Current.Append(host, kind, detail, frame, replyHex, sent);
    }

    public void Append(string host, string kind, string detail, ReadOnlySpan<byte> frame, string? replyHex, bool sent)
    {
        if (!Enabled) return;
        var line = new StringBuilder();
        line.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
        line.Append(" ET ");
        line.Append(sent ? "SENT" : "NOT-SENT");
        line.Append(' ').Append(kind);
        line.Append(" host=").Append(host);
        if (!string.IsNullOrWhiteSpace(detail)) line.Append(' ').Append(detail.Replace('\n', ' '));
        if (!frame.IsEmpty) line.Append(" pccc=").Append(Convert.ToHexString(frame).ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(replyHex)) line.Append(" reply=").Append(replyHex);
        // Logic 1.7.8: no editor login, so each line records the OS user that sent it.
        line.Append(" user=").Append(User);
        var text = line.Append('\n').ToString();
        lock (Gate)
        {
            try
            {
                RollIfNeeded(text.Length);
                File.AppendAllText(Path, text, Encoding.UTF8);
            }
            catch
            {
                // Logging must never block a write path.
            }
        }
    }

    void RollIfNeeded(int incoming)
    {
        try
        {
            var fi = new FileInfo(Path);
            if (!fi.Exists || fi.Length + incoming <= MaxBytes) return;
            for (int i = MaxFiles - 1; i >= 1; i--)
            {
                var src = Path + "." + i;
                var dst = Path + "." + (i + 1);
                if (i + 1 >= MaxFiles)
                {
                    if (File.Exists(src)) File.Delete(src);
                    continue;
                }
                if (File.Exists(src))
                {
                    if (File.Exists(dst)) File.Delete(dst);
                    File.Move(src, dst);
                }
            }
            var first = Path + ".1";
            if (File.Exists(first)) File.Delete(first);
            File.Move(Path, first);
        }
        catch { }
    }
}
