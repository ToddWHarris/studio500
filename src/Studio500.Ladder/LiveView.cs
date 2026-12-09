// Copyright (c) Bartlow Enterprises. All rights reserved.
// What a data-table or status view shows: live words from the online monitor while online,
// the file image only offline. Shared by the Avalonia windows and Verify. Never writes a PLC.
using System.Globalization;

namespace Studio500.Ladder;

public enum LiveSource { File, Live, PartlyLive, NotReadYet }

public static class LiveView
{
    /// <summary>
    /// The words a data file window shows. Online, every word that came back from the PLC replaces the
    /// file word; a word that was not read keeps the file value and is counted in <paramref name="unread"/>.
    /// Offline (live null or not online), the file image as is.
    /// </summary>
    public static DataFile Compose(DataFile file, LiveTable? live, out int unread, out LiveSource source)
    {
        unread = 0;
        if (live is not { Online: true })
        {
            source = LiveSource.File;
            return file;
        }
        int n = file.Words.Count;
        var w = new int[n];
        for (int i = 0; i < n; i++)
        {
            var v = live.GetWord(file.Key, i);
            if (v is int x) w[i] = x;
            else { w[i] = file.Words[i]; unread++; }
        }
        source = n == 0 || unread == 0 ? LiveSource.Live : unread == n ? LiveSource.NotReadYet : LiveSource.PartlyLive;
        return new DataFile(file.TypeName, file.FileNumber, w);
    }

    /// <summary>"Live from the PLC at <plc-ip>:44818, read every 400 ms (last read 2:54:07 PM)."</summary>
    public static string Banner(LiveTable live)
    {
        string at = string.IsNullOrWhiteSpace(live.PlcIp) ? "" : " at " + live.PlcIp + ":" + live.Port;
        string every = live.PollMs > 0 ? ", read every " + live.PollMs.ToString(CultureInfo.InvariantCulture) + " ms" : "";
        string last = live.Utc == default ? "" : " (last read " + live.Utc.ToLocalTime().ToString("h:mm:ss tt", CultureInfo.InvariantCulture) + ")";
        return "Live from the PLC" + at + every + last + ".";
    }

    public static string DataBanner(LiveSource source, int unread, int total, LiveTable? live)
        => source switch
        {
            LiveSource.Live => Banner(live!),
            LiveSource.PartlyLive => Banner(live!) + " " + unread + " of " + total + " words were not read from the PLC; those cells show the file image.",
            LiveSource.NotReadYet => "Online, but this file has not been read from the PLC yet"
                + (string.IsNullOrWhiteSpace(live?.Error) ? "" : " (" + live!.Error + ")") + ". Showing the file image.",
            _ => "",
        };

    /// <summary>Forces Enabled / Installed from live S:1/5 and S:1/6, or null when S:1 has not been read.</summary>
    public static string? ForcesText(LiveTable live)
    {
        if (live.GetWord("S2", 1) is not int s1) return null;
        return "Forces Enabled (S:1/5) " + (((s1 >> 5) & 1) == 1 ? "Yes" : "No")
            + ", Forces Installed (S:1/6) " + (((s1 >> 6) & 1) == 1 ? "Yes" : "No") + ".";
    }
}
