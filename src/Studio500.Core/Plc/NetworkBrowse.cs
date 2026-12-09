// Copyright (c) Bartlow Enterprises. All rights reserved.
// RSLinx Classic-style network browse for Communications > Device Browser, with two driver types:
//   "EtherNet/IP Driver" (default name AB_ETHIP-1): automatic browse by an EtherNet/IP List Identity (0x0063)
//      request over UDP, sent only on the interface and subnet the user picked (no default to all interfaces).
//   "Ethernet devices" (default name AB_ETH-1): a user-entered Host Name list. Each host gets a unicast TCP
//      List Identity; if that is not answered, a Register Session (0x0065) proves the host is an EtherNet/IP
//      endpoint; otherwise the row is Not responding. Unicast TCP reaches across routers.
// Names: "EtherNet/IP driver (AB_ETHIP-x)" (1747-RM001G-EN-P App. A p. A-18), "Ethernet devices", "AB_ETH-1",
// "station mapping", "Host Name" (1761-UM006E-EN-P pp. 3-5 to 3-7), red X (LINX-GR002B-EN-P Ch. 3 Tree control).
// SAFETY: never binds 0.0.0.0 or ::; never sends to 255.255.255.255; the exclude list (default: blockIps in plc-access.json, shipped empty; visible and editable in Exclude List...) is checked before any contact, and replies from excluded addresses are
// dropped and never shown. Browse only reads identity. No PCCC, no writes.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Studio500.Core.Plc;

/// <summary>Auto browse settings for an EtherNet/IP Driver. Null or no interface means browse is off.</summary>
public sealed class BrowseSettings
{
    /// <summary>IPv4 address of the local interface to send from and listen on. Never 0.0.0.0. No default.</summary>
    public string? InterfaceAddress { get; set; }
    /// <summary>Prefix length of that interface (from the interface itself; the user cannot widen it).</summary>
    public int? PrefixLength { get; set; }
    /// <summary>EtherNet/IP encapsulation port to browse (44818 on a real network; a free loopback port in test mode).</summary>
    public int Port { get; set; } = EnipPcccClient.DefaultPort;
    /// <summary>Loopback test mode for the emulator: unicast to 127.0.0.1:Port only, then a TCP List Identity at the same port.</summary>
    public bool LoopbackTest { get; set; }
    /// <summary>How long one discovery cycle waits for replies.</summary>
    public int TimeoutMs { get; set; } = 1500;
}

public sealed record LocalInterface(string Name, string Address, int PrefixLength, bool IsLoopback)
{
    public string Subnet => NetworkBrowse.SubnetText(IPAddress.Parse(Address), PrefixLength);
    public string Display => Name + "  " + Address + "/" + PrefixLength + (IsLoopback ? "  (loopback, test mode only)" : "  subnet " + Subnet);
}

public sealed record AutoBrowsePlan(IPAddress BindAddress, IPEndPoint Destination, bool Broadcast, bool LoopbackTest, string Subnet, int TimeoutMs);

/// <summary>One List Identity identity item (CIP Identity, item type 0x000C).</summary>
public sealed record ListIdentityItem(
    ushort EncapVersion, string SocketAddress, int SocketPort, ushort Vendor, ushort DeviceType, ushort ProductCode,
    byte RevMajor, byte RevMinor, ushort Status, uint Serial, string ProductName, byte? State);

public enum BrowseState { Responding, NotResponding, Excluded, NotBrowsed }

/// <summary>One Device Browser device row. Fields not read are null; the UI shows them as blank, never guessed.</summary>
public sealed record BrowseRow(
    string DriverName, string Address, int Port, BrowseState State, string Source,
    string? ProductName, ushort? Vendor, ushort? DeviceType, ushort? ProductCode, string? Revision,
    ushort? Status, uint? Serial, string? Detail = null, bool PreviouslyRecognized = false)
{
    public string Key => Address + ":" + Port;
    /// <summary>RSLinx Classic marks a device it recognized before and now cannot with a red X (LINX-GR002B-EN-P Ch. 3).</summary>
    public bool RedX => State == BrowseState.NotResponding && PreviouslyRecognized;
    public string StatusText => State switch
    {
        BrowseState.Responding => Status is ushort s ? "0x" + s.ToString("X4", CultureInfo.InvariantCulture) : "Responding",
        BrowseState.Excluded => NetworkBrowse.ExcludedText,
        BrowseState.NotBrowsed => NetworkBrowse.NotBrowsedText,
        _ => PreviouslyRecognized ? NetworkBrowse.NotRespondingText + " (X)" : NetworkBrowse.NotRespondingText,
    };
    public string ProductCodeText => NetworkBrowse.ProductCodeText(Vendor, DeviceType, ProductCode);
}

public sealed record AutoBrowseResult(IReadOnlyList<BrowseRow> Rows, int Sent, int Received, int Dropped, string? Error);

public static class NetworkBrowse
{
    public const string NotRespondingText = "Not responding";
    public const string ExcludedText = "Excluded (not contacted)";
    public const string NotBrowsedText = "Not browsed yet";
    public const string BrowseOffText = "Browse is off: no interface selected. To browse its subnet: Configure Drivers..., select this EtherNet/IP Driver, click Configure..., and choose an Interface. Its saved stations are still asked directly.";
    public const string SourceUdp = "List Identity (UDP)";
    public const string SourceTcp = "List Identity (TCP)";
    public const string SourceRegister = "Register Session";

    /// <summary>Default exclude list: blockIps in plc-access.json (see PlcAccessSettings). Shipped default is empty.
    /// Used when a connections file has no browseExclude yet. The list is editable.</summary>
    public static string[] ShippedExclude => PlcAccessSettings.BlockIps;

    // ---------------- exclude list ----------------

    /// <summary>Seed the shipped default only when the file has no exclude list at all (an edited list is kept as is).</summary>
    public static bool EnsureShippedExclude(PlcConnectionFile file)
    {
        if (file.BrowseExclude is not null) return false;
        file.BrowseExclude = new(ShippedExclude);
        return true;
    }

    public static void RestoreShippedExclude(PlcConnectionFile file)
    {
        file.BrowseExclude ??= new();
        foreach (var ip in ShippedExclude)
            if (!file.BrowseExclude.Any(e => SameIp(e, ip))) file.BrowseExclude.Add(ip);
    }

    public static bool IsShippedExclude(string ip) => ShippedExclude.Any(s => SameIp(s, ip));

    public static Func<IPAddress, bool> ExcludeFilter(IEnumerable<string>? list)
    {
        var set = new HashSet<IPAddress>();
        foreach (var s in list ?? Enumerable.Empty<string>())
            if (TryIp(s, out var a)) set.Add(a);
        return a => set.Contains(Norm(a));
    }

    public static bool IsExcluded(PlcConnectionFile file, string host) =>
        TryIp(host, out var a) && ExcludeFilter(file.BrowseExclude)(a);

    public static string? ValidateExcludeEntry(string? text)
    {
        if (!TryIp(text, out var a) || a.AddressFamily != AddressFamily.InterNetwork) return "Enter one IPv4 address (for example 192.0.2.10).";
        if (a.Equals(IPAddress.Any)) return "0.0.0.0 is not a device address.";
        return null;
    }

    static bool SameIp(string a, string b) => TryIp(a, out var x) && TryIp(b, out var y) && x.Equals(y);

    static IPAddress Norm(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;

    public static bool TryIp(string? s, out IPAddress addr)
    {
        addr = IPAddress.None;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.Trim().Trim('[', ']');
        // Dotted IPv4 only with plain decimal octets (no octal or short forms that IPAddress.Parse would accept).
        if (t.Contains('.') && !t.Contains(':'))
        {
            var parts = t.Split('.');
            if (parts.Length != 4) return false;
            var b = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                if (parts[i].Length is 0 or > 3 || !parts[i].All(char.IsAsciiDigit)) return false;
                int v = int.Parse(parts[i], CultureInfo.InvariantCulture);
                if (v > 255) return false;
                b[i] = (byte)v;
            }
            addr = new IPAddress(b);
            return true;
        }
        if (IPAddress.TryParse(t, out var p)) { addr = Norm(p); return true; }
        return false;
    }

    // ---------------- interfaces and the auto browse plan ----------------

    /// <summary>Local IPv4 interfaces that are up. The UI lists these; nothing is pre-selected.</summary>
    public static List<LocalInterface> LocalIPv4Interfaces()
    {
        var list = new List<LocalInterface>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback) continue;
                foreach (var u in ni.GetIPProperties().UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    list.Add(new LocalInterface(ni.Name, u.Address.ToString(), u.PrefixLength, IPAddress.IsLoopback(u.Address)));
                }
            }
        }
        catch { /* no interfaces readable: the picker stays empty and browse stays off */ }
        return list;
    }

    public static IPAddress DirectedBroadcast(IPAddress addr, int prefix)
    {
        uint ip = BinaryPrimitives.ReadUInt32BigEndian(addr.GetAddressBytes());
        uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, ip | ~mask);
        return new IPAddress(b);
    }

    public static string SubnetText(IPAddress addr, int prefix)
    {
        uint ip = BinaryPrimitives.ReadUInt32BigEndian(addr.GetAddressBytes());
        uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, ip & mask);
        return new IPAddress(b) + "/" + prefix;
    }

    /// <summary>
    /// Pure safety gate for an auto browse. Returns a plan, or null with the reason. Rules: an interface must be chosen
    /// (no default); it must be one of the local interfaces passed in; the socket binds that address (never 0.0.0.0);
    /// a real browse sends only to that subnet's directed broadcast (never 255.255.255.255) with prefix 16 to 30;
    /// loopback test mode needs a loopback interface and sends unicast to 127.0.0.1 only.
    /// </summary>
    public static AutoBrowsePlan? PlanAutoBrowse(PlcDriver driver, IReadOnlyList<LocalInterface> interfaces, out string? error)
    {
        error = null;
        if (driver.Type != PlcDriver.EtherNetIp) { error = "Auto browse is only for an EtherNet/IP Driver."; return null; }
        var b = driver.Browse;
        if (b is null || string.IsNullOrWhiteSpace(b.InterfaceAddress)) { error = BrowseOffText; return null; }
        if (!TryIp(b.InterfaceAddress, out var addr) || addr.AddressFamily != AddressFamily.InterNetwork)
        { error = "Interface address " + b.InterfaceAddress + " is not an IPv4 address."; return null; }
        if (addr.Equals(IPAddress.Any) || addr.Equals(IPAddress.Broadcast))
        { error = "Refusing to bind " + addr + ". Choose a specific interface address."; return null; }
        if (b.Port is < 1 or > 65535) { error = "Port must be 1 to 65535."; return null; }
        int timeout = Math.Clamp(b.TimeoutMs, 200, 10000);
        var match = interfaces.FirstOrDefault(i => TryIp(i.Address, out var a) && a.Equals(addr));
        if (b.LoopbackTest)
        {
            if (!IPAddress.IsLoopback(addr)) { error = "Loopback test mode needs the loopback interface (127.0.0.1)."; return null; }
            return new AutoBrowsePlan(addr, new IPEndPoint(IPAddress.Loopback, b.Port), false, true, "127.0.0.1 (loopback test)", timeout);
        }
        if (IPAddress.IsLoopback(addr)) { error = "The loopback interface is for Loopback test mode only. Tick Loopback test mode, or choose a network interface."; return null; }
        if (match is null) { error = "Interface " + addr + " is not on this computer now. Choose it again in the driver configuration."; return null; }
        int prefix = match.PrefixLength;
        if (b.PrefixLength is int p && p != prefix) { error = "Saved subnet /" + p + " does not match the interface (/" + prefix + "). Choose the interface again."; return null; }
        if (prefix is < 16 or > 30) { error = "Subnet /" + prefix + " is not browsed (allowed /16 to /30)."; return null; }
        var dest = DirectedBroadcast(addr, prefix);
        if (dest.Equals(IPAddress.Broadcast)) { error = "Refusing 255.255.255.255."; return null; }
        return new AutoBrowsePlan(addr, new IPEndPoint(dest, b.Port), true, false, SubnetText(addr, prefix), timeout);
    }

    // ---------------- List Identity encode / decode ----------------

    public static byte[] ListIdentityRequest(ulong senderContext = 0)
    {
        var pkt = new byte[24];
        BinaryPrimitives.WriteUInt16LittleEndian(pkt, 0x0063);
        BinaryPrimitives.WriteUInt64LittleEndian(pkt.AsSpan(12), senderContext);
        return pkt;
    }

    /// <summary>Parse a List Identity reply (24-byte encapsulation header + CPF items). Layout as in our bench capture
    /// the 20261122-b2 browse UDP capture (pcapng) and the team's DownloadController.ListIdentityReply.</summary>
    public static bool TryParseListIdentity(ReadOnlySpan<byte> pkt, out ListIdentityItem? item, out string? error)
    {
        item = null; error = null;
        if (pkt.Length < 24) { error = "short reply"; return false; }
        ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(pkt);
        ushort len = BinaryPrimitives.ReadUInt16LittleEndian(pkt[2..]);
        uint status = BinaryPrimitives.ReadUInt32LittleEndian(pkt[8..]);
        if (cmd != 0x0063) { error = "not a List Identity reply (command 0x" + cmd.ToString("X4", CultureInfo.InvariantCulture) + ")"; return false; }
        if (status != 0) { error = "List Identity ENIP status 0x" + status.ToString("X8", CultureInfo.InvariantCulture); return false; }
        if (len == 0) { error = "List Identity request (no items)"; return false; }
        if (24 + len > pkt.Length) { error = "truncated reply"; return false; }
        var b = pkt.Slice(24, len);
        if (b.Length < 2) { error = "short item list"; return false; }
        int count = BinaryPrimitives.ReadUInt16LittleEndian(b);
        int off = 2;
        for (int i = 0; i < count && off + 4 <= b.Length; i++)
        {
            ushort typ = BinaryPrimitives.ReadUInt16LittleEndian(b[off..]);
            ushort ilen = BinaryPrimitives.ReadUInt16LittleEndian(b[(off + 2)..]);
            off += 4;
            if (off + ilen > b.Length) { error = "truncated item"; return false; }
            if (typ == 0x000C)
            {
                var d = b.Slice(off, ilen);
                if (d.Length < 33) { error = "short identity item"; return false; }
                ushort ver = BinaryPrimitives.ReadUInt16LittleEndian(d);
                int sport = BinaryPrimitives.ReadUInt16BigEndian(d[4..]);
                string sip = new IPAddress(d.Slice(6, 4)).ToString();
                ushort vendor = BinaryPrimitives.ReadUInt16LittleEndian(d[18..]);
                ushort dtype = BinaryPrimitives.ReadUInt16LittleEndian(d[20..]);
                ushort prod = BinaryPrimitives.ReadUInt16LittleEndian(d[22..]);
                byte maj = d[24], min = d[25];
                ushort st = BinaryPrimitives.ReadUInt16LittleEndian(d[26..]);
                uint serial = BinaryPrimitives.ReadUInt32LittleEndian(d[28..]);
                int nlen = d[32];
                if (33 + nlen > d.Length) { error = "product name runs past the item"; return false; }
                string name = Encoding.ASCII.GetString(d.Slice(33, nlen));
                byte? state = 33 + nlen < d.Length ? d[33 + nlen] : null;
                item = new ListIdentityItem(ver, sip, sport, vendor, dtype, prod, maj, min, st, serial, name, state);
                return true;
            }
            off += ilen;
        }
        error = "no identity item";
        return false;
    }

    public static BrowseRow RowFrom(string driver, string address, int port, ListIdentityItem id, string source) =>
        new(driver, address, port, BrowseState.Responding, source, id.ProductName, id.Vendor, id.DeviceType, id.ProductCode,
            id.RevMajor.ToString(CultureInfo.InvariantCulture) + "." + id.RevMinor.ToString(CultureInfo.InvariantCulture),
            id.Status, id.Serial);

    // ---------------- catalog from our own records only ----------------

    /// <summary>Product code to catalog, ONLY from our own records. Today one entry: the bench MicroLogix 1100
    /// (List Identity vendor 1, device type 0x0C, product 185, name "1763-L16BWA B/9.00"), from capture
    /// the 20261122-b2 browse UDP capture (pcapng) and bench/download-spec.md line 3. Anything else shows the raw code.</summary>
    public static readonly IReadOnlyDictionary<(ushort Vendor, ushort DeviceType, ushort ProductCode), (string Catalog, string Source)> CatalogRecords =
        new Dictionary<(ushort, ushort, ushort), (string, string)>
        {
            [(1, 0x0C, 185)] = ("1763-L16BWA", "bench List Identity capture 20261122-b2"),
        };

    public static string? CatalogFor(ushort? vendor, ushort? deviceType, ushort? productCode) =>
        vendor is ushort v && deviceType is ushort t && productCode is ushort p && CatalogRecords.TryGetValue((v, t, p), out var c) ? c.Catalog : null;

    public static string ProductCodeText(ushort? vendor, ushort? deviceType, ushort? productCode)
    {
        if (productCode is not ushort p) return "";
        var cat = CatalogFor(vendor, deviceType, p);
        return cat is null ? p.ToString(CultureInfo.InvariantCulture) : p.ToString(CultureInfo.InvariantCulture) + " (" + cat + ")";
    }

    // ---------------- auto browse (UDP) ----------------

    /// <summary>Pure reply filter used by AutoBrowseAsync: drop replies from an excluded source address or whose identity
    /// item names an excluded address. Dropped replies are never turned into rows.</summary>
    public static BrowseRow? AcceptReply(string driverName, IPEndPoint from, ReadOnlySpan<byte> pkt, Func<IPAddress, bool> excluded, out bool dropped)
    {
        dropped = false;
        var src = Norm(from.Address);
        if (excluded(src)) { dropped = true; return null; }
        if (!TryParseListIdentity(pkt, out var id, out _) || id is null) return null;
        if (TryIp(id.SocketAddress, out var inner) && !inner.Equals(IPAddress.Any) && excluded(inner)) { dropped = true; return null; }
        return RowFrom(driverName, src.ToString(), from.Port, id, SourceUdp);
    }

    /// <summary>One discovery cycle. Binds the plan's interface address only, sends one List Identity, collects
    /// replies until the timeout. In loopback test mode, if nothing answered over UDP, a TCP List Identity (and then
    /// Register Session) is tried on 127.0.0.1 at the same port, because the emulator answers only over TCP. No fallback
    /// after any UDP reply (including a dropped one), so an excluded responder is never contacted further.</summary>
    public static async Task<AutoBrowseResult> AutoBrowseAsync(string driverName, AutoBrowsePlan plan, Func<IPAddress, bool> excluded, CancellationToken ct = default)
    {
        if (plan.BindAddress.Equals(IPAddress.Any) || plan.BindAddress.Equals(IPAddress.IPv6Any))
            return new([], 0, 0, 0, "Refusing to bind 0.0.0.0.");
        if (plan.Destination.Address.Equals(IPAddress.Broadcast))
            return new([], 0, 0, 0, "Refusing 255.255.255.255.");
        if (plan.LoopbackTest && !IPAddress.IsLoopback(plan.Destination.Address))
            return new([], 0, 0, 0, "Loopback test mode sends to 127.0.0.1 only.");
        var rows = new Dictionary<string, BrowseRow>();
        int received = 0, dropped = 0, sent = 0;
        try
        {
            using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            udp.Bind(new IPEndPoint(plan.BindAddress, 0));
            if (plan.Broadcast) udp.EnableBroadcast = true;
            var req = ListIdentityRequest((ulong)Random.Shared.NextInt64());
            await udp.SendToAsync(req, SocketFlags.None, plan.Destination, ct).ConfigureAwait(false);
            sent = 1;
            var buf = new byte[1500];
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < plan.TimeoutMs)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1, plan.TimeoutMs - sw.ElapsedMilliseconds)));
                SocketReceiveFromResult r;
                try { r = await udp.ReceiveFromAsync(buf, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { break; }
                catch (SocketException) { break; }
                received++;
                var from = (IPEndPoint)r.RemoteEndPoint;
                var row = AcceptReply(driverName, from, buf.AsSpan(0, r.ReceivedBytes), excluded, out bool drop);
                if (drop) { dropped++; continue; }
                if (row is not null) rows[row.Address] = row with { Port = plan.Destination.Port };
            }
        }
        catch (SocketException ex) { return new(rows.Values.ToList(), sent, received, dropped, "UDP browse failed: " + ex.Message); }
        if (plan.LoopbackTest && received == 0 && !excluded(IPAddress.Loopback))
        {
            var r = await ProbeHostAsync(driverName, "127.0.0.1", plan.Destination.Port, excluded, plan.TimeoutMs, ct).ConfigureAwait(false);
            if (r.State == BrowseState.Responding) rows[r.Address] = r;
        }
        return new(rows.Values.OrderBy(r => r.Address, StringComparer.Ordinal).ToList(), sent, received, dropped, null);
    }

    // ---------------- manual browse (Ethernet devices, unicast TCP) ----------------

    /// <summary>Unicast identity probe of one listed host: TCP List Identity, then Register Session. Excluded hosts are
    /// never contacted. Read-only: no PCCC, no CIP connection, no write.</summary>
    public static async Task<BrowseRow> ProbeHostAsync(string driverName, string host, int port, Func<IPAddress, bool> excluded, int timeoutMs = 1500, CancellationToken ct = default)
    {
        if (!TryIp(host, out var addr) || addr.Equals(IPAddress.Any) || addr.Equals(IPAddress.IPv6Any) || addr.Equals(IPAddress.Broadcast))
            return new(driverName, host, port, BrowseState.NotResponding, "", null, null, null, null, null, null, null, "Enter a specific IP address (host names are not resolved).");
        if (excluded(addr))
            return new(driverName, addr.ToString(), port, BrowseState.Excluded, "", null, null, null, null, null, null, null, "On the exclude list. Not contacted.");
        if (addr.AddressFamily == AddressFamily.InterNetwork && addr.GetAddressBytes()[0] >= 224)
            return new(driverName, addr.ToString(), port, BrowseState.NotResponding, "", null, null, null, null, null, null, null, "Multicast addresses are not browsed.");
        string? liError;
        try
        {
            var pkt = await TcpExchangeAsync(addr, port, ListIdentityRequest(), timeoutMs, ct).ConfigureAwait(false);
            if (TryParseListIdentity(pkt, out var id, out liError) && id is not null)
                return RowFrom(driverName, addr.ToString(), port, id, SourceTcp);
        }
        catch (Exception ex) when (ex is SocketException or IOException or TimeoutException or OperationCanceledException)
        {
            return new(driverName, addr.ToString(), port, BrowseState.NotResponding, "", null, null, null, null, null, null, null, OneLine(ex.Message));
        }
        // List Identity not answered: Register Session proves an EtherNet/IP endpoint is there.
        try
        {
            var reg = new byte[28];
            BinaryPrimitives.WriteUInt16LittleEndian(reg, 0x0065);
            BinaryPrimitives.WriteUInt16LittleEndian(reg.AsSpan(2), 4);
            reg[24] = 1;
            var r = await TcpExchangeAsync(addr, port, reg, timeoutMs, ct, unregister: true).ConfigureAwait(false);
            uint st = r.Length >= 12 ? BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(8)) : uint.MaxValue;
            uint session = r.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(4)) : 0;
            if (r.Length >= 28 && BinaryPrimitives.ReadUInt16LittleEndian(r) == 0x0065 && st == 0 && session != 0)
                return new(driverName, addr.ToString(), port, BrowseState.Responding, SourceRegister, null, null, null, null, null, null, null,
                    "EtherNet/IP session accepted; identity not reported (" + (liError ?? "List Identity not answered") + ").");
            return new(driverName, addr.ToString(), port, BrowseState.NotResponding, "", null, null, null, null, null, null, null,
                "List Identity: " + (liError ?? "no reply") + "; Register Session status 0x" + st.ToString("X8", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is SocketException or IOException or TimeoutException or OperationCanceledException)
        {
            return new(driverName, addr.ToString(), port, BrowseState.NotResponding, "", null, null, null, null, null, null, null, OneLine(ex.Message));
        }
    }

    public static async Task<List<BrowseRow>> BrowseHostListAsync(PlcDriver driver, Func<IPAddress, bool> excluded, int timeoutMs = 1500, CancellationToken ct = default)
    {
        var tasks = driver.Stations.Select(s => ProbeHostAsync(driver.Name, s.Ip, s.Port <= 0 ? EnipPcccClient.DefaultPort : s.Port, excluded, timeoutMs, ct)).ToList();
        var rows = await Task.WhenAll(tasks).ConfigureAwait(false);
        return rows.ToList();
    }

    static async Task<byte[]> TcpExchangeAsync(IPAddress addr, int port, byte[] request, int timeoutMs, CancellationToken ct, bool unregister = false)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        using var tcp = new TcpClient(addr.AddressFamily);
        await tcp.ConnectAsync(addr, port, cts.Token).ConfigureAwait(false);
        using var s = tcp.GetStream();
        await s.WriteAsync(request, cts.Token).ConfigureAwait(false);
        var hdr = new byte[24];
        await s.ReadExactlyAsync(hdr, cts.Token).ConfigureAwait(false);
        int len = BinaryPrimitives.ReadUInt16LittleEndian(hdr.AsSpan(2));
        var all = new byte[24 + len];
        hdr.CopyTo(all, 0);
        if (len > 0) await s.ReadExactlyAsync(all.AsMemory(24, len), cts.Token).ConfigureAwait(false);
        if (unregister && all.Length >= 8)
        {
            var un = new byte[24];
            BinaryPrimitives.WriteUInt16LittleEndian(un, 0x0066);
            Buffer.BlockCopy(all, 4, un, 4, 4);
            try { await s.WriteAsync(un, cts.Token).ConfigureAwait(false); } catch { }
        }
        return all;
    }

    // ---------------- red X memory ----------------

    /// <summary>Merge a new cycle into the shown rows the same way as before: a device seen before that is now missing or failing
    /// stays in the list as Not responding with the red X, until the user removes it.</summary>
    public static List<BrowseRow> MergeCycle(IReadOnlyList<BrowseRow> shown, IReadOnlyList<BrowseRow> cycle)
    {
        var byKey = cycle.ToDictionary(r => r.Key);
        var result = new List<BrowseRow>();
        foreach (var old in shown)
        {
            bool wasSeen = old.State == BrowseState.Responding || old.PreviouslyRecognized;
            if (byKey.TryGetValue(old.Key, out var now))
            {
                byKey.Remove(old.Key);
                result.Add(now.State == BrowseState.NotResponding && wasSeen
                    ? now with { PreviouslyRecognized = true, ProductName = old.ProductName, Vendor = old.Vendor, DeviceType = old.DeviceType, ProductCode = old.ProductCode, Revision = old.Revision, Serial = old.Serial, Status = null }
                    : now);
            }
            else if (wasSeen && old.State is not (BrowseState.Excluded or BrowseState.NotBrowsed))
                result.Add(old with { State = BrowseState.NotResponding, PreviouslyRecognized = true, Status = null, Detail = "Recognized before, not answering now." });
        }
        result.AddRange(byKey.Values);
        return result;
    }

    // ---------------- driver names ----------------

    public static string DefaultNameStem(string type) => type == PlcDriver.EthernetDevices ? "AB_ETH-" : "AB_ETHIP-";

    public static string NextDriverName(PlcConnectionFile file, string type)
    {
        var stem = DefaultNameStem(type);
        for (int n = 1; n < 100; n++)
            if (!file.Drivers.Any(d => string.Equals(d.Name, stem + n, StringComparison.OrdinalIgnoreCase))) return stem + n;
        return stem + "x";
    }

    public static string FormatTable(IEnumerable<BrowseRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join("  ", Head.Select(h => h.Text.PadRight(h.Width))));
        foreach (var r in rows) sb.AppendLine(string.Join("  ", Cells(r).Select((c, i) => c.PadRight(Head[i].Width))));
        return sb.ToString();
    }

    /// <summary>Device Browser list headings used by Logic, Setup and the server --browse output.</summary>
    public static readonly (string Text, int Width)[] Head =
    [
        ("Address", 16), ("Status", 26), ("Product Name", 22), ("Source", 20), ("Vendor", 6), ("Device Type", 11), ("Product Code", 20), ("Revision", 8)
    ];

    public static string[] Cells(BrowseRow r) =>
    [
        (r.RedX ? "X " : "") + r.Address + (r.Port == EnipPcccClient.DefaultPort ? "" : ":" + r.Port.ToString(CultureInfo.InvariantCulture)),
        // Status and Source come right after Address (retest #38/#39: the old last columns were off the right edge).
        r.StatusText,
        r.ProductName ?? "",
        r.Source,
        r.Vendor?.ToString(CultureInfo.InvariantCulture) ?? "",
        r.DeviceType is ushort t ? "0x" + t.ToString("X2", CultureInfo.InvariantCulture) : "",
        r.ProductCodeText,
        r.Revision ?? "",
    ];

    static string OneLine(string s)
    {
        s = s.Replace('\n', ' ').Replace('\r', ' ').Trim();
        return s.Length > 160 ? s[..157] + "..." : s;
    }
}
