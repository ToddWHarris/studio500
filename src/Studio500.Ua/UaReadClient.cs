// Copyright (c) Bartlow Enterprises. All rights reserved.
// Shared UA connection used by the CLI and Windows configuration app. Anonymous
// by default; the CLI can log in with a user name and password (Operator users
// may write whitelisted tags).
// Uses the 2.0.2 ManagedSession API from ConsoleReferenceClient / MinimalClient.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Client.Subscriptions;
using Opc.Ua.Client.Subscriptions.Streaming;

namespace Studio500.Ua;

public sealed class UaReadClient : IAsyncDisposable
{
    private readonly IHost _host;
    public ManagedSession Session { get; }

    private UaReadClient(IHost host, ManagedSession session) { _host = host; Session = session; }

    public static async Task<UaReadClient> ConnectAsync(string endpoint, bool trustServer, string pkiRoot,
        CancellationToken ct, bool insecure = false, IUserIdentity? identity = null)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "opc.tcp")
            throw new ArgumentException("Endpoint must be an opc.tcp URL.");
        HostApplicationBuilder b = Host.CreateApplicationBuilder();
        b.Logging.ClearProviders();
        b.Logging.AddSimpleConsole(o => o.SingleLine = true);
        b.Logging.SetMinimumLevel(LogLevel.Warning);
        b.Services.AddOpcUa().AddClient(o =>
        {
            o.ApplicationName = "Studio500.ReadClient";
            o.ApplicationUri = $"urn:{System.Net.Dns.GetHostName()}:BartlowEnterprises:Studio500.ReadClient";
            o.ProductUri = "urn:bartlow-enterprises:studio500:client";
            o.PkiRoot = Path.GetFullPath(pkiRoot);
            // Only explicitly enabled for the local bench test. Default is false.
            o.AutoAcceptUntrustedCertificates = trustServer;
            o.Session = new ManagedSessionOptions
            {
                ReconnectPolicy = new ReconnectPolicyOptions { MaxRetries = 2 },
                // Eager identity is fine for this short-lived CLI session (a user
                // name token does not expire). IdentityProvider needs a secret store.
#pragma warning disable CS0618
                Identity = identity,
#pragma warning restore CS0618
            };
        }).AddDiscoveryAndConnect(o =>
        {
            o.DiscoveryUrl = endpoint;
            o.SecurityMode = insecure ? MessageSecurityMode.None : MessageSecurityMode.SignAndEncrypt;
            o.SecurityPolicyUri = insecure ? SecurityPolicies.None : SecurityPolicies.Basic256Sha256;
        });
        IHost host = b.Build();
        try
        {
            await host.StartAsync(ct).ConfigureAwait(false);
            var connect = host.Services.GetRequiredService<Func<CancellationToken, Task<ManagedSession>>>();
            ManagedSession session = await connect(ct).ConfigureAwait(false);
            return new UaReadClient(host, session);
        }
        catch
        {
            await host.StopAsync(CancellationToken.None).ConfigureAwait(false);
            host.Dispose();
            throw;
        }
    }

    /// <summary>Raw GetEndpoints on the discovery URL (SecurityPolicy None, no session).</summary>
    public static async Task<List<EndpointDescription>> GetEndpointsAsync(string discoveryUrl, CancellationToken ct)
    {
        var telemetry = DefaultTelemetry.Create(_ => { });
        using var disc = await DiscoveryClient.CreateAsync(new Uri(discoveryUrl), telemetry, DiagnosticsMasks.None, ct).ConfigureAwait(false);
        var list = new List<EndpointDescription>();
        foreach (EndpointDescription ep in await disc.GetEndpointsAsync(default, ct).ConfigureAwait(false)) list.Add(ep);
        return list;
    }

    public async Task<List<ReferenceDescription>> BrowseAsync(NodeId nodeId, CancellationToken ct)
    {
        var browser = new Browser(Session)
        {
            BrowseDirection = BrowseDirection.Forward,
            ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
            IncludeSubtypes = true,
            NodeClassMask = (uint)(NodeClass.Object | NodeClass.Variable),
        };
        ArrayOf<ReferenceDescription> refs = await browser.BrowseAsync(nodeId, ct).ConfigureAwait(false);
        var list = new List<ReferenceDescription>();
        foreach (ReferenceDescription r in refs) list.Add(r);
        return list;
    }

    /// <summary>Accepts a NodeId (ns=...;s=... or i=...) or Objects/Project/Machine/Tag.</summary>
    public async Task<NodeId> ResolveAsync(string idOrPath, CancellationToken ct)
    {
        if (idOrPath.StartsWith("ns=", StringComparison.Ordinal) || idOrPath.StartsWith("i=", StringComparison.Ordinal)
            || idOrPath.StartsWith("s=", StringComparison.Ordinal))
            return NodeId.Parse(idOrPath);
        string[] parts = idOrPath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && parts[0] == "Objects") parts = parts.Skip(1).ToArray();
        NodeId node = ObjectIds.ObjectsFolder;
        foreach (string part in parts)
        {
            var children = await BrowseAsync(node, ct).ConfigureAwait(false);
            var matches = new List<ReferenceDescription>();
            foreach (ReferenceDescription child in children)
                if (child.BrowseName.Name == part) matches.Add(child);
            if (matches.Count != 1)
                throw new InvalidOperationException($"Path component '{part}' has {matches.Count} matches below {node}.");
            node = ExpandedNodeId.ToNodeId(matches[0].NodeId, Session.NamespaceUris);
            if (node.IsNull) throw new InvalidOperationException("Remote node cannot be resolved locally.");
        }
        return node;
    }

    /// <summary>Low-level Read preserves Bad quality rather than throwing it away.</summary>
    public async Task<DataValue> ReadAsync(NodeId nodeId, CancellationToken ct)
    {
        ReadResponse response = await Session.ReadAsync(null, 0, TimestampsToReturn.Both,
            [new ReadValueId { NodeId = nodeId, AttributeId = Attributes.Value }], ct).ConfigureAwait(false);
        return response.Results[0];
    }

    /// <summary>Reads several Value attributes in one request. Order matches nodeIds.</summary>
    public async Task<List<DataValue>> ReadManyAsync(IReadOnlyList<NodeId> nodeIds, CancellationToken ct)
    {
        var request = new ReadValueId[nodeIds.Count];
        for (int i = 0; i < nodeIds.Count; i++)
            request[i] = new ReadValueId { NodeId = nodeIds[i], AttributeId = Attributes.Value };
        ReadResponse response = await Session.ReadAsync(null, 0, TimestampsToReturn.Both, request, ct).ConfigureAwait(false);
        var list = new List<DataValue>(nodeIds.Count);
        foreach (DataValue v in response.Results) list.Add(v);
        return list;
    }

    /// <summary>Writes one Value attribute. Returns the server's status for that node.</summary>
    public async Task<StatusCode> WriteAsync(NodeId nodeId, Variant value, CancellationToken ct)
    {
        WriteResponse response = await Session.WriteAsync(null,
            [new WriteValue { NodeId = nodeId, AttributeId = Attributes.Value, Value = new DataValue(value) }], ct).ConfigureAwait(false);
        return response.Results[0];
    }

    /// <summary>NodeId of Project/Machine/Child in the namespace, per the server's string NodeId scheme.</summary>
    public NodeId StudioNodeId(string path)
    {
        int ns = Session.NamespaceUris.GetIndex(StudioNamespaceUri);
        if (ns < 0) throw new InvalidOperationException("Server does not expose the Studio 500 namespace " + StudioNamespaceUri);
        return new NodeId(path, (ushort)ns);
    }

    public const string StudioNamespaceUri = "urn:bartlow-enterprises:studio500";

    public async Task SubscribeAsync(NodeId nodeId, Action<DataValue> callback, CancellationToken ct)
    {
        await foreach (DataValueChange change in Session.DefaultStreaming
            .SubscribeDataChangesAsync(nodeId, ct: ct).WithCancellation(ct).ConfigureAwait(false))
            callback(change.Value);
    }

    public static string Format(DataValue v) => $"{v.WrappedValue} | {v.StatusCode} | source {v.SourceTimestamp}";

    public async ValueTask DisposeAsync()
    {
        await Session.DisposeAsync().ConfigureAwait(false);
        await _host.StopAsync(CancellationToken.None).ConfigureAwait(false);
        _host.Dispose();
    }
}
