// Copyright (c) Bartlow Enterprises. All rights reserved.
// server.listenAddress: the IP the OPC UA stack binds. Same rules on Windows and Linux.
// Empty means "use the host in server.endpointUrl" (legacy). A value must be a
// literal unicast IP. 0.0.0.0 and [::] are refused. 127.0.0.1 / ::1 are loopback.
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Studio500.Core.Config;

public static class ListenBind
{
    public const string LoopbackV4 = "127.0.0.1";

    public static bool TryParse(string? value, out IPAddress? address, out string? error)
    {
        address = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value))
            return true;
        string text = value.Trim();
        if (!IPAddress.TryParse(text, out IPAddress? ip))
        {
            error = "server.listenAddress must be a literal IP address (for example 127.0.0.1), or empty to use the endpoint URL host.";
            return false;
        }
        if (IPAddress.Any.Equals(ip) || IPAddress.IPv6Any.Equals(ip))
        {
            error = "server.listenAddress must not be 0.0.0.0 or [::] (all interfaces). Use 127.0.0.1 or ::1 for loopback, or a specific interface address.";
            return false;
        }
        address = ip;
        return true;
    }

    public static bool IsLoopbackSetting(string? value)
        => TryParse(value, out IPAddress? ip, out _) && ip is not null && IPAddress.IsLoopback(ip);

    /// <summary>True when the OPC UA URL names loopback (127.0.0.1, ::1, or localhost).</summary>
    public static bool IsLoopbackUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        string text = url.Trim().Replace("{hostname}", "x.invalid", StringComparison.OrdinalIgnoreCase);
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri)) return false;
        string host = uri.Host.Trim().Trim('[').TrimEnd(']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host, out IPAddress? ip) && IPAddress.IsLoopback(ip);
    }


    public static string ResolvedUrl(ServerSettings server)
    {
        string advertised = server.ResolvedEndpointUrl();
        if (string.IsNullOrWhiteSpace(server.ListenAddress))
            return advertised;
        var uri = new Uri(advertised);
        var builder = new UriBuilder(uri) { Host = server.ListenAddress.Trim() };
        string url = builder.Uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.Unescaped);
        return url.TrimEnd('/');
    }

    public static int PortOf(string url) => new Uri(url).Port;

    public static IReadOnlyList<IPEndPoint> ListenersOnPort(int port)
        => IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Where(e => e.Port == port)
            .ToList();

    /// <summary>
    /// After the server starts, confirm the process is not listening on all
    /// interfaces when a listenAddress was set. Returns null when the sockets
    /// match the setting. Same check on Windows and Linux.
    /// </summary>
    public static string? CheckBoundSockets(string? listenAddress, int port)
    {
        if (!TryParse(listenAddress, out IPAddress? expected, out string? err))
            return err;
        var listeners = ListenersOnPort(port);
        if (listeners.Count == 0)
            return $"No TCP listener found on port {port} after server start.";
        foreach (IPEndPoint ep in listeners)
        {
            if (expected is null)
                continue;
            if (IPAddress.Any.Equals(ep.Address) || IPAddress.IPv6Any.Equals(ep.Address))
                return $"server.listenAddress is {listenAddress} but the process is listening on {Format(ep)} (all interfaces). Refusing to stay up.";
            if (IPAddress.IsLoopback(expected) && !IPAddress.IsLoopback(ep.Address))
                return $"server.listenAddress is loopback ({listenAddress}) but a listener is on {Format(ep)}.";
            if (!IPAddress.IsLoopback(expected) && !ep.Address.Equals(expected) && !IPAddress.IsLoopback(ep.Address))
                return $"server.listenAddress is {listenAddress} but a listener is on {Format(ep)}.";
        }
        return null;
    }

    public static string Format(IPEndPoint ep) => ep.ToString();

    public static int FreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>Offline checks for --self-test-listen. Returns null on success.</summary>
    public static string? RunBuiltInTests()
    {
        void ExpectOk(string? input)
        {
            if (!TryParse(input, out _, out string? error))
                throw new InvalidOperationException($"expected '{input}' to be accepted, got: {error}");
        }
        void ExpectFail(string? input, string contains)
        {
            if (TryParse(input, out _, out string? error) || error is null || error.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidOperationException($"expected '{input}' to fail with '{contains}', got: {error}");
        }

        ExpectOk(null);
        ExpectOk("");
        ExpectOk("   ");
        ExpectOk("127.0.0.1");
        ExpectOk("::1");
        ExpectOk("10.0.0.5");
        ExpectFail("0.0.0.0", "must not be 0.0.0.0");
        ExpectFail("::", "must not");
        ExpectFail("localhost", "literal IP");
        ExpectFail("not-an-ip", "literal IP");

        if (!IsLoopbackSetting("127.0.0.1") || !IsLoopbackSetting("::1") || IsLoopbackSetting("10.0.0.5") || IsLoopbackSetting(""))
            return "IsLoopbackSetting gave the wrong answer.";

        var loop = new ServerSettings { EndpointUrl = "opc.tcp://{hostname}:4841/Studio500", ListenAddress = "127.0.0.1" };
        string url = ResolvedUrl(loop);
        if (!url.StartsWith("opc.tcp://127.0.0.1:4841", StringComparison.Ordinal) || !url.Contains("/Studio500", StringComparison.Ordinal))
            return "ResolvedUrl for loopback failed: " + url;

        var empty = new ServerSettings { EndpointUrl = "opc.tcp://example.invalid:4840/Studio500", ListenAddress = "" };
        if (ResolvedUrl(empty) != "opc.tcp://example.invalid:4840/Studio500")
            return "ResolvedUrl with empty listenAddress should keep the advertised URL: " + ResolvedUrl(empty);

        var cfg = new ProjectConfig { ProjectName = "ListenSelfTest", Server = new ServerSettings { EndpointUrl = "opc.tcp://127.0.0.1:4841/Studio500", ListenAddress = "0.0.0.0" } };
        var errors = ConfigStore.Validate(cfg);
        if (!errors.Any(e => e.Contains("must not be 0.0.0.0", StringComparison.Ordinal)))
            return "ConfigStore.Validate should reject listenAddress 0.0.0.0. Got: " + string.Join("; ", errors);

        var okCfg = new ProjectConfig { ProjectName = "ListenSelfTest", Server = new ServerSettings { EndpointUrl = "opc.tcp://127.0.0.1:4841/Studio500", ListenAddress = "127.0.0.1" } };
        var okErrors = ConfigStore.Validate(okCfg);
        if (okErrors.Any(e => e.Contains("listenAddress", StringComparison.Ordinal)))
            return "ConfigStore.Validate should accept listenAddress 127.0.0.1. Got: " + string.Join("; ", okErrors);

        return null;
    }
}
