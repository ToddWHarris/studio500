// Copyright (c) Bartlow Enterprises. All rights reserved.
// Pure rules for the online-bar comms icon (4 squares) and the comms-loss fault window, so Verify can test them
// without a window. RSLogix 500 help 199293 (Online toolbar): "a rotating ladder icon when online". Our icon
// is the 4-square glyph; it steps one square per good poll and freezes when a poll gets no reply.
using System.Globalization;

namespace Studio500.Ladder;

public static class CommsIndicator
{
    public static readonly TimeSpan LossTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Index (0..3) of the lit square, or -1 when frozen (offline or the last poll got no reply).</summary>
    public static int ActiveCell(bool online, bool lastPollOk, long polls)
        => online && lastPollOk ? (int)(polls % 4) : -1;

    /// <summary>True when online and no good reply for longer than the timeout (default 10 s).</summary>
    public static bool Lost(bool online, DateTime lastGoodUtc, DateTime nowUtc, TimeSpan? timeout = null)
        => online && lastGoodUtc != default && nowUtc - lastGoodUtc > (timeout ?? LossTimeout);

    public static string TargetWord(bool emulator) => emulator ? "EMULATOR" : "PLC";

    public static string LostTitle(bool emulator) => "Communication lost with the " + (emulator ? "emulator" : "PLC");

    /// <summary>Body of the modal fault window. lastGoodLocal is in the user's local time zone.</summary>
    public static string LostMessage(bool emulator, string ipPort, DateTime lastGoodLocal, TimeSpan? timeout = null)
        => "No good reply from the " + TargetWord(emulator) + " at " + ipPort + " for more than "
           + (timeout ?? LossTimeout).TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " seconds.\n\n"
           + "Last good reply: " + lastGoodLocal.ToString("h:mm:ss tt", CultureInfo.InvariantCulture) + " "
           + LocalZoneAbbrev(lastGoodLocal) + ".\n\n"
           + "Studio 500 Logic is now Offline. Your edits are kept and nothing was written to the "
           + TargetWord(emulator) + ". Check the cable, the IP address, and that the " + (emulator ? "emulator" : "controller")
           + " is powered, then use Comms > Go Online.";

    static string LocalZoneAbbrev(DateTime local)
    {
        var tz = TimeZoneInfo.Local;
        string n = tz.IsDaylightSavingTime(local) ? tz.DaylightName : tz.StandardName;
        // Short label: "Eastern Standard Time" -> "EST"; IANA ids like "America/New_York" are kept as is.
        if (n.Contains(' ')) return string.Concat(n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]));
        return n;
    }
}
