// Copyright (c) Bartlow Enterprises. All rights reserved.
// Read Channel 1 IPv4 fields from a type 0x49 image using the word-swapped
// encoding already proven for Channel 1 IP (download-spec: bench
// 00 c0 fa 02 = the bench PLC IP at offset 38). Subnet, gateway and name servers
// use that same encoding in the four 4-byte words that follow. Other 0x47/0x49
// fields (BOOTP, MAC, timeouts, Channel 0 serial) are not decoded here; no
// capture or manual has placed them. No network I/O.

namespace Studio500.Ladder;

public enum ChannelConfigSource
{
    ProjectDefaults,
    LastUpload,
    Processor,
}

public static class ChannelConfigImage
{
    /// <summary>Offset of the word-swapped Channel 1 IP in a 138-byte type 0x49 file.</summary>
    public const int Channel1IpOffset = 38;
    public const int Channel1MaskOffset = 42;
    public const int Channel1GatewayOffset = 46;
    public const int Channel1Dns1Offset = 50;
    public const int Channel1Dns2Offset = 54;
    public const int Type49Size = 138;
    public const int Type47Size = 90;

    /// <summary>Decode b,a,d,c (word-swapped a.b.c.d), the same layout as DownloadPlan.Channel1ContainsIp.</summary>
    public static bool TryReadWordSwappedIpv4(ReadOnlySpan<byte> data, int offset, out string ip)
    {
        ip = "";
        if (offset < 0 || offset + 4 > data.Length) return false;
        int a = data[offset + 1], b = data[offset], c = data[offset + 3], d = data[offset + 2];
        ip = a + "." + b + "." + c + "." + d;
        return true;
    }

    public static ChannelConfig FromImage(byte[]? t47, byte[] t49, string family, ChannelConfigSource source, string where, DateTime when)
    {
        if (t49 is null) throw new ArgumentNullException(nameof(t49));
        var cfg = ChannelConfig.OfflineDefaults(family);
        cfg.Source = source;
        cfg.SourceTime = when;
        cfg.ImageIpv4Decoded = false;
        if (TryReadWordSwappedIpv4(t49, Channel1IpOffset, out var ip))
        {
            cfg.Channel1.IpAddress = ip;
            cfg.ImageIpv4Decoded = true;
        }
        if (TryReadWordSwappedIpv4(t49, Channel1MaskOffset, out var mask))
            cfg.Channel1.SubnetMask = mask;
        if (TryReadWordSwappedIpv4(t49, Channel1GatewayOffset, out var gw))
            cfg.Channel1.GatewayAddress = gw;
        if (TryReadWordSwappedIpv4(t49, Channel1Dns1Offset, out var dns1))
            cfg.Channel1.PrimaryNameServer = dns1;
        if (TryReadWordSwappedIpv4(t49, Channel1Dns2Offset, out var dns2))
            cfg.Channel1.SecondaryNameServer = dns2;
        cfg.SourceHeader = Header(source, where, when, cfg);
        cfg.SourceNote = cfg.SourceNote
            + " Channel 1 IP, subnet, gateway and name servers are the word-swapped IPv4 words at offsets 38, 42, 46, 50 and 54 of type 0x49 (same encoding as the documented Channel 1 IP). BOOTP, DHCP, MAC, timeouts and Channel 0 serial are not decoded from 0x47/0x49 (no captured layout) and are not shown as processor values.";
        return cfg;
    }

    public static ChannelConfig? TryFromUploadFolder(string? dir, string? family = null)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;
        string? Find(int typ)
        {
            var hits = Directory.EnumerateFiles(dir)
                .Select(Path.GetFileName)
                .Where(n => n is not null && n.Contains("_type" + typ.ToString("x2"), StringComparison.OrdinalIgnoreCase))
                .Cast<string>()
                .ToList();
            return hits.Count == 0 ? null : Path.Combine(dir, hits[0]);
        }
        var p49 = Find(0x49);
        if (p49 is null) return null;
        var t49 = File.ReadAllBytes(p49);
        byte[]? t47 = null;
        var p47 = Find(0x47);
        if (p47 is not null) t47 = File.ReadAllBytes(p47);
        var when = File.GetLastWriteTime(p49);
        var stamp = TryFolderStamp(dir);
        if (stamp is { } s) when = s;
        var fam = family ?? "ML1100";
        return FromImage(t47, t49, fam, ChannelConfigSource.LastUpload, dir, when);
    }

    public static string Header(ChannelConfigSource source, string where, DateTime? when, ChannelConfig cfg)
    {
        var t = when is { } w ? w.ToString("h:mm:ss tt") + " ET on " + (when.Value).ToString("yyyy-MM-dd") : "";
        return source switch
        {
            ChannelConfigSource.Processor =>
                "Showing: processor (online)" + (string.IsNullOrWhiteSpace(where) ? "" : ", read from " + where) + (t.Length == 0 ? "." : ", " + t + "."),
            ChannelConfigSource.LastUpload =>
                "Showing: last upload" + (t.Length == 0 ? "" : ", " + t) + (string.IsNullOrWhiteSpace(where) ? "." : ", from " + where + "."),
            _ =>
                "Showing: project defaults (" + (cfg.Family.Contains("1400", StringComparison.OrdinalIgnoreCase) ? ChannelConfig.Source1400 : ChannelConfig.Source1100) + ") No 0x47/0x49 image is loaded. IP 0.0.0.0 means undefined.",
        };
    }

    public static DateTime? TryFolderStamp(string dir)
    {
        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (name.Length >= 15 && DateTime.TryParseExact(name[..15], "yyyyMMdd-HHmmss",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var t))
            return t;
        return null;
    }
}
