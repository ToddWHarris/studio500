// Copyright (c) Bartlow Enterprises. All rights reserved.
// Build and optionally send MicroLogix 1100/1400 online-edit PCCC frames
// (CMD 0x0F FNC 0xA9 to file type 0x65). The 2-address-field layout matches
// 1756-PM020J and the loopback emulator. See docs/online-edit-protocol.md.
using Studio500.Core.Plc;
using Studio500.Core.Security;

namespace Studio500.Ladder;

public enum OnlineEditAction { AcceptInsert, AcceptDelete, TestEdits, AssembleEdits, CancelEditsAfterAccept }

public sealed record OnlineEditFrame(int Burst, int Index, string Role, byte[] Pccc, string Note)
{
    public string Hex => Convert.ToHexString(Pccc).ToLowerInvariant();
}

public sealed class OnlineEditDryRun
{
    public const byte Cmd = PcccCommands.CmdUnprotected;
    public const byte FncA9 = PcccCommands.FncOnlineEdit;
    public const byte FileTypeOnlineEdit = PcccCommands.FileTypeOnlineEdit;
    public const string LogName = "studio500-online-edit-dryrun.log";

    /// <summary>Observed burst-open data, 2-field form (capture g/g2).</summary>
    public static readonly byte[] BurstOpenData = [0x01, 0x01, 0x01, 0x00, 0x11, 0x00];
    /// <summary>Observed burst-close data, 2-field form (capture g/g2).</summary>
    public static readonly byte[] BurstCloseData = [0x01, 0x01, 0x01, 0x00, 0x12, 0x00];
    /// <summary>Observed Test Edits middle data, 2-field form (capture g 71952, g2 1164).</summary>
    public static readonly byte[] TestMiddleData = [0x01, 0x01, 0x01, 0x00, 0x14, 0x00];

    readonly List<OnlineEditFrame> _frames = new();
    int _tns = 0x0100;
    public IReadOnlyList<OnlineEditFrame> Frames => _frames;
    public string LogPath { get; }

    public OnlineEditDryRun(string? logPath = null)
    {
        LogPath = logPath ?? Path.Combine(Path.GetTempPath(), LogName);
    }

    /// <summary>Build the three-request 0xA9 burst for one UI step. Does not send.</summary>
    public IReadOnlyList<OnlineEditFrame> Record(OnlineEditAction action, byte[]? middleData, string detail)
    {
        var mid = middleData ?? (action == OnlineEditAction.TestEdits ? TestMiddleData : Array.Empty<byte>());
        if (action == OnlineEditAction.CancelEditsAfterAccept)
        {
            LogLine("DRY-RUN " + action + " Cancel Edits after Accept was not present in captures g/g2. No invented frame. " + detail);
            return Array.Empty<OnlineEditFrame>();
        }
        var burst = (_frames.Count / 3) + 1;
        var made = new List<OnlineEditFrame>
        {
            Add(burst, 1, "open", BuildA9(BurstOpenData), "burst open (observed 01 01 01 00 11 00)"),
            Add(burst, 2, "body", BuildA9(mid), action + " middle: " + detail),
            Add(burst, 3, "close", BuildA9(BurstCloseData), "burst close (observed 01 01 01 00 12 00)")
        };
        LogLine("BUILD " + action + " burst " + burst + " (3x CMD 0x0F FNC 0xA9 type 0x65). " + detail);
        foreach (var f in made)
            LogLine("  " + f.Role + " tns=" + (f.Pccc[2] + (f.Pccc[3] << 8)).ToString("x4") + " " + f.Hex + "  " + f.Note);
        return made;
    }

    /// <summary>Send a previously built burst if policy allows. Logs every frame to the write log.</summary>
    public IReadOnlyList<byte[]> Send(string host, int port, IEnumerable<string>? roles, PlcCommandService svc, IReadOnlyList<OnlineEditFrame> frames, string detail)
    {
        if (frames.Count == 0) return Array.Empty<byte[]>();
        return svc.SendOnlineEditBurst(host, port, roles, frames.Select(f => f.Pccc).ToList(), detail);
    }

    OnlineEditFrame Add(int burst, int index, string role, byte[] pccc, string note)
    {
        var f = new OnlineEditFrame(burst, index, role, pccc, note);
        _frames.Add(f);
        return f;
    }

    /// <summary>2-address-field 0xA9: [CMD STS TNS FNC][size][file=0][type=0x65][elem=0][data], size = data.Length.</summary>
    public byte[] BuildA9(byte[] data)
    {
        var tns = (ushort)_tns++;
        if (_tns > 0xFFFF) _tns = 0x0100;
        return PcccCommands.OnlineEditA9(tns, data);
    }

    /// <summary>2-field assemble body: 01 01 01 00 plus the 16-bit word seen in captures (g2: 0x0CD8, g: 0xF727).</summary>
    public static byte[] AssembleMiddle(ushort assembleWord = 0) =>
        [0x01, 0x01, 0x01, (byte)(assembleWord & 0xFF), (byte)(assembleWord >> 8)];

    public void LogLine(string line)
    {
        try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\n"); }
        catch { }
    }
}
