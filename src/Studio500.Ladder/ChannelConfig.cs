// Copyright (c) Bartlow Enterprises. All rights reserved.
// Channel 0 serial and Channel 1 Ethernet fields documented in the ML1100 and
// ML1400 user manuals (1763-UM001G, 1766-UM001P). Only those fields. No PCCC
// byte layout is invented here. A changed config is sent on download only if a
// capture proves the 0x47/0x49 write; otherwise it is saved in the project and
// marked as needing a capture. Never change the bench Channel 1 IP (the bench PLC).

namespace Studio500.Ladder;

public sealed class ChannelConfig
{
    public const string Source1100 = "1763-UM001G-EN-P Table 7 (Channel 0 DF1 Full-duplex defaults) and Table 48 (Ethernet Channel 1).";
    public const string Source1400 = "1766-UM001P-EN-P Table 6 (Channel 0 DF1 Full-duplex defaults) and Table 55 (Ethernet Channel 1).";

    public string Family { get; set; } = "ML1100";
    public string SourceNote { get; set; } = Source1100;
    public ChannelConfigSource Source { get; set; } = ChannelConfigSource.ProjectDefaults;
    public string SourceHeader { get; set; } = "";
    public DateTime? SourceTime { get; set; }
    /// <summary>True when Channel 1 IPv4 fields were read from a type 0x49 image.</summary>
    public bool ImageIpv4Decoded { get; set; }
    public Channel0Serial Channel0 { get; set; } = new();
    public Channel1Ethernet Channel1 { get; set; } = new();

    public ChannelConfig Clone() => new()
    {
        Family = Family, SourceNote = SourceNote,
        Source = Source, SourceHeader = SourceHeader, SourceTime = SourceTime,
        ImageIpv4Decoded = ImageIpv4Decoded,
        Channel0 = Channel0.Clone(), Channel1 = Channel1.Clone(),
    };

    /// <summary>Power-up / first-use defaults stated in the user manuals. BOOTP Enable default is 1 (enabled).</summary>
    public static ChannelConfig OfflineDefaults(string family)
    {
        bool ml1400 = family.Contains("1400", StringComparison.OrdinalIgnoreCase);
        var cfg = new ChannelConfig
        {
            Family = ml1400 ? "ML1400" : "ML1100",
            SourceNote = ml1400 ? Source1400 : Source1100,
            Channel0 = new Channel0Serial
            {
                Driver = "DF1 Full-duplex",
                BaudRate = "19.2 Kbps",
                Parity = "None",
                SourceId = 1,
                ControlLine = "No handshaking",
                ErrorDetection = "CRC",
                EmbeddedResponses = "Auto detect",
                DuplicatePacketDetect = true,
                AckTimeoutCounts = 50,
                NakRetries = 3,
                EnqRetries = 3,
                StopBits = 1,
                DataBits = 8,
            },
            Channel1 = new Channel1Ethernet
            {
                IpAddress = "0.0.0.0",
                SubnetMask = "0.0.0.0",
                GatewayAddress = "0.0.0.0",
                DefaultDomainName = "",
                PrimaryNameServer = "0.0.0.0",
                SecondaryNameServer = "0.0.0.0",
                BootpEnable = true,
                DhcpEnable = false,
                SnmpServerEnable = ml1400, // 1766 Table 55 default 1 (enabled); 1763 Table 48 default 0 (disabled), not applicable to ML1100
                SmtpClientEnable = false,
                AutoNegotiate = true,
                PortSetting = "10/100 Mbps Full-duplex/Half-duplex",
                MsgConnectionTimeoutMs = 15000,
                MsgReplyTimeoutMs = 3000,
                InactivityTimeoutMinutes = 30,
                NetworkLinkId = 0,
                StartingDataFileNumber = 0,
                NumberOfPages = 1,
                Dnp3OverIpEnable = false,
                ModbusTcpEnable = false,
                DisableEtherNetIpIncoming = false,
                DisableDuplicateIpDetection = false,
            },
        };
        cfg.Source = ChannelConfigSource.ProjectDefaults;
        cfg.SourceHeader = ChannelConfigImage.Header(ChannelConfigSource.ProjectDefaults, "", null, cfg);
        cfg.ImageIpv4Decoded = false;
        return cfg;
    }

    public static IReadOnlyList<string> Channel0Drivers(string family)
    {
        var list = new List<string>
        {
            "DF1 Full-duplex", "DF1 Half-duplex master", "DF1 Half-duplex slave",
            "DF1 Radio modem", "Modbus RTU master", "Modbus RTU slave", "ASCII",
        };
        if (family.Contains("1400", StringComparison.OrdinalIgnoreCase))
            list.Add("DNP3 slave");
        return list;
    }
}

public sealed class Channel0Serial
{
    public string Driver { get; set; } = "DF1 Full-duplex";
    public string BaudRate { get; set; } = "19.2 Kbps";
    public string Parity { get; set; } = "None";
    public int SourceId { get; set; } = 1;
    public string ControlLine { get; set; } = "No handshaking";
    public string ErrorDetection { get; set; } = "CRC";
    public string EmbeddedResponses { get; set; } = "Auto detect";
    public bool DuplicatePacketDetect { get; set; } = true;
    public int AckTimeoutCounts { get; set; } = 50;
    public int NakRetries { get; set; } = 3;
    public int EnqRetries { get; set; } = 3;
    public int StopBits { get; set; } = 1;
    public int DataBits { get; set; } = 8;
    public Channel0Serial Clone() => (Channel0Serial)MemberwiseClone();
}

public sealed class Channel1Ethernet
{
    public string HardwareAddress { get; set; } = ""; // read-only when known from the processor
    public string IpAddress { get; set; } = "0.0.0.0";
    public string SubnetMask { get; set; } = "0.0.0.0";
    public string GatewayAddress { get; set; } = "0.0.0.0";
    public string DefaultDomainName { get; set; } = "";
    public string PrimaryNameServer { get; set; } = "0.0.0.0";
    public string SecondaryNameServer { get; set; } = "0.0.0.0";
    public bool BootpEnable { get; set; } = true;
    public bool DhcpEnable { get; set; } = false;
    public bool SnmpServerEnable { get; set; }
    public bool SmtpClientEnable { get; set; }
    public bool AutoNegotiate { get; set; } = true;
    public string PortSetting { get; set; } = "10/100 Mbps Full-duplex/Half-duplex";
    public int MsgConnectionTimeoutMs { get; set; } = 15000;
    public int MsgReplyTimeoutMs { get; set; } = 3000;
    public int InactivityTimeoutMinutes { get; set; } = 30;
    public int NetworkLinkId { get; set; }
    public int StartingDataFileNumber { get; set; }
    public int NumberOfPages { get; set; } = 1;
    public bool Dnp3OverIpEnable { get; set; }
    public bool ModbusTcpEnable { get; set; }
    public bool DisableEtherNetIpIncoming { get; set; }
    public bool DisableDuplicateIpDetection { get; set; }
    public Channel1Ethernet Clone() => (Channel1Ethernet)MemberwiseClone();
}
