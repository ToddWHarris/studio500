// Copyright (c) Bartlow Enterprises. All rights reserved.
// In-process activity log for the status window. Not a protocol change.
namespace Studio500Emulator;

public static class EmulatorLog
{
    public const int MaxLines = 500;
    static readonly object Gate = new();
    static readonly List<string> Lines = new();

    public static event Action? Changed;
    public static string? LastWrite { get; private set; }
    public static DateTime? LastWriteAt { get; private set; }

    public static IReadOnlyList<string> Snapshot()
    {
        lock (Gate) return Lines.ToArray();
    }

    public static void Write(string message)
    {
        var line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message;
        lock (Gate)
        {
            Lines.Add(line);
            while (Lines.Count > MaxLines) Lines.RemoveAt(0);
        }
        Changed?.Invoke();
    }

    public static void NoteWrite(string client, string address, string value)
    {
        LastWrite = (string.IsNullOrWhiteSpace(client) ? "local" : client) + "  " + address + " = " + value;
        LastWriteAt = DateTime.Now;
        Write("Last write: " + LastWrite);
    }

    public static void NoteComms(string? client)
    {
        // High-rate; do not log every packet. The faceplate COMM LED uses EnipServer.Packets.
        _ = client;
    }
}
